using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SessionNotifier
{
    /// Makes text safe to show: nothing invisible, and nothing that reorders or covers other text.
    static class PlainText
    {
        public static string Visible(string s)
        {
            var shown = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= ' ' && c <= '~' || c == '\n') { shown.Append(c); continue; }
                if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') continue;  // a Windows line end
                if (c == '\t') { shown.Append("\u2192 "); continue; }

                bool pair = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);
                int code = pair ? char.ConvertToUtf32(c, s[i + 1]) : c;
                if (Hidden(code, CharUnicodeInfo.GetUnicodeCategory(s, i))) shown.Append("[U+" + code.ToString("X4") + "]");
                else shown.Append(s, i, pair ? 2 : 1);
                if (pair) i++;
            }
            return shown.ToString();
        }

        static bool Hidden(int code, UnicodeCategory category)
        {
            switch (category)
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:  // reading direction, zero-width joiners, tags
                case UnicodeCategory.Surrogate:
                case UnicodeCategory.PrivateUse:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.SpaceSeparator:  // the ordinary space never gets here
                    return true;
                case UnicodeCategory.OtherNotAssigned:
                    return code < 0x1F000 || code > 0x1FBFF;  // newer emoji, unknown to this .NET but visible
            }
            return Blank.Contains(code) || code >= 0x180B && code <= 0x180F
                || code >= 0xFE00 && code <= 0xFE0F || code >= 0xE0000 && code <= 0xE0FFF;
        }

        /// Characters that count as letters or marks but show nothing, and the sign for damaged text.
        static readonly HashSet<int> Blank = new HashSet<int> { 0x034F, 0x115F, 0x1160, 0x17B4, 0x17B5, 0x2800, 0x3164, 0xFFA0, 0xFFFC, 0xFFFD };
    }

    /// One line of a wrapped command.
    sealed class Line
    {
        public string Text;
        public bool Continues;   // the rest of the line above: drawn indented
        public bool WordGoesOn;  // broken inside a word: drawn with a mark at the end
    }

    static class TextLayout
    {
        /// Break text into lines without losing a character. Breaks after a space where it can.
        public static List<Line> Wrap(string text, float width, float indent, Func<string, float> measure)
        {
            var lines = new List<Line>();
            foreach (string paragraph in text.Split('\n'))
            {
                var line = new StringBuilder();
                float used = 0, usedAtBreak = 0;
                int breakAt = 0;
                bool continues = false;
                foreach (string e in Elements(paragraph))
                {
                    float w = measure(e);
                    while (e != " " && line.Length > 0 && used + w > width - (continues ? indent : 0))
                    {
                        bool atSpace = breakAt > 0;
                        int cut = atSpace ? breakAt : line.Length;
                        lines.Add(new Line { Text = line.ToString(0, cut), Continues = continues, WordGoesOn = !atSpace });
                        line.Remove(0, cut);
                        used = atSpace ? used - usedAtBreak : 0;
                        breakAt = 0;
                        continues = true;
                    }
                    bool afterWord = e == " " && (breakAt > 0 || line.Length > 0 && line[line.Length - 1] != ' ');
                    line.Append(e);
                    used += w;
                    if (afterWord) { breakAt = line.Length; usedAtBreak = used; }
                }
                lines.Add(new Line { Text = line.ToString(), Continues = continues });
            }
            return lines;
        }

        /// Cut a name to fit, on one line, ending in an ellipsis.
        public static string Cut(string s, float width, Func<string, float> measure)
        {
            s = s.Replace('\n', ' ');
            var elements = Elements(s).ToList();
            if (elements.Sum(measure) <= width) return s;
            var kept = new StringBuilder();
            float room = width - measure("…");
            foreach (string e in elements)
            {
                room -= measure(e);
                if (room < 0) break;
                kept.Append(e);
            }
            return kept.ToString().TrimEnd() + "…";
        }

        /// The characters as a reader counts them: a letter with its accents, or a whole emoji, is one.
        public static IEnumerable<string> Elements(string s)
        {
            if (s.All(c => c < 0x80)) return s.Select(c => Ascii[c]);
            var found = new List<string>();
            var each = StringInfo.GetTextElementEnumerator(s);
            while (each.MoveNext()) found.Add(each.GetTextElement());
            return found;
        }

        static readonly string[] Ascii = Enumerable.Range(0, 0x80).Select(i => ((char)i).ToString()).ToArray();
    }
}
