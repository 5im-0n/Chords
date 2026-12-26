using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Chords {
    /// <summary>
    /// Tiny dependency-free JSON reader/writer.
    /// Parse() returns Dictionary&lt;string, object&gt; / List&lt;object&gt; / string / double / bool / null.
    /// Serialize() pretty-prints and writes non-ASCII characters verbatim (UTF-8 friendly).
    /// </summary>
    internal static class Json {

        // ------------------------------------------------------------------ parsing

        public static object Parse(string text) {
            if (text == null) throw new FormatException("JSON: empty input");
            int i = 0;
            if (text.Length > 0 && text[0] == '\uFEFF') i = 1;   // strip BOM
            object v = ParseValue(text, ref i);
            SkipWs(text, ref i);
            if (i < text.Length) throw new FormatException("JSON: unexpected trailing characters at position " + i);
            return v;
        }

        static void SkipWs(string s, ref int i) {
            while (i < s.Length) {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++; else break;
            }
        }

        static object ParseValue(string s, ref int i) {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON: unexpected end of input");
            char c = s[i];
            switch (c) {
                case '{': return ParseObject(s, ref i);
                case '[': return ParseArray(s, ref i);
                case '"': return ParseString(s, ref i);
                case 't': ExpectWord(s, ref i, "true"); return true;
                case 'f': ExpectWord(s, ref i, "false"); return false;
                case 'n': ExpectWord(s, ref i, "null"); return null;
                default: return ParseNumber(s, ref i);
            }
        }

        static void ExpectWord(string s, ref int i, string word) {
            if (i + word.Length > s.Length || string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                throw new FormatException("JSON: expected '" + word + "' at position " + i);
            i += word.Length;
        }

        static Dictionary<string, object> ParseObject(string s, ref int i) {
            Dictionary<string, object> d = new Dictionary<string, object>();
            i++; // '{'
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (true) {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("JSON: expected a property name at position " + i);
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("JSON: expected ':' at position " + i);
                i++;
                object val = ParseValue(s, ref i);
                d[key] = val;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return d; }
                throw new FormatException("JSON: expected ',' or '}' at position " + i);
            }
        }

        static List<object> ParseArray(string s, ref int i) {
            List<object> list = new List<object>();
            i++; // '['
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true) {
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new FormatException("JSON: expected ',' or ']' at position " + i);
            }
        }

        static string ParseString(string s, ref int i) {
            StringBuilder sb = new StringBuilder();
            i++; // opening quote
            while (true) {
                if (i >= s.Length) throw new FormatException("JSON: unterminated string");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\') {
                    if (i >= s.Length) throw new FormatException("JSON: bad escape sequence");
                    char e = s[i++];
                    switch (e) {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u': {
                            if (i + 4 > s.Length) throw new FormatException("JSON: bad unicode escape");
                            int code = 0;
                            for (int k = 0; k < 4; k++) {
                                int h = HexVal(s[i + k]);
                                if (h < 0) throw new FormatException("JSON: bad unicode escape");
                                code = (code << 4) | h;
                            }
                            i += 4;
                            sb.Append((char)code);
                            break;
                        }
                        default: throw new FormatException("JSON: unknown escape \\" + e);
                    }
                } else {
                    sb.Append(c);
                }
            }
        }

        static int HexVal(char c) {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        static object ParseNumber(string s, ref int i) {
            int start = i;
            while (i < s.Length) {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') i++;
                else break;
            }
            if (i == start) throw new FormatException("JSON: unexpected character '" + s[start] + "' at position " + start);
            double d;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("JSON: bad number at position " + start);
            return d;
        }

        // ------------------------------------------------------------------ writing

        public static string Serialize(object value) {
            StringBuilder sb = new StringBuilder();
            Write(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, int level) {
            for (int i = 0; i < level; i++) sb.Append("  ");
        }

        static void Write(StringBuilder sb, object value, int level) {
            if (value == null) { sb.Append("null"); return; }

            string str = value as string;
            if (str != null) { WriteString(sb, str); return; }
            if (value is bool) { sb.Append(((bool)value) ? "true" : "false"); return; }
            if (value is int) { sb.Append(((int)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is long) { sb.Append(((long)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is double) { sb.Append(((double)value).ToString("R", CultureInfo.InvariantCulture)); return; }

            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null) {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                bool first = true;
                foreach (KeyValuePair<string, object> kv in dict) {
                    if (!first) sb.Append(",\n");
                    first = false;
                    Indent(sb, level + 1);
                    WriteString(sb, kv.Key);
                    sb.Append(": ");
                    Write(sb, kv.Value, level + 1);
                }
                sb.Append('\n');
                Indent(sb, level);
                sb.Append('}');
                return;
            }

            IEnumerable list = value as IEnumerable;
            if (list != null) {
                List<object> items = new List<object>();
                foreach (object o in list) items.Add(o);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++) {
                    if (i > 0) sb.Append(",\n");
                    Indent(sb, level + 1);
                    Write(sb, items[i], level + 1);
                }
                sb.Append('\n');
                Indent(sb, level);
                sb.Append(']');
                return;
            }

            throw new FormatException("JSON: cannot serialize " + value.GetType().Name);
        }

        static void WriteString(StringBuilder sb, string s) {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
