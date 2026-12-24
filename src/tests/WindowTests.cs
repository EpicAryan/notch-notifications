using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SessionNotifier
{
    /// These tests show the real notch at the top of the main monitor for a few seconds: tests.exe --window
    /// They send mouse messages to it, so they never move the real pointer.
    static partial class Tests
    {
        const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A, WM_MOUSELEAVE = 0x2A3, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, GWL_EXSTYLE = -20;

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref Flash ask);
        [StructLayout(LayoutKind.Sequential)] struct Flash { public int Size; public IntPtr Window; public int Flags, Count, Timeout; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);

        sealed class Stage : IDisposable
        {
            public readonly Notch Notch;
            public readonly NotchWindow Window;
            public readonly List<string> Did = new List<string>();

            public Stage(Edge edge = Edge.Top)
            {
                var monitors = Screens.All();
                var main = monitors.Single(m => m.Main);
                var positions = new Positions();
                positions.Set(monitors, new Spot { Corner = main.Area.Location, Edge = edge, X = main.Area.Width / 2, Y = main.Area.Height / 2 });
                Notch = new Notch(scale => painter, positions, monitors, DateTime.UtcNow);
                Window = new NotchWindow(Notch);
                Notch.Answered = (id, allow) => Did.Add((allow ? "allow " : "reject ") + id);
            }

            public void Got(Dictionary<string, string> m) { Window.Do(now => Notch.Event(m, now)); }

            /// Send a mouse message for a point on the screen, as Windows would.
            public void Mouse(int message, Point screen, bool down = false)
            {
                var inside = screen - (Size)Window.Corner;
                PostMessage(Window.Handle, message, (IntPtr)(down ? 1 : 0), (IntPtr)(inside.Y << 16 | inside.X & 0xFFFF));
                Until(() => false, 20);
            }

            public void Click(string key)
            {
                var at = Middle(Notch, Notch.Picture.Hits.Single(h => h.Key == key));
                Mouse(WM_MOUSEMOVE, at); Mouse(WM_LBUTTONDOWN, at, true); Mouse(WM_LBUTTONUP, at);
            }

            public void Dispose() { Window.Dispose(); }
        }

        static Point Middle(Notch notch, Hit hit)
        {
            return notch.Body.Location + new Size(hit.Area.X + hit.Area.Width / 2, hit.Area.Y + hit.Area.Height / 2);
        }

        /// A notch with a pipe of its own, outside the real screens: no real click can reach it there, and it is in nobody's way.
        static Hub Offstage(string pipe)
        {
            var hub = new Hub(pipe, Path.Combine(Path.GetTempPath(), pipe));
            hub.Window.Do(now => hub.Notch.SetMonitors(new[] { Mon(-9000, -9000, 1920, 1080, true) }, now));
            return hub;
        }

        /// Wait until the guard is over, then click the only button of this kind that is showing.
        static void ClickIn(Hub hub, string action)
        {
            True(Until(() => hub.Notch.Picture.Hits.Any(h => h.Action == action), 4000), "no button to " + action);
            Until(() => false, 800);
            var at = Middle(hub.Notch, hub.Notch.Picture.Hits.Single(h => h.Action == action)) - (Size)hub.Window.Corner;
            foreach (int message in new[] { WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP })
                PostMessage(hub.Window.Handle, message, IntPtr.Zero, (IntPtr)(at.Y << 16 | at.X & 0xFFFF));
            Until(() => false, 50);
        }

        static void WindowTests()
        {
            PrepareHelper();

            Test("Windows reports at least one monitor, and a taskbar leaves nearly all of it free", () =>
            {
                var all = Screens.All();
                Equal(1, all.Count(m => m.Main), "main monitors");
                foreach (var m in all)
                {
                    Console.WriteLine("      monitor " + m.Area + ", free " + m.Usable + ", scale " + m.Scale);
                    True(m.Area.Contains(m.Usable) && m.Usable.Height > m.Area.Height * .8, "free part");
                }
            });

            Test("no window of the notch can take the focus, and the shadow lets clicks through", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(AskMsg("1", "a", "ls"));
                    foreach (string title in new[] { "Session Notifier", "Session Notifier shadow", "Session Notifier strip" })
                    {
                        IntPtr window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, title);
                        int style = GetWindowLong(window, GWL_EXSTYLE);
                        True((style & 0x8000088) == 0x8000088, title + " is no-activate, tool and topmost: " + style.ToString("x"));
                        Equal(title != "Session Notifier", (style & 0x20) != 0, title + " lets clicks through");
                        Equal((IntPtr)MA_NOACTIVATE, SendMessage(window, WM_MOUSEACTIVATE, IntPtr.Zero, IntPtr.Zero), title);
                    }
                }
            });

            Test("an alert and a click on it leave the focus where it was", () =>
            {
                using (var stage = new Stage())
                {
                    IntPtr before = GetForegroundWindow();
                    stage.Got(AskMsg("1", "a", "ls"));
                    True(IsWindowVisible(stage.Window.Handle), "it is showing");
                    Until(() => false, 700);
                    stage.Click("allow:1");
                    Equal("allow 1", string.Join(", ", stage.Did));
                    Equal(before, GetForegroundWindow(), "the window in front");
                }
            });

            Test("a click right after the alert appears does nothing, the same click later works", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(AskMsg("1", "a", "ls"));
                    stage.Click("allow:1"); Equal("", string.Join(", ", stage.Did));
                    Until(() => false, 700);
                    stage.Click("reject:1"); Equal("reject 1", string.Join(", ", stage.Did));
                }
            });

            Test("when Windows is slow, an early click does not count as a late one", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(AskMsg("1", "a", "ls"));
                    Until(() => false, 300);
                    var at = Middle(stage.Notch, stage.Notch.Picture.Hits.Single(h => h.Key == "allow:1")) - (Size)stage.Window.Corner;
                    foreach (int message in new[] { WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP })
                        PostMessage(stage.Window.Handle, message, IntPtr.Zero, (IntPtr)(at.Y << 16 | at.X & 0xFFFF));
                    Thread.Sleep(1000);  // the notch cannot react for a second
                    Until(() => false, 50);
                    Equal("", string.Join(", ", stage.Did));
                }
            });

            Test("the notch is on top where it is painted, and not where only its shadow is", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(AskMsg("1", "a", "ls"));
                    Until(() => false, 400);
                    var body = stage.Notch.Body;
                    Equal(stage.Window.Handle, WindowFromPoint(new Point(body.X + 20, body.Y + 60)), "in the body");
                    IntPtr below = WindowFromPoint(new Point(body.X + 100, body.Bottom + 10));
                    True(below != stage.Window.Handle && below != FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, "Session Notifier shadow"), "in the shadow");
                }
            });

            Test("resting on it opens the list, the wheel scrolls it, and it closes by itself", () =>
            {
                using (var stage = new Stage())
                {
                    for (int i = 0; i < 40; i++) stage.Got(Msg("UserPromptSubmit", "s" + i));
                    var at = stage.Notch.Body.Location + new Size(30, 12);
                    stage.Window.Do(now => stage.Notch.PointerMove(at, now));  // not as a message: Windows knows that the real pointer is elsewhere
                    True(Until(() => stage.Notch.Mode == Mode.List, 1000), "it opens");
                    True(Until(() => stage.Window.Corner.X + painter.Margin == stage.Notch.Body.X, 1000), "it reaches its full size");
                    string first = stage.Notch.Picture.Hits.First(h => h.Action == "row").Id;
                    PostMessage(stage.Window.Handle, WM_MOUSEWHEEL, (IntPtr)(-240 << 16), IntPtr.Zero); Until(() => false, 50);
                    True(first != stage.Notch.Picture.Hits.First(h => h.Action == "row").Id, "it scrolls");
                    PostMessage(stage.Window.Handle, WM_MOUSELEAVE, IntPtr.Zero, IntPtr.Zero);
                    True(Until(() => stage.Notch.Mode == Mode.Rest, 1500), "it closes");
                }
            });

            Test("the scroll bar can be dragged with either mouse button, also outside the window", () =>
            {
                foreach (bool left in new[] { true, false })
                    using (var stage = new Stage())
                    {
                        stage.Got(AskMsg("1", "a", LongCommand(200))); Until(() => false, 300);
                        var at = Middle(stage.Notch, new Hit { Area = stage.Notch.Picture.Thumb }); string which = left ? "left" : "right";
                        stage.Mouse(WM_MOUSEMOVE, at); stage.Mouse(left ? WM_LBUTTONDOWN : WM_RBUTTONDOWN, at, true);
                        stage.Mouse(WM_MOUSEMOVE, at + new Size(0, 80), true); True(!stage.Notch.Picture.Hits.Any(h => h.Key == "allow:1"), which + ": Allow on the way");
                        stage.Mouse(WM_MOUSEMOVE, at + new Size(-500, 700), true); stage.Mouse(left ? WM_LBUTTONUP : WM_RBUTTONUP, at + new Size(-500, 700));
                        True(stage.Notch.Picture.Hits.Any(h => h.Key == "allow:1"), which + ": no Allow at the end"); Equal("", string.Join(", ", stage.Did), which);
                    }
            });

            Test("a right click on Allow or Reject does nothing", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(AskMsg("1", "a", "ls")); Until(() => false, 800);
                    foreach (string key in new[] { "allow:1", "reject:1" })
                    {
                        var at = Middle(stage.Notch, stage.Notch.Picture.Hits.Single(h => h.Key == key));
                        stage.Mouse(WM_MOUSEMOVE, at); stage.Mouse(WM_RBUTTONDOWN, at, true); stage.Mouse(WM_RBUTTONUP, at); Equal("", string.Join(", ", stage.Did), key);
                    }
                    stage.Click("allow:1"); Equal("allow 1", string.Join(", ", stage.Did), "the left button");
                }
            });

            Test("it follows a drag and snaps to the left edge", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(Msg("UserPromptSubmit", "a"));
                    var screen = Screens.All().Single(m => m.Main).Usable;
                    var at = stage.Notch.Body.Location + new Size(20, 12);
                    var goal = new Point(screen.Left + 60, screen.Top + 400);
                    stage.Mouse(WM_MOUSEMOVE, at); stage.Mouse(WM_LBUTTONDOWN, at, true); stage.Mouse(WM_MOUSEMOVE, goal, true);
                    Equal(Edge.Float, stage.Notch.Edge); Equal(6, stage.Notch.Strip.Width);
                    stage.Mouse(WM_LBUTTONUP, goal);
                    Equal(Edge.Left, stage.Notch.Edge); Equal(screen.Left, stage.Notch.Body.X);
                }
            });

            Test("a click goes to the helper that asked, through the real pipe, and to no other", () =>
            {
                string pipe = "SessionNotifier.Test." + Guid.NewGuid().ToString("N");
                using (var hub = Offstage(pipe))
                {
                    var one = Helper(pipe, Bash("one").Replace("abc", "s1")); True(Until(() => hub.Notch.Sessions.Waiting == 1), "the first arrives");
                    var two = Helper(pipe, Bash("two").Replace("abc", "s2")); True(Until(() => hub.Notch.Sessions.Waiting == 2), "the second arrives");
                    var three = Helper(pipe, Bash("three").Replace("abc", "s3")); True(Until(() => hub.Notch.Sessions.Waiting == 3), "the third arrives");

                    ClickIn(hub, "allow"); Equal(AllowJson, Said(one)); True(!two.HasExited && !three.HasExited, "the others wait");
                    ClickIn(hub, "reject"); True(Said(two).Contains("deny"), "the second is rejected"); True(!three.HasExited, "the third waits");
                    Equal("", Said(Helper(pipe, Event("Interrupt", "s3")))); Equal("", Said(three));  // answered in Claude instead
                    True(Until(() => hub.Notch.Sessions.Waiting == 0), "nothing waits any more");
                }
            });

            Test("wherever a click lands on Allow or Reject, the helper says just that, and so does the notch", () =>
            {
                foreach (string action in new[] { "reject", "allow" })
                    foreach (bool left in new[] { true, false })
                    {
                        string which = action + (left ? ", top left" : ", bottom right"), pipe = "SessionNotifier.Test." + Guid.NewGuid().ToString("N");
                        using (var hub = Offstage(pipe))
                        {
                            var helper = Helper(pipe, Bash("touch test-" + action + ".txt"), "--wait 60");
                            True(Until(() => hub.Notch.Sessions.Waiting == 1), which + ": it did not arrive");
                            foreach (int wait in new[] { 500, 400 })  // the first click is too early and must do nothing
                            {
                                Until(() => false, wait);
                                Equal(false, helper.HasExited, which + ": answered too early");
                                var area = hub.Notch.Picture.Hits.Single(h => h.Action == action).Area;
                                var at = hub.Notch.Body.Location - (Size)hub.Window.Corner + new Size(left ? area.X + 2 : area.Right - 3, area.Y + (left ? 2 : area.Height - 3));
                                foreach (int message in new[] { WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP })
                                    PostMessage(hub.Window.Handle, message, IntPtr.Zero, (IntPtr)(at.Y << 16 | at.X & 0xFFFF));
                            }
                            True(Until(() => helper.HasExited, 3000), which + ": no answer");
                            string said = Said(helper);
                            Equal(action == "allow" ? "allow" : "deny", said.Contains("\"allow\"") ? "allow" : said.Contains("\"deny\"") ? "deny" : said, which);
                            True(hub.Notch.Picture.Words.Contains(action == "allow" ? "Allowed" : "Rejected"), which + ": the notch says " + string.Join(", ", hub.Notch.Picture.Words));
                        }
                    }
            });

            Test("at the bottom edge it makes room while a taskbar that hides itself is showing", () =>
            {
                var main = Screens.All().Single(m => m.Main);
                if (main.Usable.Bottom < main.Area.Bottom - 10) { Console.WriteLine("      not checked: this taskbar does not hide itself"); return; }
                using (var stage = new Stage(Edge.Bottom))
                {
                    stage.Got(Msg("UserPromptSubmit", "a"));
                    Equal(main.Usable.Bottom, stage.Notch.Body.Bottom, "at first");
                    using (var window = new Form { Text = "Session Notifier test", StartPosition = FormStartPosition.Manual })
                    {
                        ShowWindow(window.Handle, 7);  // minimised, without taking the focus
                        var ask = new Flash { Size = Marshal.SizeOf(typeof(Flash)), Window = window.Handle, Flags = 2 | 4, Count = 100 };
                        FlashWindowEx(ref ask);  // a program that wants attention makes a hidden taskbar slide in
                        True(Until(() => stage.Notch.Body.Bottom < main.Area.Bottom - 30, 4000), "it stayed at " + stage.Notch.Body);
                    }
                    True(Until(() => stage.Notch.Body.Bottom == main.Usable.Bottom, 8000), "it did not go back, but stayed at " + stage.Notch.Body);
                }
            });

            Test("what is on the screen is what was painted", () =>
            {
                using (var stage = new Stage())
                {
                    stage.Got(AskMsg("1", "a", "npm test"));
                    Until(() => false, 400);
                    var body = stage.Notch.Body;
                    using (var expected = painter.Render(stage.Notch.Picture, stage.Notch.Edge))
                    using (var seen = new Bitmap(body.Width, body.Height))
                    {
                        using (var g = Graphics.FromImage(seen)) g.CopyFromScreen(body.Location, Point.Empty, body.Size);  // only the notch itself
                        int off = 0;
                        for (int y = 20; y < body.Height - 20; y += 3)
                            for (int x = 20; x < body.Width - 20; x += 3)
                            {
                                Color a = expected.GetPixel(x + painter.Margin, y + painter.Margin), b = seen.GetPixel(x, y);
                                if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24) off++;
                            }
                        True(off < 20, off + " sampled points differ");
                    }
                }
            });

            RemoveHelper();
        }
    }
}
