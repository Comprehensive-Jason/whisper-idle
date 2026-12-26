# WhisperIdle

Experimental Windows proof-of-concept tray utility for Superwhisper (tested on Windows 11 with Superwhisper 1.8.2).

While Superwhisper sits idle on Windows, its WebView2 main window stays active in the background and its renderer process continues consuming CPU (and, with GPU acceleration enabled on Intel Iris Xe, feeds a steady GPU memory leak). WhisperIdle suspends only Superwhisper's WebView2 renderer process after a dictation finishes, dropping idle renderer CPU usage to 0%, and wakes it immediately when you press your Superwhisper hotkey or focus Superwhisper.

> **Disclaimer:** This is an unsupported personal workaround and proof-of-concept, not affiliated with Superwhisper. It relies on undocumented Windows NT process-state calls (`NtCreateProcessStateChange` / `NtChangeProcessState`) and Superwhisper 1.8.2's local file layout (`preferences.json` and `recordings\*\performance.json`). Future Windows or Superwhisper updates can break it. The proper long-term fix belongs in Superwhisper itself (stopping idle redraws and calling WebView2's documented `ICoreWebView2Controller::put_IsVisible(FALSE)` + `ICoreWebView2_3::TrySuspend`).

## How it works

1. **Starts awake** and reads your configured shortcuts from `%LOCALAPPDATA%\com.superwhisper.app\preferences.json` (`pushToTalkShortcut`, `toggleRecordingShortcut`, `clickToTalkShortcut`, `modeSelectShortcut`, `cancelRecordingShortcut`, and `p2t`). It watches `preferences.json` and reloads automatically if you change shortcuts in Superwhisper.
2. **Wakes on hotkey:** A low-level Windows keyboard hook (`WH_KEYBOARD_LL`) listens only for your configured Superwhisper shortcuts (including keys re-injected by keyboard remappers such as Kanata). On push-to-talk key-down, it wakes the renderer before Superwhisper processes the dictation.
3. **Waits for completion, then suspends:** After push-to-talk key-up, it waits for both a new `performance.json` paired with a fresh `Output.wav` under `%LOCALAPPDATA%\com.superwhisper.app\recordings\` and a clipboard sequence-number change, then waits 10 seconds of quiet time before suspending the single WebView2 renderer process and trimming its working set (`K32EmptyWorkingSet`). Trimming hands idle renderer RAM pages back to Windows' Standby list/pagefile (without changing committed allocations). On the test laptop, Superwhisper's WebView2 figure in Task Manager fell from about 100 MB to 21 MB while paused. Trimming can be toggled off in the tray menu if you ever notice wake latency.
4. **Fails safe:**
   - Missing completion evidence after 90 seconds leaves the renderer awake.
   - Toggle, click-to-talk, and mode-select shortcuts wake the renderer and leave it awake (no auto-pause) until your next push-to-talk dictation.
   - Focusing Superwhisper, active microphone usage (Windows CapabilityAccessManager check), lock/power transitions, or an unrecognized shortcut in `preferences.json` wake the renderer and prevent pausing.
   - Process suspension uses a kernel state handle (`NtCreateProcessStateChange`), so Windows automatically releases the pause if `WhisperIdle.exe` crashes or is terminated in Task Manager.

**Privacy:** WhisperIdle never reads audio files, transcripts, clipboard text, or typed keystrokes. It only inspects file timestamps/sizes, Windows' clipboard sequence counter, and modifier state when a configured Superwhisper key is pressed.

## Build from source

Requires Windows 10/11 (x64) with the built-in .NET Framework 4 compiler (`csc.exe`). No external SDKs or packages are needed.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` compiles and runs `dist\Checks.exe` (hotkey parsing, cycle state machine, and disposable-process pause/resume/crash-recovery checks), builds `dist\Trial.exe` and `dist\WhisperIdle.exe`, and runs `dist\Trial.exe --check` if Superwhisper is running.

## Usage

- **Run normally:** launch `dist\WhisperIdle.exe`.
- **Run a timed diagnostic trial:** `.\dist\Trial.exe --trial 90` prints every state transition to the console for 90 seconds and exits cleanly with the renderer awake.
- **Start at Windows logon:** place a shortcut to `dist\WhisperIdle.exe` in your Startup folder (`Win+R`, `shell:startup`) with arguments `--wait 120` so it waits up to 2 minutes for Superwhisper and its WebView2 renderer to finish starting.
- **Start from the Start menu or a launcher such as Raycast:** place the same shortcut in `%APPDATA%\Microsoft\Windows\Start Menu\Programs`. Launching it while WhisperIdle is already running does nothing.
- **Tray icon states:** green = awake, amber = waiting or cooling down, blue with pause bars (`||`) = renderer paused, gray = off or hotkey config error.
- **Tray menu:** left-click keeps Superwhisper awake; right-click offers `Keep awake`, `Auto after next dictation`, `Pause now (only if idle)`, `Trim RAM when paused` (on by default; your choice is saved in `HKCU\Software\WhisperIdle`), and `Wake and exit`. Use `Keep awake` before meetings, updates, or settings changes.

## Limitations

- Tested only with Superwhisper 1.8.2 on Windows 11 x64.
- Assumes Superwhisper spawns a single WebView2 renderer process (`msedgewebview2.exe --type=renderer`).
- Completion detection uses indirect signals (`performance.json` + clipboard sequence change); if auto-paste is disabled in Superwhisper, the 90-second fail-safe will keep the renderer awake rather than pausing.
- Restart `WhisperIdle.exe` after restarting or updating Superwhisper.
