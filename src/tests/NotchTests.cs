using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SessionNotifier
{
    /// The behaviour of the notch, with a pretend pointer and a pretend clock.
    static partial class Tests
    {
        sealed class Desk
        {
            public readonly Notch Notch;
            public readonly List<string> Did = new List<string>();
            public double Now;
            public bool Paints = true;  // false: the screen has not caught up yet

            public Desk(string saved = "", params Monitor[] monitors)
            {
                if (monitors.Length == 0) monitors = new[] { Mon(0, 0, 1920, 1080, true), Mon(1920, 0, 1920, 1080) };
                Notch = new Notch(scale => painter, Positions.Parse(saved), monitors, At(0));
                Notch.Answered = (id, allow) => Did.Add((allow ? "allow " : "reject ") + id);
                Notch.OpenSession = id => Did.Add("open " + id);
                Notch.Saved = text => Did.Add("saved");
            }

            /// Let time pass, waking the notch only when it asked to be woken.
            public Desk Wait(double seconds)
            {
                double end = Now + seconds;
                for (int i = 0; Notch.Due <= At(end); i++)
                {
                    True(i < 5000, "the notch keeps asking to be woken");
                    Now = Math.Max(Now, (Notch.Due - T0).TotalSeconds);
                    Notch.Tick(At(Now));
                    Painted();
                }
                Now = end;
                return this;
            }

            Desk Painted()
            {
                if (Paints) Notch.Painted(At(Now));
                return this;
            }

            public Desk Got(Dictionary<string, string> m) { Notch.Event(m, At(Now)); return Painted(); }
            public Desk Ask(string id, string session = "a", string command = "ls") { return Got(AskMsg(id, session, command)); }
            public Desk Move(int x, int y) { Notch.PointerMove(new Point(x, y), At(Now)); return Painted(); }
            public Desk Leave() { Notch.PointerLeave(At(Now)); return Painted(); }
            public Desk Press(bool left = true) { Notch.PointerDown(At(Now), left); return Painted(); }
            public Desk Release(bool left = true) { Notch.PointerUp(At(Now), left); return Painted(); }
            public Desk Wheel(int delta) { Notch.Wheel(delta, At(Now)); return Painted(); }
            public Desk Over() { var b = Notch.Body; return Move(b.X + b.Width / 2, b.Y + 10); }
            public Desk To(string key)
            {
                var hit = Notch.Picture.Hits.FirstOrDefault(h => h.Key == key);
                True(hit != null, "there is no " + key + " in " + string.Join(" ", Notch.Picture.Hits.Select(h => h.Key)));
                return Move(Notch.Body.X + hit.Area.X + hit.Area.Width / 2, Notch.Body.Y + hit.Area.Y + hit.Area.Height / 2);
            }
            public Desk Click(string key) { return To(key).Press().Release(); }
            public Rectangle Track { get { return OnScreen(Notch.Picture.Track); } }
            public Rectangle Thumb { get { return OnScreen(Notch.Picture.Thumb); } }
            Rectangle OnScreen(Rectangle a) { return new Rectangle(Notch.Body.Location + (Size)a.Location, a.Size); }
            public Desk ToThumb() { return Move(Thumb.X + Thumb.Width / 2, Thumb.Y + Thumb.Height / 2); }
            public bool Says(string words) { return Notch.Picture.Words.Contains(words); }
            public bool Has(string key) { return Notch.Picture.Hits.Any(h => h.Key == key); }
            public string All { get { return string.Join(", ", Did); } }
        }

        /// The end of a turn, with the limits as the helper passes them on. They start again after this many seconds.
        static Dictionary<string, string> LimitsMsg(string session, int five, int week, double fiveUntil = 3600, double weekUntil = 86400)
        {
            return Msg("Stop", session, "limits", "five_hour " + five + " " + At(fiveUntil).Ticks + ";seven_day " + week + " " + At(weekUntil).Ticks);
        }

        static void NotchTests()
        {
            Test("without sessions nothing is shown, and the first session makes the notch appear", () =>
            {
                var d = new Desk(); Equal(false, d.Notch.Visible);
                d.Got(Msg("SessionStart", "a")); Equal(true, d.Notch.Visible); Equal(Mode.Rest, d.Notch.Mode);
                d.Got(Msg("SessionEnd", "a")); Equal(false, d.Notch.Visible);
            });

            Test("resting the pointer on it for 120 ms opens the list, passing over it does not", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a"));
                d.Over().Wait(.11); Equal(Mode.Rest, d.Notch.Mode);
                d.Wait(.02); Equal(Mode.List, d.Notch.Mode);
                d = new Desk().Got(Msg("UserPromptSubmit", "a"));
                d.Over().Wait(.05).Leave().Wait(1); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("the list closes 220 ms after the pointer left, unless it comes back", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a"));
                d.Over().Wait(1).Leave().Wait(.2); Equal(Mode.List, d.Notch.Mode);
                d.Over().Wait(5); Equal(Mode.List, d.Notch.Mode);
                d.Leave().Wait(.23); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("a click on the header pins the list, and a second one closes it until the pointer has left", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a"));
                d.Over().Wait(1).Click("head:").Leave().Wait(60); Equal(Mode.List, d.Notch.Mode);
                d.Click("head:").Wait(5); Equal(Mode.Rest, d.Notch.Mode);
                d.Leave().Wait(1).Over().Wait(1); Equal(Mode.List, d.Notch.Mode);
            });

            Test("a request opens an alert by itself, and hovering does not replace it", () =>
            {
                var d = new Desk().Ask("1"); Equal(Mode.Alert, d.Notch.Mode);
                d.Over().Wait(3); Equal(Mode.Alert, d.Notch.Mode);
                d.Leave().Wait(3600); Equal(Mode.Alert, d.Notch.Mode);
            });

            Test("a request does not replace an open list, and its alert follows when the list closes", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Over().Wait(1).Ask("1");
                Equal(Mode.List, d.Notch.Mode); True(d.Has("allow:1"), "it is in its row");
                d.Leave().Wait(1); Equal(Mode.Alert, d.Notch.Mode);
            });

            Test("Reject is left and Allow right, and what a button says is what a click on it does, on every part of it and at every edge", () =>
            {
                Color light = Color.FromArgb(0xF3, 0xF4, 0xF5), dark = Color.FromArgb(0x24, 0x28, 0x2C);  // Allow and Reject as painted
                foreach (string at in new[] { "0|0|Top|977|19", "0|0|Bottom|300|1070", "0|0|Left|19|540", "0|0|Right|1900|200", "1920|0|Float|700|400" })
                {
                    var d = new Desk("0,0,1920,1080;1920,0,1920,1080=" + at).Ask("0").Wait(1);
                    var body = d.Notch.Body;
                    var points = new Dictionary<string, List<Point>> { { "allow", new List<Point>() }, { "reject", new List<Point>() } };
                    using (var picture = painter.Render(d.Notch.Picture, d.Notch.Edge))
                        for (int y = 0; y < body.Height; y += 4)
                        {
                            // The longest stretch of one colour in a row is a button's edge to edge, except where its label is.
                            Func<Color, int, int, Tuple<int, int>> stretch = (colour, from, to) =>
                            {
                                int best = 0, end = 0;
                                for (int x = from, run = 0; x < to; x++)
                                {
                                    run = picture.GetPixel(x + painter.Margin, y + painter.Margin) == colour ? run + 1 : 0;
                                    if (run > best) { best = run; end = x; }
                                }
                                return Tuple.Create(end - best + 1, end);
                            };
                            var allow = stretch(light, 0, body.Width);
                            if (allow.Item2 - allow.Item1 < 40) continue;  // not in the row of the buttons
                            var reject = stretch(dark, 0, allow.Item1);
                            for (int x = allow.Item1; x <= allow.Item2; x += 5) points["allow"].Add(new Point(body.X + x, body.Y + y));
                            for (int x = reject.Item1; x <= reject.Item2; x += 5) points["reject"].Add(new Point(body.X + x, body.Y + y));
                        }
                    foreach (var button in points)
                    {
                        True(button.Value.Count > 100, at + ": only " + button.Value.Count + " points of " + button.Key);
                        foreach (var p in button.Value)
                        {
                            d.Leave().Move(p.X, p.Y).Press().Release(); Equal(button.Key + " 0", d.Did.LastOrDefault(), at + ", a click at " + (p - (Size)body.Location));
                            d.Did.Clear(); d.Ask("0").Wait(3); Equal(body, d.Notch.Body, "the same place again");  // after the note about this click
                        }
                    }
                }
            });

            Test("a click within 600 ms after a button appears does nothing, a later one answers", () =>
            {
                var d = new Desk().Ask("1").Wait(.59).Click("allow:1"); Equal("", d.All);
                d.Wait(.02).Click("allow:1"); Equal("allow 1", d.All);
                d = new Desk().Ask("2").Wait(.59).Click("reject:2"); Equal("", d.All);
                d.Wait(.02).Click("reject:2"); Equal("reject 2", d.All);
            });

            Test("the 600 ms count from when the button is really on the screen", () =>
            {
                var d = new Desk { Paints = false }.Ask("1").Wait(5).Click("allow:1"); Equal("", d.All);
                d.Paints = true; d.Wait(1).To("allow:1").Wait(.59).Click("allow:1"); Equal("", d.All);
                d.Wait(.02).Click("allow:1"); Equal("allow 1", d.All);
            });

            Test("a double click cannot answer the next request", () =>
            {
                var d = new Desk().Ask("1", "a").Ask("2", "b").Wait(2);
                d.Click("allow:1").Wait(.3); d.Press().Release(); d.Wait(.2); d.Press().Release();
                d.Wait(1.4); Equal(false, d.Has("allow:2"), "first it says what was clicked");
                d.Wait(.2); True(d.Has("allow:2"), "then the next one is showing"); d.Press().Release(); d.Wait(.4); d.Press().Release(); Equal("allow 1", d.All);
                d.Wait(.2).Press().Release(); Equal("allow 1, allow 2", d.All);
            });

            Test("pressing too early and letting go later still does nothing", () =>
            {
                var d = new Desk().Ask("1").Wait(.3).To("allow:1").Press().Wait(2).Release(); Equal("", d.All);
            });

            Test("pressing a button and letting go elsewhere does nothing", () =>
            {
                var d = new Desk().Ask("1").Wait(2).To("allow:1").Press().To("reject:1").Release(); Equal("", d.All);
                d.To("reject:1").Press().To("allow:1").Release(); Equal("", d.All);
            });

            Test("buttons that moved have to wait again, in the list too", () =>
            {
                var d = new Desk().Ask("1", "a").Got(Msg("UserPromptSubmit", "b")).Click("head:").Leave().Wait(5);
                d.Got(Msg("UserPromptSubmit", "a")).Ask("2", "a").Ask("3", "b").Wait(5);
                d.Got(Msg("PostToolUse", "a", "match", "Bash:ls")).Wait(.5);  // the first row shrinks, so the second one moves up
                d.Click("allow:3"); Equal("", d.All);
                d.Wait(.2).Click("allow:3"); Equal("allow 3", d.All);
            });

            Test("Later folds the alert, and a click on its row brings it back", () =>
            {
                var d = new Desk().Ask("1").Wait(1).Click("later:1").Leave().Wait(1);
                Equal(Mode.Rest, d.Notch.Mode); Equal("", d.All);
                d.Over().Wait(1).Click("row:a"); Equal(Mode.Alert, d.Notch.Mode); True(d.Has("allow:1"), "it can be answered");
                d.Wait(1).Click("allow:1"); Equal("allow 1", d.All);
            });

            Test("a click on a row shows that request, even if an older one is waiting", () =>
            {
                var d = new Desk().Ask("1", "a").Ask("2", "b").Wait(1).Click("head:").Click("row:b"); Equal(Mode.Alert, d.Notch.Mode); True(d.Has("allow:2"), "the clicked one");
                d.Wait(1).Click("later:2"); True(d.Has("allow:1"), "then the older one"); Equal("", d.All);
            });

            Test("a click on a row without a request opens that session", () =>
            {
                var d = new Desk().Got(Msg("Stop", "a")).Wait(10).Over().Wait(1).Click("row:a");
                Equal("open a", d.All); Equal(Mode.Rest, d.Notch.Mode); Equal(State.Idle, d.Notch.Sessions.ById("a").State);
            });

            Test("after a click the notch says for two seconds what was clicked, and then folds", () =>
            {
                foreach (string action in new[] { "allow", "reject" })
                {
                    string said = action == "allow" ? "Allowed" : "Rejected";
                    var d = new Desk().Ask("1").Wait(1); var before = d.Notch.Body;
                    d.Click(action + ":1"); Equal(Mode.Alert, d.Notch.Mode); True(d.Says(said), "it says " + said); Equal(before, d.Notch.Body, "it stays where it is");
                    d.Wait(1.9); True(d.Says(said), "it still says " + said); d.Wait(.2); Equal(Mode.Rest, d.Notch.Mode);
                }
            });

            Test("an answer given in the list is shown in its row, and no alert follows", () =>
            {
                var d = new Desk().Ask("1", "a").Got(Msg("UserPromptSubmit", "b")).Click("head:").Wait(1).Click("reject:1");
                Equal(Mode.List, d.Notch.Mode); True(d.Says("Rejected"), "it is in its row");
                d.Click("head:").Leave().Wait(.1); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("a command held by a mod also says what was clicked before it leaves", () =>
            {
                var m = AskMsg("1", "a", "ls"); m["brief"] = "yes";
                var d = new Desk().Got(m).Wait(1).Click("reject:1"); True(d.Says("Rejected"), "it says so"); d.Wait(2.1); Equal(false, d.Notch.Visible);
            });

            Test("a finished row offers Dismiss under the pointer", () =>
            {
                var d = new Desk().Got(Msg("Stop", "a")).Got(Msg("UserPromptSubmit", "b")).Wait(10).Over().Wait(1); Equal(false, d.Says("Dismiss"));
                d.To("row:b"); Equal(false, d.Says("Dismiss"), "nothing to dismiss there");
                d.To("row:a"); True(d.Says("Dismiss"), "it says so"); d.Click("dismiss:a");
                Equal(State.Idle, d.Notch.Sessions.ById("a").State); Equal("", d.All, "it is not opened"); Equal(Mode.List, d.Notch.Mode);
                d.To("row:a"); Equal(false, d.Has("dismiss:a"));
            });

            Test("a click on a paused session opens it and takes it off the notch", () =>
            {
                var d = new Desk().Got(Msg("Stop", "a", "place", "desktop app")).Got(Msg("SessionEnd", "a", "reason", "other")).Wait(10); Equal(true, d.Notch.Visible);
                d.Notch.OpenSession = id => d.Did.Add("open " + (d.Notch.Sessions.ById(id) == null ? "nothing" : id));
                d.Over().Wait(1).Click("row:a"); Equal("open a", d.All); Equal(false, d.Notch.Visible);
            });

            Test("after an answer the list does not jump open under the pointer", () =>
            {
                var d = new Desk().Ask("1").Wait(1).Click("allow:1").Wait(5); Equal(Mode.Rest, d.Notch.Mode);
                d = new Desk().Ask("1").Over().Wait(1); d.Notch.HelperGone("1", false, At(d.Now)); d.Wait(5); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("a request settled elsewhere leaves the notch, and a late click on it does nothing", () =>
            {
                var d = new Desk().Ask("1").Wait(2).To("allow:1").Press();
                d.Notch.HelperGone("1", false, At(d.Now)); d.Release(); Equal("", d.All); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("a finished alert folds after 6 seconds, but not under the pointer", () =>
            {
                var d = new Desk().Got(Msg("Stop", "a")); Equal(Mode.Alert, d.Notch.Mode);
                d.Wait(5.9); Equal(Mode.Alert, d.Notch.Mode); d.Wait(.2); Equal(Mode.Rest, d.Notch.Mode);
                d = new Desk().Got(Msg("Stop", "a")).Over().Wait(30); Equal(Mode.Alert, d.Notch.Mode);
                d.Leave().Wait(.1); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("a session that finishes while the list is open is not announced again afterwards", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Over().Wait(1).Got(Msg("Stop", "a")).Wait(1).Leave().Wait(.3);
                Equal(Mode.Rest, d.Notch.Mode); Equal(State.Finished, d.Notch.Sessions.ById("a").State);
            });

            Test("dragging starts after 6 px, shows where it will snap, and stays there", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Move(960, 10).Press().Move(963, 14); Equal(Rectangle.Empty, d.Notch.Strip);
                d.Move(1000, 300); Equal(Edge.Float, d.Notch.Edge); Equal(Rectangle.Empty, d.Notch.Strip);
                True(Math.Abs(d.Notch.Body.X + d.Notch.Body.Width / 2 - 1000) <= 1, "it follows the pointer: " + d.Notch.Body);
                d.Move(60, 500); Equal(new Rectangle(0, 0, 6, 1080), d.Notch.Strip);
                d.Release(); Equal(Edge.Left, d.Notch.Edge); Equal(0, d.Notch.Body.X); Equal(Rectangle.Empty, d.Notch.Strip); Equal("saved", d.All);
                d.Wait(5); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("a small movement while clicking is still a click", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Move(960, 10).Press().Move(963, 13).Release().Leave().Wait(5);
                Equal(Mode.List, d.Notch.Mode); Equal("", d.All);
            });

            Test("it can be dragged to the other monitor and floats at the edge they share", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Move(960, 10).Press().Move(1950, 500).Release(); Equal(Edge.Float, d.Notch.Edge);
                d.Leave().Wait(1); d.Over().Press().Move(3830, 500).Release(); Equal(Edge.Right, d.Notch.Edge); Equal(3840, d.Notch.Body.Right);
            });

            Test("a drag that starts on a button neither moves the notch nor answers", () =>
            {
                var d = new Desk().Ask("1").Wait(2).To("allow:1").Press().Move(300, 600); Equal(Edge.Top, d.Notch.Edge); Equal(Mode.Alert, d.Notch.Mode);
                d.Release(); Equal("", d.All);
            });

            Test("the place is remembered for the next start", () =>
            {
                string saved = ""; var d = new Desk(); d.Notch.Saved = text => saved = text;
                d.Got(Msg("UserPromptSubmit", "a")).Move(960, 10).Press().Move(3830, 700).Release(); var body = d.Notch.Body;
                Equal(body, new Desk(saved).Got(Msg("UserPromptSubmit", "a")).Notch.Body);
            });

            Test("when a monitor is unplugged the notch comes back into view, and returns with it", () =>
            {
                var one = Mon(0, 0, 1920, 1080, true); var two = Mon(1920, 0, 1920, 1080);
                var d = new Desk("", one, two).Got(Msg("UserPromptSubmit", "a")).Move(960, 10).Press().Move(3830, 700).Release(); var body = d.Notch.Body;
                d.Notch.SetMonitors(new[] { one }, At(d.Now)); True(one.Area.Contains(d.Notch.Body), "in view at " + d.Notch.Body);
                d.Notch.SetMonitors(new[] { one, two }, At(d.Now)); Equal(body, d.Notch.Body);
            });

            Test("a long command is scrolled with the wheel, and Allow works once the end was seen", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(40)).Wait(2).Over(); Equal(false, d.Has("allow:1"));
                d.Wheel(-120); Equal(false, d.Has("allow:1"));
                for (int i = 0; i < 40; i++) d.Wheel(-120);
                True(d.Has("allow:1"), "at the end"); d.Click("allow:1"); Equal("", d.All);
                d.Wheel(9000); d.Wait(1).Click("allow:1"); Equal("allow 1", d.All);
            });

            Test("having read one long command does not turn on Allow for the next", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(40)).Ask("2", "b", LongCommand(40)).Wait(2).Over();
                d.Wheel(-90000); d.Wait(1).Click("allow:1").Wait(2.1);
                True(d.Has("reject:2"), "the next one is showing"); Equal(false, d.Has("allow:2"));
            });

            Test("a click on a long command scrolls one page, for a mouse without a wheel", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(20)).Wait(2).Click("text:1"); True(d.Has("allow:1"), "20 lines are two pages");
            });

            Test("the scroll bar of a long command can be dragged, and at the end Allow turns on", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(200)).Wait(2).ToThumb();
                Rectangle body = d.Notch.Body, bar = d.Track, thumb = d.Thumb; int x = thumb.X + thumb.Width / 2, y = thumb.Y + thumb.Height / 2;
                d.Press().Move(x, y + 50); Equal(thumb.Y + 50, d.Thumb.Y, "it follows the pointer"); Equal(false, d.Has("allow:1"), "Allow on the way");
                d.Move(x - 900, y + 900); Equal(bar.Bottom, d.Thumb.Bottom, "the end, with the pointer far outside"); Equal(true, d.Has("allow:1"), "Allow at the end");
                d.Move(x, y).Release(); Equal(thumb.Y, d.Thumb.Y, "back at the start"); Equal(true, d.Has("allow:1"), "Allow once the end was seen");
                d.Move(x, y + 90); Equal(thumb.Y, d.Thumb.Y, "after letting go"); Equal(body, d.Notch.Body, "the notch itself");
                d.Wait(1).Click("allow:1"); Equal("allow 1", d.All);
            });

            Test("the scroll bar is brighter while it is held, wherever the pointer is", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(200)).Wait(2);
                Func<byte> brightness = () =>
                {
                    using (var image = painter.Render(d.Notch.Picture, d.Notch.Edge))
                        return image.GetPixel(painter.Margin + d.Notch.Picture.Thumb.X + 3, painter.Margin + d.Notch.Picture.Thumb.Y + 16).R;
                };
                Equal((byte)0x6D, brightness(), "at first"); d.ToThumb(); Equal((byte)0xA9, brightness(), "under the pointer");
                d.Press().Move(d.Thumb.X - 700, d.Thumb.Y + 90); Equal((byte)0xA9, brightness(), "held, with the pointer elsewhere"); d.Release(); Equal((byte)0x6D, brightness(), "after letting go");
            });

            Test("a press beside the thumb brings it there at once, so one click reaches the end", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(200)).Wait(2); var bar = d.Track; int middle = bar.Y + bar.Height / 2;
                d.Move(bar.X + 3, middle).Press(); True(Math.Abs(d.Thumb.Y + d.Thumb.Height / 2 - middle) <= 1, "in the middle: " + d.Thumb);
                d.Move(bar.X + 3, middle + 30); True(Math.Abs(d.Thumb.Y + d.Thumb.Height / 2 - middle - 30) <= 1, "and it can be dragged on: " + d.Thumb);
                d.Release(); Equal(false, d.Has("allow:1"));
                d.Move(bar.X + 3, bar.Bottom + 2).Press().Release(); Equal(true, d.Has("allow:1"), "one click at the very bottom of the box"); Equal("", d.All);
            });

            Test("letting go of the scroll bar over a button does not press the button", () =>
            {
                foreach (string button in new[] { "reject:1", "allow:1" })
                {
                    var d = new Desk().Ask("1", "a", LongCommand(200)).Wait(2).ToThumb().Press(); var bar = d.Track;
                    d.Move(bar.X, bar.Bottom + 5).Wait(1).To(button).Release(); Equal("", d.All, button);
                }
            });

            Test("a scroll bar that is held does not scroll the request that comes next", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(200)).Ask("2", "b", LongCommand(200)).Wait(2).ToThumb(); var thumb = d.Thumb;
                d.Press().Move(thumb.X + 5, thumb.Y + 60).Got(Msg("Interrupt", "a"));  // answered in Claude in the meantime
                d.Move(thumb.X + 5, thumb.Y + 900); Equal(thumb.Y, d.Thumb.Y, "the start of the next one"); Equal(false, d.Has("allow:2"), "Allow");
                d.Release(); Equal(false, d.Has("allow:2"), "Allow after letting go"); Equal("", d.All);
            });

            Test("the right mouse button drags the scroll bar too, and does nothing anywhere else", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(200)).Wait(2).ToThumb(); var thumb = d.Thumb; var body = d.Notch.Body;
                d.Press(false).Move(thumb.X + 5, thumb.Y + 900).Release(false); Equal(true, d.Has("allow:1"), "Allow at the end");
                int end = d.Thumb.Y; d.Move(thumb.X + 5, thumb.Y); Equal(end, d.Thumb.Y, "after letting go");
                foreach (string key in new[] { "allow:1", "reject:1", "later:1", "open:a", "text:1" }) d.Wait(1).To(key).Press(false).Release(false);
                d.To("head:").Press(false).Move(700, 500).Release(false); Equal("", d.All); Equal(body, d.Notch.Body, "the notch itself"); Equal(true, d.Has("allow:1"), "the alert");
                d.To("allow:1").Press().Press(false).Release(false); Equal("", d.All, "while the left button is down"); d.Release(); Equal("allow 1", d.All, "the left button itself");
                Equal(Mode.List, new Desk().Got(Msg("UserPromptSubmit", "a")).Over().Press(false).Release(false).Wait(1).Notch.Mode, "the list still opens under the pointer");
            });

            Test("a request brings a hidden notch back", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")); d.Notch.ToggleHidden(At(0)); Equal(false, d.Notch.Visible);
                d.Got(Msg("Stop", "a")); Equal(false, d.Notch.Visible);
                d.Ask("1"); Equal(true, d.Notch.Visible);
                d.Notch.ToggleHidden(At(1)); d.Notch.ToggleHidden(At(2)); Equal(true, d.Notch.Visible);
            });

            Test("a new session brings a hidden notch back, also when all others have ended", () =>
            {
                var d = new Desk().Got(Msg("SessionStart", "a")); d.Notch.ToggleHidden(At(0)); Equal(false, d.Notch.Visible);
                d.Got(Msg("SessionStart", "b")); Equal(true, d.Notch.Visible, "a second session");
                d.Notch.ToggleHidden(At(1)); d.Got(Msg("SessionEnd", "a")).Got(Msg("SessionEnd", "b")); Equal(false, d.Notch.Visible);
                d.Got(Msg("SessionStart", "c")); Equal(true, d.Notch.Visible, "the only session");
            });

            Test("a session that is already known leaves a hidden notch hidden, even one that finished, was paused and starts again", () =>
            {
                var d = new Desk().Got(Msg("SessionStart", "a", "place", "desktop app")).Got(Msg("SessionStart", "b")); d.Notch.ToggleHidden(At(0));
                foreach (string what in new[] { "UserPromptSubmit", "PostToolUse", "Interrupt", "UserPromptSubmit", "Stop", "SessionEnd", "SessionStart" })
                {
                    d.Got(Msg(what, "a")); Equal(false, d.Notch.Visible, what);
                }
                Equal(2, d.Notch.Sessions.Count, "sessions, with the one that was paused");
                d.Got(Msg("SessionEnd", "a")); Equal(1, d.Notch.Sessions.Count); Equal(false, d.Notch.Visible, "after one has left");
                d.Got(Msg("SessionStart", "a")); Equal(true, d.Notch.Visible, "one that had left counts as new");
            });

            Test("the limits stand in the open list only after they were switched on, and that is remembered", () =>
            {
                string kept = ""; var d = new Desk().Got(LimitsMsg("a", 47, 78)).Wait(10).Click("head:"); d.Notch.Saved = text => kept = text;
                Equal(Mode.List, d.Notch.Mode); Equal(false, d.Says("47%"), "at first");
                d.Notch.ToggleLimits(At(d.Now)); foreach (string words in new[] { "Claude, 5 hours", "47%", "Claude, week", "78%" }) True(d.Says(words), words + " is missing");
                Equal(true, Limits.WasOn(kept), "remembered"); Equal(Positions.Parse(kept).ToText(), Positions.Parse(kept.Replace("limits=on", "")).ToText(), "the place");
                d.Notch.ToggleLimits(At(d.Now)); Equal(false, d.Says("47%"), "switched off"); Equal(false, Limits.WasOn(kept), "remembered as off"); Equal(false, Limits.WasOn(""), "never saved");
            });

            Test("a drag does not forget that the limits are on", () =>
            {
                string kept = ""; var d = new Desk().Got(Msg("SessionStart", "a")); d.Notch.ToggleLimits(At(0)); d.Notch.Saved = text => kept = text;
                d.Over().Press().Move(300, 500).Release(); True(kept.Contains("|300|"), "the new place: " + kept); Equal(true, Limits.WasOn(kept));
            });

            Test("the last answer counts, a session without limits changes nothing, and a limit that starts again leaves by itself", () =>
            {
                var d = new Desk().Got(LimitsMsg("a", 47, 78)).Wait(10).Click("head:"); d.Notch.ToggleLimits(At(d.Now));
                d.Got(LimitsMsg("b", 52, 79)); True(d.Says("52%") && d.Says("79%") && !d.Says("47%"), "the newer numbers");
                d.Got(Msg("Stop", "c")).Got(Msg("Stop", "c", "limits", "")); True(d.Says("52%") && d.Says("79%"), "after a session without limits");
                d.Wait(3599 - d.Now); True(d.Says("52%"), "just before it starts again"); d.Wait(2); True(!d.Says("52%") && !d.Says("Claude, 5 hours") && d.Says("79%"), "only the week is left");
                d.Got(LimitsMsg("a", 60, 80, 1800)); True(!d.Says("60%") && d.Says("80%"), "one that was already over when it arrived");
            });

            Test("damaged limits are not shown and break nothing", () =>
            {
                foreach (string odd in new[] { "nonsense", ";;", "five_hour 47", "five_hour x 1", "five_hour 4711 " + At(99).Ticks, "five_hour 47 99999999999999999999999", "month 47 " + At(99).Ticks, "five_hour 47 -5" })
                {
                    var d = new Desk(); d.Notch.ToggleLimits(At(0)); d.Got(Msg("Stop", "a", "limits", odd)).Wait(10).Click("head:");
                    Equal(Mode.List, d.Notch.Mode, odd); True(!d.Notch.Picture.Words.Any(w => w.EndsWith("%")), odd);
                }
            });

            Test("the small notch names a limit only from 90% on, the fullest one, and only if they are switched on", () =>
            {
                Func<int, int, string, bool, string> small = (five, week, place, on) =>
                {
                    var d = new Desk(place); if (on) d.Notch.ToggleLimits(At(0));
                    d.Got(LimitsMsg("a", five, week)).Wait(10); Equal(Mode.Rest, d.Notch.Mode);
                    return string.Join("|", d.Notch.Picture.Words);
                };
                const string side = "0,0,1920,1080;1920,0,1920,1080=0|0|Left|19|540";
                Equal("", small(89, 40, "", true)); Equal("5 h 90%", small(90, 40, "", true)); Equal("Week 97%", small(93, 97, "", true)); Equal("5 h 100%", small(100, 97, "", true));
                Equal("90%", small(90, 40, side, true), "on a side there is only room for the number"); Equal("", small(95, 95, "", false), "switched off");
            });

            Test("a message that only brings limits changes the numbers and nothing else", () =>
            {
                Func<string, int, Dictionary<string, string>> only = (session, used) => { var m = LimitsMsg(session, used, 40); m["event"] = "Limits"; return m; };
                var d = new Desk(); d.Notch.ToggleLimits(At(0)); d.Got(only("a", 95)); Equal(0, d.Notch.Sessions.Count, "sessions"); Equal(false, d.Notch.Visible);
                d.Got(Msg("UserPromptSubmit", "a")); True(d.Says("5 h 95%"), "with the first session");
                d.Got(only("a", 97)).Got(only("unknown", 98)); True(d.Says("5 h 98%"), "the last one counts"); Equal(1, d.Notch.Sessions.Count, "still one session"); Equal(State.Working, d.Notch.Sessions.ById("a").State);
                d.Notch.ToggleHidden(At(0)); d.Got(only("a", 99)); Equal(false, d.Notch.Visible, "a hidden notch stays hidden");
            });

            Test("a full limit leaves the small notch by itself, the moment it starts again", () =>
            {
                var d = new Desk(); d.Notch.ToggleLimits(At(0)); d.Got(LimitsMsg("a", 95, 40, 1000)).Wait(999); True(d.Says("5 h 95%"), "just before");
                d.Wait(2); Equal(false, d.Says("5 h 95%"), "after it"); Equal(Mode.Rest, d.Notch.Mode);
            });

            Test("rows keep their place while the pointer is over the list", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Got(Msg("UserPromptSubmit", "b")).Over().Wait(1).Ask("1", "b");
                Func<string> rows = () => string.Join(" ", d.Notch.Picture.Hits.Where(h => h.Action == "row").Select(h => h.Id));
                Equal("a b", rows()); d.Click("head:").Leave().Wait(1); Equal("b a", rows());
            });

            Test("ages keep counting while the list is open, and at rest it hardly ever wakes up", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")).Click("head:").Leave(); int before = d.Notch.Version;
                d.Wait(120); True(d.Notch.Version - before >= 2, "it redraws");
                d.Click("head:").Leave().Wait(1); before = d.Notch.Version;
                d.Wait(3600); True(d.Notch.Version - before <= 3, "in an hour at rest it redraws " + (d.Notch.Version - before) + " times");
            });

            Test("after hours of sleep old sessions are gone at once and nothing pops up", () =>
            {
                var d = new Desk().Got(Msg("Stop", "a")).Got(Msg("Stop", "b")).Wait(10); d.Now += 14 * 3600; d.Notch.Tick(At(d.Now));
                Equal(false, d.Notch.Visible); d.Wait(5); Equal(Mode.Rest, d.Notch.Mode);
            });
        }
    }
}
