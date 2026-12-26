using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Chords {
    public enum InsertMode {
        Auto = 0,   // type short plain text with keystrokes, paste everything else
        Type = 1,   // always send keystrokes (Unicode)
        Paste = 2   // always go through the clipboard
    }

    public sealed class Chord {
        public string Sequence = "";
        public string Replacement = "";
        public InsertMode Mode = InsertMode.Auto;
        public bool Enabled = true;

        // Modifier bits for hotkey sequences ({ctrl}H ...)
        public const uint ModCtrl = 1;
        public const uint ModAlt = 2;
        public const uint ModShift = 4;
        public const uint ModWin = 8;

        // Compiled from Sequence (never persisted)
        public string TriggerChars = "";
        public int TerminatorVk;
        public bool IsHotkey;      // true for {ctrl}H-style sequences
        public int KeyVk;          // key of a hotkey sequence
        public uint HotkeyMods;    // modifier mask of a hotkey sequence
        public string Error;

        public Chord Clone() {
            Chord c = new Chord();
            c.Sequence = Sequence;
            c.Replacement = Replacement;
            c.Mode = Mode;
            c.Enabled = Enabled;
            c.TriggerChars = TriggerChars;
            c.TerminatorVk = TerminatorVk;
            c.IsHotkey = IsHotkey;
            c.KeyVk = KeyVk;
            c.HotkeyMods = HotkeyMods;
            c.Error = Error;
            return c;
        }

        /// <summary>Splits "dd{tab}" into the typed characters ("dd") and the commit key (VK_TAB).</summary>
        public static bool TryParseSequence(string sequence, out string chars, out int terminatorVk, out string error) {
            chars = null;
            terminatorVk = 0;
            error = null;
            string s = sequence ?? "";
            if (s.Length < 2 || s[s.Length - 1] != '}') {
                error = "a sequence must end with {tab}, {enter} or {space}";
                return false;
            }
            int open = s.LastIndexOf('{');
            if (open < 0) {
                error = "a sequence must end with {tab}, {enter} or {space}";
                return false;
            }
            string name = s.Substring(open + 1, s.Length - open - 2).Trim().ToLowerInvariant();
            int vk;
            if (name == "tab") vk = Native.VK_TAB;
            else if (name == "enter" || name == "return") vk = Native.VK_RETURN;
            else if (name == "space") vk = Native.VK_SPACE;
            else {
                error = "unknown terminator {" + name + "} - use {tab}, {enter} or {space}";
                return false;
            }
            chars = Unescape(s.Substring(0, open));
            terminatorVk = vk;
            return true;
        }

        /// <summary>
        /// Validates the sequence and fills TriggerChars / TerminatorVk (text sequences) or
        /// IsHotkey / KeyVk / HotkeyMods (modifier sequences like {ctrl}H), plus Error.
        /// </summary>
        public void Compile() {
            IsHotkey = false;
            KeyVk = 0;
            HotkeyMods = 0;
            TriggerChars = "";
            TerminatorVk = 0;
            Error = null;

            string s = Sequence ?? "";
            if (s.Length == 0) {
                Error = "the sequence is empty";
                return;
            }

            List<SeqItem> items = Tokenize(s);

            // Any modifier token turns the sequence into a hotkey ({ctrl}H ...).
            for (int i = 0; i < items.Count; i++) {
                if (items[i].IsToken && ModifierFromName(items[i].Text) != 0) {
                    CompileHotkey(items);
                    return;
                }
            }

            string chars;
            int vk;
            string err;
            if (!TryParseSequence(s, out chars, out vk, out err)) {
                Error = err;
                return;
            }
            TriggerChars = chars;
            TerminatorVk = vk;
            Error = chars.Length == 0 ? "the sequence needs at least one character before the terminator" : null;
        }

        // ------------------------------------------------------------------ hotkey sequences

        sealed class SeqItem {
            public bool IsToken;
            public string Text;
        }

        /// <summary>Splits a sequence into brace tokens and literal characters. {{ and }} are literal braces.</summary>
        static List<SeqItem> Tokenize(string s) {
            List<SeqItem> items = new List<SeqItem>();
            int i = 0;
            while (i < s.Length) {
                char c = s[i];
                if (c == '{' && i + 1 < s.Length && s[i + 1] == '{') { items.Add(Literal("{")); i += 2; continue; }
                if (c == '}' && i + 1 < s.Length && s[i + 1] == '}') { items.Add(Literal("}")); i += 2; continue; }
                if (c == '{') {
                    int close = s.IndexOf('}', i + 1);
                    if (close > i) {
                        SeqItem t = new SeqItem();
                        t.IsToken = true;
                        t.Text = s.Substring(i + 1, close - i - 1).Trim();
                        items.Add(t);
                        i = close + 1;
                        continue;
                    }
                }
                items.Add(Literal(c.ToString()));
                i++;
            }
            return items;
        }

        static SeqItem Literal(string text) {
            SeqItem it = new SeqItem();
            it.IsToken = false;
            it.Text = text;
            return it;
        }

        static uint ModifierFromName(string name) {
            switch ((name ?? "").Trim().ToLowerInvariant()) {
                case "ctrl":
                case "control":
                case "ctl":
                    return ModCtrl;
                case "alt":
                    return ModAlt;
                case "shift":
                    return ModShift;
                case "win":
                case "windows":
                case "super":
                    return ModWin;
            }
            return 0;
        }

        static int NamedKeyVk(string name) {
            string n = (name ?? "").Trim().ToLowerInvariant();
            switch (n) {
                case "enter":
                case "return":
                    return Native.VK_RETURN;
                case "tab":
                    return Native.VK_TAB;
                case "space":
                case "spacebar":
                    return Native.VK_SPACE;
                case "backspace":
                case "back":
                case "bksp":
                    return Native.VK_BACK;
                case "delete":
                case "del":
                    return Native.VK_DELETE;
                case "insert":
                case "ins":
                    return Native.VK_INSERT;
                case "esc":
                case "escape":
                    return Native.VK_ESCAPE;
                case "up":
                case "arrowup":
                case "cursorup":
                case "keyup":
                    return Native.VK_UP;
                case "down":
                case "arrowdown":
                case "cursordown":
                case "keydown":
                    return Native.VK_DOWN;
                case "left":
                case "arrowleft":
                case "cursorleft":
                    return Native.VK_LEFT;
                case "right":
                case "arrowright":
                case "cursorright":
                    return Native.VK_RIGHT;
                case "home":
                    return Native.VK_HOME;
                case "end":
                    return Native.VK_END;
                case "pageup":
                case "pgup":
                case "prior":
                    return Native.VK_PRIOR;
                case "pagedown":
                case "pgdn":
                case "next":
                    return Native.VK_NEXT;
                case "printscreen":
                case "prtsc":
                case "prtscr":
                case "snapshot":
                    return Native.VK_SNAPSHOT;
                case "pause":
                case "break":
                    return Native.VK_PAUSE;
                case "capslock":
                case "caps":
                    return Native.VK_CAPITAL;
                case "numlock":
                    return Native.VK_NUMLOCK;
                case "scrolllock":
                case "scroll":
                    return Native.VK_SCROLL;
                case "apps":
                case "application":
                case "menu":
                case "contextmenu":
                    return Native.VK_APPS;
                case "multiply":
                case "mul":
                case "star":
                    return Native.VK_MULTIPLY;
                case "add":
                case "plus":
                    return Native.VK_ADD;
                case "separator":
                    return Native.VK_SEPARATOR;
                case "subtract":
                case "sub":
                case "minus":
                    return Native.VK_SUBTRACT;
                case "decimal":
                case "dec":
                    return Native.VK_DECIMAL;
                case "divide":
                case "div":
                    return Native.VK_DIVIDE;
                case "mute":
                case "volumemute":
                    return Native.VK_VOLUME_MUTE;
                case "volumedown":
                    return Native.VK_VOLUME_DOWN;
                case "volumeup":
                    return Native.VK_VOLUME_UP;
                case "medianext":
                case "nexttrack":
                    return Native.VK_MEDIA_NEXT_TRACK;
                case "mediaprev":
                case "prevtrack":
                    return Native.VK_MEDIA_PREV_TRACK;
                case "mediastop":
                    return Native.VK_MEDIA_STOP;
                case "mediaplaypause":
                case "playpause":
                    return Native.VK_MEDIA_PLAY_PAUSE;
                case "launchmail":
                    return Native.VK_LAUNCH_MAIL;
                case "launchmedia":
                    return Native.VK_LAUNCH_MEDIA_SELECT;
                case "launchapp1":
                    return Native.VK_LAUNCH_APP1;
                case "launchapp2":
                    return Native.VK_LAUNCH_APP2;
                case "browserback":
                    return Native.VK_BROWSER_BACK;
                case "browserforward":
                    return Native.VK_BROWSER_FORWARD;
                case "browserrefresh":
                    return Native.VK_BROWSER_REFRESH;
                case "browserstop":
                    return Native.VK_BROWSER_STOP;
                case "browsersearch":
                    return Native.VK_BROWSER_SEARCH;
                case "browserfavorites":
                    return Native.VK_BROWSER_FAVORITES;
                case "browserhome":
                    return Native.VK_BROWSER_HOME;
            }
            // Function keys: {f1} .. {f24}
            if (n.Length >= 2 && n[0] == 'f') {
                int num;
                if (int.TryParse(n.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out num) &&
                    num >= 1 && num <= 24) {
                    return 0x70 + (num - 1);   // VK_F1 .. VK_F24
                }
            }
            // Numpad digits: {num0} .. {num9}, {numpad0} .. {numpad9}, {kp0} .. {kp9}
            string digits = null;
            if (n.StartsWith("numpad", StringComparison.Ordinal)) digits = n.Substring(6);
            else if (n.StartsWith("num", StringComparison.Ordinal)) digits = n.Substring(3);
            else if (n.StartsWith("kp", StringComparison.Ordinal)) digits = n.Substring(2);
            if (digits != null && digits.Length == 1 && digits[0] >= '0' && digits[0] <= '9') {
                return Native.VK_NUMPAD0 + (digits[0] - '0');
            }
            return 0;
        }

        /// <summary>Maps the last item of a hotkey sequence to a virtual key.</summary>
        static bool TryHotkeyKey(SeqItem item, out int vk, out uint extraMods, out string error) {
            vk = 0;
            extraMods = 0;
            error = null;

            if (item.IsToken) {
                if (ModifierFromName(item.Text) != 0) {
                    error = "{" + item.Text + "} is a modifier, not a key - put the key after it (e.g. {ctrl}H)";
                    return false;
                }
                vk = NamedKeyVk(item.Text);
                if (vk == 0) {
                    error = "unknown key {" + item.Text + "} - use a letter or digit, or a named key such as " +
                            "{enter}, {tab}, {space}, {up}, {down}, {left}, {right}, {home}, {end}, {pageup}, " +
                            "{pagedown}, {delete}, {insert}, {esc}, {f1}..{f24}, {num0}..{num9}, ...";
                    return false;
                }
                return true;
            }

            if (item.Text.Length != 1) {
                error = "a hotkey ends with a single key (e.g. {ctrl}H)";
                return false;
            }
            char c = item.Text[0];

            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) {
                vk = (int)char.ToUpperInvariant(c);
                return true;
            }
            if (c >= '0' && c <= '9') {
                vk = (int)c;
                return true;
            }

            // Punctuation and anything else the current keyboard layout can produce.
            short scan = Native.VkKeyScan(c);
            if (scan == -1) {
                error = "the key '" + c + "' cannot be used in a hotkey on this keyboard layout";
                return false;
            }
            vk = scan & 0xFF;
            int state = (scan >> 8) & 0xFF;
            if ((state & 1) != 0) extraMods |= ModShift;   // character needs Shift on this layout
            if ((state & 2) != 0) extraMods |= ModCtrl;
            if ((state & 4) != 0) extraMods |= ModAlt;
            return true;
        }

        void CompileHotkey(List<SeqItem> items) {
            if (items.Count < 2) {
                Error = "a hotkey needs a modifier and a key, e.g. {ctrl}H";
                return;
            }

            uint mods = 0;
            for (int i = 0; i < items.Count - 1; i++) {
                SeqItem it = items[i];
                if (!it.IsToken) {
                    Error = "a hotkey is modifiers followed by one key, e.g. {ctrl}H (plain characters are not allowed before the key)";
                    return;
                }
                uint m = ModifierFromName(it.Text);
                if (m == 0) {
                    Error = "{" + it.Text + "} is not a modifier - only {ctrl}, {alt}, {shift} and {win} may come before the key";
                    return;
                }
                mods |= m;
            }

            int vk;
            uint extra;
            string keyErr;
            if (!TryHotkeyKey(items[items.Count - 1], out vk, out extra, out keyErr)) {
                Error = keyErr;
                return;
            }
            mods |= extra;
            if (mods == 0) {
                Error = "a hotkey needs a modifier, e.g. {ctrl}H";
                return;
            }

            IsHotkey = true;
            KeyVk = vk;
            HotkeyMods = mods;
        }

        /// <summary>Human-readable form of a hotkey, e.g. "Ctrl+Shift+N".</summary>
        public static string DescribeHotkey(uint mods, int vk) {
            StringBuilder sb = new StringBuilder();
            if ((mods & ModCtrl) != 0) sb.Append("Ctrl+");
            if ((mods & ModAlt) != 0) sb.Append("Alt+");
            if ((mods & ModShift) != 0) sb.Append("Shift+");
            if ((mods & ModWin) != 0) sb.Append("Win+");
            sb.Append(KeyName(vk));
            return sb.ToString();
        }

        static string KeyName(int vk) {
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);
            if (vk >= 'A' && vk <= 'Z') return ((char)vk).ToString();
            if (vk >= '0' && vk <= '9') return ((char)vk).ToString();
            if (vk >= Native.VK_NUMPAD0 && vk <= Native.VK_NUMPAD9) return "Num" + (vk - Native.VK_NUMPAD0);
            switch (vk) {
                case Native.VK_RETURN: return "Enter";
                case Native.VK_TAB: return "Tab";
                case Native.VK_SPACE: return "Space";
                case Native.VK_BACK: return "Backspace";
                case Native.VK_DELETE: return "Delete";
                case Native.VK_INSERT: return "Insert";
                case Native.VK_ESCAPE: return "Esc";
                case Native.VK_UP: return "Up";
                case Native.VK_DOWN: return "Down";
                case Native.VK_LEFT: return "Left";
                case Native.VK_RIGHT: return "Right";
                case Native.VK_HOME: return "Home";
                case Native.VK_END: return "End";
                case Native.VK_PRIOR: return "PageUp";
                case Native.VK_NEXT: return "PageDown";
                case Native.VK_SNAPSHOT: return "PrintScreen";
                case Native.VK_PAUSE: return "Pause";
                case Native.VK_CAPITAL: return "CapsLock";
                case Native.VK_NUMLOCK: return "NumLock";
                case Native.VK_SCROLL: return "ScrollLock";
                case Native.VK_APPS: return "Apps";
                case Native.VK_MULTIPLY: return "Multiply";
                case Native.VK_ADD: return "Add";
                case Native.VK_SEPARATOR: return "Separator";
                case Native.VK_SUBTRACT: return "Subtract";
                case Native.VK_DECIMAL: return "Decimal";
                case Native.VK_DIVIDE: return "Divide";
                case Native.VK_VOLUME_MUTE: return "VolumeMute";
                case Native.VK_VOLUME_DOWN: return "VolumeDown";
                case Native.VK_VOLUME_UP: return "VolumeUp";
                case Native.VK_MEDIA_NEXT_TRACK: return "MediaNext";
                case Native.VK_MEDIA_PREV_TRACK: return "MediaPrev";
                case Native.VK_MEDIA_STOP: return "MediaStop";
                case Native.VK_MEDIA_PLAY_PAUSE: return "MediaPlayPause";
                case Native.VK_LAUNCH_MAIL: return "LaunchMail";
                case Native.VK_LAUNCH_MEDIA_SELECT: return "LaunchMedia";
                case Native.VK_LAUNCH_APP1: return "LaunchApp1";
                case Native.VK_LAUNCH_APP2: return "LaunchApp2";
                case Native.VK_BROWSER_BACK: return "BrowserBack";
                case Native.VK_BROWSER_FORWARD: return "BrowserForward";
                case Native.VK_BROWSER_REFRESH: return "BrowserRefresh";
                case Native.VK_BROWSER_STOP: return "BrowserStop";
                case Native.VK_BROWSER_SEARCH: return "BrowserSearch";
                case Native.VK_BROWSER_FAVORITES: return "BrowserFavorites";
                case Native.VK_BROWSER_HOME: return "BrowserHome";
            }
            return "key " + vk;
        }

        public static string Unescape(string s) {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("{{", "{").Replace("}}", "}");
        }

        public static InsertMode ParseMode(string s) {
            if (s == null) return InsertMode.Auto;
            switch (s.Trim().ToLowerInvariant()) {
                case "type":
                case "keystrokes":
                    return InsertMode.Type;
                case "paste":
                case "clipboard":
                    return InsertMode.Paste;
                default:
                    return InsertMode.Auto;
            }
        }

        public static string ModeToString(InsertMode m) {
            if (m == InsertMode.Type) return "type";
            if (m == InsertMode.Paste) return "paste";
            return "auto";
        }
    }

    public sealed class Config {
        public bool CaseSensitive;
        public List<Chord> Chords = new List<Chord>();

        // Set by Load() when the file could not be parsed; not persisted.
        public string LoadError;
        // Set by Load() when the file was created on first run; not persisted.
        public bool FirstRun;

        public static string FolderPath {
            get {
                // CHORDS_CONFIG_DIR overrides the location (used by the end-to-end tests).
                string over = Environment.GetEnvironmentVariable("CHORDS_CONFIG_DIR");
                if (!string.IsNullOrEmpty(over)) return over;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chords");
            }
        }

        public static string FilePath {
            get { return Path.Combine(FolderPath, "chords.json"); }
        }

        public static Config Default() {
            Config c = new Config();
            Chord a = new Chord();
            a.Sequence = "dd{tab}";
            a.Replacement = "{date}";
            Chord b = new Chord();
            b.Sequence = "sals{enter}";
            b.Replacement = "Saluti,\r\nSimon";
            c.Chords.Add(a);
            c.Chords.Add(b);
            c.Compile();
            return c;
        }

        public void Compile() {
            for (int i = 0; i < Chords.Count; i++) Chords[i].Compile();
        }

        public static Config Load() {
            string path = FilePath;
            if (!File.Exists(path)) {
                Config fresh = Default();
                fresh.FirstRun = true;
                try { fresh.Save(); } catch { }
                return fresh;
            }

            Config cfg = new Config();
            try {
                string text = File.ReadAllText(path, Encoding.UTF8);
                Dictionary<string, object> obj = Json.Parse(text) as Dictionary<string, object>;
                if (obj == null) throw new FormatException("the top-level JSON value must be an object");

                object v;
                if (obj.TryGetValue("caseSensitive", out v) && v is bool) cfg.CaseSensitive = (bool)v;

                if (obj.TryGetValue("chords", out v)) {
                    List<object> arr = v as List<object>;
                    if (arr == null) throw new FormatException("\"chords\" must be an array");
                    foreach (object item in arr) {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d == null) continue;
                        Chord c = new Chord();
                        object x;
                        if (d.TryGetValue("sequence", out x) && x is string) c.Sequence = (string)x;
                        if (d.TryGetValue("replacement", out x) && x is string) c.Replacement = (string)x;
                        if (d.TryGetValue("mode", out x) && x is string) c.Mode = Chord.ParseMode((string)x);
                        if (d.TryGetValue("enabled", out x) && x is bool) c.Enabled = (bool)x;
                        cfg.Chords.Add(c);
                    }
                }
                cfg.Compile();
                return cfg;
            } catch (Exception ex) {
                Config fallback = Default();
                fallback.LoadError = "Could not read " + path + ":\r\n\r\n" + ex.Message +
                                     "\r\n\r\nChords is running with the built-in examples. " +
                                     "Saving from the editor will replace the file.";
                return fallback;
            }
        }

        public void Save() {
            Directory.CreateDirectory(FolderPath);

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["caseSensitive"] = CaseSensitive;

            List<object> arr = new List<object>();
            for (int i = 0; i < Chords.Count; i++) {
                Chord c = Chords[i];
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["sequence"] = c.Sequence ?? "";
                d["replacement"] = c.Replacement ?? "";
                if (c.Mode != InsertMode.Auto) d["mode"] = Chord.ModeToString(c.Mode);
                if (!c.Enabled) d["enabled"] = false;
                arr.Add(d);
            }
            root["chords"] = arr;

            string json = Json.Serialize(root);
            File.WriteAllText(FilePath, json, new UTF8Encoding(false));
        }
    }
}
