# System Audio Notes (Local Whisper MVP)

A Windows desktop app that:
1) Captures **system playback audio** (what you hear) via **WASAPI loopback**
2) Splits audio into short WAV segments (e.g. 12s)
3) Calls **whisper.cpp CLI** locally to transcribe each segment
4) Applies a simple "旁听式重点笔记" rule engine to generate bullet notes with **bold highlights** (Markdown)

## Requirements
- Windows 10/11
- .NET 8 SDK
- whisper.cpp executable (e.g. `whisper-cli.exe` or `main.exe`)
- A whisper model file (ggml/gguf)

## Build & Run
### Visual Studio
Open the folder, restore NuGet, Run.

### dotnet CLI
```bash
cd SystemAudioLoopbackRecorder
dotnet restore
dotnet run
```

## How to use
1) Choose playback device
2) Choose mode: 中文为主 / 英文为主 / 中英混合(自动检测)
3) Browse to whisper executable
4) Browse to model file
5) Click Start, play any audio, see Transcript and Notes tabs update

## Notes
- This MVP runs whisper per segment, so latency ~= segment length + model speed.
- If you want *lower latency*, reduce segment seconds (but accuracy may drop).
- Be mindful of privacy and local laws/policies when recording calls.

## Next improvements
- Better chunking (VAD), merge segments, punctuation
- Export notes to Markdown file
- Add "Meeting mode" vs "Course mode" presets
- Add a small overlay / always-on-top notes window
