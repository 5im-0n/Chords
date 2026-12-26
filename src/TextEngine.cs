using System;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace Chords {
    /// <summary>Expands the replacement templates ({date}, {newline}, {cursor}, ...).</summary>
    internal static class TextEngine {

        /// <summary>
        /// Expands <paramref name="spec"/>. If it contains {cursor}, the text after the cursor
        /// position is returned in <paramref name="afterCursor"/>; the returned string is the full text.
        /// </summary>
        public static string Expand(string spec, out string afterCursor, out bool hasCursor) {
            afterCursor = "";
            hasCursor = false;
            if (string.IsNullOrEmpty(spec)) return "";

            StringBuilder before = new StringBuilder();
            StringBuilder after = new StringBuilder();
            int i = 0;
            int n = spec.Length;

            while (i < n) {
                char c = spec[i];

                if (c == '{') {
                    // "{{" -> literal '{'
                    if (i + 1 < n && spec[i + 1] == '{') {
                        (hasCursor ? after : before).Append('{');
                        i += 2;
                        continue;
                    }
                    int close = spec.IndexOf('}', i + 1);
                    if (close > i + 1) {
                        string token = spec.Substring(i + 1, close - i - 1);
                        string key = token;
                        string fmt = null;
                        int colon = token.IndexOf(':');
                        if (colon >= 0) {
                            key = token.Substring(0, colon);
                            fmt = token.Substring(colon + 1);
                        }
                        string k = key.Trim().ToLowerInvariant();

                        if (k == "cursor") {
                            if (!hasCursor) hasCursor = true;
                            i = close + 1;
                            continue;
                        }

                        string value = null;
                        DateTime now = DateTime.Now;
                        if (k == "date") value = now.ToString(string.IsNullOrEmpty(fmt) ? "d" : fmt, CultureInfo.CurrentCulture);
                        else if (k == "time") value = now.ToString(string.IsNullOrEmpty(fmt) ? "t" : fmt, CultureInfo.CurrentCulture);
                        else if (k == "datetime") value = now.ToString(string.IsNullOrEmpty(fmt) ? "g" : fmt, CultureInfo.CurrentCulture);
                        else if (k == "newline") value = "\r\n";
                        else if (k == "tab") value = "\t";
                        else if (k == "clipboard") value = ClipboardText();

                        if (value != null) {
                            (hasCursor ? after : before).Append(value);
                            i = close + 1;
                            continue;
                        }
                        // unknown token: emit the '{' literally and keep scanning
                    }
                    (hasCursor ? after : before).Append(c);
                    i++;
                    continue;
                }

                if (c == '}' && i + 1 < n && spec[i + 1] == '}') {
                    (hasCursor ? after : before).Append('}');
                    i += 2;
                    continue;
                }

                (hasCursor ? after : before).Append(c);
                i++;
            }

            afterCursor = after.ToString();
            return before.ToString() + afterCursor;
        }

        /// <summary>
        /// True when the text should go through the clipboard instead of simulated keystrokes.
        /// Short single-line text — including emoji and other astral characters, which are typed as
        /// UTF-16 surrogate pairs — is typed directly: that is instant and needs no clipboard round trip.
        /// Line breaks and tabs force a paste (typing Enter would send a chat message, typing Tab moves
        /// focus), and long text is faster to paste than to type keystroke by keystroke.
        /// </summary>
        public static bool NeedsPaste(string text) {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length > 40) return true;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                if (c == '\r' || c == '\n' || c == '\t') return true;
            }
            return false;
        }

        /// <summary>Number of arrow-key presses needed to move over <paramref name="s"/>.</summary>
        public static int CountTextElements(string s) {
            if (string.IsNullOrEmpty(s)) return 0;
            return StringInfo.ParseCombiningCharacters(s).Length;
        }

        static string ClipboardText() {
            try {
                if (Clipboard.ContainsText()) return Clipboard.GetText();
            } catch { }
            return "";
        }
    }
}
