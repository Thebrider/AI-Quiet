<p align="center">
  <img src="assets/banner.svg" width="100%" alt="AI Quiet">
</p>

<p align="center">
  <strong>Dictate in Codex or Hermes Desktop without talking over your Discord call.</strong>
</p>

<p align="center">
  <a href="https://github.com/Thebrider/AI-Quiet/releases/latest/download/AIQuiet.exe"><strong>Download for Windows x64</strong></a> ·
  <a href="https://github.com/Thebrider/AI-Quiet/releases/latest">Release notes &amp; checksum</a> ·
  <a href="README.ru.md">По-русски</a>
</p>

AI Quiet lives in the Windows tray. Click **Dictate** in a supported desktop app and it switches on **Deafen** in Discord. This silences the call and mutes your Discord microphone while the dictation app keeps listening. Finish or cancel the recording and AI Quiet restores the audio it switched off.

## Get started

1. Save [AIQuiet.exe](https://github.com/Thebrider/AI-Quiet/releases/latest/download/AIQuiet.exe) in a folder you plan to keep. Launch it as your usual Windows user.
2. Keep the Discord desktop window open, join a voice channel and click the microphone in **Codex** or **Hermes Desktop**.
3. **Wait for the crossed-out headphones in Discord before speaking.** The switch takes a moment. The first syllable could be heard if you start immediately.
4. Stop or cancel dictation. Check that the headphones return to their previous state.

Right-click the waveform in the tray for the last result, **Pause**, **Start with Windows** and **Exit**. The app uses Russian on Russian Windows installations and English otherwise. Startup is opt-in. The portable executable is unsigned.

| Tray color | Meaning |
| --- | --- |
| Mint | Watching for dictation |
| Amber | Dictation detected. Check Discord for confirmation. |
| Gray | Paused |

## What happens to your call

| Before or during dictation | What AI Quiet does |
| --- | --- |
| No voice connection | Leaves Discord alone. |
| Mic already muted | Restores incoming audio and preserves your mute. |
| Already deafened | Leaves the headphones off, even after dictation. |
| You turn Deafen off yourself | Stops managing the call once it detects the change. |
| Two supported apps are dictating | Waits for the last detected recording to end. |
| Discord restarts, disconnects or its controls disappear | Avoids an unconfirmed restore. Check the headphones manually. |

## Compatibility

- **Windows x64** with .NET Framework 4.8 and an interactive desktop. Tested on Windows 11.
- **Discord Phoenix for Windows** in its standard per-user install location. The voice panel must be accessible. If detection fails, restore Discord from the tray. Browser Discord and the older Electron client are unsupported.
- **Codex** from the Microsoft Store or **Hermes Desktop** with English or Russian dictation controls. Start dictation in the foreground chat window. Mobile, browser, terminal and bot input are outside the scope of this build.
- A wake word or voice call in Hermes alone does not trigger Deafen.

AI Quiet recognizes standard Hermes Desktop installations and source builds under `HERMES_HOME` or `%USERPROFILE%\.hermes`. For a custom location, set the user environment variable `AIQUIET_HERMES_EXE` to the full local path of the desktop `Hermes.exe`, then restart AI Quiet. When set, this path replaces automatic discovery.

## Local behavior and limits

AI Quiet uses Windows UI Automation to check the dictation button and Discord's voice controls. It checks the primary mouse button while a supported window is active, and reads Windows audio session state during dictation. It never opens a microphone recording stream, collects transcripts or sends telemetry. It needs no Discord login or bot token.

The last result lives in session memory. The displayed time runs from detection to the Discord check. A slow or inaccessible UI can delay or prevent muting. **Do not rely on AI Quiet as a privacy barrier.** It cannot verify channel identity when Discord reuses its controls.

To update, exit from the tray and replace the executable. To uninstall, turn off **Start with Windows**, exit and delete the file. If you exit during dictation, AI Quiet waits for the recording to end.

## Build and test

Clone the repository and run PowerShell from its root. The build uses the Windows .NET Framework compiler and has no NuGet dependencies.

```powershell
.\src\build.ps1            # Produces AIQuiet.exe
.\mock\end.ps1             # Recording lifecycle and application paths
.\mock\run.ps1             # Isolated UI tests on an interactive Windows desktop
```

[Windows CI](https://github.com/Thebrider/AI-Quiet/actions/workflows/windows.yml) builds the app and mock and runs the non-interactive tests. The UI tests use a separate WPF mock. For read-only diagnostics run `.\mock\check-desktop.ps1` or, while AI Quiet is running, `.\mock\status.ps1`.

[Report a bug](https://github.com/Thebrider/AI-Quiet/issues/new/choose) with your client versions, interface language and tray result. Please leave out chat content, credentials and voice recordings.

## License

[The Unlicense](LICENSE). Use, change, share or sell the software without an attribution requirement.
