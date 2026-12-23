using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SessionNotifier
{
    static partial class Tests
    {
        static Monitor Mon(int x, int y, int w, int h, bool main = false, float scale = 1, int taskbar = 0)
        {
            return new Monitor { Area = new Rectangle(x, y, w, h), Usable = new Rectangle(x, y, w, h - taskbar), Main = main, Scale = scale };
        }

        static Edge Snap(int x, int y, params Monitor[] monitors) { return Place.Near(new Point(x, y), monitors).Edge; }

        static void PlaceTests()
        {
            var one = Mon(0, 0, 1920, 1080, true);
            var two = Mon(1920, 0, 1920, 1080);

            Test("a taskbar at the bottom takes away what can be seen of it, also while it slides in", () =>
            {
                var screen = new Rectangle(0, 0, 1920, 1080);
                Func<int, Rectangle> free = top => Place.Above(screen, screen, new[] { new Rectangle(0, top, 1920, 48) });
                Equal(1032, free(1032).Bottom, "showing"); Equal(1060, free(1060).Bottom, "sliding"); Equal(1078, free(1078).Bottom, "hidden, with 2 px left");
                Equal(1080, free(1080).Bottom, "completely gone");
                Equal(1032, Place.Above(screen, new Rectangle(0, 0, 1920, 1032), new Rectangle[0]).Bottom, "what Windows reserves stays reserved");
                Equal(2160, Place.Above(new Rectangle(0, 1080, 1920, 1080), new Rectangle(0, 1080, 1920, 1080), new[] { new Rectangle(0, 1078, 1920, 48) }).Bottom, "the bar of the monitor above");
                Equal(1080, Place.Above(screen, screen, new[] { new Rectangle(0, 0, 48, 1080), new Rectangle(1920, 1032, 1920, 48) }).Bottom, "a bar at the side or on another monitor");
            });

            Test("snaps within 80 px of the top and bottom and 170 px of a side, otherwise floats", () =>
            {
                Equal(Edge.Top, Snap(960, 79, one)); Equal(Edge.Float, Snap(960, 80, one));
                Equal(Edge.Bottom, Snap(960, 1001, one)); Equal(Edge.Float, Snap(960, 1000, one));
                Equal(Edge.Left, Snap(169, 500, one)); Equal(Edge.Float, Snap(170, 500, one));
                Equal(Edge.Right, Snap(1751, 500, one)); Equal(Edge.Float, Snap(1750, 500, one));
            });

            Test("in a corner the nearest edge wins, and a side can win beyond 80 px", () =>
            {
                Equal(Edge.Left, Snap(30, 60, one));
                Equal(Edge.Top, Snap(60, 30, one));
                Equal(Edge.Left, Snap(120, 100, one));
            });

            Test("the edge between two monitors does not snap, the outer edges do", () =>
            {
                Equal(Edge.Float, Snap(1900, 500, one, two)); Equal(Edge.Float, Snap(1940, 500, one, two));
                Equal(Edge.Left, Snap(20, 500, one, two)); Equal(Edge.Right, Snap(3820, 500, one, two));
                Equal(Edge.Top, Snap(1940, 20, one, two));
            });

            Test("an edge that two monitors share only partly still snaps along the free part", () =>
            {
                var lower = Mon(1920, 300, 1280, 720);
                Equal(Edge.Right, Snap(1900, 100, one, lower));
                Equal(Edge.Float, Snap(1900, 500, one, lower));
            });

            Test("distances grow with display scaling", () =>
            {
                var sharp = Mon(0, 0, 2880, 1620, true, 1.5f);
                Equal(Edge.Top, Snap(1400, 119, sharp)); Equal(Edge.Float, Snap(1400, 120, sharp));
            });

            Test("a docked notch touches its edge and keeps its centre when it grows", () =>
            {
                var top = new Spot { Edge = Edge.Top, X = 960 };
                Equal(new Rectangle(901, 0, 118, 32), Place.Fit(top, new Size(118, 32), new[] { one }));
                Equal(new Rectangle(788, 0, 344, 192), Place.Fit(top, new Size(344, 192), new[] { one }));
                Equal(new Rectangle(1576, 200, 344, 100), Place.Fit(new Spot { Edge = Edge.Right, Y = 250 }, new Size(344, 100), new[] { one }));
                Equal(new Rectangle(0, 200, 344, 100), Place.Fit(new Spot { Edge = Edge.Left, Y = 250 }, new Size(344, 100), new[] { one }));
            });

            Test("a visible taskbar lifts a notch at the bottom", () =>
            {
                var spot = new Spot { Edge = Edge.Bottom, X = 960 };
                Equal(1080 - 34, Place.Fit(spot, new Size(288, 34), new[] { one }).Y);
                Equal(1032 - 34, Place.Fit(spot, new Size(288, 34), new[] { Mon(0, 0, 1920, 1080, true, 1, 48) }).Y);
            });

            Test("every size stays fully on screen on every edge, with room for the edge curves", () =>
            {
                foreach (Edge edge in Enum.GetValues(typeof(Edge)))
                    foreach (var size in new[] { new Size(32, 32), new Size(118, 32), new Size(344, 192), new Size(344, 900) })
                        foreach (var at in new[] { new Point(0, 0), new Point(1919, 0), new Point(0, 1079), new Point(1919, 1079), new Point(960, 540) })
                        {
                            var r = Place.Fit(new Spot { Corner = new Point(1920, 0), Edge = edge, X = at.X, Y = at.Y }, size, new[] { one, two });
                            bool upright = edge == Edge.Left || edge == Edge.Right, docked = edge != Edge.Float;
                            r.Inflate(docked && !upright ? 16 : 0, docked && upright ? 16 : 0);
                            True(two.Area.Contains(r), edge + " " + size + " at " + at + " gives " + r);
                        }
            });

            Test("without its monitor the notch goes to the top centre of the main one", () =>
            {
                var gone = new Spot { Corner = new Point(1920, 0), Edge = Edge.Right, Y = 700 };
                Equal(new Rectangle(901, 0, 118, 32), Place.Fit(gone, new Size(118, 32), new[] { one }));
            });

            Test("dropping the notch remembers the monitor and the place along the edge", () =>
            {
                var spot = Place.Near(new Point(2500, 10), new[] { one, two });
                Equal(new Point(1920, 0), spot.Corner);
                Equal(580, spot.X);
            });

            Test("a pointer outside every monitor belongs to the nearest one", () =>
            {
                Equal(new Point(1920, 0), Place.Near(new Point(4000, 500), new[] { one, two }).Corner);
            });

            Test("positions are kept per monitor layout, and damaged lines are ignored", () =>
            {
                var p = new Positions();
                p.Set(new[] { one, two }, new Spot { Corner = new Point(1920, 0), Edge = Edge.Right, X = 1900, Y = 300 });
                p.Set(new[] { one }, new Spot { Edge = Edge.Bottom, X = 500, Y = 1070 });
                var again = Positions.Parse("rubbish\n0,0,1920,1080 = \n" + p.ToText() + "\n;;;=1|2|3");
                Equal(Edge.Right, again.Get(new[] { one, two }).Edge);
                Equal(300, again.Get(new[] { two, one }).Y);  // the order of the monitors does not matter
                Equal(Edge.Bottom, again.Get(new[] { one }).Edge);
                var fresh = again.Get(new[] { two });
                Equal(Edge.Top, fresh.Edge); Equal(960, fresh.X);  // a layout never seen before: top centre
            });
        }
    }
}
