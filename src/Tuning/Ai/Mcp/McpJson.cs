using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PaviseApp
{
    // MCP 只用到 JSON 的基本类型 对象解析成 Dictionary 数组解析成 List 数字统一为 double
    internal static class McpJson
    {
        private const int MaxDepth = 64;

        internal static object Parse(string text)
        {
            if (text == null) throw new FormatException("Empty JSON");
            var reader = new Reader(text);
            reader.SkipSpace();
            object value = reader.Value(0);
            reader.SkipSpace();
            if (!reader.End) throw new FormatException("Unexpected trailing JSON");
            return value;
        }

        internal static string Write(object value)
        {
            var text = new StringBuilder(256);
            Append(text, value, 0);
            return text.ToString();
        }

        private static void Append(StringBuilder text, object value, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON nesting too deep");
            if (value == null) { text.Append("null"); return; }
            if (value is string) { AppendString(text, (string)value); return; }
            if (value is bool) { text.Append((bool)value ? "true" : "false"); return; }
            if (value is Enum) { AppendString(text, value.ToString()); return; }
            if (value is int || value is long || value is uint || value is short || value is byte || value is ulong)
            {
                text.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is double || value is float || value is decimal)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(number) || double.IsInfinity(number)) text.Append("null");
                else text.Append(number.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            var map = value as IDictionary;
            if (map != null)
            {
                text.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in map)
                {
                    if (!first) text.Append(',');
                    first = false;
                    AppendString(text, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    text.Append(':');
                    Append(text, entry.Value, depth + 1);
                }
                text.Append('}');
                return;
            }
            var list = value as IEnumerable;
            if (list != null)
            {
                text.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) text.Append(',');
                    first = false;
                    Append(text, item, depth + 1);
                }
                text.Append(']');
                return;
            }
            AppendString(text, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void AppendString(StringBuilder text, string value)
        {
            text.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                case '\b': text.Append("\\b"); break;
                case '\f': text.Append("\\f"); break;
                default:
                    if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029) text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else text.Append(c);
                    break;
                }
            }
            text.Append('"');
        }

        private sealed class Reader
        {
            private readonly string text;
            private int at;

            internal Reader(string text) { this.text = text; }

            internal bool End { get { return at >= text.Length; } }

            internal void SkipSpace()
            {
                while (at < text.Length && (text[at] == ' ' || text[at] == '\t' || text[at] == '\r' || text[at] == '\n')) at++;
            }

            internal object Value(int depth)
            {
                if (depth > MaxDepth) throw new FormatException("JSON nesting too deep");
                if (End) throw new FormatException("Unexpected end of JSON");
                char c = text[at];
                if (c == '{') return Object(depth);
                if (c == '[') return Array(depth);
                if (c == '"') return String();
                if (c == 't') { Word("true"); return true; }
                if (c == 'f') { Word("false"); return false; }
                if (c == 'n') { Word("null"); return null; }
                if (c == '-' || (c >= '0' && c <= '9')) return Number();
                throw new FormatException("Unexpected JSON character at " + at.ToString(CultureInfo.InvariantCulture));
            }

            private Dictionary<string, object> Object(int depth)
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                at++;
                SkipSpace();
                if (!End && text[at] == '}') { at++; return map; }
                while (true)
                {
                    SkipSpace();
                    if (End || text[at] != '"') throw new FormatException("Expected JSON property name");
                    string name = String();
                    SkipSpace();
                    Expect(':');
                    SkipSpace();
                    map[name] = Value(depth + 1);
                    SkipSpace();
                    if (End) throw new FormatException("Unterminated JSON object");
                    if (text[at] == ',') { at++; continue; }
                    if (text[at] == '}') { at++; return map; }
                    throw new FormatException("Expected , or } in JSON object");
                }
            }

            private List<object> Array(int depth)
            {
                var list = new List<object>();
                at++;
                SkipSpace();
                if (!End && text[at] == ']') { at++; return list; }
                while (true)
                {
                    SkipSpace();
                    list.Add(Value(depth + 1));
                    SkipSpace();
                    if (End) throw new FormatException("Unterminated JSON array");
                    if (text[at] == ',') { at++; continue; }
                    if (text[at] == ']') { at++; return list; }
                    throw new FormatException("Expected , or ] in JSON array");
                }
            }

            private string String()
            {
                at++;
                var value = new StringBuilder();
                while (true)
                {
                    if (End) throw new FormatException("Unterminated JSON string");
                    char c = text[at++];
                    if (c == '"') return value.ToString();
                    if (c < 0x20) throw new FormatException("Control character in JSON string");
                    if (c != '\\') { value.Append(c); continue; }
                    if (End) throw new FormatException("Unterminated JSON escape");
                    char e = text[at++];
                    switch (e)
                    {
                    case '"': value.Append('"'); break;
                    case '\\': value.Append('\\'); break;
                    case '/': value.Append('/'); break;
                    case 'b': value.Append('\b'); break;
                    case 'f': value.Append('\f'); break;
                    case 'n': value.Append('\n'); break;
                    case 'r': value.Append('\r'); break;
                    case 't': value.Append('\t'); break;
                    case 'u':
                        if (at + 4 > text.Length) throw new FormatException("Short JSON unicode escape");
                        int code;
                        if (!int.TryParse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) throw new FormatException("Bad JSON unicode escape");
                        value.Append((char)code);
                        at += 4;
                        break;
                    default: throw new FormatException("Bad JSON escape");
                    }
                }
            }

            private double Number()
            {
                int start = at;
                if (text[at] == '-') at++;
                if (End) throw new FormatException("Bad JSON number");
                if (text[at] == '0')
                {
                    at++;
                    if (!End && text[at] >= '0' && text[at] <= '9')
                        throw new FormatException("Bad JSON number");
                }
                else if (text[at] >= '1' && text[at] <= '9')
                {
                    while (!End && text[at] >= '0' && text[at] <= '9') at++;
                }
                else
                {
                    throw new FormatException("Bad JSON number");
                }
                if (!End && text[at] == '.')
                {
                    at++;
                    if (End || text[at] < '0' || text[at] > '9')
                        throw new FormatException("Bad JSON number");
                    while (!End && text[at] >= '0' && text[at] <= '9') at++;
                }
                if (!End && (text[at] == 'e' || text[at] == 'E'))
                {
                    at++;
                    if (!End && (text[at] == '+' || text[at] == '-')) at++;
                    if (End || text[at] < '0' || text[at] > '9')
                        throw new FormatException("Bad JSON number");
                    while (!End && text[at] >= '0' && text[at] <= '9') at++;
                }
                double number;
                if (!double.TryParse(text.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                    || double.IsNaN(number) || double.IsInfinity(number))
                    throw new FormatException("Bad JSON number");
                return number;
            }

            private void Word(string word)
            {
                if (string.CompareOrdinal(text, at, word, 0, word.Length) != 0) throw new FormatException("Bad JSON literal");
                at += word.Length;
            }

            private void Expect(char c)
            {
                if (End || text[at] != c) throw new FormatException("Expected " + c + " in JSON");
                at++;
            }
        }
    }
}
