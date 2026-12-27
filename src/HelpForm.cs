using System;
using System.Drawing;
using System.Windows.Forms;

namespace Chords {
    /// <summary>Read-only help window reachable from the editor with the Help button or F1.</summary>
    internal sealed class HelpForm : Form {
        readonly Font _body = new Font("Segoe UI", 9.5f);
        readonly Font _bold = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        readonly Font _heading = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        readonly Font _code = new Font("Consolas", 9f);
        RichTextBox _box;

        public HelpForm() {
            Text = "Chords \u2014 Help";
            Font = _body;
            ClientSize = new Size(680, 600);
            MinimumSize = new Size(540, 420);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = true;        // the window is modeless: it can be tucked away, or simply closed
            MaximizeBox = false;
            Icon = AppIcon.Get();

            _box = new RichTextBox();
            _box.ReadOnly = true;
            _box.BorderStyle = BorderStyle.FixedSingle;
            _box.BackColor = SystemColors.Window;
            _box.DetectUrls = false;
            _box.WordWrap = true;
            _box.ScrollBars = RichTextBoxScrollBars.Vertical;
            _box.Location = new Point(12, 12);
            _box.Size = new Size(656, 532);
            _box.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _box.TabStop = false;

            Button close = new Button();
            close.Text = "Close";
            close.Size = new Size(88, 28);
            close.Location = new Point(580, 560);
            close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            close.Click += delegate { Close(); };

            Controls.Add(_box);
            Controls.Add(close);
            CancelButton = close;      // Esc closes; Enter is left alone (the window is not a dialog)

            Build();
            _box.Select(0, 0);
            _box.ScrollToCaret();
        }

        // ------------------------------------------------------------------ content helpers

        void Add(string text, Font font) {
            int start = _box.TextLength;
            _box.AppendText(text);
            _box.Select(start, text.Length);
            _box.SelectionFont = font;
        }

        void H(string text) { Add(text + "\n", _heading); }
        void P(string text) { Add(text + "\n", _body); }
        void B(string text) { Add("   \u2022  " + text + "\n", _body); }
        void C(string text) { Add("        " + text + "\n", _code); }
        void Gap() { Add("\n", _body); }

        // ------------------------------------------------------------------ content

        void Build() {
            Add("How Chords works\n", _heading);
            Gap();
            P("A chord is a short sequence you type, followed by a commit key. When the sequence matches, " +
              "Chords swallows the commit key, erases what you typed and inserts the replacement in its place. " +
              "If nothing matches, every key goes to the focused window untouched.");
            Gap();
            P("Example: type  dd  then press Tab.");
            C("dd{tab}   \u2192   the dd and the Tab disappear, today's date is inserted");
            Gap();

            Add("Editing chords\n", _heading);
            Gap();
            B("Add appends an empty chord and puts the caret in Sequence.");
            B("Sequence is what you type; Replacement is what appears in its place (multiline: Enter adds a line).");
            B("Remove deletes the selected chord.");
            B("Drag a chord up or down in the list to change its position; the list follows the mouse while " +
              "you drag and pressing Esc puts the rows back. The new order is saved with Save.");
            B("Save checks everything and applies it immediately \u2014 no restart needed.");
            B("To leave without saving, simply close the editor window (X or Alt+F4): if you have unsaved changes " +
              "it asks whether to save them first \u2014 Yes saves, No discards them, Cancel keeps the window open.");
            B("While the editor is open, expansion is paused.");
            B("This help window does not block the editor: keep it open while you edit, and press Help (or F1) " +
              "again to bring it back to the front.");
            B("The chords live in %APPDATA%\\Chords\\chords.json. Right-click the tray icon \u2192 Open config file to " +
              "edit it with your JSON editor; saved changes are picked up automatically within a second.");
            Gap();

            Add("Sequences\n", _heading);
            Gap();
            P("There are two kinds of sequence: typed text with a terminator (below), and hotkeys (next section).");
            Gap();
            P("A text sequence is the characters you type, followed by exactly one terminator token:");
            C("{tab}      the Tab key");
            C("{enter}    the Enter key  ({return} works too)");
            C("{space}    the Space bar");
            Gap();
            B("The sequence must end with one of those tokens.");
            B("At least one character must come before the terminator: {tab} alone is rejected.");
            B("The terminator is swallowed, so it never reaches the application. {space} is a real space key: " +
              "brb{space} ends in no trailing space.");
            B("Spaces may appear inside a trigger: hello world{enter} works. The space is typed through and kept in the buffer.");
            B("Matching ignores case by default: dd{tab} also fires when you type DD or dD. " +
              "Set \"caseSensitive\": true in chords.json to change that.");
            B("Characters are matched as they would be typed: hold Shift to produce an uppercase letter.");
            B("{{ and }} produce literal { and }.");
            B("If several sequences could match, the longest one wins.");
            B("Two chords with the same sequence are rejected when you press Save.");
            B("Shortcuts (Ctrl, Alt, Win), mouse clicks, arrow keys, Esc/Delete, dead-key accents and switching " +
              "windows reset the buffer.");
            B("Dead keys keep composing normally: ` then e still gives \u00e8 in the application, and the accent " +
              "just empties the buffer.");
            Gap();

            Add("Hotkeys (modifier sequences)\n", _heading);
            Gap();
            P("A sequence that starts with a modifier token is a key combination instead of typed text. " +
              "The key is swallowed, nothing is erased, and the replacement is inserted at the caret:");
            C("{ctrl}H            Ctrl+H        \u2192  \u2764");
            C("{ctrl}{shift}n    Ctrl+Shift+N");
            C("{alt}{f4}         Alt+F4");
            C("{win}d            Win+D");
            C("{ctrl}{enter}     Ctrl+Enter");
            Gap();
            C("{ctrl}{up}       Ctrl+Up        {ctrl}{down}   Ctrl+Down");
            C("{ctrl}{pgdn}     Ctrl+PageDown  {ctrl}{delete} Ctrl+Delete");
            C("{ctrl}{num5}     Ctrl+numpad 5  {alt}{prtsc}   Alt+PrintScreen");
            Gap();
            B("Modifiers: {ctrl}, {alt}, {shift}, {win} ({control} and {windows} also work).");
            B("The key comes last and is either a single character (a letter, a digit, punctuation) or a named key:");
            C("{enter} {tab} {space} {backspace} {delete} {insert} {esc}");
            C("{up} {down} {left} {right} {home} {end} {pageup} {pagedown}");
            C("{printscreen} {pause} {capslock} {numlock} {scrolllock} {apps}");
            C("{f1} \u2026 {f24}");
            C("{num0} \u2026 {num9} {decimal} {add} {subtract} {multiply} {divide}");
            C("{mute} {volumedown} {volumeup} {playpause} {medianext} {mediaprev} {mediastop}");
            C("{browserback} {browserforward} {browserrefresh} {browserhome} \u2026");
            B("Aliases: {keyup}/{keydown}/{arrowup}/{arrowdown}/{arrowleft}/{arrowright} for the arrow keys, " +
              "{pgup}/{pgdn}, {del}, {ins}, {prtsc}, {esc}; {numpad0}/{kp0} also work for the numpad, and " +
              "{plus}/{minus}/{star}/{div} for its operators.");
            B("No terminator is needed for a hotkey \u2014 pressing the key is what fires it. A terminator after a key " +
              "is rejected.");
            B("The modifiers must match exactly: {ctrl}H fires for Ctrl+H but not for Ctrl+Shift+H or Ctrl+Alt+H.");
            B("The modifier keys themselves still reach the application (apps ignore a bare Ctrl); only the final key " +
              "is swallowed, so the hotkey does not also reach the app that would have handled it.");
            B("Because a hotkey is global, it takes the combination away from every other application.");
            B("Punctuation that needs Shift on your layout (for example + or ?) brings Shift along automatically.");
            B("Two hotkeys with the same combination are rejected when you press Save, and a hotkey cannot have " +
              "plain characters before the key: {ctrl}ab is an error.");
            Gap();

            Add("Replacement text\n", _heading);
            Gap();
            P("Braces hold tokens that are expanded when the chord fires:");
            C("{date}              today, e.g. 26/12/2026 (culture short date)");
            C("{date:dd/MM/yyyy}   today in a custom format");
            C("{time}              current time;  {time:HH:mm} for a custom format");
            C("{datetime}          date and time;  {datetime:yyyy-MM-dd HH:mm}");
            C("{newline}           a line break");
            C("{tab}               a tab character");
            C("{clipboard}         the text that was on the clipboard");
            C("{cursor}            where the caret ends up after inserting");
            C("{{   }}             literal { and }");
            Gap();
            B("Formats are standard .NET date/time patterns: d, D, t, T, g, G, yyyy, MM, dd, HH, mm, ss, dddd, MMMM, ...");
            B("Anything inside braces that is not one of these tokens is left as it is.");
            B("{cursor} inserts nothing: the rest of the text is still inserted and the caret is then moved back " +
              "over it. Works for short trailing text; in some editors it is best effort.");
            B("Any Unicode text is fine: accents, Greek, CJK, emoji.");
            Gap();

            Add("Insert mode\n", _heading);
            Gap();
            P("This is the last row of fields in the editor. It only affects how the text is delivered.");
            C("Auto (type or paste)  the default; see below");
            C("Type keystrokes       always simulate typing, one Unicode keystroke per character");
            C("Paste from clipboard  always paste; the old clipboard content is restored afterwards");
            Gap();
            P("Auto types the replacement directly when it is at most 40 characters on one line with no tabs \u2014 " +
              "emoji included, they are typed as a Unicode surrogate pair. Typing is instant: nothing touches the " +
              "clipboard. Line breaks and tabs force a paste (a typed Enter would send a chat message, a typed Tab " +
              "moves focus), and long text is faster to paste.");
            B("If an application does not accept typed emoji, set that chord to Paste from clipboard.");
            B("While a chord inserts, any modifier key you are still holding is released for the injection and pressed " +
              "again afterwards, so the application sees plain text (or a plain Ctrl+V) instead of Ctrl+Shift+V.");
            Gap();

            Add("Examples\n", _heading);
            Gap();
            C("dd{tab}      {date}                            \u2192  26/12/2026");
            C("sals{enter}  Saluti,{newline}Simon             \u2192  two lines");
            C("brb{space}   be right back");
            C("emo{tab}     \U0001F44D");
            C("mail{tab}    simon@example.com");
            C("dt{enter}    {date:yyyy-MM-dd} {time:HH:mm}");
            C("sig{enter}   Saluti,{cursor}{newline}Simon     \u2192  caret ends after the comma");
            C("{ctrl}H      \u2764                                \u2192  hotkey, no terminator needed");
            Gap();

            Add("Updates\n", _heading);
            Gap();
            P("Chords checks GitHub for a newer release once a day, and once right after it starts.");
            B("Right-click the tray icon \u2192 Updates\u2026 opens the Updates window: it says whether Chords is up " +
              "to date and offers a newer release when there is one.");
            B("Install downloads the new version, checks it and restarts Chords into it; the window shows the " +
              "progress and Cancel stops the download.");
            B("Skip this version keeps that release from being offered again; Stop skipping brings it back.");
            B("Install new versions automatically is a preference: with it ticked a new release is installed at the " +
              "next scheduled check without asking, and nothing is shown before the restart. Ticking it while a " +
              "release is on offer leaves the install to that check; Check now only reports what it finds.");
            B("Closing the window while a download is running stops it, unless automatic updates started it.");
            Gap();

            Add("Limits worth knowing\n", _heading);
            Gap();
            B("Windows running as Administrator are invisible to Chords (and to any non-elevated keyboard hook): " +
              "nothing expands there and nothing is swallowed.");
            B("Erasing the typed trigger uses Backspace, so it depends on the application handling Backspace normally.");
            B("While an input method (IME) is composing text, triggers are not recognised.");
            B("Paste-mode chords replace the clipboard for about a third of a second and then restore it.");
            B("A hotkey is global: the focused application never sees the combination, so its own shortcut for it " +
              "stops working.");
            Gap();
        }
    }
}
