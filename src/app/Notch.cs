using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SessionNotifier
{
    /// How the notch behaves: when it opens, where it sits and what a click does. It has no window and no clock:
    /// the window passes on what happens and when, shows Picture at Body, and calls Tick at Due.
    sealed class Notch
    {
        static readonly DateTime Never = DateTime.MaxValue;
        static readonly TimeSpan OpenAfter = TimeSpan.FromMilliseconds(120), CloseAfter = TimeSpan.FromMilliseconds(220);
        static readonly TimeSpan Guard = TimeSpan.FromMilliseconds(600);
        const int DragAfter = 6, StripWidth = 6, PageLines = 11, LineHeight = 19;

        public readonly Sessions Sessions = new Sessions();
        public readonly Limits Limits = new Limits();
        public Action<string, bool> Answered = delegate { };  // a request, and true for Allow
        public Action<string> OpenSession = delegate { };
        public Action<string> Saved = delegate { };           // the remembered places and whether the limits are on, as text

        public bool Visible { get; private set; }
        public bool Hidden { get; private set; }     // by the user, from the tray
        public Mode Mode { get; private set; }
        public Edge Edge { get; private set; }
        public Painter Painter { get; private set; }
        public Picture Picture { get; private set; }
        public Rectangle Body { get; private set; }   // on the screen, as are all other places here
        public Rectangle Strip { get; private set; }  // the edge a dragged notch will snap to
        public bool Dragging { get { return dragged != null; } }
        public DateTime Due { get; private set; }
        public int Version { get; private set; }      // changes when there is something new to paint

        readonly Func<float, Painter> painters;
        readonly Positions positions;
        IList<Monitor> monitors;
        Spot spot, dragged;       // where it belongs, and where it would land while being dragged

        bool open, pinned;        // the list
        bool inside, over;        // the pointer is in the window, and on the notch
        bool stayClosed;          // until the pointer has left the notch
        DateTime openAt = Never, closeAt = Never;

        Point pointer, pressedAt;
        Hit pressed;
        DateTime pressedTime;
        string hover = "", reading = "";  // the area under the pointer, and the request whose text is scrolled
        string answered = "";             // the request that was answered in its alert: the alert says so for a moment
        double textScroll, listScroll;
        int grab;                         // how far below its top the scroll bar's thumb is held
        List<string> order = new List<string>();

        /// Allow and Reject buttons: where each one is, and since when it has been on the screen there.
        Dictionary<string, Tuple<Rectangle, DateTime>> placed = new Dictionary<string, Tuple<Rectangle, DateTime>>();

        public Notch(Func<float, Painter> painters, Positions positions, IList<Monitor> monitors, DateTime now)
        {
            this.painters = painters;
            this.positions = positions;
            SetMonitors(monitors, now);
        }

        // ---- what happens ----

        /// Returns the request, if the message was one and its helper should wait for an answer.
        public Ask Event(IDictionary<string, string> message, DateTime now)
        {
            int known = Sessions.Count;
            var ask = Sessions.Event(message, now);
            Limits.Take(message);
            if (ask != null || Sessions.Count > known) Hidden = false;  // a new request or a new session must be seen
            Update(now);
            return ask;
        }

        public void HelperGone(string askId, bool ranOutOfTime, DateTime now)
        {
            Sessions.HelperGone(askId, ranOutOfTime);
            Update(now);
        }

        public void SetMonitors(IList<Monitor> list, DateTime now)
        {
            monitors = list;
            spot = positions.Get(list);
            if (dragged != null) dragged = Place.Near(pointer, list);
            Update(now);
        }

        public void ToggleHidden(DateTime now)
        {
            Hidden = !Hidden;
            Update(now);
        }

        public void ToggleLimits(DateTime now)
        {
            Limits.On = !Limits.On;
            Save();
            Update(now);
        }

        public void Tick(DateTime now) { Update(now); }

        public void PointerMove(Point p, DateTime now)
        {
            pointer = p;
            inside = true;
            bool far = Distance(p, pressedAt) >= DragAfter * Painter.Scale;
            if (dragged != null || pressed != null && pressed.Action == "head" && far)
            {
                open = pinned = false;
                dragged = Place.Near(p, monitors);
                Update(now);
            }
            else if (Scrolling) FollowPointer(now);
            else if (over != Body.Contains(p) || KeyAt(p) != hover) Update(now);
        }

        public void PointerLeave(DateTime now)
        {
            inside = false;
            Update(now);
        }

        /// "now" is the moment the button was pressed, even if Windows reports it late. The right button only works on the scroll bar.
        public void PointerDown(DateTime now, bool left = true)
        {
            var hit = over ? HitAt(pointer) : null;
            if (!left && (hit == null || hit.Action != "bar")) return;
            pressed = hit;
            pressedAt = pointer;
            pressedTime = now;
            openAt = Never;
            if (!Scrolling) return;
            int inThumb = pointer.Y - Body.Y - Picture.Thumb.Y;
            grab = inThumb >= 0 && inThumb < Picture.Thumb.Height ? inThumb : Picture.Thumb.Height / 2;  // beside it, it jumps to the pointer
            FollowPointer(now);
        }

        bool Scrolling { get { return pressed != null && pressed.Action == "bar"; } }

        /// Scroll to where the scroll bar is held. If another request has taken the place of that one, it has to be read from its own start.
        void FollowPointer(DateTime now)
        {
            if (pressed.Id == reading && Picture.TextMax > 0)
            {
                double way = Picture.Track.Height - Picture.Thumb.Height;
                textScroll = Math.Max(0, Math.Min(1, (pointer.Y - Body.Y - Picture.Track.Y - grab) / way)) * Picture.TextMax;
            }
            Update(now);
        }

        public void PointerUp(DateTime now, bool left = true)
        {
            if (!left && !Scrolling) return;
            var hit = pressed;
            pressed = null;
            if (dragged != null)
            {
                spot = dragged;
                dragged = null;
                stayClosed = true;
                positions.Set(monitors, spot);
                Save();
            }
            else if (hit != null && over && KeyAt(pointer) == hit.Key) Click(hit, now);
            Update(now);
        }

        void Save() { Saved(Limits.Save(positions.ToText())); }

        /// The press was taken away, for example by another window that opened.
        public void PointerCancel(DateTime now)
        {
            if (pressed == null) return;
            pressed = null;
            dragged = null;
            Update(now);
        }

        public void Wheel(int delta, DateTime now)
        {
            double by = -delta / 120.0 * 3 * LineHeight * Painter.Scale;
            if (Mode == Mode.List) listScroll = Math.Max(0, Math.Min(Picture.ListMax, listScroll + by));
            if (Mode == Mode.Alert) textScroll = Math.Max(0, Math.Min(Picture.TextMax, textScroll + by));
            Update(now);
        }

        void Click(Hit hit, DateTime now)
        {
            switch (hit.Action)
            {
                case "head":
                    open = pinned = !pinned;
                    break;
                case "allow":
                case "reject":
                    // It must already have been here for a while when the press began, or the user meant something else.
                    if (pressedTime - placed[hit.Key].Item2 < Guard) break;
                    if (Sessions.Answered(hit.Id, hit.Action == "allow", now) == null) break;
                    if (Mode == Mode.Alert) answered = hit.Id;  // in the list, its row says so
                    Answered(hit.Id, hit.Action == "allow");
                    break;
                case "later":
                    Sessions.Later(hit.Id);
                    break;
                case "dismiss":
                    Sessions.Dismiss(hit.Id);
                    break;
                case "text":
                    textScroll += PageLines * LineHeight * Painter.Scale;
                    break;
                case "row":
                case "open":
                    open = pinned = false;
                    if (hit.Action == "row" && Sessions.Choose(hit.Id)) break;  // its alert opens instead
                    OpenSession(hit.Id);
                    Sessions.Opened(hit.Id);  // a paused session leaves the notch here
                    break;
            }
        }

        /// The finished picture is on the screen. Only now do new or moved buttons begin to wait for their 600 ms.
        public void Painted(DateTime now)
        {
            foreach (string key in placed.Keys.Where(k => placed[k].Item2 == Never).ToList()) placed[key] = Tuple.Create(placed[key].Item1, now);
        }

        // ---- what to show ----

        void Update(DateTime now)
        {
            Track(now);
            Sessions.Tick(now, over);
            if (now >= openAt)
            {
                openAt = Never;
                open = Mode == Mode.Rest;  // an alert that came in the meantime stays
            }
            if (now >= closeAt)
            {
                closeAt = Never;
                open = false;
            }
            var before = Mode;
            Lay(now);
            if (before != Mode.Rest && Mode == Mode.Rest) stayClosed = true;  // do not open again under a resting pointer
            if (Track(now)) Lay(now);  // the notch grew, shrank or moved, so the pointer is now on it or no longer

            Due = new[] { openAt, closeAt, Sessions.Due(over) }.Concat(Limits.Shown(now).Select(l => l.Until)).Min();
            if (Visible && Mode == Mode.List)
                foreach (string id in order)
                {
                    var next = Words.NextAge(Sessions.ById(id).StateSince, now);
                    if (next < Due) Due = next;
                }
        }

        /// Notice whether the pointer is on the notch. Returns true if that changed.
        bool Track(DateTime now)
        {
            bool was = over;
            over = Visible && inside && Body.Contains(pointer);
            if (!over) stayClosed = false;
            if (over == was) return false;
            openAt = over && Mode == Mode.Rest && !stayClosed && pressed == null ? now + OpenAfter : Never;
            closeAt = !over && open && !pinned ? now + CloseAfter : Never;
            return true;
        }

        void Lay(DateTime now)
        {
            bool wasList = Mode == Mode.List;
            Ask ask = Sessions.NextAsk, last = Sessions.JustAnswered;
            if (last != null && last.Id == answered) ask = last;  // first say what was clicked, then go on
            Visible = Sessions.Count > 0 && !Hidden;
            Mode = dragged != null ? Mode.Rest : open ? Mode.List : ask != null || Sessions.JustFinished != null ? Mode.Alert : Mode.Rest;

            var rows = Sessions.Ordered(wasList && over ? order : null);  // rows never move under the pointer by themselves
            order = rows.Select(s => s.Id).ToList();
            if (!wasList) listScroll = 0;
            if (Mode == Mode.List) Sessions.SkipAlert();  // its row already shows that it finished
            if (Mode != Mode.Alert) ask = null;
            if (ask != null && ask.Id != reading)
            {
                reading = ask.Id;
                textScroll = 0;
            }

            var at = dragged == null ? spot : new Spot { Corner = dragged.Corner, Edge = Edge.Float, X = dragged.X, Y = dragged.Y };
            var monitor = Place.Home(at, monitors);
            Edge = at.Edge;
            Painter = painters(monitor.Scale);
            Strip = dragged == null ? Rectangle.Empty : StripAt(dragged.Edge, monitor.Usable, (int)(StripWidth * monitor.Scale));

            var view = new View
            {
                Mode = Mode, Edge = Edge, Pinned = pinned, Now = now, Sessions = Sessions, Rows = rows, Ask = ask, Finished = Sessions.JustFinished,
                Hover = hover, TextScroll = (int)textScroll, ListScroll = (int)listScroll, MaxHeight = monitor.Usable.Height - (int)(80 * monitor.Scale),
                Limits = Limits.Shown(now)
            };
            Picture = Painter.Lay(view);
            Body = Place.Fit(at, Picture.Size, monitors);
            textScroll = Math.Min(textScroll, Picture.TextMax);
            listScroll = Math.Min(listScroll, Picture.ListMax);
            if (ask != null && Visible && (int)textScroll == Picture.TextMax) ask.EndSeen = true;

            string key = Scrolling ? pressed.Key : over ? KeyAt(pointer) : "";
            if (key != hover)
            {
                view.Hover = hover = key;
                Picture = Painter.Lay(view);
            }
            Guarded();
            Version++;
        }

        /// Note where Allow and Reject are now. One that is new or has moved has to wait before it can be clicked.
        void Guarded()
        {
            var before = placed;
            placed = new Dictionary<string, Tuple<Rectangle, DateTime>>();
            foreach (var h in Picture.Hits.Where(h => h.Action == "allow" || h.Action == "reject"))
            {
                var area = new Rectangle(h.Area.Location + (Size)Body.Location, h.Area.Size);
                Tuple<Rectangle, DateTime> old;
                bool same = Visible && before.TryGetValue(h.Key, out old) && old.Item1 == area;
                placed[h.Key] = same ? before[h.Key] : Tuple.Create(area, Never);  // until it has been painted
            }
        }

        Hit HitAt(Point p)
        {
            var inPicture = p - (Size)Body.Location;
            return Picture.Hits.FirstOrDefault(h => h.Area.Contains(inPicture));
        }

        string KeyAt(Point p)
        {
            var hit = HitAt(p);
            return hit == null ? "" : hit.Key;
        }

        static double Distance(Point a, Point b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }

        static Rectangle StripAt(Edge edge, Rectangle u, int width)
        {
            switch (edge)
            {
                case Edge.Top: return new Rectangle(u.Left, u.Top, u.Width, width);
                case Edge.Bottom: return new Rectangle(u.Left, u.Bottom - width, u.Width, width);
                case Edge.Left: return new Rectangle(u.Left, u.Top, width, u.Height);
                case Edge.Right: return new Rectangle(u.Right - width, u.Top, width, u.Height);
                default: return Rectangle.Empty;
            }
        }
    }
}
