using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SessionNotifier
{
    /// Reads and writes JSON. Objects are Dictionary<string, object>, lists are List<object>, numbers are double.
    /// Anything that is not exactly JSON throws FormatException.
    sealed class Json
    {
        const int MaxDepth = 64;
        readonly string s;
        int at;

        Json(string text) { s = text; }

        public static object Parse(string text)
        {
            var reader = new Json(text);
            object value = reader.Value(0);
            reader.Space();
            if (reader.at < text.Length) throw reader.Bad();
            return value;
        }

        object Value(int depth)
        {
            if (depth > MaxDepth) throw Bad();
            Space();
            char c = Peek();
            if (c == '{') return Object(depth);
            if (c == '[') return List(depth);
            if (c == '"') return String();
            if (c == '-' || c >= '0' && c <= '9') return Number();
            if (Word("true")) return true;
            if (Word("false")) return false;
            if (Word("null")) return null;
            throw Bad();
        }

        Dictionary<string, object> Object(int depth)
        {
            var o = new Dictionary<string, object>();
            at++;
            Space();
            if (Skip('}')) return o;
            do
            {
                Space();
                if (Peek() != '"') throw Bad();
                string key = String();
                Space();
                if (!Skip(':') || o.ContainsKey(key)) throw Bad();
                o[key] = Value(depth + 1);
                Space();
            } while (Skip(','));
            if (!Skip('}')) throw Bad();
            return o;
        }

        List<object> List(int depth)
        {
            var list = new List<object>();
            at++;
            Space();
            if (Skip(']')) return list;
            do
            {
                list.Add(Value(depth + 1));
                Space();
            } while (Skip(','));
            if (!Skip(']')) throw Bad();
            return list;
        }

        string String()
        {
            var o = new StringBuilder();
            at++;
            while (true)
            {
                char c = Peek();
                at++;
                if (c == '"') return o.ToString();
                if (c < ' ') throw Bad();
                if (c != '\\') { o.Append(c); continue; }
                char e = Peek();
                at++;
                int plain = "\"\\/bfnrt".IndexOf(e);
                if (plain >= 0) { o.Append("\"\\/\b\f\n\r\t"[plain]); continue; }
                int code;
                if (e != 'u' || at + 4 > s.Length || !int.TryParse(s.Substring(at, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) throw Bad();
                o.Append((char)code);
                at += 4;
            }
        }

        object Number()
        {
            int start = at;
            Skip('-');
            if (!Skip('0')) Digits();
            if (Skip('.')) Digits();
            if (Skip('e') || Skip('E'))
            {
                if (!Skip('+')) Skip('-');
                Digits();
            }
            return double.Parse(s.Substring(start, at - start), CultureInfo.InvariantCulture);
        }

        void Digits()
        {
            int start = at;
            while (at < s.Length && s[at] >= '0' && s[at] <= '9') at++;
            if (at == start) throw Bad();
        }

        void Space() { while (at < s.Length && (s[at] == ' ' || s[at] == '\n' || s[at] == '\r' || s[at] == '\t')) at++; }
        char Peek() { if (at >= s.Length) throw Bad(); return s[at]; }
        bool Skip(char c) { if (at >= s.Length || s[at] != c) return false; at++; return true; }
        bool Word(string w) { if (string.CompareOrdinal(s, at, w, 0, w.Length) != 0) return false; at += w.Length; return true; }
        FormatException Bad() { return new FormatException("Not JSON at character " + at); }

        /// Keys are sorted, so the same content always gives the same text.
        public static string Write(object value)
        {
            if (value == null) return "null";
            if (value is bool) return (bool)value ? "true" : "false";
            if (value is double) return ((double)value).ToString("R", CultureInfo.InvariantCulture);
            var o = value as Dictionary<string, object>;
            if (o != null) return "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Quote(p.Key) + ":" + Write(p.Value))) + "}";
            var list = value as List<object>;
            return list != null ? "[" + string.Join(",", list.Select(Write)) + "]" : Quote((string)value);
        }

        static string Quote(string text)
        {
            var o = new StringBuilder("\"");
            foreach (char c in text)
            {
                if (c == '"' || c == '\\') o.Append('\\').Append(c);
                else if (c == '\n') o.Append("\\n");
                else if (c < ' ') o.Append("\\u" + ((int)c).ToString("x4"));
                else o.Append(c);
            }
            return o.Append('"').ToString();
        }
    }
}
