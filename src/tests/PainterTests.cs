using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SessionNotifier
{
    static partial class Tests
    {
        static Painter painter = new Painter(1);

        /// The four sessions from the design, with the same ages. "Now" is 12 minutes after T0.
        static Sessions DesignSessions(bool asking = true)
        {
            var s = new Sessions();
            s.Event(Msg("UserPromptSubmit", "portfolio-site", "place", "terminal"), At(0));
            s.Event(Msg("UserPromptSubmit", "docs-cleanup", "client", "Codex", "place", "desktop app"), At(6 * 60));
            s.Event(Msg("Stop", "admin-dashboard", "client", "Codex", "place", "terminal", "summary", "6 files changed, all tests pass"), At(9 * 60));
            if (asking) s.Event(AskFrom("payments-api", "1", "npm run migrate"), At(11 * 60));
            else s.Event(Msg("UserPromptSubmit", "payments-api", "place", "desktop app"), At(11 * 60));
            return s;
        }

        static Dictionary<string, string> AskFrom(string session, string id, string command, string kind = "permission")
        {
            var m = AskMsg(id, session, command, kind);
            m["place"] = "desktop app";
            return m;
        }

        static View Look(Sessions s, Mode mode, Edge edge = Edge.Top)
        {
            var v = new View { Sessions = s, Mode = mode, Edge = edge, Now = At(12 * 60), Rows = s.Ordered() };
            if (mode == Mode.Alert) v.Ask = s.NextAsk;
            if (mode == Mode.Alert && v.Ask == null) v.Finished = s.JustFinished;
            return v;
        }

        static string Actions(Picture p) { return string.Join(" ", p.Hits.Select(h => h.Key).Where(k => k.StartsWith("allow") || k.StartsWith("reject"))); }
        static string LongCommand(int lines) { return string.Join("\n", Enumerable.Range(1, lines).Select(i => "echo step " + i)); }

        static void PainterTests()
        {
            Test("the words on the notch are right for one and for several", () =>
            {
                Equal("1 session|4 sessions|1 of 4 needs you|2 of 4 need you", string.Join("|", Words.Headline(0, 1), Words.Headline(0, 4), Words.Headline(1, 4), Words.Headline(2, 4)));
                Equal("Nothing waiting|1 session needs you|3 sessions need you", string.Join("|", Words.Tray(0), Words.Tray(1), Words.Tray(3)));
                Equal("now|1m|59m|1h|23h|2d", string.Join("|", new[] { 59.0, 60, 3599, 3600, 86399, 172800 }.Select(x => Words.Age(TimeSpan.FromSeconds(x)))));
                Equal("Claude, desktop app|Codex", Words.Where(new Session { Client = "Claude", Place = "desktop app" }) + "|" + Words.Where(new Session { Client = "Codex" }));
                Equal("wants to run|wants to edit|wants to fetch|wants to use a tool", string.Join("|", new[] { "Bash", "Write", "WebFetch", "mcp__mail__send" }.Select(Words.Wants)));
            });

            Test("each state has the size it has in the design", () =>
            {
                Equal(new Size(118, 32), painter.Lay(Look(DesignSessions(false), Mode.Rest)).Size, "quiet");
                Equal(new Size(32, 114), painter.Lay(Look(DesignSessions(false), Mode.Rest, Edge.Right)).Size, "quiet, side");
                Equal(34, painter.Lay(Look(DesignSessions(), Mode.Rest)).Size.Height, "waiting");
                Equal(36, painter.Lay(Look(DesignSessions(), Mode.Rest, Edge.Right)).Size.Height, "waiting, side");
                Equal(new Size(344, 192), painter.Lay(Look(DesignSessions(), Mode.Alert)).Size, "permission alert");
                Equal(new Size(344, 341), painter.Lay(Look(DesignSessions(), Mode.List)).Size, "open list");
                var s = new Sessions();
                s.Event(Msg("Stop", "admin-dashboard", "place", "terminal", "summary", "6 files changed, all tests pass"), At(0));
                Equal(new Size(344, 139), painter.Lay(Look(s, Mode.Alert)).Size, "finished alert");
            });

            Test("a short command can be allowed or rejected in the alert and in the list", () =>
            {
                Equal("reject:1 allow:1", Actions(painter.Lay(Look(DesignSessions(), Mode.Alert))));
                Equal("reject:1 allow:1", Actions(painter.Lay(Look(DesignSessions(), Mode.List))));
                Equal("", Actions(painter.Lay(Look(DesignSessions(), Mode.Rest))));
            });

            Test("after a click the same picture says Allowed or Rejected in place of the buttons", () =>
            {
                foreach (Mode mode in new[] { Mode.Alert, Mode.List })
                    foreach (string command in new[] { "npm test", LongCommand(40) })
                        foreach (bool allow in new[] { true, false })
                        {
                            string what = mode + (allow ? ", allowed, " : ", rejected, ") + command.Length + " characters";
                            var s = DesignSessions(false); s.Event(AskFrom("payments-api", "1", command), At(11 * 60));
                            var before = painter.Lay(Look(s, mode));
                            s.Answered("1", allow, At(12 * 60));
                            var v = Look(s, mode); if (mode == Mode.Alert) v.Ask = s.JustAnswered;
                            var after = painter.Lay(v);
                            Equal(before.Size, after.Size, what + ": the size"); Equal("", Actions(after), what);
                            foreach (string word in new[] { "Allowed", "Rejected" }) Equal(word == (allow ? "Allowed" : "Rejected"), after.Words.Contains(word), what + ": " + word);
                            foreach (string old in new[] { "Allow", "Reject", "Later", "needs you", "Scroll", "Click the name" }) True(!after.Words.Any(w => w == old || old.Contains(" ") && w.Contains(old) || old == "Scroll" && w.StartsWith(old)), what + ": still says " + old);
                        }
            });

            Test("a long command cannot be allowed until its end has been on screen", () =>
            {
                var s = new Sessions();
                s.Event(AskFrom("a", "1", LongCommand(200)), At(0));
                var v = Look(s, Mode.Alert);
                var p = painter.Lay(v);
                Equal("reject:1", Actions(p)); True(p.TextMax > 1000, "scrolls by " + p.TextMax);
                v.TextScroll = p.TextMax - 1; Equal("reject:1", Actions(painter.Lay(v)));
                v.TextScroll = p.TextMax; Equal("reject:1 allow:1", Actions(painter.Lay(v)));
                v.TextScroll = 0; v.Ask.EndSeen = true; Equal("reject:1 allow:1", Actions(painter.Lay(v)));
            });

            Test("the scroll bar shows which part is showing, is easy to grab, and is only there when it is needed", () =>
            {
                foreach (float scale in new[] { 1, 1.25f, 1.5f, 2 })
                    using (var p = new Painter(scale))
                        foreach (int lines in new[] { 12, 13, 40, 3000 })
                        {
                            var s = new Sessions(); s.Event(AskFrom("a", "1", LongCommand(lines)), At(0));
                            var v = Look(s, Mode.Alert); string which = lines + " lines at " + scale;
                            var first = p.Lay(v); v.TextScroll = int.MaxValue; var last = p.Lay(v);
                            if (lines == 12) { Equal(Rectangle.Empty, first.Thumb, which); True(!first.Hits.Any(h => h.Action == "bar"), which); continue; }
                            Rectangle bar = first.Hits.Single(h => h.Action == "bar").Area, text = first.Hits.Single(h => h.Action == "text").Area;
                            Equal(first.Track, last.Track, which); Equal(first.Track.Top, first.Thumb.Top, which + ", at the start"); Equal(first.Track.Bottom, last.Thumb.Bottom, which + ", at the end");
                            True(first.Thumb.Height >= (int)(32 * scale) && first.Thumb.Height < first.Track.Height, which + ": the thumb is " + first.Thumb.Size);
                            True(bar.Contains(first.Track) && bar.Width >= (int)(24 * scale) && bar.Top == text.Top && bar.Bottom == text.Bottom, which + ": it can be grabbed in " + bar);
                        }
            });

            Test("a long command never runs into the mark at the end of a line, nor that into the scroll bar", () =>
            {
                var s = new Sessions(); s.Event(AskFrom("a", "1", new string('W', 2000)), At(0));
                var p = painter.Lay(Look(s, Mode.Alert)); var box = p.Hits.Single(h => h.Action == "text").Area;
                using (var image = painter.Render(p, Edge.Top))
                    for (int y = box.Top + 10; y < box.Bottom - 10; y++)
                        foreach (int fromRight in new[] { 25, 12, 11 })  // just before the mark, and between the mark and the bar
                            Equal(Color.FromArgb(0x24, 0x28, 0x2C), image.GetPixel(box.Right - fromRight + painter.Margin, y + painter.Margin), fromRight + " px from the right, at " + y);
            });

            Test("a command with hidden characters never looks like the same command without them", () =>
            {
                Func<string, Mode, string> look = (command, mode) =>
                {
                    var s = new Sessions();
                    s.Event(AskFrom("a", "1", command), At(0));
                    var p = painter.Lay(Look(s, mode));
                    using (var image = painter.Render(p, Edge.Top))
                    {
                        // The dots of the first two lines in the command box are enough to tell two commands apart.
                        int left = painter.Margin + (mode == Mode.Alert ? 26 : 52), top = painter.Margin + p.Hits.Single(h => h.Action == "allow").Area.Top - 48;
                        var dots = new System.Text.StringBuilder(p.Size + ":");
                        for (int y = top; y < top + 44; y++) for (int x = left; x < left + 200; x++) dots.Append(image.GetPixel(x, y).R > 128 ? '#' : '.');
                        return dots.ToString();
                    }
                };
                foreach (Mode mode in new[] { Mode.Alert, Mode.List })
                {
                    Equal(look("rm a b", mode), look("rm a b", mode), "the same command looks the same");
                    foreach (string hidden in new[] { "\u200B", "\u202E", "\u2066", "\u00AD", "\u0007", "\uFEFF", "\u00A0" })
                        True(look("rm a b", mode) != look("rm a" + hidden + " b", mode), "U+" + ((int)hidden[0]).ToString("X4") + " cannot be seen in the " + mode);
                }
            });

            Test("nothing is left out silently: what a tool will do in the list, and lines that do not fit", () =>
            {
                Func<string, string, bool, Mode, string> words = (tool, text, late, mode) =>
                {
                    var s = new Sessions();
                    var m = AskFrom("a", "1", text); m["tool"] = tool; s.Event(m, At(0));
                    if (late) s.HelperGone("1", true);
                    return string.Join("|", painter.Lay(Look(s, mode)).Words);
                };
                True(words("Edit", "/a/b.ts", false, Mode.List).Contains("Wants to edit"), "the list says that it is an edit");
                True(words("Read", "/a/b.ts", false, Mode.List).Contains("Wants to read"), "the list says that it is only read");
                True(!words("Bash", "ls", false, Mode.List).Contains("Wants to"), "a command speaks for itself, as in the design");
                True(words("Bash", LongCommand(30), true, Mode.Alert).Contains("The first 4 of 30 lines"), "out of time: " + words("Bash", LongCommand(30), true, Mode.Alert));
                True(!words("Bash", "ls", true, Mode.Alert).Contains("The first"), "all of it is showing");
            });

            Test("the bars of the limits come below the rows, as long as the number says, and orange from 90% on", () =>
            {
                Color grey = Color.FromArgb(0xC9, 0xCE, 0xD2), orange = Color.FromArgb(0xFF, 0x9F, 0x45);
                foreach (Edge edge in new[] { Edge.Top, Edge.Bottom })
                    foreach (int used in new[] { 0, 47, 89, 90, 100 })
                    {
                        View plain = Look(DesignSessions(), Mode.List, edge), more = Look(DesignSessions(), Mode.List, edge);
                        more.Limits.Add(new Limit { Name = "Claude, 5 hours", Short = "5 h", Used = used }); more.Limits.Add(new Limit { Name = "Claude, week", Short = "Week", Used = 20 });
                        Picture without = painter.Lay(plain), with = painter.Lay(more); string which = used + "% at the " + edge;
                        Equal(without.Size.Height + 66, with.Size.Height, which + ": height"); Equal(Actions(without), Actions(with), which + ": buttons");
                        int longest = 0; var seen = new HashSet<Color>();
                        using (var image = painter.Render(with, edge))
                            for (int y = 0; y < image.Height; y++)
                                for (int x = 0, run = 0; x < image.Width; x++)
                                {
                                    var c = image.GetPixel(x, y); run = c == (used >= 90 ? orange : grey) ? run + 1 : 0;
                                    if (run > longest) longest = run;
                                    if (x > painter.Margin + 130 && (c == grey || c == orange)) seen.Add(c);
                                }
                        int bar = used >= 90 ? 156 * used / 100 : 156 * Math.Max(used, 20) / 100;  // the other bar is at 20%, and grey
                        True(Math.Abs(longest - bar) <= 4, which + ": the bar is " + longest + " and not " + bar + " long"); Equal(used >= 90, seen.Contains(orange), which + ": orange");
                    }
            });

            Test("what a command would change is shown under it, and takes nothing away from the command", () =>
            {
                const string effect = "Guard: would delete 214 files (about 3.1 MB)";
                foreach (Mode mode in new[] { Mode.Alert, Mode.List })
                    foreach (string command in new[] { "rm -r old", LongCommand(40) })
                    {
                        var plain = new Sessions(); plain.Event(AskFrom("a", "1", command), At(0));
                        var held = new Sessions(); var m = AskFrom("a", "1", command); m["effect"] = effect; held.Event(m, At(0));
                        Picture without = painter.Lay(Look(plain, mode)), with = painter.Lay(Look(held, mode));
                        True(string.Join(" ", with.Words).Contains(effect), "in the " + mode + ": " + string.Join("|", with.Words));
                        True(with.Size.Height > without.Size.Height, "it has room of its own");
                        Equal(without.TextMax, with.TextMax); Equal(Actions(without), Actions(with));
                    }
                var s = new Sessions(); var huge = AskFrom("a", "1", "ls"); huge["effect"] = string.Join(" ", Enumerable.Repeat("many-paths", 90)); s.Event(huge, At(0));
                var p = painter.Lay(Look(s, Mode.Alert));
                True(p.Words.Any(w => w.EndsWith("…")) && p.Size.Height < 280, "a long one is cut where it can be seen: " + p.Size);
            });

            Test("a command too long for its row cannot be allowed there, even after reading it", () =>
            {
                var s = new Sessions();
                s.Event(AskFrom("a", "1", LongCommand(5)), At(0));
                s.Event(AskFrom("b", "2", LongCommand(4)), At(1));
                Equal("reject:1 reject:2 allow:2", Actions(painter.Lay(Look(s, Mode.List))));
            });

            Test("questions, plans and requests out of time never show Allow or Reject", () =>
            {
                foreach (string kind in new[] { "question", "plan", "anything else" })
                {
                    var s = new Sessions();
                    s.Event(AskFrom("a", "1", "Tea or coffee?", kind), At(0));
                    Equal("", Actions(painter.Lay(Look(s, Mode.Alert))) + Actions(painter.Lay(Look(s, Mode.List))), kind);
                    True(painter.Lay(Look(s, Mode.Alert)).Hits.Any(h => h.Key == "open:a"), kind + " offers Open session");
                }
            });

            Test("in a scrolled list a request can only be allowed while its command is in view", () =>
            {
                var s = new Sessions();
                for (int i = 1; i <= 9; i++) s.Event(AskFrom("s" + i, "" + i, "make " + i), At(i));
                var v = Look(s, Mode.List);
                v.MaxHeight = 400;
                for (v.ListScroll = 0; ; v.ListScroll += 7)
                {
                    var p = painter.Lay(v);
                    Equal(400, p.Size.Height);
                    foreach (var allow in p.Hits.Where(h => h.Action == "allow"))
                        True(allow.Area.Top - 43 >= 38 && allow.Area.Bottom <= 400, "Allow at " + allow.Area + " with scroll " + v.ListScroll);
                    if (v.ListScroll >= p.ListMax) break;
                }
                True(painter.Lay(v).Hits.Any(h => h.Key == "allow:9"), "the last one is reachable");
            });

            Test("no reacting area lies outside the picture, and Allow never overlaps Reject", () =>
            {
                foreach (Edge edge in Enum.GetValues(typeof(Edge)))
                    foreach (Mode mode in Enum.GetValues(typeof(Mode)))
                    {
                        var p = painter.Lay(Look(DesignSessions(), mode, edge));
                        foreach (var h in p.Hits) True(new Rectangle(Point.Empty, p.Size).Contains(h.Area), mode + " " + edge + ": " + h.Key + " " + h.Area + " in " + p.Size);
                        var a = p.Hits.FirstOrDefault(h => h.Action == "allow"); var r = p.Hits.FirstOrDefault(h => h.Action == "reject");
                        if (a != null) True(!a.Area.IntersectsWith(r.Area), "overlap");
                    }
            });

            Test("at the bottom edge an alert keeps its distance from the rounded top", () =>
            {
                Func<Edge, int> allowTop = edge => painter.Lay(Look(DesignSessions(), Mode.Alert, edge)).Hits.Single(h => h.Action == "allow").Area.Top;
                Equal(108, allowTop(Edge.Top));
                Equal(108 - 38 + 12, allowTop(Edge.Bottom));
            });

            Test("very long names and texts do not change the width", () =>
            {
                var s = new Sessions();
                string name = new string('x', 300) + " \u05D0\u05D1\u05D2 😀";
                s.Event(AskFrom("a", "1", "ls"), At(0)); s.Event(Msg("Notification", "a", "title", name), At(1));
                Equal(344, painter.Lay(Look(s, Mode.Alert)).Size.Width);
                Equal(344, painter.Lay(Look(s, Mode.List)).Size.Width);
                int rest = painter.Lay(Look(s, Mode.Rest)).Size.Width;
                True(rest < 344, "at rest it is " + rest + " wide");
            });

            Test("at rest at most 6 marks are shown, then a number", () =>
            {
                var s = new Sessions();
                for (int i = 0; i < 6; i++) s.Event(Msg("UserPromptSubmit", "s" + i), At(i));
                int six = painter.Lay(Look(s, Mode.Rest)).Size.Width;
                Equal(16 + 6 * 14 + 5 * 10 + 16, six);
                for (int i = 6; i < 40; i++) s.Event(Msg("UserPromptSubmit", "s" + i), At(i));
                True(painter.Lay(Look(s, Mode.Rest)).Size.Width < six + 40, "40 sessions stay small");
            });

            Test("everything is painted at 100, 125, 150 and 200 percent without an error", () =>
            {
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                    using (var big = new Painter(scale))
                        foreach (Edge edge in Enum.GetValues(typeof(Edge)))
                            foreach (Mode mode in Enum.GetValues(typeof(Mode)))
                            {
                                var v = Look(DesignSessions(), mode, edge);
                                var p = big.Lay(v);
                                using (var image = big.Render(p, edge)) True(image.Width >= p.Size.Width, "too small");
                            }
            });
        }
    }
}
