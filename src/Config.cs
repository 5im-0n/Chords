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

        // Compiled from Sequence (never persisted)
        public string TriggerChars = "";
        public int TerminatorVk;
        public string Error;

        public Chord Clone() {
            Chord c = new Chord();
            c.Sequence = Sequence;
            c.Replacement = Replacement;
            c.Mode = Mode;
            c.Enabled = Enabled;
            c.TriggerChars = TriggerChars;
            c.TerminatorVk = TerminatorVk;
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

        /// <summary>Validates the sequence and fills TriggerChars / TerminatorVk / Error.</summary>
        public void Compile() {
            string chars;
            int vk;
            string err;
            if (!TryParseSequence(Sequence, out chars, out vk, out err)) {
                TriggerChars = "";
                TerminatorVk = 0;
                Error = err;
                return;
            }
            TriggerChars = chars;
            TerminatorVk = vk;
            Error = chars.Length == 0 ? "the sequence needs at least one character before the terminator" : null;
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
