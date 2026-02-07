using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SystemAudioLoopbackRecorder
{
    /// <summary>
    /// Wrapper around whisper.cpp CLI (main.exe/whisper-cli.exe).
    /// User provides executable path and model path.
    /// </summary>
    public sealed class WhisperCppRunner
    {
        public string WhisperExePath { get; set; } = "";
        public string ModelPath { get; set; } = "";
        public string Language { get; set; } = "zh";
        public LanguageMode Mode { get; set; } = LanguageMode.ChinesePrimary;
        public int Threads { get; set; } = Math.Max(2, Environment.ProcessorCount / 2);

        public async Task<string> TranscribeWavAsync(string wavPath, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(WhisperExePath) || !File.Exists(WhisperExePath))
                throw new FileNotFoundException("Whisper executable not found.", WhisperExePath);

            if (string.IsNullOrWhiteSpace(ModelPath) || !File.Exists(ModelPath))
                throw new FileNotFoundException("Whisper model not found.", ModelPath);

            if (!File.Exists(wavPath))
                throw new FileNotFoundException("Input wav not found.", wavPath);

            var outBase = Path.Combine(Path.GetDirectoryName(wavPath)!, Path.GetFileNameWithoutExtension(wavPath) + ".whisper");
            var outTxt = outBase + ".txt";

            // whisper.cpp common flags:
            // -m model, -f input, -l language, -otxt output txt, -of output base, -t threads
            var langArg = Mode == LanguageMode.Mixed ? "" : $"-l {Language} ";
            var args = $"-m \"{ModelPath}\" -f \"{wavPath}\" {langArg}-otxt -of \"{outBase}\" -t {Threads}";

            var psi = new ProcessStartInfo
            {
                FileName = WhisperExePath,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var p = new Process { StartInfo = psi };

            var sbOut = new StringBuilder();
            var sbErr = new StringBuilder();

            p.OutputDataReceived += (_, e) => { if (e.Data != null) sbOut.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) sbErr.AppendLine(e.Data); };

            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            await p.WaitForExitAsync(ct);

            if (p.ExitCode != 0)
            {
                var msg = $"whisper.cpp exited with code {p.ExitCode}\nSTDERR:\n{sbErr}\nSTDOUT:\n{sbOut}";
                throw new Exception(msg);
            }

            if (File.Exists(outTxt))
                return await File.ReadAllTextAsync(outTxt, ct);

            // Fallback: sometimes the program prints transcript to stdout
            var stdout = sbOut.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(stdout))
                return stdout;

            return "";
        }
    }
}
