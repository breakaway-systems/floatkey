# FloatKey

A floating touch button for Windows tablets that replaces hotkeys. Built for a ROG Flow Z13 used without its keyboard, it works on any Windows 10/11 touch device.

![FloatKey demo: a tap, swipes with their labels, the half-circle menu and the arrow pad](docs/floatkey-demo.gif)

*Simulated demo of the gestures.*

FloatKey docks on an edge of the screen (right by default). It never takes focus, so keys it sends go to the app you are using.

- **Tap** fires one action (default `Win+Tab`).
- **Swipe** quickly up, down, left or right on the button to fire that direction's action when you let go (default: swipe down sends `Enter`). While you swipe, a small label next to the button names the action. Slide back to the button before letting go to cancel. The direction that points off the screen does nothing.
- **Swipe and hold** to repeat a key, like holding it on a keyboard: with swipe left set to `Backspace`, swipe left and keep your finger there to keep deleting until you let go or slide back. Repeating starts after your keyboard's repeat delay and runs at its repeat rate (Control Panel > Keyboard). Only Keys actions repeat; Text, Launch app and Show keyboard fire once.
- **Hold** (about 350 ms) opens a half circle of options away from the edge. You can let go: the menu stays open and the button shows an X. Tap an option to fire it. Tap the X, or anywhere outside the menu, to close it.
  - **Arrows**, at one end of the half circle: opens the arrow pad (below).
  - **Settings**, at the other end: opens the settings window. You can hide it in settings.
- **Hold, then drag** to move the button: keep your finger down after the menu appears and drag. The menu closes and the button follows your finger. Let go to drop it on the nearest left, top or right edge.

### Arrow pad

The arrow pad is a ring of four arrow keys (Up, Right, Down, Left) with an X in the middle, next to the button. Each arrow sends its key when you press it and repeats while you hold it, at your keyboard's repeat rate. The pad stays open while you work: taps outside it go to the app underneath, and the button keeps working (tap, swipes, the menu, moving it). Tap the X in the middle of the pad to close it.

The tray icon has **Settings**, **Open config**, **Reload config** and **Exit**.

FloatKey is written in C# with WPF on .NET 8. It uses a dark (graphite) theme by default; a light theme sits next to it in `src/FloatKey/Theme/`. The button, tray icon and exe icon show a keyboard glyph.

## Settings

Open settings from the half circle, the tray menu, or by running `FloatKey.exe --settings`. If FloatKey is already running, `--settings` opens the running copy's window. Everything is set by touch:

- **Tap action** and **Swipe actions**: choose Keys, Text, Launch app or Show keyboard. Keys are built from Ctrl / Shift / Alt / Win chips plus a key list; "None" makes a modifier-only combo such as `Ctrl+Win`. Each swipe can be switched off, and **Hold a swipe to repeat it** turns swipe-and-hold repeating on or off.
- **Menu buttons**: add, remove, reorder and edit up to 8. That's what fits the half circle next to Arrows and Settings.
- **Behaviour**: placement (Left, Top, Right or Bottom), hold delay, button size, the Settings target, starting FloatKey when you sign in, and **Keep the touch keyboard hidden**.

### Keeping the touch keyboard hidden

With no keyboard attached, Windows opens the touch keyboard whenever you tap a text field. If you dictate instead, turn on **Keep the touch keyboard hidden**. It sets the Windows setting Settings > Time & language > Typing > Touch keyboard > **Show the touch keyboard** to **Never** (the per-user registry value `HKCU\Software\Microsoft\TabletTip\1.7\TouchKeyboardTapInvoke` = 0). The switch shows what Windows is set to now, so changing it in Windows Settings is reflected here. FloatKey remembers the previous setting in `config.json`; turning the switch off, or running `scripts\uninstall.ps1`, puts it back, as long as it is still Never. Windows may not apply the change fully until you restart or sign out and back in, so do that if the keyboard keeps appearing. The setting is per user and doesn't affect the sign-in or lock screen: the touch keyboard still appears there for your PIN or password.

To type a password, give a tap, swipe or menu button the **Show keyboard** action. It opens the touch keyboard on demand (and closes it if it is open), even while it is kept hidden.

Save writes `config.json` and applies the changes straight away. Cancel discards them.

## Requirements

- Windows 10 or 11, ideally with a touch screen (mouse works too).
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build.
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run (the SDK includes it).

## Install

Clone the repository and run the install script from its root. It installs for your user only and needs no admin rights.

```powershell
git clone <repository-url> floatkey
cd floatkey
.\scripts\install.ps1            # add -Launch to start it afterwards
```

If PowerShell refuses to run the script, allow it for this session first: `Set-ExecutionPolicy -Scope Process Bypass`.

The script publishes a single-file `FloatKey.exe` to `%LOCALAPPDATA%\Programs\FloatKey`. It adds a Start menu shortcut, so FloatKey shows up in Windows Search, and an entry in Settings > Installed apps. Run it again to upgrade; it stops the installed copy first.

To remove it, use Settings > Installed apps, or run:

```powershell
.\scripts\uninstall.ps1          # add -RemoveConfig to also delete %APPDATA%\FloatKey
```

"Start FloatKey when you sign in" uses the per-user `Run` registry key and points at whichever copy turned it on. The uninstall script also puts back the touch keyboard setting if FloatKey changed it. Removing FloatKey from Settings > Installed apps runs the same script.

### Unsigned app

FloatKey is not code-signed. If you run a downloaded `FloatKey.exe`, Windows SmartScreen may warn that the publisher is unknown. To run it anyway, choose **More info**, then **Run anyway**. Building from source with `scripts/install.ps1` avoids the warning, because a file you build yourself isn't marked as downloaded.

## Build and run from source

```powershell
dotnet build FloatKey.sln -c Release
.\src\FloatKey\bin\Release\net8.0-windows\FloatKey.exe
```

One copy runs per config folder. For side-by-side testing, set `FLOATKEY_CONFIG_DIR` to another folder.

## Configuration

`%APPDATA%\FloatKey\config.json` is created with defaults on first run. The settings window covers everything, but you can also edit the file and choose **Reload config**. A short notice confirms the reload or shows the error. If the file can't be read, FloatKey uses its defaults and leaves your file alone. Moving the button rewrites only `position`, so other edits in the file are kept. Unknown fields are kept when settings saves, but comments are not.

```json
{
  "tap": { "type": "keys", "keys": "Win+Tab" },
  "swipes": {
    "up": null,
    "down": { "type": "keys", "keys": "Enter" },
    "left": null,
    "right": null
  },
  "slots": [
    { "label": "Copy",  "action": { "type": "keys", "keys": "Ctrl+C" } },
    { "label": "Paste", "action": { "type": "keys", "keys": "Ctrl+V" } },
    { "label": "Undo",  "action": { "type": "keys", "keys": "Ctrl+Z" } },
    { "label": "Esc",   "action": { "type": "keys", "keys": "Escape" } },
    { "label": "Snip",  "action": { "type": "keys", "keys": "Win+Shift+S" } }
  ],
  "position": { "edge": "right", "percent": 50 },
  "buttonSize": 56,
  "holdDelayMs": 350,
  "showSettingsInMenu": true,
  "swipeRepeat": true
}
```

| Field | Meaning |
|---|---|
| `tap` | Action fired by a tap. |
| `swipes` | Actions for swipes `up`, `down`, `left`, `right`; `null` means none. The direction toward the docked edge is ignored but kept. |
| `slots` | Half-circle options, in order from the Arrows end, 1–8. Each has a short `label` and an `action`. |
| `position.edge` | `"right"`, `"left"`, `"top"` or `"bottom"`. Bottom sits just above the taskbar and isn't recommended. |
| `position.percent` | Where the button's centre sits along its edge, from 0 to 100 of the work area: top to bottom on the sides, left to right on the top and bottom. The older `verticalPercent` name is still read. |
| `buttonSize` | Button diameter in DIPs (56–160). |
| `holdDelayMs` | How long to hold before the half circle opens (150–3000). |
| `showSettingsInMenu` | Show the Settings target in the half circle. |
| `swipeRepeat` | Swipe and hold repeats a `keys` swipe at the keyboard repeat delay and rate. Missing means `true`. |
| `touchKeyboardRestore` | Written by FloatKey while it keeps the touch keyboard hidden: `{ "previous": 1 }` holds the "Show the touch keyboard" value it replaced, `null` if there was none. Don't edit it; it is removed when the setting is put back. |

Action types:

- `{ "type": "keys", "keys": "Ctrl+Win+Space" }`: a key combo. Modifiers are `Ctrl`, `Shift`, `Alt` and `Win` (also `RCtrl`, `RAlt`, `RShift`, `RWin`); a combo can be modifiers only, such as `Ctrl+Win`. Keys include letters, digits, `F1`–`F24`, `Esc`, `Enter`, `Tab`, `Space`, `Backspace`, `Delete`, `Insert`, `Home`, `End`, `PageUp`, `PageDown`, the arrow keys, `PrintScreen`, `Apps`, the media and volume keys, and punctuation. Use `Plus` (or `Ctrl++`) for the plus key.
- `{ "type": "text", "text": "Hello\nWorld" }`: types Unicode text. `\n` presses Enter.
- `{ "type": "launch", "path": "%WINDIR%\\notepad.exe", "args": "" }`: starts a program, document or URL. Environment variables are expanded.
- `{ "type": "keyboard" }`: shows the Windows touch keyboard, or hides it if it is showing. It asks the running keyboard host through its `ITipInvocation` COM interface; if that isn't available it starts `TabTip.exe` from `%CommonProgramFiles%\microsoft shared\ink`.

## Known limits

- **No keys to elevated (admin) windows.** FloatKey is unsigned and runs without admin rights, so Windows blocks the keys it sends to apps running as administrator, such as Task Manager. Windows drops that input without reporting an error, so nothing happens. Sending to elevated windows would need a signed build installed in a protected folder (`uiAccess`), which FloatKey doesn't do.
- **No overlay on exclusive-fullscreen apps.** Games and apps in exclusive fullscreen draw over topmost windows. Borderless-windowed apps are fine.
- **Some combos can't be synthesized.** Windows reserves `Ctrl+Alt+Del` (the secure attention sequence) and `Win+L`, so they can't be sent.
- A modifier-only combo is a quick press and release. Apps that wait for you to hold a combo, such as push-to-talk, may need their toggle shortcut instead.
- Edge swipes that open Windows panels still work. Start swipes on the button itself, not at the bezel.

## Security

- **Treat `config.json` like a script.** A `launch` action starts any program, document or URL, and `keys` and `text` actions type into whichever app has focus. Read a config someone else gives you before using it.
- **Don't store passwords in `text` actions.** The config is a plain-text file in `%APPDATA%\FloatKey`.
- **No network access.** FloatKey makes no network connections and collects no telemetry.
- **No elevation.** It runs with your normal user rights and installs per user, without admin.
- **Registry.** FloatKey writes only two per-user values, and only when you turn the matching setting on: `FloatKey` under `HKCU\...\CurrentVersion\Run` (start at sign-in) and `TouchKeyboardTapInvoke` under `HKCU\Software\Microsoft\TabletTip\1.7` (keep the touch keyboard hidden). Programs it starts itself, such as `TabTip.exe`, are started from their full path.
- **Held keys stop when you let go.** A repeating swipe or arrow stops on release, when you slide back, when the touch or mouse capture is lost, and when the config is reloaded or saved.
- **No input hooks.** Tapping outside the open menu is caught by an invisible window under the menu (on the button's screen only), not by watching system-wide input. FloatKey's windows never take focus.
- **Limits.** A config over 1 MB is rejected, and a `text` action over 10,000 characters isn't sent.

To report a vulnerability, open a private security advisory on the GitHub repository instead of a public issue.

## License

FloatKey is released under the [MIT License](LICENSE). Copyright © 2026 Breakaway Systems LLC.
