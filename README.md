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

AI Quiet lives in the Windows tray. Click **Dictate** in a supported desktop app and it silences Discord using **Deafen** or the full-screen stream controls. This silences the call and mutes your Discord microphone while the dictation app keeps listening. Finish or cancel the recording and AI Quiet restores the audio it switched off.

## Get started

1. Save [AIQuiet.exe](https://github.com/Thebrider/AI-Quiet/releases/latest/download/AIQuiet.exe) in a folder you plan to keep. Launch it as your usual Windows user.
2. Keep the Discord desktop window open, join a voice channel and click the microphone in **Codex** or **Hermes Desktop**.
3. **Check that your Discord microphone is muted before speaking.** The switch takes a moment. The first syllable could be heard if you start immediately.
4. Stop or cancel dictation. Check that your audio returns to its previous state.

Right-click the waveform in the tray for the last result, **Check apps**, **Hermes mic mode**, **Pause**, **Start with Windows** and **Exit**. The app uses Russian on Russian Windows installations and English otherwise. Startup is opt-in. The portable executable is unsigned.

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

## When Discord is minimized

Starting with 1.4.1, minimize the main window to the taskbar without extra setup. On Phoenix, AI Quiet requests a fresh view of the voice controls while the window stays minimized. On Phoenix and Classic, if Discord opens itself right after a toggle, AI Quiet tries to minimize it again. New user input or switching to another app cancels that attempt.

In 1.4.2, when Phoenix is open in the background, AI Quiet verifies the button position twice and sends the press directly to its window without moving the pointer. Classic and minimized windows use Windows accessibility actions. If Discord takes focus, AI Quiet tries to return focus to the previous window.

A brief flash or focus change is possible. AI Quiet warns if playback returns but the microphone stays muted. If the connection or controls change, check Discord manually. Closing Discord to the tray can hide its controls from Windows.

Tested on a live Phoenix call and simulated Classic windows.

## Watching a full-screen stream

Discord Phoenix hides the Deafen button in full screen. AI Quiet mutes the mic using the stream toolbar and silences Discord playback through the Windows volume mixer. The headphones icon stays unchanged. Other apps keep playing. If your mic was muted to begin with, it stays muted.

Only playback sessions muted by AI Quiet are restored. If you close the stream or change layouts during a recording, check the mic manually. If AI Quiet exits unexpectedly, also check Discord in the Windows volume mixer.

## If Discord stays audible

Open a chat with a dictation button and the main Discord window. Right-click the tray waveform and select **Check apps**. This read-only check does not switch the mic or record audio.

- **Hermes** should show “Mic button detected”. If the button is missing, see the steps below.
- **Discord** should show Phoenix, Classic or Full screen. If the controls are unavailable, restore the main window, close settings and confirm you are in a voice channel. On Classic, try the normal window view.
- **Upgrading** requires exiting the old copy of AI Quiet from the tray, replacing the file and launching the new copy. Opening another copy leaves the running version in control. Hermes can stay open.

## Custom Hermes builds

Version 1.4 can recognize a Hermes dictation button even when the usual Electron resources are missing. Open a chat and select **Check apps**. If it says **Mic button detected**, leave the default mode on. Start and cancel a silent test recording and check Discord both times.

If your wrapper hides the button from Windows, try the optional fallback.

1. Keep one Hermes build open. Choose **Hermes mic mode** in the AI Quiet tray menu, check the path and confirm.
2. Focus the Hermes chat and wait a second with dictation off. Start recording. AI Quiet looks for a new microphone session while that window is active. Switching windows during capture keeps Discord quiet.
3. Stop recording. If the mic stays busy, check for voice calls or wake-word listening in Hermes. Uncheck **Hermes mic mode** to go back to button detection. Doing this during a recording can turn your Discord mic back on.

**This mode can also trigger on a Hermes voice call.** A permanently open microphone, a separate recording executable or an unavailable Windows audio session may prevent muting or restoration. Only dedicated Hermes Desktop executables on Windows are eligible. Shared browser, Electron and VM processes are excluded.

This setting saves the selected executable path in `%LOCALAPPDATA%\AIQuiet\hermes-audio.txt`. If Hermes moves, uncheck and re-enable the option. Disabling it removes the file.

## Compatibility

- **Windows x64** with .NET Framework 4.8 and an interactive desktop. Tested on Windows 11.
- **Discord Phoenix for Windows** in its standard per-user install location. Full-screen streams were tested on the Russian Phoenix client. **Discord Classic (Electron)** support is experimental in the normal window. English and Russian Classic controls were tested with a UI mock. Browser Discord is unsupported.
- **Codex** from the Microsoft Store or **Hermes Desktop** with English or Russian dictation controls. Start dictation in the foreground chat window. Mobile, browser, terminal and bot input are outside the scope of this build.
- In the default mode, a wake word or voice call in Hermes alone does not trigger Deafen.

AI Quiet identifies running Hermes Desktop builds by their executable metadata and Electron resources or by a known process name and matching dictation controls, including installations under `%LOCALAPPDATA%\hermes`. To override discovery, set the user environment variable `AIQUIET_HERMES_EXE` to the full local path of the desktop `Hermes.exe`, then restart AI Quiet. When set, this path replaces automatic discovery.

## Local behavior and limits

AI Quiet uses Windows UI Automation to check the dictation button and Discord's voice controls. It checks the primary mouse button while a supported window is active, and reads Windows audio session state during dictation. With **Hermes mic mode** enabled, it also checks session state while the selected Hermes build has focus. It never opens a microphone recording stream, collects transcripts or sends telemetry. It needs no Discord login or bot token.

The last result lives in session memory. The displayed time runs from detection to the Discord check. A slow or inaccessible UI can delay or prevent muting. **Do not rely on AI Quiet as a privacy barrier.** It cannot verify channel identity when Discord reuses its controls.

To update, exit from the tray and replace the executable. To uninstall, turn off **Hermes mic mode** and **Start with Windows**, exit and delete the file. If you exit during dictation, AI Quiet waits for the recording to end.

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
