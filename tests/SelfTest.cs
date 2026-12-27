using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Chords {
    /// <summary>Records what the expander would emit instead of injecting it.</summary>
    internal sealed class Capture : IEmitter {
        readonly List<string> _log = new List<string>();
        readonly ManualResetEventSlim _signal = new ManualResetEventSlim(false);
        readonly object _lock = new object();

        public void Backspaces(int count) { Add("bs:" + count); }
        public void TypeUnicode(string text) { Add("type:" + text); _signal.Set(); }
        public void PasteText(string text) { Add("paste:" + text); _signal.Set(); }
        public void LeftArrows(int count) { Add("left:" + count); }

        void Add(string s) {
            lock (_lock) _log.Add(s);
        }

        public bool Wait(int ms) {
            return _signal.Wait(ms);
        }

        public string Take() {
            lock (_lock) {
                string s = string.Join("|", _log.ToArray());
                _log.Clear();
                _signal.Reset();
                return s;
            }
        }
    }

    /// <summary>Headless checks for the non-UI logic. Run with test.bat. Exit code 0 = all passed.</summary>
    internal static class SelfTest {
        static int _failures;
        static int _checks;

        static void Check(bool cond, string name) {
            _checks++;
            if (!cond) {
                _failures++;
                Console.WriteLine("FAIL  " + name);
            }
        }

        static void Eq(string expected, string actual, string name) {
            _checks++;
            if (!string.Equals(expected, actual, StringComparison.Ordinal)) {
                _failures++;
                Console.WriteLine("FAIL  " + name);
                Console.WriteLine("      expected: " + Show(expected));
                Console.WriteLine("      actual:   " + Show(actual));
            }
        }

        static string Show(string s) {
            if (s == null) return "(null)";
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s) {
                if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.Append("\"").ToString();
        }

        static int Main() {
            TestJson();
            TestSequenceParsing();
            TestExpand();
            TestNeedsPaste();
            TestTailMatch();
            TestHotkeyParsing();
            TestConfigRoundTrip();
            TestPipeline();
            TestHotkeyPipeline();
            TestUpdate();

            Console.WriteLine();
            Console.WriteLine(_failures == 0
                ? "All " + _checks + " checks passed."
                : _failures + " of " + _checks + " checks FAILED.");
            return _failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------

        static void TestJson() {
            object v = Json.Parse("{\"a\":1,\"b\":[true,null,\"x\\n\\u00e9\\ud83d\\ude00\"],\"c\":{\"d\":\"e\"}}");
            Dictionary<string, object> root = v as Dictionary<string, object>;
            Check(root != null, "json: root is an object");
            if (root == null) return;

            Check(root["a"] is double && (double)root["a"] == 1.0, "json: number");
            List<object> b = root["b"] as List<object>;
            Check(b != null && b.Count == 3, "json: array length");
            if (b != null && b.Count == 3) {
                Check(b[0] is bool && (bool)b[0], "json: true");
                Check(b[1] == null, "json: null");
                Eq("x\n\u00e9\U0001F600", (string)b[2], "json: escapes + surrogate pair");
            }
            Dictionary<string, object> c = root["c"] as Dictionary<string, object>;
            Check(c != null && (string)c["d"] == "e", "json: nested object");

            bool threw = false;
            try { Json.Parse("{\"a\":}"); } catch (FormatException) { threw = true; }
            Check(threw, "json: rejects malformed input");

            threw = false;
            try { Json.Parse("{\"a\":1} trailing"); } catch (FormatException) { threw = true; }
            Check(threw, "json: rejects trailing garbage");

            // round trip with unicode, emoji and control characters
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["s"] = "Saluti,\r\nSimon\t\u00e8 \U0001F600 \"quoted\" \\slash";
            o["n"] = false;
            List<object> arr = new List<object>();
            Dictionary<string, object> inner = new Dictionary<string, object>();
            inner["k"] = "v";
            arr.Add(inner);
            o["list"] = arr;

            string text = Json.Serialize(o);
            Dictionary<string, object> back = Json.Parse(text) as Dictionary<string, object>;
            Check(back != null, "json: round-trip parses");
            if (back != null) {
                Eq((string)o["s"], (string)back["s"], "json: round-trip string");
                Check(back["n"] is bool && !(bool)back["n"], "json: round-trip bool");
                List<object> l2 = back["list"] as List<object>;
                Check(l2 != null && l2.Count == 1, "json: round-trip array");
                if (l2 != null && l2.Count == 1) {
                    Dictionary<string, object> d2 = l2[0] as Dictionary<string, object>;
                    Check(d2 != null && (string)d2["k"] == "v", "json: round-trip nested");
                }
            }
            Check(text.IndexOf('\u00e8') >= 0, "json: non-ASCII written verbatim (UTF-8 friendly)");
            Check(text.IndexOf("\\r\\n", StringComparison.Ordinal) >= 0, "json: newline escaped in output");
        }

        // ------------------------------------------------------------------

        static void TestSequenceParsing() {
            string chars;
            int vk;
            string err;

            Check(Chord.TryParseSequence("dd{tab}", out chars, out vk, out err), "seq: dd{tab} parses");
            Eq("dd", chars, "seq: dd{tab} chars");
            Check(vk == Native.VK_TAB, "seq: dd{tab} terminator is Tab");

            Check(Chord.TryParseSequence("sals{enter}", out chars, out vk, out err), "seq: sals{enter} parses");
            Eq("sals", chars, "seq: sals{enter} chars");
            Check(vk == Native.VK_RETURN, "seq: sals{enter} terminator is Enter");

            Check(Chord.TryParseSequence("brb{SPACE}", out chars, out vk, out err), "seq: token is case-insensitive");
            Check(vk == Native.VK_SPACE, "seq: {SPACE} terminator is Space");

            Check(Chord.TryParseSequence("hello world{return}", out chars, out vk, out err), "seq: {return} alias");
            Eq("hello world", chars, "seq: chars may contain spaces");

            Check(!Chord.TryParseSequence("dd", out chars, out vk, out err), "seq: missing terminator rejected");
            Check(!Chord.TryParseSequence("dd{foo}", out chars, out vk, out err), "seq: unknown terminator rejected");
            Check(!Chord.TryParseSequence("", out chars, out vk, out err), "seq: empty rejected");
            Check(!Chord.TryParseSequence("{tab}", out chars, out vk, out err) || chars.Length == 0,
                "seq: terminator without characters yields empty chars");

            // Compile marks an empty trigger as an error
            Chord c = new Chord();
            c.Sequence = "{tab}";
            c.Compile();
            Check(c.Error != null, "seq: compile rejects empty trigger");
            c.Sequence = "dd{tab}";
            c.Compile();
            Check(c.Error == null && c.TriggerChars == "dd" && c.TerminatorVk == Native.VK_TAB, "seq: compile ok");

            Eq("{", Chord.Unescape("{{"), "seq: unescape {{");
            Eq("}", Chord.Unescape("}}"), "seq: unescape }}");
            Eq("a{b}c", Chord.Unescape("a{{b}}c"), "seq: unescape mixed");
        }

        // ------------------------------------------------------------------

        static void TestExpand() {
            string after;
            bool hasCursor;

            Eq("", TextEngine.Expand(null, out after, out hasCursor), "expand: null");
            Check(!hasCursor, "expand: null has no cursor");

            Eq("plain text", TextEngine.Expand("plain text", out after, out hasCursor), "expand: plain");

            string expectedDate = DateTime.Now.ToString("yyyy-MM-dd");
            string got = TextEngine.Expand("{date}", out after, out hasCursor);
            // the date may have rolled over between the two calls; accept either today's rendered value
            Eq(DateTime.Now.ToString("d", CultureInfo.CurrentCulture), got, "expand: {date} uses short date");

            Eq(expectedDate, TextEngine.Expand("{date:yyyy-MM-dd}", out after, out hasCursor), "expand: {date:format}");

            string t = TextEngine.Expand("{time:HH}", out after, out hasCursor);
            Check(t.Length == 2 && t == DateTime.Now.ToString("HH", CultureInfo.CurrentCulture), "expand: {time:HH}");

            Eq("A\r\nB", TextEngine.Expand("A{newline}B", out after, out hasCursor), "expand: {newline}");
            Eq("A\tB", TextEngine.Expand("A{tab}B", out after, out hasCursor), "expand: {tab}");
            Eq("A{space}B", TextEngine.Expand("A{space}B", out after, out hasCursor), "expand: {space} is not a replacement token");

            Eq("{date}", TextEngine.Expand("{{date}}", out after, out hasCursor), "expand: {{ }} escapes");
            Eq("{nope}", TextEngine.Expand("{nope}", out after, out hasCursor), "expand: unknown token kept verbatim");
            Eq("{", TextEngine.Expand("{", out after, out hasCursor), "expand: lone brace");
            Eq("a", TextEngine.Expand("a", out after, out hasCursor), "expand: after-cursor text");

            string full = TextEngine.Expand("Saluti,{cursor}\r\nSimon", out after, out hasCursor);
            Eq("Saluti,\r\nSimon", full, "expand: cursor full text");
            Eq("\r\nSimon", after, "expand: cursor after text");
            Check(hasCursor, "expand: cursor flag");

            full = TextEngine.Expand("{cursor}abc", out after, out hasCursor);
            Eq("abc", full, "expand: cursor at start");
            Eq("abc", after, "expand: cursor at start after-text");

            full = TextEngine.Expand("abc{cursor}", out after, out hasCursor);
            Eq("abc", full, "expand: cursor at end");
            Eq("", after, "expand: cursor at end after-text");

            // emoji passthrough
            Eq("Hi \U0001F600", TextEngine.Expand("Hi \U0001F600", out after, out hasCursor), "expand: emoji passthrough");

            // clipboard token must not throw in a console (non-STA) context
            string clip = TextEngine.Expand("x{clipboard}y", out after, out hasCursor);
            Check(clip.StartsWith("x") && clip.EndsWith("y"), "expand: {clipboard} never throws");
        }

        // ------------------------------------------------------------------

        static void TestNeedsPaste() {
            Check(!TextEngine.NeedsPaste("hello world"), "paste: short ascii typed");
            Check(!TextEngine.NeedsPaste(""), "paste: empty typed");
            Check(TextEngine.NeedsPaste("line1\r\nline2"), "paste: newline forces paste");
            Check(TextEngine.NeedsPaste("line1\nline2"), "paste: LF forces paste");
            Check(TextEngine.NeedsPaste("a\tb"), "paste: tab forces paste");
            Check(!TextEngine.NeedsPaste("hi \U0001F600"), "paste: emoji is typed (surrogate pair), not pasted");
            Check(!TextEngine.NeedsPaste("\u2764"), "paste: BMP symbol typed");
            Check(!TextEngine.NeedsPaste("\U0001F44D"), "paste: single emoji typed");
            Check(TextEngine.NeedsPaste(new string('x', 41)), "paste: long text forces paste");
            Check(!TextEngine.NeedsPaste(new string('x', 40)), "paste: 40 chars still typed");
            Check(!TextEngine.NeedsPaste("caf\u00e8"), "paste: BMP non-ASCII typed");
        }

        // ------------------------------------------------------------------

        static void TestTailMatch() {
            Check(Expander.TailMatches(new StringBuilder("xxdd"), "dd", false), "match: tail dd");
            Check(Expander.TailMatches(new StringBuilder("xxDD"), "dd", false), "match: case-insensitive");
            Check(!Expander.TailMatches(new StringBuilder("xxDD"), "dd", true), "match: case-sensitive mismatch");
            Check(Expander.TailMatches(new StringBuilder("xxdd"), "dd", true), "match: case-sensitive hit");
            Check(!Expander.TailMatches(new StringBuilder("dd"), "ddd", false), "match: shorter buffer");
            Check(!Expander.TailMatches(new StringBuilder("xxde"), "dd", false), "match: different tail");
            Check(!Expander.TailMatches(new StringBuilder("dd"), "", false), "match: empty trigger never matches");
            Check(Expander.TailMatches(new StringBuilder("hello world"), "world", false), "match: multi char");
        }

        // ------------------------------------------------------------------

        static void TestHotkeyParsing() {
            Chord c = new Chord();
            c.Sequence = "{ctrl}H";
            c.Compile();
            Check(c.Error == null, "hotkey: {ctrl}H compiles");
            Check(c.IsHotkey, "hotkey: {ctrl}H is a hotkey");
            Check(c.HotkeyMods == Chord.ModCtrl, "hotkey: {ctrl}H has only the ctrl modifier");
            Check(c.KeyVk == 0x48, "hotkey: {ctrl}H key is H");
            Check(c.TerminatorVk == 0 && c.TriggerChars == "", "hotkey: no text trigger or terminator");

            c.Sequence = "{CTRL}{shift}n";
            c.Compile();
            Check(c.Error == null && c.IsHotkey, "hotkey: {CTRL}{shift}n compiles");
            Check(c.HotkeyMods == (Chord.ModCtrl | Chord.ModShift), "hotkey: ctrl+shift modifiers");
            Check(c.KeyVk == 'N', "hotkey: key is N");

            c.Sequence = "{ctrl}{enter}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_RETURN, "hotkey: {ctrl}{enter} uses VK_RETURN");

            c.Sequence = "{ctrl}{tab}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_TAB, "hotkey: {ctrl}{tab} uses VK_TAB");

            c.Sequence = "{alt}{f4}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == 0x73 && c.HotkeyMods == Chord.ModAlt, "hotkey: {alt}{f4}");

            c.Sequence = "{alt}f4";
            c.Compile();
            Check(c.Error != null, "hotkey: {alt}f4 without braces is rejected (two literal keys)");

            c.Sequence = "{win}d";
            c.Compile();
            Check(c.Error == null && c.HotkeyMods == Chord.ModWin && c.KeyVk == 'D', "hotkey: {win}d");

            c.Sequence = "{alt}{shift}1";
            c.Compile();
            Check(c.Error == null && c.KeyVk == '1' && c.HotkeyMods == (Chord.ModAlt | Chord.ModShift), "hotkey: {alt}{shift}1");

            c.Sequence = "{ctrl}";
            c.Compile();
            Check(c.Error != null, "hotkey: modifier without a key is rejected");

            c.Sequence = "{ctrl}hh";
            c.Compile();
            Check(c.Error != null, "hotkey: two keys are rejected");

            c.Sequence = "{ctrl}{shift}";
            c.Compile();
            Check(c.Error != null, "hotkey: modifiers with no key are rejected");

            c.Sequence = "{ctrl}h{tab}";
            c.Compile();
            Check(c.Error != null, "hotkey: terminator after a hotkey is rejected");

            c.Sequence = "{ctrl}{foo}";
            c.Compile();
            Check(c.Error != null, "hotkey: unknown key name is rejected");

            c.Sequence = "dd{tab}";
            c.Compile();
            Check(!c.IsHotkey && c.Error == null && c.TriggerChars == "dd", "hotkey: plain text sequence stays a text chord");

            // arrow keys and their aliases --------------------------------
            c.Sequence = "{ctrl}{up}";
            c.Compile();
            Check(c.Error == null && c.IsHotkey && c.KeyVk == Native.VK_UP && c.HotkeyMods == Chord.ModCtrl,
                "hotkey: {ctrl}{up} uses the Up arrow");

            c.Sequence = "{ctrl}{down}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_DOWN, "hotkey: {ctrl}{down} uses the Down arrow");

            c.Sequence = "{ctrl}{keyup}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_UP, "hotkey: {ctrl}{keyup} is an alias for Up");

            c.Sequence = "{ctrl}{keydown}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_DOWN, "hotkey: {ctrl}{keydown} is an alias for Down");

            c.Sequence = "{ctrl}{arrowleft}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_LEFT, "hotkey: {ctrl}{arrowleft}");

            c.Sequence = "{ctrl}{right}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_RIGHT, "hotkey: {ctrl}{right}");

            c.Sequence = "{ctrl}{pgdn}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_NEXT, "hotkey: {ctrl}{pgdn}");

            c.Sequence = "{ctrl}{delete}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_DELETE, "hotkey: {ctrl}{delete}");

            // other key families ------------------------------------------
            c.Sequence = "{ctrl}{num5}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_NUMPAD0 + 5, "hotkey: {ctrl}{num5} is numpad 5");

            c.Sequence = "{ctrl}{numpad0}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_NUMPAD0, "hotkey: {ctrl}{numpad0}");

            c.Sequence = "{alt}{kp9}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_NUMPAD9, "hotkey: {alt}{kp9}");

            c.Sequence = "{ctrl}{prtsc}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_SNAPSHOT, "hotkey: {ctrl}{prtsc} is PrintScreen");

            c.Sequence = "{ctrl}{capslock}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_CAPITAL, "hotkey: {ctrl}{capslock}");

            c.Sequence = "{win}{mute}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_VOLUME_MUTE, "hotkey: {win}{mute} is Volume Mute");

            c.Sequence = "{ctrl}{apps}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_APPS, "hotkey: {ctrl}{apps} is the Menu key");

            c.Sequence = "{ctrl}{add}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == Native.VK_ADD, "hotkey: {ctrl}{add} is numpad plus");

            c.Sequence = "{ctrl}{f12}";
            c.Compile();
            Check(c.Error == null && c.KeyVk == 0x7B, "hotkey: {ctrl}{f12}");

            c.Sequence = "{ctrl}{f25}";
            c.Compile();
            Check(c.Error != null, "hotkey: {ctrl}{f25} is rejected (F keys stop at 24)");

            c.Sequence = "{ctrl}{nosuchkey}";
            c.Compile();
            Check(c.Error != null, "hotkey: unknown named key is rejected");

            c.Sequence = "{ctrl}{num}";
            c.Compile();
            Check(c.Error != null, "hotkey: {num} without a digit is rejected");

            Eq("Ctrl+Up", Chord.DescribeHotkey(Chord.ModCtrl, Native.VK_UP), "hotkey: describe Ctrl+Up");
            Eq("Ctrl+Down", Chord.DescribeHotkey(Chord.ModCtrl, Native.VK_DOWN), "hotkey: describe Ctrl+Down");
            Eq("Ctrl+Alt+Delete", Chord.DescribeHotkey(Chord.ModCtrl | Chord.ModAlt, Native.VK_DELETE), "hotkey: describe Ctrl+Alt+Delete");
            Eq("Ctrl+Num5", Chord.DescribeHotkey(Chord.ModCtrl, Native.VK_NUMPAD0 + 5), "hotkey: describe Ctrl+Num5");
            Eq("Ctrl+PageDown", Chord.DescribeHotkey(Chord.ModCtrl, Native.VK_NEXT), "hotkey: describe Ctrl+PageDown");

            // arrow hotkey through the pipeline ---------------------------
            Config arrows = new Config();
            Chord up = new Chord();
            up.Sequence = "{ctrl}{up}";
            up.Replacement = "^";
            arrows.Chords.Add(up);
            Chord down = new Chord();
            down.Sequence = "{ctrl}{down}";
            down.Replacement = "v";
            arrows.Chords.Add(down);
            arrows.Compile();
            Check(arrows.Chords[0].Error == null && arrows.Chords[1].Error == null, "hotkey arrows: both compile");

            Capture acap = new Capture();
            Expander aex = NewTestExpander(arrows, acap);
            aex.ModifierDown = delegate(int vk) { return vk == Native.VK_CONTROL; };

            Check(aex.OnKeyDown(Native.VK_UP, 0x48), "hotkey arrows: Ctrl+Up is swallowed");
            Check(acap.Wait(3000), "hotkey arrows: Ctrl+Up fires");
            Eq("type:^", acap.Take(), "hotkey arrows: Ctrl+Up inserts ^");

            Check(aex.OnKeyDown(Native.VK_DOWN, 0x50), "hotkey arrows: Ctrl+Down is swallowed");
            Check(acap.Wait(3000), "hotkey arrows: Ctrl+Down fires");
            Eq("type:v", acap.Take(), "hotkey arrows: Ctrl+Down inserts v");

            // plain Up arrow (no modifiers) is not a hotkey and passes through
            aex.ModifierDown = delegate { return false; };
            Check(!aex.OnKeyDown(Native.VK_UP, 0x48), "hotkey arrows: plain Up passes through");

            Eq("Ctrl+H", Chord.DescribeHotkey(Chord.ModCtrl, 'H'), "hotkey: describe Ctrl+H");
            Eq("Ctrl+Shift+N", Chord.DescribeHotkey(Chord.ModCtrl | Chord.ModShift, 'N'), "hotkey: describe Ctrl+Shift+N");
            Eq("Win+D", Chord.DescribeHotkey(Chord.ModWin, 'D'), "hotkey: describe Win+D");
        }

        // ------------------------------------------------------------------

        static void TestHotkeyPipeline() {
            Config cfg = new Config();
            Chord h = new Chord();
            h.Sequence = "{ctrl}H";
            h.Replacement = "\u2764";
            cfg.Chords.Add(h);
            Chord t = new Chord();
            t.Sequence = "dd{tab}";
            t.Replacement = "text";
            cfg.Chords.Add(t);
            cfg.Compile();
            Check(cfg.Chords[0].Error == null, "hotkey pipeline: chord compiles");

            Capture cap = new Capture();
            Expander ex = NewTestExpander(cfg, cap);
            int scanH = (int)Native.MapVirtualKey(0x48, Native.MAPVK_VK_TO_VSC);

            // without Ctrl the key is ordinary text
            Check(!ex.OnKeyDown(0x48, scanH), "hotkey pipeline: plain H passes through");
            Check(cap.Take() == "", "hotkey pipeline: nothing fires without the modifier");

            // Ctrl down: swallowed, heart inserted, no backspaces
            ex.ModifierDown = delegate(int vk) { return vk == Native.VK_CONTROL; };
            Check(ex.OnKeyDown(0x48, scanH), "hotkey pipeline: Ctrl+H is swallowed");
            Check(cap.Wait(3000), "hotkey pipeline: Ctrl+H fires");
            Eq("type:\u2764", cap.Take(), "hotkey pipeline: heart inserted with no backspaces");

            // holding the key must not fire repeatedly
            Check(ex.OnKeyDown(0x48, scanH), "hotkey pipeline: repeated keydown stays swallowed");
            Check(!cap.Wait(300), "hotkey pipeline: repeat does not fire again");
            Check(cap.Take() == "", "hotkey pipeline: no output for the repeat");

            // release, then press with Ctrl+Shift: modifiers do not match, so nothing happens
            Check(ex.OnKeyUp(0x48), "hotkey pipeline: keyup swallowed");
            ex.ModifierDown = delegate(int vk) { return vk == Native.VK_CONTROL || vk == Native.VK_SHIFT; };
            Check(!ex.OnKeyDown(0x48, scanH), "hotkey pipeline: Ctrl+Shift+H passes through");
            Check(!cap.Wait(300), "hotkey pipeline: Ctrl+Shift+H does not fire");
            Check(cap.Take() == "", "hotkey pipeline: no output for the extra modifier");

            // Ctrl alone with the text chord's Tab must not fire the text chord either
            ex.ModifierDown = delegate(int vk) { return vk == Native.VK_CONTROL; };
            Check(!ex.OnKeyDown(Native.VK_TAB, 0x0F), "hotkey pipeline: Ctrl+Tab passes through");

            // the text chord still works without modifiers
            ex.ModifierDown = delegate { return false; };
            TypeString(ex, "dd");
            Check(Commit(ex, Native.VK_TAB), "hotkey pipeline: text chord still fires");
            Check(cap.Wait(3000), "hotkey pipeline: text chord produced output");
            Eq("bs:2|type:text", cap.Take(), "hotkey pipeline: text chord unchanged");
        }

        // ------------------------------------------------------------------

        static void TestConfigRoundTrip() {
            // Serialize a config and read it back through the same code path Load() uses.
            Config cfg = new Config();
            cfg.CaseSensitive = true;
            Chord a = new Chord();
            a.Sequence = "dd{tab}";
            a.Replacement = "{date}";
            Chord b = new Chord();
            b.Sequence = "sals{enter}";
            b.Replacement = "Saluti,\r\nSimon";
            b.Mode = InsertMode.Paste;
            Chord c = new Chord();
            c.Sequence = "emo{space}";
            c.Replacement = "\U0001F44D";
            c.Enabled = false;
            cfg.Chords.Add(a);
            cfg.Chords.Add(b);
            cfg.Chords.Add(c);

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["caseSensitive"] = cfg.CaseSensitive;
            List<object> arr = new List<object>();
            for (int i = 0; i < cfg.Chords.Count; i++) {
                Chord ch = cfg.Chords[i];
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["sequence"] = ch.Sequence;
                d["replacement"] = ch.Replacement;
                if (ch.Mode != InsertMode.Auto) d["mode"] = Chord.ModeToString(ch.Mode);
                if (!ch.Enabled) d["enabled"] = false;
                arr.Add(d);
            }
            root["chords"] = arr;

            string json = Json.Serialize(root);
            Dictionary<string, object> parsed = Json.Parse(json) as Dictionary<string, object>;
            Check(parsed != null, "config: serialized JSON parses");
            if (parsed == null) return;
            Check((bool)parsed["caseSensitive"], "config: caseSensitive preserved");
            List<object> list = parsed["chords"] as List<object>;
            Check(list != null && list.Count == 3, "config: chord count");
            if (list == null || list.Count != 3) return;

            Dictionary<string, object> d0 = (Dictionary<string, object>)list[0];
            Dictionary<string, object> d1 = (Dictionary<string, object>)list[1];
            Dictionary<string, object> d2 = (Dictionary<string, object>)list[2];
            Eq("dd{tab}", (string)d0["sequence"], "config: sequence 0");
            Eq("{date}", (string)d0["replacement"], "config: replacement 0");
            Check(!d0.ContainsKey("mode"), "config: auto mode is omitted");
            Eq("paste", (string)d1["mode"], "config: mode persisted");
            Eq("Saluti,\r\nSimon", (string)d1["replacement"], "config: newline preserved");
            Eq("\U0001F44D", (string)d2["replacement"], "config: emoji preserved");
            Check(d2.ContainsKey("enabled") && !(bool)d2["enabled"], "config: enabled=false preserved");

            // defaults
            Config def = Config.Default();
            Check(def.Chords.Count == 2, "config: default has 2 chords");
            Check(def.Chords[0].Error == null && def.Chords[1].Error == null, "config: defaults compile");
            Check(def.Chords[1].Replacement == "Saluti,\r\nSimon", "config: default newline");
        }

        // ------------------------------------------------------------------ hook pipeline (no real hooks)

        /// <summary>An expander whose keyboard/foreground probes are fixed, so results never depend on the real keyboard.</summary>
        static Expander NewTestExpander(Config cfg, IEmitter emitter) {
            Expander ex = new Expander(cfg, emitter);
            ex.ModifierDown = delegate { return false; };
            ex.CapsLockOn = delegate { return false; };
            ex.Foreground = delegate { return new IntPtr(0x1234); };
            return ex;
        }

        static void TypeChar(Expander ex, char c) {
            int vk = char.ToUpperInvariant(c);
            int scan = (int)Native.MapVirtualKey((uint)vk, Native.MAPVK_VK_TO_VSC);
            ex.OnKeyDown(vk, scan);
        }

        static bool Commit(Expander ex, int vk) {
            int scan = (int)Native.MapVirtualKey((uint)vk, Native.MAPVK_VK_TO_VSC);
            return ex.OnKeyDown(vk, scan);
        }

        static void TypeString(Expander ex, string s) {
            foreach (char c in s) TypeChar(ex, c);
        }

        static void TestPipeline() {
            Config cfg = new Config();
            cfg.CaseSensitive = false;
            string[][] pairs = new string[][] {
                new string[] { "dd{tab}", "{date}" },
                new string[] { "sals{enter}", "Saluti,\r\nSimon" },
                new string[] { "brb{space}", "be right back" },
                new string[] { "emo{tab}", "\U0001F44D" },
                new string[] { "ddx{tab}", "case test" },
                new string[] { "cur{tab}", "ab{cursor}cd" }
            };
            for (int i = 0; i < pairs.Length; i++) {
                Chord c = new Chord();
                c.Sequence = pairs[i][0];
                c.Replacement = pairs[i][1];
                cfg.Chords.Add(c);
            }
            cfg.Compile();
            for (int i = 0; i < cfg.Chords.Count; i++) Check(cfg.Chords[i].Error == null, "pipeline: chord " + i + " compiles");

            Capture cap = new Capture();
            Expander ex = NewTestExpander(cfg, cap);

            // dd{tab} -> {date} (typed with keystrokes, Tab swallowed)
            TypeString(ex, "dd");
            Check(Commit(ex, Native.VK_TAB), "pipeline: dd{{tab}} swallows Tab");
            Check(cap.Wait(3000), "pipeline: dd{{tab}} produced output");
            Eq("bs:2|type:" + DateTime.Now.ToString("d", CultureInfo.CurrentCulture), cap.Take(), "pipeline: dd{tab} -> date");

            // sals{enter} -> multiline -> clipboard paste
            TypeString(ex, "sals");
            Check(Commit(ex, Native.VK_RETURN), "pipeline: sals{{enter}} swallows Enter");
            Check(cap.Wait(3000), "pipeline: sals{{enter}} produced output");
            Eq("bs:4|paste:Saluti,\r\nSimon", cap.Take(), "pipeline: sals{enter} pastes");

            // brb{space} -> short ascii -> typed; Space swallowed
            TypeString(ex, "brb");
            Check(Commit(ex, Native.VK_SPACE), "pipeline: brb{{space}} swallows Space");
            Check(cap.Wait(3000), "pipeline: brb{{space}} produced output");
            Eq("bs:3|type:be right back", cap.Take(), "pipeline: brb{space}");

            // emoji -> typed directly as a surrogate pair (no clipboard round trip)
            TypeString(ex, "emo");
            Check(Commit(ex, Native.VK_TAB), "pipeline: emo{{tab}} swallows Tab");
            Check(cap.Wait(3000), "pipeline: emo{{tab}} produced output");
            Eq("bs:3|type:\U0001F44D", cap.Take(), "pipeline: emo{tab} types the emoji");

            // case-insensitive: trigger "ddx{tab}" typed as "ddx"
            TypeString(ex, "ddx");
            Check(Commit(ex, Native.VK_TAB), "pipeline: ddx{{tab}} matches case-insensitively");
            Check(cap.Wait(3000), "pipeline: ddx{{tab}} produced output");
            Eq("bs:3|type:case test", cap.Take(), "pipeline: ddx{tab}");
            Check(cap.Take() == "", "pipeline: nothing left over");

            // {cursor}: text typed, then Left arrows for the text after the cursor
            TypeString(ex, "cur");
            Check(Commit(ex, Native.VK_TAB), "pipeline: cur{{tab}} fires");
            Check(cap.Wait(3000), "pipeline: cur{{tab}} produced output");
            Thread.Sleep(60);   // let LeftArrows follow the TypeUnicode call
            Eq("bs:3|type:abcd|left:2", cap.Take(), "pipeline: {cursor} emits left arrows");

            // no chord: Tab is passed through
            TypeString(ex, "xy");
            Check(!Commit(ex, Native.VK_TAB), "pipeline: unmatched Tab passes through");

            // buffer reset by a non-character key: dd, Left, Tab must not fire
            TypeString(ex, "dd");
            ex.OnKeyDown(Native.VK_LEFT, 0);
            Check(!Commit(ex, Native.VK_TAB), "pipeline: navigation key resets the buffer");
            Check(cap.Take() == "", "pipeline: no output after reset");

            // modifier key alone does not reset the buffer: dd, Shift, Tab still fires
            TypeString(ex, "dd");
            ex.OnKeyDown(Native.VK_SHIFT, 0);
            Check(Commit(ex, Native.VK_TAB), "pipeline: Shift does not break the sequence");
            Check(cap.Wait(3000), "pipeline: dd after Shift produced output");
            cap.Take();

            // a held Ctrl breaks the sequence (probe-driven, independent of the real keyboard)
            ex.ModifierDown = delegate(int vk) { return vk == Native.VK_CONTROL; };
            TypeString(ex, "dd");
            Check(!Commit(ex, Native.VK_TAB), "pipeline: Ctrl held resets the buffer mid-sequence");
            ex.ModifierDown = delegate { return false; };
            Check(cap.Take() == "", "pipeline: no output with Ctrl held");

            // switching to another window breaks the sequence
            IntPtr first = new IntPtr(0x5001);
            IntPtr second = new IntPtr(0x5002);
            IntPtr current = first;
            ex.Foreground = delegate { return current; };
            TypeString(ex, "dd");
            current = second;
            Check(!Commit(ex, Native.VK_TAB), "pipeline: foreground window change resets the buffer");
            current = first;
            TypeString(ex, "dd");
            Check(Commit(ex, Native.VK_TAB), "pipeline: same window still fires");
            Check(cap.Wait(3000), "pipeline: output after foreground reset");
            cap.Take();

            // Space is an ordinary character when it is not a terminator: "dd " + Tab must not fire
            TypeString(ex, "dd");
            Check(!Commit(ex, Native.VK_SPACE), "pipeline: unmatched Space passes through");
            Check(!Commit(ex, Native.VK_TAB), "pipeline: Tab after unmatched Space does not fire");
            Check(cap.Take() == "", "pipeline: no output for 'dd ' + Tab");

            // disabled -> everything passes through
            ex.Enabled = false;
            TypeString(ex, "dd");
            Check(!Commit(ex, Native.VK_TAB), "pipeline: disabled expander does not fire");
            ex.Enabled = true;

            // longer trigger typed after a shorter one: "ddx" fires, not "dd"
            TypeString(ex, "ddx");
            Check(Commit(ex, Native.VK_TAB), "pipeline: ddx still fires");
            Check(cap.Wait(3000), "pipeline: ddx output");
            Eq("bs:3|type:case test", cap.Take(), "pipeline: ddx uses the longer trigger");

            // case-sensitive config: trigger "ddx" typed as "ddx" matches, "DDX" could not be typed here,
            // so verify the negative case via a chord whose trigger has uppercase letters only
            Config strict = new Config();
            strict.CaseSensitive = true;
            Chord sc = new Chord();
            sc.Sequence = "DDD{tab}";
            sc.Replacement = "strict";
            strict.Chords.Add(sc);
            strict.Compile();
            Capture cap2 = new Capture();
            Expander ex2 = NewTestExpander(strict, cap2);
            TypeString(ex2, "ddd");               // produces lowercase 'd' on every layout
            Check(!Commit(ex2, Native.VK_TAB), "pipeline: case-sensitive mismatch does not fire");
            Check(cap2.Take() == "", "pipeline: no output for case-sensitive mismatch");
        }

        // ------------------------------------------------------------------ updates

        static void TestUpdate() {
            // --- which version is newer than which --------------------------------------
            Check(SemVer.IsNewer("v0.0.1", "v0.0.2"), "update: v0.0.2 is newer than v0.0.1");
            Check(SemVer.IsNewer("v0.0.9", "v0.0.10"), "update: compared as numbers, not text (0.0.10 > 0.0.9)");
            Check(SemVer.IsNewer("v0.0.99", "v0.1.0"), "update: minor beats patch");
            Check(SemVer.IsNewer("v0.9.9", "v1.0.0"), "update: major beats minor");
            Check(!SemVer.IsNewer("v0.0.2", "v0.0.2"), "update: the same version is not newer");
            Check(!SemVer.IsNewer("v0.0.2", "v0.0.1"), "update: an older release is not newer");
            Check(!SemVer.IsNewer("v0.0.1-dirty", "v9.9.9"), "update: a dirty local build never updates");
            Check(!SemVer.IsNewer("v0.0.1-3-g1a2b3c4", "v9.9.9"), "update: a git-describe build never updates");
            Check(!SemVer.IsNewer("dev", "v9.9.9"), "update: a 'dev' build never updates");
            Check(!SemVer.IsNewer("v0.0.1", "v0.0.2-beta"), "update: a prerelease tag is not a release version");
            Check(!SemVer.IsNewer("v0.0.1", "latest"), "update: a garbage tag is not newer");
            Check(SemVer.IsNewer("0.0.1", "v0.0.2"), "update: the leading v is optional");

            int a, b, c;
            Check(SemVer.TryParse("v1.2.3", out a, out b, out c) && a == 1 && b == 2 && c == 3, "update: v1.2.3 parses");
            Check(!SemVer.TryParse("v1.2", out a, out b, out c), "update: v1.2 does not parse");
            Check(!SemVer.TryParse("", out a, out b, out c), "update: an empty tag does not parse");
            Check(!SemVer.TryParse("v1.2.3.4", out a, out b, out c), "update: four-part tags do not parse");

            // --- the /releases/latest response -------------------------------------------
            string json =
                "{\n" +
                "  \"tag_name\": \"v0.0.2\",\n" +
                "  \"draft\": false,\n" +
                "  \"prerelease\": false,\n" +
                "  \"html_url\": \"https://github.com/5im-0n/Chords/releases/tag/v0.0.2\",\n" +
                "  \"body\": \"notes\",\n" +
                "  \"assets\": [\n" +
                "    { \"name\": \"Chords-v0.0.2.zip\", \"size\": 90000, \"browser_download_url\": \"https://github.com/5im-0n/Chords/releases/download/v0.0.2/Chords-v0.0.2.zip\" },\n" +
                "    { \"name\": \"Chords-v0.0.2.exe\", \"size\": 87552, \"digest\": \"sha256:1854F96239B5D549DA18ECC74AA10C04376A56E7B40A54B265773315A8AE67C9\", \"browser_download_url\": \"https://github.com/5im-0n/Chords/releases/download/v0.0.2/Chords-v0.0.2.exe\" }\n" +
                "  ]\n" +
                "}";
            ReleaseInfo rel = ReleaseInfo.Parse(json);
            Check(rel != null, "update: release JSON parses");
            if (rel != null) {
                Eq("v0.0.2", rel.Tag, "update: tag_name");
                Eq("https://github.com/5im-0n/Chords/releases/download/v0.0.2/Chords-v0.0.2.exe", rel.ExeUrl,
                    "update: the exe asset is picked by name");
                Eq("1854f96239b5d549da18ecc74aa10c04376a56e7b40a54b265773315a8ae67c9", rel.Sha256,
                    "update: digest prefix stripped and lowercased");
                Check(rel.Size == 87552, "update: asset size");
                Eq("https://github.com/5im-0n/Chords/releases/tag/v0.0.2", rel.HtmlUrl, "update: html_url");
            }
            Check(ReleaseInfo.Parse(json.Replace("\"draft\": false", "\"draft\": true")) == null, "update: draft releases are ignored");
            Check(ReleaseInfo.Parse(json.Replace("\"prerelease\": false", "\"prerelease\": true")) == null, "update: prereleases are ignored");
            Check(ReleaseInfo.Parse(json.Replace("Chords-v0.0.2.exe", "SomethingElse.exe")) == null,
                "update: a release without the exe asset is ignored");
            ReleaseInfo noDigest = ReleaseInfo.Parse(json.Replace(
                "sha256:1854F96239B5D549DA18ECC74AA10C04376A56E7B40A54B265773315A8AE67C9", "not-a-digest"));
            Check(noDigest != null && noDigest.Sha256 == null, "update: a malformed digest becomes null (install refuses)");

            bool threw = false;
            try { ReleaseInfo.Parse("[]"); } catch (FormatException) { threw = true; }
            Check(threw, "update: a non-object response is rejected");

            // --- what one check of the feed concludes -------------------------------------
            Check(SemVer.IsRelease("v1.2.3") && !SemVer.IsRelease("dev") && !SemVer.IsRelease("v1.2") &&
                  !SemVer.IsRelease("v0.0.1-3-g1a2b3c4-dirty"),
                "update: only plain vX.Y.Z tags are release builds (the ones that self-update)");

            UpdateCheck newer = UpdateChecker.Classify("v0.0.1", json);
            Check(newer.Error == null && newer.Release != null && newer.Release.Tag == "v0.0.2",
                "update: a newer release with its exe is something to install");
            Check(UpdateChecker.Classify("v0.0.2", json).UpToDate, "update: the same version is up to date");
            Check(UpdateChecker.Classify("v0.0.3", json).UpToDate, "update: a newer build is up to date");

            UpdateCheck noExe = UpdateChecker.Classify("v0.0.1", json.Replace("Chords-v0.0.2.exe", "SomethingElse.exe"));
            Check(noExe.Error == null && noExe.Release == null && noExe.NewerTag == "v0.0.2" && !noExe.UpToDate,
                "update: a newer release without its exe is reported as not installable, not as up to date");
            Check(null != noExe.HtmlUrl && noExe.HtmlUrl.EndsWith("/v0.0.2"),
                "update: the not-installable release still links to its release page");

            UpdateCheck newerNoExe = UpdateChecker.Classify("v0.0.1",
                json.Replace("Chords-v0.0.2.exe", "SomethingElse.exe").Replace("\"v0.0.2\"", "\"v0.0.1\""));
            Check(newerNoExe.UpToDate, "update: an uninstallable release that is not newer is up to date");

            UpdateCheck bad = UpdateChecker.Classify("v0.0.1", "[1, 2, 3]");
            Check(bad.Error != null && bad.Release == null && !bad.UpToDate,
                "update: a response that is not a release is an error, not 'up to date'");
            UpdateCheck garbage = UpdateChecker.Classify("v0.0.1", "{ not json");
            Check(garbage.Error != null, "update: unparseable JSON is an error, not 'up to date'");

            // --- what a check that found a release leads to --------------------------------
            Check(UpdatePolicy.InstallAfterCheck(true, "", "v0.0.2", false),
                "update policy: the scheduled check installs when auto-update is on");
            Check(!UpdatePolicy.InstallAfterCheck(true, "", "v0.0.2", true),
                "update policy: Check now never installs, even with auto-update on");
            Check(!UpdatePolicy.InstallAfterCheck(false, "", "v0.0.2", false),
                "update policy: nothing is installed with auto-update off");
            Check(!UpdatePolicy.InstallAfterCheck(true, "v0.0.2", "v0.0.2", false),
                "update policy: a skipped version is never installed");
            Check(UpdatePolicy.InstallAfterCheck(true, "v0.0.2", "v0.0.3", false),
                "update policy: a newer version than the skipped one is installed again");
            Check(!UpdatePolicy.InstallAfterCheck(true, "", null, false),
                "update policy: a check that found nothing installs nothing");
            Check(UpdatePolicy.AnnounceAfterCheck(false, "", "v0.0.2"),
                "update policy: with auto-update off the found release is announced");
            Check(!UpdatePolicy.AnnounceAfterCheck(true, "", "v0.0.2"),
                "update policy: with auto-update on it is installed quietly instead");
            Check(!UpdatePolicy.AnnounceAfterCheck(false, "v0.0.2", "v0.0.2"),
                "update policy: a skipped version is not announced");

            // --- download address rules ---------------------------------------------------
            Check(UpdateSource.IsAllowedUrl("https://github.com/5im-0n/Chords/releases/download/v0.0.2/Chords-v0.0.2.exe"),
                "update: github.com over https is allowed");
            Check(!UpdateSource.IsAllowedUrl("http://github.com/5im-0n/Chords/releases/download/v0.0.2/Chords-v0.0.2.exe"),
                "update: plain http is refused");
            Check(!UpdateSource.IsAllowedUrl("https://evil.example/Chords.exe"), "update: another host is refused");
            Check(!UpdateSource.IsAllowedUrl("https://github.com.evil.example/Chords.exe"), "update: a look-alike host is refused");
            Check(!UpdateSource.IsAllowedUrl("file:///C:/Chords.exe"), "update: file URLs are refused");
            Check(!UpdateSource.IsAllowedUrl(""), "update: an empty URL is refused");
            Check(!UpdateSource.IsAllowedUrl("http://127.0.0.1:9/Chords.exe"), "update: loopback is refused outside test mode");

            // --- update.json, in a scratch folder so the real settings are never touched ---
            string previous = Environment.GetEnvironmentVariable("CHORDS_CONFIG_DIR");
            string dir = Path.Combine(Path.GetTempPath(), "chords-selftest-" + Guid.NewGuid().ToString("N"));
            try {
                Environment.SetEnvironmentVariable("CHORDS_CONFIG_DIR", dir);
                Check(UpdateSettings.FilePath.StartsWith(dir, StringComparison.OrdinalIgnoreCase),
                    "update: settings live in the config folder");

                UpdateSettings s = UpdateSettings.Load();
                Check(!s.AutoUpdate, "update: auto-update is off by default");
                Eq("", s.SkippedVersion, "update: nothing is skipped by default");
                Check(s.LastCheckUtc == DateTime.MinValue, "update: never checked before");

                DateTime when = new DateTime(2026, 12, 26, 22, 50, 11, DateTimeKind.Utc);
                s.AutoUpdate = true;
                s.SkippedVersion = "v0.0.3";
                s.LastCheckUtc = when;
                s.Save();

                UpdateSettings back = UpdateSettings.Load();
                Check(back.AutoUpdate, "update: autoUpdate round-trips");
                Eq("v0.0.3", back.SkippedVersion, "update: skippedVersion round-trips");
                Check(back.LastCheckUtc == when, "update: lastCheckUtc round-trips as UTC");

                File.WriteAllText(UpdateSettings.FilePath, "{ not json", new UTF8Encoding(false));
                UpdateSettings broken = UpdateSettings.Load();
                Check(!broken.AutoUpdate && broken.SkippedVersion == "" && broken.LastCheckUtc == DateTime.MinValue,
                    "update: a corrupt update.json falls back to the defaults");
            } finally {
                Environment.SetEnvironmentVariable("CHORDS_CONFIG_DIR", previous);
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
