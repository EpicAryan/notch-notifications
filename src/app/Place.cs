using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SessionNotifier
{
    enum Edge { Top, Bottom, Left, Right, Float }

    sealed class Monitor
    {
        public Rectangle Area;    // the whole screen
        public Rectangle Usable;  // without a taskbar that is showing
        public bool Main;
        public float Scale = 1;
    }

    /// Where the notch sits: its monitor (by that monitor's corner), the edge, and the notch's
    /// centre measured from the corner.
    sealed class Spot
    {
        public Point Corner;
        public Edge Edge;
        public int X, Y;
    }

    /// Edges, snapping and staying on screen. Only arithmetic, no windows.
    static class Place
    {
        public const int EdgeCurve = 16;

        /// The place for a notch dropped with the pointer at p.
        public static Spot Near(Point p, IList<Monitor> monitors)
        {
            var m = monitors.OrderBy(o => Distance(p, o.Area)).First();
            p = new Point(Clamp(p.X, m.Area.Left, m.Area.Right - 1), Clamp(p.Y, m.Area.Top, m.Area.Bottom - 1));

            var edge = Edge.Float;
            int nearest = int.MaxValue;
            Action<Edge, int, int> consider = (option, distance, limit) =>
            {
                if (distance >= limit * m.Scale || distance >= nearest || Shared(m, option, p, monitors)) return;
                edge = option;
                nearest = distance;
            };
            consider(Edge.Top, p.Y - m.Usable.Top, 80);
            consider(Edge.Bottom, m.Usable.Bottom - p.Y, 80);
            consider(Edge.Left, p.X - m.Usable.Left, 170);
            consider(Edge.Right, m.Usable.Right - p.X, 170);
            return new Spot { Corner = m.Area.Location, Edge = edge, X = p.X - m.Area.X, Y = p.Y - m.Area.Y };
        }

        /// The notch's rectangle on screen, always in full view.
        public static Rectangle Fit(Spot spot, Size size, IList<Monitor> monitors)
        {
            var m = Home(spot, monitors);
            if (m.Area.Location != spot.Corner) spot = TopCentre(m);

            Rectangle u = m.Usable;
            bool acrossEdge = spot.Edge == Edge.Top || spot.Edge == Edge.Bottom;
            bool upright = spot.Edge == Edge.Left || spot.Edge == Edge.Right;
            int curve = (int)Math.Ceiling(EdgeCurve * m.Scale), sideRoom = acrossEdge ? curve : 0, endRoom = upright ? curve : 0;

            int x = Clamp(m.Area.X + spot.X - size.Width / 2, u.Left + sideRoom, u.Right - sideRoom - size.Width);
            int y = Clamp(m.Area.Y + spot.Y - size.Height / 2, u.Top + endRoom, u.Bottom - endRoom - size.Height);
            if (spot.Edge == Edge.Top) y = u.Top;
            if (spot.Edge == Edge.Bottom) y = u.Bottom - size.Height;
            if (spot.Edge == Edge.Left) x = u.Left;
            if (spot.Edge == Edge.Right) x = u.Right - size.Width;
            return new Rectangle(x, y, size.Width, size.Height);
        }

        /// The part of a monitor above any taskbar at its bottom, also one that hides itself and is just sliding in.
        /// A hidden one keeps its last 2 px, which the pointer needs to call it back.
        public static Rectangle Above(Rectangle area, Rectangle usable, IEnumerable<Rectangle> bars)
        {
            foreach (var bar in bars.Select(b => Rectangle.Intersect(b, area)))
                if (bar.Width > bar.Height && bar.Bottom == area.Bottom && bar.Top < usable.Bottom) usable.Height = bar.Top - usable.Top;
            return usable;
        }

        /// The monitor a spot belongs to, or the main one if that monitor is gone.
        public static Monitor Home(Spot spot, IList<Monitor> monitors)
        {
            return monitors.FirstOrDefault(m => m.Area.Location == spot.Corner)
                ?? monitors.FirstOrDefault(m => m.Main) ?? monitors[0];
        }

        public static Spot TopCentre(Monitor m)
        {
            return new Spot { Corner = m.Area.Location, Edge = Edge.Top, X = m.Area.Width / 2 };
        }

        /// True if another monitor continues right behind this edge, level with the pointer.
        static bool Shared(Monitor m, Edge edge, Point p, IEnumerable<Monitor> monitors)
        {
            Point beyond = edge == Edge.Top ? new Point(p.X, m.Area.Top - 1)
                         : edge == Edge.Bottom ? new Point(p.X, m.Area.Bottom)
                         : edge == Edge.Left ? new Point(m.Area.Left - 1, p.Y)
                         : new Point(m.Area.Right, p.Y);
            return monitors.Any(o => o.Area.Contains(beyond));
        }

        static int Distance(Point p, Rectangle r)
        {
            int dx = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right + 1)), dy = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom + 1));
            return dx + dy;
        }

        static int Clamp(int value, int low, int high) { return Math.Max(low, Math.Min(value, Math.Max(low, high))); }
    }

    /// Remembered places, one for each arrangement of monitors. Saved as plain lines of text.
    sealed class Positions
    {
        readonly Dictionary<string, Spot> spots = new Dictionary<string, Spot>();

        public Spot Get(IList<Monitor> monitors)
        {
            Spot spot;
            bool known = spots.TryGetValue(Layout(monitors), out spot) && monitors.Any(m => m.Area.Location == spot.Corner);
            return known ? spot : Place.TopCentre(monitors.FirstOrDefault(m => m.Main) ?? monitors[0]);
        }

        public void Set(IList<Monitor> monitors, Spot spot) { spots[Layout(monitors)] = spot; }

        public string ToText()
        {
            return string.Join("\n", spots.Select(p => p.Key + "=" + p.Value.Corner.X + "|" + p.Value.Corner.Y + "|" + p.Value.Edge + "|" + p.Value.X + "|" + p.Value.Y));
        }

        public static Positions Parse(string text)
        {
            var result = new Positions();
            foreach (string line in text.Split('\n'))
            {
                string[] halves = line.Trim().Split('=');
                string[] v = halves.Length == 2 ? halves[1].Split('|') : new string[0];
                int cornerX, cornerY, x, y;
                Edge edge;
                if (v.Length == 5 && int.TryParse(v[0], out cornerX) && int.TryParse(v[1], out cornerY)
                    && Enum.TryParse(v[2], out edge) && Enum.IsDefined(typeof(Edge), edge)
                    && int.TryParse(v[3], out x) && int.TryParse(v[4], out y))
                    result.spots[halves[0]] = new Spot { Corner = new Point(cornerX, cornerY), Edge = edge, X = x, Y = y };
            }
            return result;
        }

        static string Layout(IEnumerable<Monitor> monitors)
        {
            return string.Join(";", monitors.Select(m => m.Area).OrderBy(a => a.X).ThenBy(a => a.Y)
                                            .Select(a => a.X + "," + a.Y + "," + a.Width + "," + a.Height));
        }
    }
}
