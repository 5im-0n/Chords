# Chords

**Type less. Say more.** A tiny Windows tray utility that turns short triggers into text — in any app you can type in.

![The Chords editor: a list of triggers on the left, the selected trigger and its replacement on the right](assets/screenshot.png)

You type `dd` and press **Tab** → the `dd` and the Tab are gone, and today's date is typed in their place.
You type `sals` and press **Enter** → `Saluti,` / `Simon` is pasted, exactly as written.
You press **Ctrl+H** → ❤ appears at the caret.

One ~115 KB `Chords.exe`. No installer, no runtime to download, no account, no subscription, no background services — just an icon in your tray.

---

## The problem

Every day you type the same things over and over: your e-mail address, your phone number, your postal address, your signature, today's date, the link to the meeting, "Thanks, I'll take a look and get back to you", a boilerplate reply you have written a hundred times.

Copy-paste gets old fast: the clipboard is a single slot, the next copy overwrites it, and pasting from a browser drags formatting (or doesn't, when you wanted it to) along for the ride. Switching windows to fetch a snippet breaks your flow a dozen times an hour.

Dedicated text-expander tools exist — and many of them are great — but they tend to be big: an installer, a runtime, a license key, a subscription, an account, a sync service, a folder of hundreds of megabytes. For "I want `dd` + Tab to be today's date" that's a lot of machinery.

**Chords is the small answer.** One executable, zero dependencies (it uses the .NET Framework 4.8.1 that is already part of every Windows 10 and 11), one plain JSON file you can read and edit in Notepad, and a tray icon. It does one thing, and it does it in a few milliseconds.

## What it does

You type a short **sequence** — the thing you can remember and never accidentally type — and commit it with a terminator key, or press a **hotkey**. Chords erases what you typed and puts the **replacement** in its place, right at the caret of whatever window you are in.

A few ideas to give you the taste of it:

| Sequence | You press | You get |
|---|---|---|
| `dd{tab}` | Tab | `29/12/2026` — today, in your locale's date format |
| `sals{enter}` | Enter | `Saluti,` then a line break, then `Simon` |
| `brb{space}` | Space | `be right back` — no trailing space, the space only commits the chord |
| `ty{tab}` | Tab | `Thank you!` |
| `sig{enter}` | Enter | your full multi-line signature, with `{date}` and `{cursor}` filled in for you |
| `mail{tab}` | Tab | `first.last@example.com` |
| `{ctrl}H` | Ctrl+H | ❤ — a global hotkey, no terminator needed |

It works in Notepad, Word, Outlook, Slack, Teams, your browser, your IDE, a terminal, a chat box — anywhere Windows can receive typed text, because Chords doesn't integrate with applications at all. It types for you.

### Why it feels good

- **The trigger never leaks into your document.** Tab, Enter or Space that completes a sequence is swallowed by Chords' keyboard hook, so you don't get a stray tab, newline or space after the expansion. If no chord matches, the key passes straight through and nothing happens.
- **Emoji and accents just work.** Short single-line replacements (including emoji) are typed as real Unicode keystrokes — no clipboard involved.
- **Long text is handled too.** Multi-line or long replacements go through the clipboard, which is snapshotted first and restored about 200 ms later. You keep your clipboard.
- **Dynamic tokens.** `{date}`, `{time}`, `{date:yyyy-MM-dd}`, `{datetime:...}`, `{clipboard}`, `{newline}`, `{tab}`, and `{cursor}` to leave the caret where you want it.
- **Hotkeys as well as words.** `{ctrl}H`, `{ctrl}{shift}n`, `{alt}{f4}`, `{ctrl}{up}` — any combination of Ctrl/Alt/Shift/Win with a letter, a digit, a punctuation key, F1–F24, arrows, numpad keys, media and browser keys.
- **Live editing.** Change a chord in the editor and it works immediately — no restart. Or edit `chords.json` by hand in your favourite editor; Chords watches the file, picks up a valid file within a second, and ignores a half-written save until it parses.
- **Nothing to install, nothing to run.** Copy the exe somewhere, double-click it, done. Tick **Run at startup** in the tray menu and forget it is there.
- **Quiet, self-updating.** Chords checks GitHub once a day for a newer release, verifies its SHA-256 and version, and can install it for you — or not, your choice. No telemetry, no account, no network traffic beyond that check.

## Get started

1. **Download** the latest release from the [Releases page](https://github.com/5im-0n/Chords/releases/latest):
   `Chords-vX.Y.Z.exe` (the single portable executable) or `Chords-vX.Y.Z.zip` (the same exe plus this README and the license).
2. **Put it somewhere permanent** — e.g. `%LOCALAPPDATA%\Programs\Chords\Chords.exe`. Keep it in a folder you can write to: the built-in updater swaps the exe in place, so `Program Files` would need elevation.
3. **Run it.** There is no window — only a tray icon (Windows may tuck it into the `^` overflow area at first; drag it onto the taskbar to keep it visible). Only one instance runs at a time.
4. **Open the editor** — double-click the tray icon, or right-click it and choose **Edit chords…**. Add your chords, press **Save**. They are live right away.
5. **Try it**: open Notepad, type `dd`, press Tab.

Tick **Run at startup** in the tray menu so Chords is there after every reboot.

### Build it yourself

Nothing to install: `build.bat` uses the C# compiler that ships with Windows.

```bat
build.bat           :: version from git describe (last v*.*.* tag, plus -<commits>-g<sha> and -dirty)
build.bat v0.0.2    :: version given explicitly (this is what the release workflow does)
```

The compiler is `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`; the output is `bin\Chords.exe`
(icon and DPI-aware manifest are embedded from `assets\`).

The version is generated by `tools\MakeVersion.ps1` into `obj\Version.g.cs` and lands in two places:

- the exe's Win32 version resource — Explorer → Properties → Details shows File version `0.0.1.0`,
  Product version `v0.0.1`;
- the running app — `src\Version.cs` reads it back (`AppVersion.Display`) for the editor window's
  title bar (`Chords v0.0.1 — chords`) and the tray tooltip.

Without git or without a tag the build says `v0.0.0-dev`; the throwaway builds made by `test.bat` and
`e2e.bat` don't compile the generated file at all and show `dev`.

---

## Using it

### The tray menu

| Item | What it does |
|---|---|
| **Edit chords…** | Opens the chord editor. Expansion is paused while the editor is open. |
| **Open config file** | Opens `%APPDATA%\Chords\chords.json` with whatever program is associated with `.json` files (created first if it was deleted). |
| **Updates…** | Opens the Updates window (see [Updates](#updates)). When a newer release is on offer the item says so — `Updates… (v0.0.3 available)` — unless you skipped that version. |
| **Run at startup** | Toggles `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Chords` → `"<path>\Chords.exe"`. The tick reflects the real registry state. |
| **Close** | Removes the tray icon, unhooks, exits. |

### The editor

The editor window shows the same icon as the tray: the list of your chords on the left, and on the right the
selected chord's sequence, its (multiline) replacement and its insert mode.

- **Add / Remove** manage the list; **Save** validates and applies everything immediately.
- **Drag a row up or down to reorder.** The list reorders live under the pointer, scrolls when the pointer rests at
  its top or bottom edge, and Esc (or dropping outside the list) puts the rows back. The order in the list is the
  order written to `chords.json` (matching itself is unaffected: the longest sequence wins).
- **Leaving without saving** is just closing the window: with unsaved changes it asks whether to save them first
  (Yes saves, No discards, Cancel keeps editing).
- **Help** (or F1) opens a scrollable, **non-modal** window (owned by the editor, so it stays in front of it)
  explaining editing, sequence rules, terminators, replacement tokens, insert modes and the known limits. You can
  keep editing with it open; pressing Help/F1 again re-activates the same window rather than opening another, and
  closing the editor closes it.

### The config file

`%APPDATA%\Chords\chords.json` — created with two examples on first run, UTF-8. It is yours: Chords polls it once a
second and applies a valid file as soon as it changes. While the editor is open the reload is deferred, and a file
that fails to parse (for example a half-written save) is ignored until it is valid.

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

The config folder defaults to `%APPDATA%\Chords`; the environment variable `CHORDS_CONFIG_DIR` overrides it
(used by the end-to-end tests).

---

## Reference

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

## Updates

Chords checks GitHub for a newer release once a day, and once right after it starts
(`GET api.github.com/repos/5im-0n/Chords/releases/latest`, unauthenticated; a failed check is retried the next
day). Only plain `vX.Y.Z` release builds take part: a local `git describe` build (`v0.0.1-3-g1a2b3c4-dirty`) or a
`dev` build never updates itself, and drafts and prereleases are ignored.

Everything about updates lives in one window — **tray icon → Updates…** (or the update balloon):

```
 Chords — Updates
 Chords v0.0.1
 Chords v0.0.3 is available.
 Last checked 27/12/2026 10:02 · next check in about 7 h

 What's new in v0.0.3            (only when the release has notes)
 ┌───────────────────────────────┐
 │ fix: the hook survives a …    │
 └───────────────────────────────┘

 ☐ Install new versions automatically

 [ Install ]  [ Skip this version ]              [ Check now ]  [ Close ]
```

- The status line says whether Chords is on the latest version, which version is on offer, or why the last check
  or install failed. Release notes appear only when the release has some.
- **Install** downloads `Chords-v0.0.3.exe` from the release, verified, and restarts Chords into it.
- **Skip this version** remembers the tag: `v0.0.3` is neither offered nor auto-installed again, the next release
  is. The window keeps showing the skipped release with **Stop skipping** as the way back.
- **Check now** asks GitHub right away and shows what it finds. It never starts an install by itself, even with
  automatic updates on. The scheduled daily check runs on its own whether or not an offer is on screen, and that
  check is what installs the release when automatic updates are on.
- **Install new versions automatically** is a preference that lives in the window for good. With it ticked, a
  newer release is installed at the next scheduled check without asking — silently, no balloon and no window;
  Chords just restarts into it a moment later. Ticking it while a release is on offer leaves the install to that
  check (**Check now** only shows the offer).
- An install shows a progress bar and **Cancel**; closing the window stops a download the window started, while
  a download automatic updates started keeps going in the background (Cancel stops it).

When a newer release is found and automatic updates are off, the tray icon shows a balloon — "Chords v0.0.3 is
available" — and clicking it opens the Updates window. With automatic updates on nothing is shown at all.

Before anything is installed the download must pass two checks: its SHA-256 must equal the `digest` that GitHub
publishes for the release asset, and the exe's stamped Product version must equal the tag. The verified file is
staged as `Chords.exe.new` next to the running exe; the swap itself is a rename (Windows lets a running exe be
renamed, it only refuses to be written to):

```
Chords.exe (running)  ->  Chords.exe.old
Chords.exe.new        ->  Chords.exe
Chords.exe --wait          (takes over as soon as the old instance releases the single-instance mutex)
```

The old instance then exits and the new one deletes `Chords.exe.old` on its next tick. If the editor is open when
an install is ready to be swapped in, the swap waits until the editor is closed (nothing is lost mid-edit), and the
window says so. A failure (offline, digest mismatch, exe folder not writable — e.g. installed under `Program
Files`) leaves the current exe in place and is shown in the Updates window; an automatic install that fails stays
quiet and reports itself there the next time the window is opened.

Settings live in `%APPDATA%\Chords\update.json` (kept apart from `chords.json`, which is yours to edit):

```json
{
  "autoUpdate": false,
  "lastCheckUtc": "2026-12-27T10:00:00.0000000Z",
  "skippedVersion": ""
}
```

`CHORDS_UPDATE_FEED` overrides the feed URL; together with `CHORDS_UPDATE_TEST=1` (allows a loopback http URL)
it is what `e2e.bat` uses to exercise the whole update against a local server. The exe is not code-signed, so
the very first download of a new version may show a SmartScreen prompt.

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
| `src/EditorForm.cs` | chord editor dialog (validation, duplicates, live list, drag-to-sort, Help button / F1) |
| `src/HelpForm.cs` | scrollable help window reachable from the editor |
| `src/AppIcon.cs` | single shared application icon (tray + windows) |
| `src/Expander.cs` | hooks, key-to-character translation, rolling buffer, matcher, worker |
| `src/TextEngine.cs` | `{token}` expansion, paste heuristic, text-element counting |
| `src/Output.cs` | `SendInput` batches, clipboard snapshot/paste/restore, `IEmitter` |
| `src/Config.cs` | chord model, sequence parsing, `chords.json` load/save |
| `src/Json.cs` | small dependency-free JSON reader/writer |
| `src/Native.cs` | Win32 P/Invoke declarations |
| `src/Autostart.cs` | `HKCU\...\Run` value |
| `src/Version.cs` | build version read back from the assembly attributes (`AppVersion.Display`) |
| `src/Update.cs` | version comparison, release JSON, `update.json` settings, the GitHub check |
| `src/UpdateForm.cs` | the Updates window |
| `src/UpdateInstall.cs` | download, SHA-256 + version verification, staging, the rename swap and restart |
| `tools/MakeVersion.ps1` | writes `obj\Version.g.cs` (version attributes) for `build.bat` |
| `assets/chords.ico`, `assets/app.manifest` | icon (generated by `tools/MakeIcon.cs`) and manifest |
| `assets/screenshot.png` | the picture at the top of this README |

## Tests

```bat
test.bat     :: 248 headless checks: JSON, sequence and hotkey parsing (incl. arrow/numpad/media key names),
                {token} expansion, matcher, worker pipeline (no hooks, no real input, keyboard state injected),
                update version comparison, release JSON, allowed download URLs, update.json round trip
e2e.bat      :: real input: SendInput/clipboard against the harness' own text box, editor/help window smoke checks
                (shared icon, no overlapping controls, modeless help, update bar layout at normal and minimum size,
                drag-to-sort: hover over another row reorders, the editors follow the dragged chord, Save keeps the order),
                then a hook end-to-end run that also verifies live config reload, real Ctrl+H / Ctrl+Down hotkeys
                and the Ctrl+Shift+Up → 👍 latency through CHORDS_CONFIG_DIR (the real config is never touched),
                then an update end-to-end run against a local fake release feed: auto-update off leaves the exe
                alone, auto-update on downloads + verifies + swaps Chords.exe, restarts as the new version and
                cleans up Chords.exe.old
```

`e2e.bat` builds a `Chords-test.exe` with `/define:CHORDS_TEST` — that build *accepts* synthetic input, which is how
the harness drives the real hook (`dd` + Tab → date, `sals` + Enter → pasted multiline text, unmatched keys pass through).
The shipping build in `bin\Chords.exe` ignores injected input, so other automation tools cannot trigger it (and it cannot trigger itself).
Test builds also scope their single-instance mutex to `CHORDS_CONFIG_DIR`, so `e2e.bat` can run while a real Chords is
still in the tray.

For the update run, `e2e.bat` compiles two stamped builds with `tools\MakeVersion.ps1` — `v0.0.1` plays the installed
Chords, `v0.0.2` is served by `tools\UpdateE2E.cs` as the release asset (with its real SHA-256 as the digest).
Both processes run in temp folders with `CHORDS_UPDATE_FEED` pointing at the fake feed and `CHORDS_UPDATE_TEST=1`;
neither the real installation nor GitHub is touched.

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

## License

MIT — see [LICENSE](LICENSE).
