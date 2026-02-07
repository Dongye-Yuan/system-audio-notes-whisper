using System;
using System.Drawing;
using System.Windows.Forms;

namespace SystemAudioLoopbackRecorder
{
    public partial class MainForm : Form
    {
        private ComboBox comboDevices = new ComboBox();
        private Button btnRefresh = new Button();
        private TextBox txtOutput = new TextBox();
        private Button btnChooseOutput = new Button();
        private Button btnStart = new Button();
        private Button btnStop = new Button();
        private Label lblStatus = new Label();
        private Label lblInfo = new Label();
        private Label lblSegDir = new Label();
        private System.Windows.Forms.Timer _writeTimer = new System.Windows.Forms.Timer();

        private GroupBox grpWhisper = new GroupBox();
        private TextBox txtWhisperExe = new TextBox();
        private Button btnPickWhisperExe = new Button();
        private TextBox txtModel = new TextBox();
        private Button btnPickModel = new Button();
        private TextBox txtLang = new TextBox();
        private NumericUpDown numSegment = new NumericUpDown();
        private ComboBox comboMode = new ComboBox();
        private ComboBox comboPreset = new ComboBox();

        private TabControl tabs = new TabControl();
        private TabPage tabTranscript = new TabPage("Transcript");
        private TabPage tabNotes = new TabPage("Notes");
        private RichTextBox richTranscript = new RichTextBox();
        private RichTextBox richNotes = new RichTextBox();

        private void InitializeComponent()
        {
            this.Text = "System Audio Notes (Local Whisper MVP) — WASAPI Loopback + whisper.cpp";
            this.ClientSize = new Size(980, 620);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;

            var lblDev = new Label()
            {
                Text = "Playback device (render endpoint):",
                Location = new Point(16, 16),
                AutoSize = true
            };

            comboDevices.Location = new Point(16, 40);
            comboDevices.Size = new Size(680, 28);
            comboDevices.DropDownStyle = ComboBoxStyle.DropDownList;

            btnRefresh.Text = "Refresh";
            btnRefresh.Location = new Point(710, 38);
            btnRefresh.Size = new Size(110, 30);
            btnRefresh.Click += btnRefresh_Click;

            var lblOut = new Label()
            {
                Text = "Full output WAV (16kHz mono):",
                Location = new Point(16, 78),
                AutoSize = true
            };

            txtOutput.Location = new Point(16, 102);
            txtOutput.Size = new Size(680, 28);
            txtOutput.ReadOnly = true;

            btnChooseOutput.Text = "Choose...";
            btnChooseOutput.Location = new Point(710, 100);
            btnChooseOutput.Size = new Size(110, 30);
            btnChooseOutput.Click += btnChooseOutput_Click;

            // Whisper config group
            grpWhisper.Text = "Local STT (whisper.cpp CLI)";
            grpWhisper.Location = new Point(16, 140);
            grpWhisper.Size = new Size(804, 190);

            var lblPreset = new Label { Text = "preset:", Location = new Point(12, 28), AutoSize = true };
            comboPreset.Location = new Point(110, 24);
            comboPreset.Size = new Size(260, 28);
            comboPreset.DropDownStyle = ComboBoxStyle.DropDownList;
            comboPreset.Items.AddRange(new object[] { "网课/教学", "会议/通话", "访谈/播客" });
            comboPreset.SelectedIndex = 0;
            comboPreset.SelectedIndexChanged += comboPreset_SelectedIndexChanged;

            var lblExe = new Label { Text = "whisper.exe:", Location = new Point(12, 64), AutoSize = true };
            txtWhisperExe.Location = new Point(110, 60);
            txtWhisperExe.Size = new Size(560, 28);
            btnPickWhisperExe.Text = "Browse...";
            btnPickWhisperExe.Location = new Point(684, 58);
            btnPickWhisperExe.Size = new Size(100, 30);
            btnPickWhisperExe.Click += btnPickWhisperExe_Click;

            var lblModel = new Label { Text = "model:", Location = new Point(12, 104), AutoSize = true };
            txtModel.Location = new Point(110, 100);
            txtModel.Size = new Size(560, 28);
            btnPickModel.Text = "Browse...";
            btnPickModel.Location = new Point(684, 98);
            btnPickModel.Size = new Size(100, 30);
            btnPickModel.Click += btnPickModel_Click;

            var lblMode = new Label { Text = "mode:", Location = new Point(12, 140), AutoSize = true };
            comboMode.Location = new Point(110, 136);
            comboMode.Size = new Size(160, 28);
            comboMode.DropDownStyle = ComboBoxStyle.DropDownList;
            comboMode.Items.AddRange(new object[] { "中文为主", "英文为主", "中英混合(自动检测)" });
            comboMode.SelectedIndex = 0;

            var lblLang = new Label { Text = "lang:", Location = new Point(290, 140), AutoSize = true };
            txtLang.Location = new Point(340, 136);
            txtLang.Size = new Size(70, 28);

            var lblSeg = new Label { Text = "segment(s):", Location = new Point(430, 140), AutoSize = true };
            numSegment.Location = new Point(525, 136);
            numSegment.Minimum = 6;
            numSegment.Maximum = 30;
            numSegment.Value = 12;
            numSegment.Size = new Size(60, 28);

            var lblSegNote = new Label
            {
                Text = "Tip: 8–15s segments usually balance latency vs accuracy.",
                Location = new Point(600, 140),
                AutoSize = true
            };

            grpWhisper.Controls.Add(lblPreset);
            grpWhisper.Controls.Add(comboPreset);
            grpWhisper.Controls.Add(lblExe);
            grpWhisper.Controls.Add(txtWhisperExe);
            grpWhisper.Controls.Add(btnPickWhisperExe);
            grpWhisper.Controls.Add(lblModel);
            grpWhisper.Controls.Add(txtModel);
            grpWhisper.Controls.Add(btnPickModel);
            grpWhisper.Controls.Add(lblMode);
            grpWhisper.Controls.Add(comboMode);
            grpWhisper.Controls.Add(lblLang);
            grpWhisper.Controls.Add(txtLang);
            grpWhisper.Controls.Add(lblSeg);
            grpWhisper.Controls.Add(numSegment);
            grpWhisper.Controls.Add(lblSegNote);

            btnStart.Text = "Start";
            btnStart.Location = new Point(840, 40);
            btnStart.Size = new Size(120, 42);
            btnStart.Click += btnStart_Click;

            btnStop.Text = "Stop";
            btnStop.Location = new Point(840, 92);
            btnStop.Size = new Size(120, 42);
            btnStop.Click += btnStop_Click;

            lblStatus.Text = "Idle.";
            lblStatus.Location = new Point(16, 300);
            lblStatus.AutoSize = true;

            lblInfo.Text = "";
            lblInfo.Location = new Point(16, 324);
            lblInfo.AutoSize = true;

            var lblSegDirTitle = new Label { Text = "Segment temp dir:", Location = new Point(16, 348), AutoSize = true };
            lblSegDir.Text = "";
            lblSegDir.Location = new Point(140, 348);
            lblSegDir.Size = new Size(820, 20);

            // Tabs
            tabs.Location = new Point(16, 375);
            tabs.Size = new Size(944, 225);

            richTranscript.Dock = DockStyle.Fill;
            richTranscript.Font = new Font("Consolas", 10);
            richTranscript.ReadOnly = true;

            richNotes.Dock = DockStyle.Fill;
            richNotes.Font = new Font("Consolas", 10);
            richNotes.ReadOnly = true;

            tabTranscript.Controls.Add(richTranscript);
            tabNotes.Controls.Add(richNotes);

            tabs.TabPages.Add(tabTranscript);
            tabs.TabPages.Add(tabNotes);

            // Add controls
            this.Controls.Add(lblDev);
            this.Controls.Add(comboDevices);
            this.Controls.Add(btnRefresh);
            this.Controls.Add(lblOut);
            this.Controls.Add(txtOutput);
            this.Controls.Add(btnChooseOutput);
            this.Controls.Add(grpWhisper);
            this.Controls.Add(btnStart);
            this.Controls.Add(btnStop);
            this.Controls.Add(lblStatus);
            this.Controls.Add(lblInfo);
            this.Controls.Add(lblSegDirTitle);
            this.Controls.Add(lblSegDir);
            this.Controls.Add(tabs);
        }
    }
}
