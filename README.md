# MiVoice

Use a paired Xiaomi RC003 remote as a push-to-talk microphone on Windows 11. MiVoice reads Bluetooth audio, decodes it locally, runs SenseVoice through ONNX Runtime and types the result into the focused text field. It does not press Enter or change the clipboard. Unofficial, hardware-specific prototype.

用小米 RC003 遥控器做 Windows 11 的按键说话输入。语音在本机识别，识别结果写入当前文本框，不会自动回车发送。

## Build and try

Requirements: Windows 11 x64 with inbox .NET Framework and WinRT metadata, PowerShell, and a paired RC003 for live dictation. Initial setup downloads the pinned model (~239 MB) and runtime packages from Hugging Face and NuGet. No API key is required.

```powershell
.\setup-local-asr.ps1
.\build.ps1
.\bin\XiaomiRemoteVoice.exe --self-test
.\bin\XiaomiRemoteVoice.exe --journal-pause
.\bin\XiaomiRemoteVoice.exe --dictate-once
```

When the console says READY, click into an empty Notepad document, hold the remote's microphone button, say a synthetic test phrase, and release. The recognized text should appear without submission. Keep Notepad in the foreground; use Ctrl+C in the console to exit. Use `--listen` for repeated dictation. The test does not need the remote until `--dictate-once` or `--listen`.

If the remote streams audio without an AUDIO_SYNC notification, the decoder refuses to guess its initial state. For that specific device behavior, retry a synthetic phrase after setting `$env:MIVOICE_ASSUME_ZERO_IMA = '1'` in the same PowerShell window. This opt-in assumes a zero initial decoder state only when AUDIO_SYNC is missing. If the audio is distorted, stop and clear the override with `Remove-Item Env:MIVOICE_ASSUME_ZERO_IMA`.

## Privacy and limits

Audio recognition is local at runtime. Diagnostic captures and logs on disk can contain raw audio, device identifiers and text. Pausing the input journal does **not** stop diagnostic capture or transcript logging. Use only synthetic text in demos, and do not share generated folders. This preview excludes the personal launcher, editor panel, original artwork, recordings, logs, model data and binaries. It does not claim universal remote or text-field compatibility.

## Third-party dependencies

`setup-local-asr.ps1` documents the exact NuGet package versions and pinned SenseVoice model revision. Downloads remain under their respective upstream terms; they are not included in this source preview. See [dependency notes](THIRD-PARTY.md).

## License

Project source: [MIT](LICENSE). Third-party downloads retain their upstream terms.

Status: source preview. Windows build, synthetic decoder tests and local recognition of a synthetic WAV passed; live RC003-to-text-field validation is pending for this snapshot.
