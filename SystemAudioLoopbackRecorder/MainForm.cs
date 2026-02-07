using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using NAudio.Wave.SampleProviders;

namespace SystemAudioLoopbackRecorder
{
    public partial class MainForm : Form
    {
        private WasapiLoopbackCapture? _capture;

        private WaveFileWriter? _fullWriter;
        private WaveFileWriter? _segmentWriter;

        private readonly WaveFormat _targetFormat = new(16000, 16, 1);
        private string? _outputPath;

        private int _segmentSeconds = 12; // tune: 8-20s recommended
        private long _segmentBytesWritten = 0;
        private string? _segmentDir;

        private BufferedWaveProvider? _buffer;
        private SampleToWaveProvider16? _pcm16;

        private readonly ConcurrentQueue<string> _pendingSegments = new();
        private CancellationTokenSource? _cts;
        private Task? _worker;

        private readonly WhisperCppRunner _whisper = new();
        private readonly SkillNoteEngine _skill = new();

        public MainForm()
        {
            InitializeComponent();
            LoadAudioDevices();
            UpdateUi(isRecording: false);
            LoadDefaults();
        }

        private void LoadDefaults()
        {
            comboPreset.SelectedIndex = 0;
            comboMode.SelectedIndex = 0;
            txtLang.Text = "zh";
            ApplyPreset(PresetMode.Course);

            numSegment.Value = _segmentSeconds;
            lblStatus.Text = "Idle. Configure whisper.exe and model.bin, then Start.";
        }


        private void comboPreset_SelectedIndexChanged(object? sender, EventArgs e)
        {
            var preset = comboPreset.SelectedIndex switch
            {
                0 => PresetMode.Course,
                1 => PresetMode.Meeting,
                _ => PresetMode.Interview
            };
            ApplyPreset(preset);
        }

        private void ApplyPreset(PresetMode preset)
        {
            // Preset controls only UI defaults (user can still override before Start)
            switch (preset)
            {
                case PresetMode.Course:
                    comboMode.SelectedIndex = 0; // 中文为主
                    txtLang.Text = "zh";
                    numSegment.Value = 12;
                    break;
                case PresetMode.Meeting:
                    comboMode.SelectedIndex = 2; // 混合
                    txtLang.Text = "zh"; // unused in mixed, but keep
                    numSegment.Value = 10;
                    break;
                case PresetMode.Interview:
                    comboMode.SelectedIndex = 2; // 混合
                    txtLang.Text = "zh";
                    numSegment.Value = 14;
                    break;
            }
        }

        private void LoadAudioDevices()
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                comboDevices.DisplayMember = "FriendlyName";
                comboDevices.Items.Clear();

                foreach (var d in devices)
                    comboDevices.Items.Add(d);

                var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                for (int i = 0; i < comboDevices.Items.Count; i++)
                {
                    if (comboDevices.Items[i] is MMDevice md && md.ID == def.ID)
                    {
                        comboDevices.SelectedIndex = i;
                        break;
                    }
                }
                if (comboDevices.SelectedIndex < 0 && comboDevices.Items.Count > 0)
                    comboDevices.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to enumerate audio devices:\n" + ex.Message,
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnRefresh_Click(object sender, EventArgs e) => LoadAudioDevices();

        private void btnChooseOutput_Click(object sender, EventArgs e)
        {
            using var sfd = new SaveFileDialog();
            sfd.Filter = "WAV audio (*.wav)|*.wav";
            sfd.FileName = $"system-audio-{DateTime.Now:yyyyMMdd-HHmmss}.wav";
            if (sfd.ShowDialog(this) == DialogResult.OK)
            {
                _outputPath = sfd.FileName;
                txtOutput.Text = _outputPath;
            }
        }

        private void btnPickWhisperExe_Click(object sender, EventArgs e)
        {
            using var ofd = new OpenFileDialog();
            ofd.Filter = "Executable (*.exe)|*.exe";
            ofd.Title = "Select whisper.cpp executable (whisper-cli.exe / main.exe)";
            if (ofd.ShowDialog(this) == DialogResult.OK)
                txtWhisperExe.Text = ofd.FileName;
        }

        private void btnPickModel_Click(object sender, EventArgs e)
        {
            using var ofd = new OpenFileDialog();
            ofd.Filter = "Model (*.bin;*.gguf)|*.bin;*.gguf|All files (*.*)|*.*";
            ofd.Title = "Select whisper model file (ggml/gguf)";
            if (ofd.ShowDialog(this) == DialogResult.OK)
                txtModel.Text = ofd.FileName;
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (_capture != null) return;

            if (comboDevices.SelectedItem is not MMDevice device)
            {
                MessageBox.Show("Please select a playback device.", "Info",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (string.IsNullOrWhiteSpace(_outputPath))
            {
                var doc = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                _outputPath = Path.Combine(doc, $"system-audio-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
                txtOutput.Text = _outputPath;
            }

            if (string.IsNullOrWhiteSpace(txtWhisperExe.Text) || !File.Exists(txtWhisperExe.Text))
            {
                MessageBox.Show("Please select whisper.cpp executable (whisper-cli.exe / main.exe).",
                    "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (string.IsNullOrWhiteSpace(txtModel.Text) || !File.Exists(txtModel.Text))
            {
                MessageBox.Show("Please select whisper model file.", "Info",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _segmentSeconds = (int)numSegment.Value;
            var lang = string.IsNullOrWhiteSpace(txtLang.Text) ? "zh" : txtLang.Text.Trim();

            var mode = comboMode.SelectedIndex switch
            {
                0 => LanguageMode.ChinesePrimary,
                1 => LanguageMode.EnglishPrimary,
                _ => LanguageMode.Mixed
            };

            // Sensible defaults for whisper language codes
            if (string.IsNullOrWhiteSpace(txtLang.Text))
                lang = mode == LanguageMode.EnglishPrimary ? "en" : "zh";

            _whisper.WhisperExePath = txtWhisperExe.Text.Trim();
            _whisper.ModelPath = txtModel.Text.Trim();
            _whisper.Language = lang;
            _whisper.Mode = mode;

            _skill.Mode = mode;

            // Apply preset to rule toggles + uncertainty sensitivity
            var preset = comboPreset.SelectedIndex switch
            {
                0 => PresetMode.Course,
                1 => PresetMode.Meeting,
                _ => PresetMode.Interview
            };

            if (preset == PresetMode.Course)
            {
                _skill.EnableDefinitions = true;
                _skill.EnableSteps = true;
                _skill.EnableNumbers = true;
                _skill.EnableWarnings = true;
                _skill.EnableConclusions = true;
                _skill.EnableActions = false;
                _skill.UncertaintySensitivity = 1;
            }
            else if (preset == PresetMode.Meeting)
            {
                _skill.EnableDefinitions = false;
                _skill.EnableSteps = false;
                _skill.EnableNumbers = true;
                _skill.EnableWarnings = true;
                _skill.EnableConclusions = true;
                _skill.EnableActions = true;
                _skill.UncertaintySensitivity = 2;
            }
            else // Interview
            {
                _skill.EnableDefinitions = false;
                _skill.EnableSteps = false;
                _skill.EnableNumbers = true;
                _skill.EnableWarnings = true;
                _skill.EnableConclusions = true;
                _skill.EnableActions = false;
                _skill.UncertaintySensitivity = 1;
            }

            try
            {
                _segmentDir = Path.Combine(Path.GetDirectoryName(_outputPath!)!, "segments_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(_segmentDir);

                _capture = new WasapiLoopbackCapture(device);
                var sourceFormat = _capture.WaveFormat;

                _buffer = new BufferedWaveProvider(sourceFormat) { DiscardOnBufferOverflow = true };

                _capture.DataAvailable += (s, a) =>
                {
                    _buffer.AddSamples(a.Buffer, 0, a.BytesRecorded);
                    // DataAvailable is raised on a non-UI thread -> marshal to UI
                    if (!IsDisposed && lblStatus.IsHandleCreated)
                    {
                        try { BeginInvoke(() => lblStatus.Text = $"Recording... {DateTime.Now:T}"); }
                        catch { }
                    }
                };
                _capture.RecordingStopped += Capture_RecordingStopped;

                // Pipeline: buffer -> sample provider -> mono -> resample -> pcm16
                ISampleProvider sampleProvider = _buffer.ToSampleProvider();

                if (sourceFormat.Channels == 2)
                {
                    sampleProvider = new StereoToMonoSampleProvider(sampleProvider) { LeftVolume = 0.5f, RightVolume = 0.5f };
                }
                else if (sourceFormat.Channels > 2)
                {
                    sampleProvider = new MultiplexingSampleProvider(new[] { sampleProvider }, 1);
                }

                var resampled = new WdlResamplingSampleProvider(sampleProvider, _targetFormat.SampleRate);
                _pcm16 = new SampleToWaveProvider16(resampled);

                _fullWriter = new WaveFileWriter(_outputPath!, _pcm16.WaveFormat);
                OpenNewSegmentWriter();

                // start background worker for transcription + notes
                _cts = new CancellationTokenSource();
                _worker = Task.Run(() => WorkerLoop(_cts.Token));

                _writeTimer.Interval = 50;
                _writeTimer.Tick += WriteTimer_Tick;
                _writeTimer.Start();

                richTranscript.Clear();
                richNotes.Clear();
                richNotes.AppendText("【要点笔记】\n\n");

                _capture.StartRecording();
                UpdateUi(isRecording: true);
            }
            catch (Exception ex)
            {
                Cleanup();
                MessageBox.Show("Failed to start:\n" + ex.Message,
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void WriteTimer_Tick(object? sender, EventArgs e)
        {
            if (_pcm16 == null || _fullWriter == null || _segmentWriter == null) return;

            byte[] readBuf = new byte[_pcm16.WaveFormat.AverageBytesPerSecond / 20]; // ~50ms
            int read = _pcm16.Read(readBuf, 0, readBuf.Length);
            if (read <= 0) return;

            _fullWriter.Write(readBuf, 0, read);
            _segmentWriter.Write(readBuf, 0, read);
            _segmentBytesWritten += read;

            // roll segment
            var segLimit = (long)_pcm16.WaveFormat.AverageBytesPerSecond * _segmentSeconds;
            if (_segmentBytesWritten >= segLimit)
            {
                CloseSegmentWriterAndEnqueue();
                OpenNewSegmentWriter();
            }

            try
            {
                var fi = new FileInfo(_outputPath!);
                lblInfo.Text = $"Full WAV size: {fi.Length / 1024.0:F1} KB | Segment: {_segmentSeconds}s | Pending: {_pendingSegments.Count}";
            }
            catch { }
        }

        private void OpenNewSegmentWriter()
        {
            _segmentBytesWritten = 0;
            var segPath = Path.Combine(_segmentDir!, $"seg-{DateTime.Now:HHmmssfff}.wav");
            _segmentWriter = new WaveFileWriter(segPath, _targetFormat);
            lblSegDir.Text = _segmentDir!;
        }

        private void CloseSegmentWriterAndEnqueue()
        {
            if (_segmentWriter == null) return;
            var path = (_segmentWriter.Filename); // NAudio internal filename
            _segmentWriter.Dispose();
            _segmentWriter = null;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                _pendingSegments.Enqueue(path);
        }

        private async Task WorkerLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                if (_pendingSegments.TryDequeue(out var segPath))
                {
                    try
                    {
                        // transcribe
                        var text = await _whisper.TranscribeWavAsync(segPath, ct);
                        text = (text ?? "").Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            // UI append transcript
                            BeginInvoke(() =>
                            {
                                richTranscript.AppendText(text + "\n");
                            });

                            // rules -> notes
                            var notes = _skill.ProcessChunk(text);
                            if (notes.Count > 0)
                            {
                                BeginInvoke(() =>
                                {
                                    foreach (var line in notes)
                                        richNotes.AppendText(line + "\n");
                                    richNotes.AppendText("\n");
                                });
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        BeginInvoke(() =>
                        {
                            richNotes.AppendText($"- 【转写错误】{ex.Message}\n\n");
                        });
                    }
                    finally
                    {
                        // optionally delete segment files to save space
                        try { File.Delete(segPath); } catch { }
                        // delete whisper output txt if created
                        try
                        {
                            var baseName = Path.Combine(Path.GetDirectoryName(segPath)!, Path.GetFileNameWithoutExtension(segPath) + ".whisper.txt");
                            if (File.Exists(baseName)) File.Delete(baseName);
                        }
                        catch { }
                    }
                }
                else
                {
                    await Task.Delay(120, ct);
                }
            }
        }

        private void btnStop_Click(object sender, EventArgs e) => StopRecording();

        private void StopRecording()
        {
            try { _capture?.StopRecording(); } catch { }
        }

        private void Capture_RecordingStopped(object? sender, StoppedEventArgs e)
        {
            _writeTimer.Stop();

            // close segment and enqueue last partial one (if any bytes written)
            try
            {
                if (_segmentWriter != null)
                {
                    if (_segmentBytesWritten > 0)
                    {
                        CloseSegmentWriterAndEnqueue();
                    }
                    else
                    {
                        _segmentWriter.Dispose();
                        _segmentWriter = null;
                    }
                }
            }
            catch { }

            // stop worker
            try { _cts?.Cancel(); } catch { }
            try { _worker?.Wait(800); } catch { }

            if (e.Exception != null)
            {
                BeginInvoke(() => MessageBox.Show("Recording stopped due to an error:\n" + e.Exception.Message,
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
            }

            Cleanup();
            UpdateUi(isRecording: false);
            if (!IsDisposed && lblStatus.IsHandleCreated)
            {
                try { BeginInvoke(() => lblStatus.Text = "Stopped."); }
                catch { }
            }
        }

        private void Cleanup()
        {
            try { _fullWriter?.Dispose(); } catch { }
            _fullWriter = null;

            try { _segmentWriter?.Dispose(); } catch { }
            _segmentWriter = null;

            try { _capture?.Dispose(); } catch { }
            _capture = null;

            _buffer = null;
            _pcm16 = null;

            try { _cts?.Dispose(); } catch { }
            _cts = null;
            _worker = null;

            while (_pendingSegments.TryDequeue(out _)) { }
        }

        private void UpdateUi(bool isRecording)
        {
            btnStart.Enabled = !isRecording;
            btnStop.Enabled = isRecording;
            comboDevices.Enabled = !isRecording;
            btnRefresh.Enabled = !isRecording;
            btnChooseOutput.Enabled = !isRecording;

            grpWhisper.Enabled = !isRecording; // freeze config during run
            numSegment.Enabled = !isRecording;
            txtLang.Enabled = !isRecording;
            comboMode.Enabled = !isRecording;
            comboPreset.Enabled = !isRecording;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_capture != null)
            {
                StopRecording();
            }
            base.OnFormClosing(e);
        }
    }
}
