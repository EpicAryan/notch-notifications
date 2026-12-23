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
            public Desk Press() { Notch.PointerDown(At(Now)); return Painted(); }
            public Desk Release() { Notch.PointerUp(At(Now)); return Painted(); }
            public Desk Wheel(int delta) { Notch.Wheel(delta, At(Now)); return Painted(); }
            public Desk Over() { var b = Notch.Body; return Move(b.X + b.Width / 2, b.Y + 10); }
            public Desk To(string key)
            {
                var hit = Notch.Picture.Hits.FirstOrDefault(h => h.Key == key);
                True(hit != null, "there is no " + key + " in " + string.Join(" ", Notch.Picture.Hits.Select(h => h.Key)));
                return Move(Notch.Body.X + hit.Area.X + hit.Area.Width / 2, Notch.Body.Y + hit.Area.Y + hit.Area.Height / 2);
            }
            public Desk Click(string key) { return To(key).Press().Release(); }
            public bool Has(string key) { return Notch.Picture.Hits.Any(h => h.Key == key); }
            public string All { get { return string.Join(", ", Did); } }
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
                Equal("allow 1", d.All); True(d.Has("allow:2"), "the next one is showing");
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
                d.Wheel(-90000); d.Wait(1).Click("allow:1").Wait(1);
                True(d.Has("reject:2"), "the next one is showing"); Equal(false, d.Has("allow:2"));
            });

            Test("a click on a long command scrolls one page, for a mouse without a wheel", () =>
            {
                var d = new Desk().Ask("1", "a", LongCommand(20)).Wait(2).Click("text:1"); True(d.Has("allow:1"), "20 lines are two pages");
            });

            Test("hiding lasts until a request arrives", () =>
            {
                var d = new Desk().Got(Msg("UserPromptSubmit", "a")); d.Notch.ToggleHidden(At(0)); Equal(false, d.Notch.Visible);
                d.Got(Msg("Stop", "a")); Equal(false, d.Notch.Visible);
                d.Ask("1"); Equal(true, d.Notch.Visible);
                d.Notch.ToggleHidden(At(1)); d.Notch.ToggleHidden(At(2)); Equal(true, d.Notch.Visible);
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
