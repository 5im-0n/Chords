# Chords

A tiny Windows tray utility that expands short triggers into text.

You type `dd` then press **Tab** → the `dd` and the Tab disappear and the current date is typed in their place.
You type `sals` then press **Enter** → `Saluti,` / `Simon` is pasted.

Trigger keys (including the final `Tab` / `Enter` / `Space`) are swallowed by the app's global keyboard hook,
so they never reach the focused window.

- Single ~50 KB `Chords.exe`, .NET Framework 4.8.1 (present on every Windows 10/11), no installer, no dependencies.
- Tray icon, right-click menu: **Edit chords…**, **Run at startup**, **Close**.
- Full Unicode: emoji, accents, anything — short single-line text (emoji included) is typed as Unicode keystrokes, multiline/long text goes through the clipboard.

---

## Build

```bat
build.bat
```

Uses the C# compiler that ships with Windows: `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`.
Output: `bin\Chords.exe` (icon and DPI-aware manifest are embedded from `assets\`).

## Run

Start `bin\Chords.exe`. It has no window — only a tray icon (double-click it to open the editor).
Only one instance runs at a time.

Right-click the tray icon:

| Item | What it does |
|---|---|
| **Edit chords…** | Opens the chord editor. Expansion is paused while the editor is open. |
| **Open config file** | Opens `%APPDATA%\Chords\chords.json` with whatever program is associated with `.json` files (created first if it was deleted). |
| **Run at startup** | Toggles `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Chords` → `"<path>\Chords.exe"`. The tick reflects the real registry state. |
| **Close** | Removes the tray icon, unhooks, exits. |

The editor window shows the same icon as the tray. **Help** (or F1) opens a scrollable, **non-modal** window
(owned by the editor, so it stays in front of it) explaining editing, sequence rules, terminators, replacement
tokens, insert modes and the known limits. You can keep editing with it open; pressing Help/F1 again re-activates
the same window rather than opening another, and closing the editor closes it.

## Configuration

`%APPDATA%\Chords\chords.json` — created with two examples on first run, UTF-8.

```json
{
  "caseSensitive": false,
  "chords": [
    {
      "sequence": "dd{tab}",
      "replacement": "{date}"
    },
    {
      "sequence": "sals{enter}",
      "replacement": "Saluti,\r\nSimon"
    }
  ]
}
```

Edited through **Edit chords…** (list on the left, sequence + multiline replacement + insert mode on the right).
Saving applies immediately — no restart. You can also edit the file by hand (tray menu → **Open config file**):
Chords polls the file once a second and applies a valid file as soon as it changes. While the editor is open
the reload is deferred, and a file that fails to parse (for example a half-written save) is ignored until it is valid.

The config folder defaults to `%APPDATA%\Chords`; the environment variable `CHORDS_CONFIG_DIR` overrides it
(used by the end-to-end tests).

### `sequence`

Two kinds of sequence: typed text with a terminator, or a hotkey (modifiers + key).

#### Text sequences

The characters you type, followed by the key that commits the expansion:

| Terminator | Key |
|---|---|
| `{tab}` | Tab |
| `{enter}` (or `{return}`) | Enter |
| `{space}` | Space |

- The sequence needs at least one character before the terminator (`{tab}` alone is rejected).
- `{space}` as a terminator means the space itself is swallowed too: `brb{space}` → `be right back`, no trailing space.
- Spaces inside a sequence are fine: `hello world{enter}` works (the space is typed through and kept in the buffer).
- `{{` and `}}` in the character part are literal braces.
- Matching is case-insensitive unless `"caseSensitive": true`.
- If two sequences could match, the longest one wins.
- Duplicate sequences are rejected when saving.

#### Hotkey sequences

A sequence that begins with a modifier token is a **key combination** rather than typed text:

```json
{ "sequence": "{ctrl}H", "replacement": "\u2764" }
```

- Modifiers: `{ctrl}` (`{control}`), `{alt}`, `{shift}`, `{win}` (`{windows}`). Repeat or combine freely:
  `{ctrl}{shift}n`.
- The key comes last and is either a single character (letter, digit, punctuation) or a named key:

  | Group | Names |
  |---|---|
  | Editing | `{enter}` `{tab}` `{space}` `{backspace}` `{delete}` `{insert}` `{esc}` |
  | Navigation | `{up}` `{down}` `{left}` `{right}` `{home}` `{end}` `{pageup}` `{pagedown}` |
  | Function | `{f1}` … `{f24}` |
  | Locks / system | `{printscreen}` `{pause}` `{capslock}` `{numlock}` `{scrolllock}` `{apps}` |
  | Numpad | `{num0}` … `{num9}` `{decimal}` `{add}` `{subtract}` `{multiply}` `{divide}` `{separator}` |
  | Media | `{mute}` `{volumedown}` `{volumeup}` `{playpause}` `{medianext}` `{mediaprev}` `{mediastop}` |
  | Browser / launch | `{browserback}` `{browserforward}` `{browserrefresh}` `{browserstop}` `{browsersearch}` `{browserfavorites}` `{browserhome}` `{launchmail}` `{launchmedia}` `{launchapp1}` `{launchapp2}` |

  Aliases: `{keyup}`/`{keydown}`/`{arrowup}`/`{arrowdown}`/`{arrowleft}`/`{arrowright}` (arrow keys),
  `{pgup}`/`{prior}`, `{pgdn}`/`{next}`, `{del}`, `{ins}`, `{prtsc}`/`{prtscr}`, `{escape}`, `{caps}`, `{scroll}`,
  `{menu}`/`{contextmenu}`, `{numpad0}`/`{kp0}`, `{plus}`/`{minus}`/`{star}`/`{div}`, `{mute}`, `{playpause}`,
  `{numenter}`/`{kpenter}`. Arrow keys, `{insert}`, `{delete}`, `{home}`, `{end}`, `{pageup}`, `{pagedown}` are
  extended keys; the hook matches them by virtual key, so `{ctrl}{up}` fires for Ctrl+Up exactly as expected.
- **No terminator** is used or allowed: pressing the key is the trigger. `{ctrl}h{tab}` is an error.
- The modifiers must match exactly — `{ctrl}H` fires for Ctrl+H but not for Ctrl+Shift+H or Ctrl+Alt+H.
- Nothing is erased (`Backspaces = 0`); the replacement is inserted at the caret, exactly like a text chord.
- The final key is swallowed (key down and key up), so the application never sees the combination; the modifier
  keys themselves pass through (applications ignore a bare Ctrl). Because the hotkey is global, it takes the
  combination away from every application.
- Punctuation that needs Shift on the active layout brings Shift along automatically.
- Auto-repeat is swallowed: holding the combination does not fire it again until the key is released.
- Plain characters may not come before the key: `{ctrl}ab` is an error. Duplicate combinations are rejected on Save.

### `replacement`

| Token | Result |
|---|---|
| `{date}` | today, short date format of the current culture (`26/12/2026`) |
| `{date:yyyy-MM-dd}` | today in a custom .NET date/time format |
| `{time}` / `{time:HH:mm}` | current time (short time / custom format) |
| `{datetime}` / `{datetime:...}` | date + time (`g` by default) |
| `{newline}` | line break |
| `{tab}` | tab character |
| `{clipboard}` | the text that was on the clipboard when the chord fired |
| `{cursor}` | not text: marks where the caret should end up afterwards (best effort, see below) |
| `{{` `}}` | literal `{` and `}` |
| anything else | kept verbatim |

Text after `{cursor}` is still inserted; the app then sends Left-arrow presses to move the caret back over it.
It works for short trailing text (up to 200 characters); in some editors it is approximate.

### `mode` (optional)

| Value | Behaviour |
|---|---|
| `"auto"` (default) | type with Unicode keystrokes when the result is ≤ 40 characters, single line and has no tabs (emoji included — typed as a surrogate pair); otherwise use the clipboard |
| `"type"` | always simulate keystrokes |
| `"paste"` | always go through the clipboard |

`"enabled": false` keeps a chord in the file without using it.

---

## How it works

```
WH_KEYBOARD_LL hook (UI thread)
  ignore injected input, shortcuts (Ctrl/Alt/Win), CapsLock, dead keys
  (ToUnicodeEx is called with wFlags = 4 so the kernel keyboard state is never touched)
  translate the key to a character with ToUnicodeEx on the foreground window's layout
  append to a rolling buffer (reset on focus change, mouse click, arrows/Esc/Delete, 5 s idle)

  on Tab / Enter / Space:  does the buffer end with a known trigger?
      no  → pass the key through
      yes → swallow the key (and its key-up), reset the buffer, queue a job

worker thread (STA)
  wait 20 ms → N × Backspace (SendInput) → wait 15 ms → replacement
       type  : SendInput KEYEVENTF_UNICODE, one down/up pair per UTF-16 code unit — emoji included
               (modifier keys the user is still holding are released and re-pressed in the same batch)
       paste : snapshot clipboard → set text → wait 15 ms → Ctrl+V (Shift/Alt/Win released so the
               application sees a plain Ctrl+V) → wait 200 ms → restore clipboard
  if {cursor}: Left arrows over the trailing text
```

Both paths batch every event into one `SendInput` call where possible, so a hotkey's replacement is
inserted within a few milliseconds of the key press (measured ~16 ms end-to-end in `e2e.bat`).

Files:

| File | Role |
|---|---|
| `src/Program.cs` | entry point, single-instance mutex, unhandled-exception safety net |
| `src/TrayApp.cs` | `NotifyIcon` + context menu, wiring to editor/config |
| `src/EditorForm.cs` | chord editor dialog (validation, duplicates, live list, Help button / F1) |
| `src/HelpForm.cs` | scrollable help window reachable from the editor |
| `src/AppIcon.cs` | single shared application icon (tray + windows) |
| `src/Expander.cs` | hooks, key-to-character translation, rolling buffer, matcher, worker |
| `src/TextEngine.cs` | `{token}` expansion, paste heuristic, text-element counting |
| `src/Output.cs` | `SendInput` batches, clipboard snapshot/paste/restore, `IEmitter` |
| `src/Config.cs` | chord model, sequence parsing, `chords.json` load/save |
| `src/Json.cs` | small dependency-free JSON reader/writer |
| `src/Native.cs` | Win32 P/Invoke declarations |
| `src/Autostart.cs` | `HKCU\...\Run` value |
| `assets/chords.ico`, `assets/app.manifest` | icon (generated by `tools/MakeIcon.cs`) and manifest |

## Tests

```bat
test.bat     :: 206 headless checks: JSON, sequence and hotkey parsing (incl. arrow/numpad/media key names),
                {token} expansion, matcher, worker pipeline (no hooks, no real input, keyboard state injected)
e2e.bat      :: real input: SendInput/clipboard against the harness' own text box, editor/help window smoke checks
                (shared icon, no overlapping controls, modeless help), then a hook end-to-end run that also
                verifies live config reload, real Ctrl+H / Ctrl+Down hotkeys and the Ctrl+Shift+Up → 👍
                latency through CHORDS_CONFIG_DIR (the real config is never touched)
```

`e2e.bat` builds a `Chords-test.exe` with `/define:CHORDS_TEST` — that build *accepts* synthetic input, which is how
the harness drives the real hook (`dd` + Tab → date, `sals` + Enter → pasted multiline text, unmatched keys pass through).
The shipping build in `bin\Chords.exe` ignores injected input, so other automation tools cannot trigger it (and it cannot trigger itself).

## Known limits

- **Elevated windows are invisible to the hook.** If you type into an app running as Administrator and Chords is not elevated, nothing is expanded (and the trigger keys are not swallowed). Windows does not allow a non-elevated hook to see or block them. Run Chords elevated too if you need that — the startup entry would then need a scheduled task instead of the `Run` key.
- **Clipboard-based replacements replace the clipboard briefly.** The previous content (all formats) is snapshotted and restored ~200 ms after the paste. If the clipboard is locked by another app, the expansion is skipped rather than typed wrongly. Slow applications may read the clipboard after the restore; if that happens force `"mode": "type"` for that chord. Only multiline or long (`> 40` characters) replacements take this path — single-line text and emoji are typed directly.
- **Typed emoji rely on the target app accepting UTF-16 surrogate pairs** through `WM_CHAR`. Modern editors, browsers, Word and Electron apps do; if an application drops them, give that chord `"mode": "paste"`.
- **Modifier masking**: while a hotkey inserts its text, modifier keys you are still physically holding are released and pressed again inside one `SendInput` batch. If you release the modifier in that instant (a few milliseconds), it can be left logically down until you press it again.
- **IME / CJK composition**: the hook sees raw keystrokes during composition, so triggers are not recognised while an IME is composing.
- **Games and anti-cheat**: may ignore or block synthetic input.
- **Dead keys** (accent composition, e.g. `` ` `` + `e` → `è` on US-International) keep working: the dead key resets Chord's buffer and is passed through, and the translation that reads the keystroke runs with `ToUnicodeEx`'s no-state-change flag (`wFlags = 4`, Windows 10 1607+), so the pending dead key is never consumed. On older Windows that flag does not exist and composition would be disturbed while Chords runs.
- Erasing the typed trigger relies on the focused app handling Backspace normally; aggressive autocomplete/autocorrect in the target app can interfere.

## Uninstall

Close Chords from the tray menu, untick **Run at startup** (or delete the `Chords` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`), then delete `bin\Chords.exe` and, if you want a clean slate, `%APPDATA%\Chords`.
