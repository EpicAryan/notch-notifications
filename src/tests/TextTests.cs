using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SessionNotifier
{
    static partial class Tests
    {
        /// One unit per character, two for wide ones, so the expected lines can be counted by hand.
        static float Units(string element) { return element[0] > 0x2E80 ? 2 : 1; }

        static string Shown(IEnumerable<Line> lines)
        {
            return string.Join("/", lines.Select(l => (l.Continues ? ">" : "") + l.Text + (l.WordGoesOn ? "~" : "")));
        }

        static void TextTests()
        {
            Test("ordinary text is left alone", () =>
                Equal("npm run migrate && echo 'é 日本 ✓ 😀'\nnext", PlainText.Visible("npm run migrate && echo 'é 日本 ✓ 😀'\r\nnext")));

            Test("characters that change the reading direction become visible", () =>
                Equal("rm [U+202E]txt.exe[U+2066]a[U+200F]", PlainText.Visible("rm \u202Etxt.exe\u2066a\u200F")));

            Test("characters that take no space become visible", () =>
            {
                foreach (string hidden in new[] { "\u200B", "\u200D", "\u2060", "\uFEFF", "\u00AD", "\u034F", "\u3164", "\u115F", "\uFE0F", "\u180E", "\U000E0041", "\U000E0101" })
                {
                    string shown = PlainText.Visible("a" + hidden + "b");
                    True(shown.StartsWith("a[U+") && shown.EndsWith("]b"), "U+" + char.ConvertToUtf32(hidden, 0).ToString("X4") + " is shown as " + shown);
                }
            });

            Test("control characters and unusual spaces become visible, a tab becomes an arrow", () =>
            {
                Equal("a[U+0000]b[U+001B]c[U+0008]d[U+000D]e[U+007F]f[U+0085]g", PlainText.Visible("a\0b\u001Bc\bd\re\u007Ff\u0085g"));
                Equal("rm[U+00A0]-rf[U+2003]/[U+2028]x", PlainText.Visible("rm\u00A0-rf\u2003/\u2028x"));
                Equal("a\u2192 b", PlainText.Visible("a\tb"));
            });

            Test("broken Unicode becomes visible", () =>
                Equal("a[U+D83D]b[U+DE00]c[U+FFFD]", PlainText.Visible("a\uD83Db\uDE00c\uFFFD")));

            Test("a short command stays on one line", () =>
                Equal("npm run migrate", Shown(TextLayout.Wrap("npm run migrate", 38, 2, Units))));

            Test("a line breaks after a space, and the rest is indented", () =>
                Equal("aaaa bbbb />cccc", Shown(TextLayout.Wrap("aaaa bbbb cccc", 10, 2, Units))));

            Test("a word longer than the line is broken and marked", () =>
                Equal("aaaaaaaaaa~/>aaaaa", Shown(TextLayout.Wrap(new string('a', 15), 10, 2, Units))));

            Test("a real line break starts at the left, so it cannot be mistaken for wrapping", () =>
                Equal("echo a/rm b//x", Shown(TextLayout.Wrap("echo a\nrm b\n\nx", 10, 2, Units))));

            Test("wrapping never loses, adds or moves a character, and never makes a line too wide", () =>
            {
                var random = new Random(7);
                string[] pieces = { "a", "bb", " ", "  ", "\n", "日", "😀", "-rf", "/", "e\u0301", "longerword" };
                for (int round = 0; round < 400; round++)
                {
                    var text = new StringBuilder();
                    for (int i = random.Next(60); i > 0; i--) text.Append(pieces[random.Next(pieces.Length)]);
                    int width = random.Next(6, 40);
                    var lines = TextLayout.Wrap(text.ToString(), width, 2, Units);
                    string back = string.Concat(lines.Select((l, i) => (i > 0 && !l.Continues ? "\n" : "") + l.Text));
                    Equal(text.ToString(), back, "round " + round);
                    foreach (var l in lines)
                    {
                        float used = TextLayout.Elements(l.Text.TrimEnd(' ')).Sum(e => Units(e)) + (l.Continues ? 2 : 0);
                        True(used <= width, "round " + round + ": line of " + used + " in " + width);
                    }
                }
            });

            Test("a huge command is laid out quickly", () =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var lines = TextLayout.Wrap(string.Concat(Enumerable.Repeat("some words and /a/long/path ", 9000)), 38, 2, Units);
                True(lines.Count > 6000 && watch.ElapsedMilliseconds < 1000, lines.Count + " lines in " + watch.ElapsedMilliseconds + " ms");
            });

            Test("a long name is cut with an ellipsis, a short one is not", () =>
            {
                Equal("payments-api", TextLayout.Cut("payments-api", 12, Units));
                Equal("payments-a…", TextLayout.Cut("payments-api-v2", 11, Units));
                Equal("😀😀…", TextLayout.Cut("😀😀😀😀", 5, Units));
                Equal("one two", TextLayout.Cut("one\ntwo", 20, Units));
            });
        }
    }
}
