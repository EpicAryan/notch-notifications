using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SessionNotifier
{
    enum Mode { Rest, List, Alert }

    /// What to show. The painter only reads it.
    sealed class View
    {
        public Mode Mode;
        public Edge Edge;
        public bool Pinned;
        public DateTime Now;
        public Sessions Sessions;
        public List<Session> Rows;          // in the order to show
        public Ask Ask;                     // the request in the alert
        public Session Finished;            // or the session in a finished alert
        public string Hover = "";           // key of the area under the pointer
        public int TextScroll, ListScroll;  // in pixels
        public int MaxHeight = int.MaxValue;
        public List<Limit> Limits = new List<Limit>();  // of the plan, if they are to be shown
    }

    /// A part of the picture that reacts to the pointer, measured from the picture's corner.
    sealed class Hit
    {
        public string Action, Id;
        public Rectangle Area;
        public string Key { get { return Action + ":" + Id; } }
    }

    /// A laid-out state or a part of one: its size, what reacts, and the strokes that paint it.
    sealed class Picture
    {
        public Size Size;
        public readonly List<Hit> Hits = new List<Hit>();
        public readonly List<Action<Graphics>> Strokes = new List<Action<Graphics>>();
        public readonly List<string> Words = new List<string>();  // all it says, apart from commands
        public int TextMax, ListMax;     // how far the command and the list can scroll
        public Rectangle Track, Thumb;  // the scroll bar beside a long command
    }

    /// Lays out and paints every state. All sizes are for 100% scaling.
    sealed class Painter : IDisposable
    {
        const int Wide = 344, Inner = 312, AlertLines = 12, RowLines = 4, MostMarks = 6, BarRoom = 10;

        static readonly Color Surface = Hex(0x101214), Box = Hex(0x24282C), BoxHover = Hex(0x30353A), RowHover = Hex(0x1E2226),
            Ink = Hex(0xF3F4F5), Faint = Hex(0xA9AFB5), Orange = Hex(0xFF9F45), OrangeInk = Hex(0xFFB066), Blue = Hex(0x6CB2FF), Grey = Hex(0x6D747A), Filled = Hex(0xC9CED2);

        readonly float scale;
        readonly Font text, strong, small, code;
        readonly StringFormat format = new StringFormat(StringFormat.GenericTypographic);
        readonly Graphics ruler = Graphics.FromImage(new Bitmap(1, 1));
        readonly Dictionary<Font, Dictionary<string, float>> widths = new Dictionary<Font, Dictionary<string, float>>();
        readonly ConditionalWeakTable<Ask, List<Line>> alertLines = new ConditionalWeakTable<Ask, List<Line>>(), longLines = new ConditionalWeakTable<Ask, List<Line>>(), rowLines = new ConditionalWeakTable<Ask, List<Line>>();

        public Painter(float scale)
        {
            this.scale = scale;
            text = Pick(13, "Segoe UI Variable Text", "Segoe UI");
            strong = Pick(13, "Segoe UI Variable Text Semibold", "Segoe UI Semibold");
            small = Pick(12, "Segoe UI Variable Text", "Segoe UI");
            code = Pick(13, "Cascadia Mono", "Consolas");
            format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            ruler.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        public float Scale { get { return scale; } }

        /// Empty space around the body, in which the edge curves are drawn.
        public int Margin { get { return S(Place.EdgeCurve); } }

        public Picture Lay(View v)
        {
            if (v.Mode == Mode.Rest) return Rest(v);

            var whole = new Picture();
            var head = v.Mode == Mode.List ? ListHead(v) : AlertHead(v);
            int room = Math.Max(S(120), v.MaxHeight - head.Size.Height), scroll = 0;
            Picture body;
            if (v.Mode == Mode.List)
            {
                body = Rows(v, 0, int.MaxValue);
                if (body.Size.Height > room)
                {
                    whole.ListMax = body.Size.Height - room;
                    scroll = Math.Max(0, Math.Min(v.ListScroll, whole.ListMax));
                    body = Rows(v, scroll, scroll + room);
                }
            }
            else body = v.Ask == null ? FinishedBody(v) : v.Ask.CanAnswer ? PermissionBody(v, whole) : WaitingBody(v);

            int shown = Math.Min(room, body.Size.Height);
            bool upwards = v.Edge == Edge.Bottom;  // the header stays next to the screen edge
            whole.Size = new Size(S(Wide), head.Size.Height + shown);
            if (upwards && v.Mode == Mode.Alert) scroll = -S(12);  // the wide margin belongs at the rounded end
            Put(whole, body, upwards ? 0 : head.Size.Height, shown, scroll);
            Put(whole, head, upwards ? shown : 0, head.Size.Height, 0);
            return whole;
        }

        // ---- at rest ----

        Picture Rest(View v)
        {
            var p = new Picture();
            bool side = v.Edge == Edge.Left || v.Edge == Edge.Right;
            var first = v.Rows.FirstOrDefault(s => s.State == State.NeedsYou);
            int waiting = v.Rows.Count(s => s.State == State.NeedsYou);
            var others = v.Rows.Where(s => s != first).Select(s => s.State).ToList();
            string rest = others.Count > MostMarks ? "+" + (others.Count - MostMarks) : "";
            var tight = v.Limits.Where(l => l.Tight).OrderByDescending(l => l.Used).FirstOrDefault();
            string limit = tight == null ? "" : (side ? "" : tight.Short + " ") + tight.Used + "%";

            if (side && first == null)
            {
                int y = S(14);
                foreach (var state in others.Take(MostMarks)) { Mark(p, state, S(9), y); y += S(24); }
                if (rest != "") { Write(p, rest, small, Faint, (S(32) - Width(rest, small)) / 2, y, S(14)); y += S(24); }
                if (limit != "") { Write(p, limit, small, OrangeInk, (S(32) - Width(limit, small)) / 2, y, S(14)); y += S(24); }
                p.Size = new Size(S(32), y - S(10) + S(14));
            }
            else
            {
                int height = S(first == null ? 32 : side ? 36 : 34);
                float x = S(side ? 12 : 16);
                if (first != null)
                {
                    Mark(p, State.NeedsYou, x, (height - S(14)) / 2);
                    string title = Cut(first.Name, strong, S(200)) + (side ? "" : " needs you") + (waiting > 1 ? " +" + (waiting - 1) : "");
                    x += S(24);
                    Write(p, title, strong, Ink, x, 0, height);
                    x += Width(title, strong) + S(14);
                }
                if (!side)
                {
                    foreach (var state in others.Take(MostMarks)) { Mark(p, state, x, (height - S(14)) / 2); x += S(24); }
                    if (rest != "") { Write(p, rest, small, Faint, x, 0, height); x += Width(rest, small) + S(10); }
                    if (limit != "") { Write(p, limit, small, OrangeInk, x, 0, height); x += Width(limit, small) + S(10); }
                    x += S(6);
                }
                p.Size = new Size((int)Math.Round(x), height);
            }
            p.Hits.Add(new Hit { Action = "head", Id = "", Area = new Rectangle(Point.Empty, p.Size) });
            return p;
        }

        // ---- headers ----

        Picture ListHead(View v)
        {
            var p = Head();
            string pin = v.Pinned ? "Pinned" : "Click to pin";
            Write(p, Words.Headline(v.Rows.Count(s => s.State == State.NeedsYou), v.Rows.Count), strong, Ink, S(16), 0, S(38));
            Write(p, pin, small, Faint, S(Wide - 16) - Width(pin, small), 0, S(38));
            return p;
        }

        Picture AlertHead(View v)
        {
            var p = Head();
            var s = Subject(v);
            string verb = Words.Title(v.Ask, s), title = Cut(s.Name, strong, S(Wide - 56) - Width(verb, strong)) + verb;
            Mark(p, v.Ask == null ? State.Finished : v.Ask.Allowed != null ? s.State : State.NeedsYou, S(16), S(12));
            Write(p, title, strong, Ink, S(40), 0, S(38));
            float x = S(40) + Width(title, strong) + S(14);
            foreach (var other in v.Rows.Where(o => o != s).Take(MostMarks))
            {
                if (x + S(14) > S(Wide - 16)) break;
                Mark(p, other.State, x, S(12));
                x += S(24);
            }
            return p;
        }

        Picture Head()
        {
            var p = new Picture { Size = new Size(S(Wide), S(38)) };
            p.Hits.Add(new Hit { Action = "head", Id = "", Area = new Rectangle(Point.Empty, p.Size) });
            return p;
        }

        // ---- alerts ----

        Picture PermissionBody(View v, Picture whole)
        {
            var p = new Picture();
            var s = Subject(v);
            int y = What(p, v, S(2));
            var lines = Lines(alertLines, v.Ask, Inner);
            if (lines.Count > AlertLines) lines = Lines(longLines, v.Ask, Inner - BarRoom);  // beside the scroll bar
            whole.TextMax = Math.Max(0, lines.Count - AlertLines) * S(19);
            int scroll = Math.Max(0, Math.Min(v.TextScroll, whole.TextMax));
            bool seen = scroll == whole.TextMax || v.Ask.EndSeen;

            var box = new Rectangle(S(16), y, S(Inner), CodeBox(p, lines, S(16), y, S(Inner), AlertLines, scroll));
            y = box.Bottom;
            if (whole.TextMax > 0)
            {
                ScrollBar(p, v, box, lines.Count, (double)scroll / whole.TextMax);
                p.Hits.Add(new Hit { Action = "text", Id = v.Ask.Id, Area = box });
                if (v.Ask.Allowed == null) Write(p, seen ? "You have seen the whole command" : "Scroll to the end to turn on Allow", small, Faint, S(16), y + S(6), S(15));
                y += S(21);
            }
            y = Effect(p, v.Ask, S(16), y, S(Inner)) + S(10);
            Answers(p, v, v.Ask, S(16), y, S(Inner), seen);
            y += S(36 + 6);
            Link(p, v, "open", s.Id, "Open session", S(16), y);
            if (v.Ask.Allowed == null) Link(p, v, "later", v.Ask.Id, "Later", S(Wide - 16) - Width("Later", small), y);
            p.Size = new Size(S(Wide), y + S(28 + 14));
            return p;
        }

        /// A question, a plan, or a request whose helper ran out of time: it has to be answered in the session.
        Picture WaitingBody(View v)
        {
            var p = new Picture();
            var s = Subject(v);
            int y = S(2);
            if (v.Ask.Kind == AskKind.TimedOut)
            {
                y = What(p, v, y);
                var lines = Lines(alertLines, v.Ask, Inner);
                y += CodeBox(p, lines, S(16), y, S(Inner), RowLines, 0) + S(8);
                string cut = lines.Count > RowLines ? "The first " + RowLines + " of " + lines.Count + " lines. " : "";
                Write(p, cut + "Answer it in " + (string.IsNullOrEmpty(s.Client) ? "the session" : s.Client), text, Ink, S(16), y, S(19));
                y += S(19);
            }
            else
            {
                y = Paragraph(p, v.Ask.Text, S(16), y, S(Inner), 4);
                Write(p, Cut(Words.Where(s), small, S(Inner)), small, Faint, S(16), y + S(3), S(15));
                y += S(18);
            }
            return Choice(p, v, y + S(12), s.Id, "later", v.Ask.Id, "Later");
        }

        Picture FinishedBody(View v)
        {
            var p = new Picture();
            var s = Subject(v);
            int y = string.IsNullOrEmpty(s.Summary) ? S(2) : Paragraph(p, s.Summary, S(16), S(2), S(Inner), 1);
            Write(p, Cut(Words.Where(s), small, S(Inner)), small, Faint, S(16), y + S(3), S(15));
            return Choice(p, v, y + S(18 + 12), s.Id, "dismiss", s.Id, "Dismiss");
        }

        /// The small line that says who wants what, and the last prompt when another session has the same name.
        int What(Picture p, View v, int y)
        {
            var s = Subject(v);
            string hint = v.Sessions.Hint(s);
            if (hint != "")
            {
                Write(p, Cut("“" + Safe(hint) + "”", small, S(Inner)), small, Faint, S(16), y, S(15));
                y += S(18);
            }
            Write(p, Cut(Words.Where(s) + " " + Words.Wants(v.Ask.Tool), small, S(Inner)), small, Faint, S(16), y, S(15));
            return y + S(15 + 8);
        }

        /// Ordinary words, cut after a number of lines. Never used for commands.
        int Paragraph(Picture p, string words, int x, int y, int width, int most)
        {
            var lines = TextLayout.Wrap(Safe(words).Replace('\n', ' '), width, 0, e => ElementWidth(e, text));
            for (int i = 0; i < lines.Count && i < most; i++, y += S(19))
                Write(p, i == most - 1 && lines.Count > most ? Cut(lines[i].Text + lines[i + 1].Text, text, width) : lines[i].Text, text, Ink, x, y, S(19));
            return y;
        }

        /// What the command would change, if that is known.
        int Effect(Picture p, Ask a, int x, int y, int width)
        {
            return string.IsNullOrEmpty(a.Effect) ? y : Paragraph(p, a.Effect, x, y + S(8), width, 3);
        }

        Picture Choice(Picture p, View v, int y, string sessionId, string action, string id, string label)
        {
            int half = (S(Inner) - S(8)) / 2;
            Button(p, v, "open", sessionId, "Open session", true, true, S(16), y, half);
            Button(p, v, action, id, label, false, true, S(16) + S(Inner) - half, y, half);
            p.Size = new Size(S(Wide), y + S(36 + 14));
            return p;
        }

        // ---- the open list ----

        /// All rows, and the limits below them. "from" and "to" are the heights between which the list is visible.
        Picture Rows(View v, int from, int to)
        {
            var p = new Picture();
            int y = 0;
            foreach (var s in v.Rows)
            {
                var hit = new Hit { Action = "row", Id = s.Id, Area = new Rectangle(S(6), y, S(332), S(52)) };
                var dismiss = new Hit { Action = "dismiss", Id = s.Id };
                bool hover = v.Hover == hit.Key || v.Hover == dismiss.Key, canDismiss = hover && s.State == State.Finished;
                string label = canDismiss ? "Dismiss" : Words.StateOf(s) + ", " + Words.Age(v.Now - s.StateSince), hint = v.Sessions.Hint(s);
                float right = S(328) - Width(label, small), room = right - S(12) - S(42);

                dismiss.Area = new Rectangle((int)right - S(8), y, (int)Width(label, small) + S(16), S(52));
                if (canDismiss) p.Hits.Add(dismiss);  // before its row, because it lies on it
                p.Hits.Add(hit);
                if (hover) Fill(p, hit.Area, 9, RowHover);
                Mark(p, s.State, S(16), y + S(19));
                Write(p, label, small, s.State == State.NeedsYou ? OrangeInk : s.State == State.Finished && v.Hover != hit.Key ? Ink : Faint, right, y, S(52));
                Write(p, Cut(s.Name, strong, room), strong, Ink, S(42), y + S(10), S(16));
                Write(p, Cut(Words.Where(s) + (hint == "" ? "" : " · " + hint), small, room), small, Faint, S(42), y + S(28), S(15));
                y += S(52);
                if (s.Answered != null) y = RowAsk(p, v, s.Answered, y, from, to);
                foreach (var a in s.Asks.OrderBy(a => a.Since)) y = RowAsk(p, v, a, y, from, to);
            }
            if (v.Limits.Count > 0) y = Bars(p, v.Limits, y + S(6));
            p.Size = new Size(S(Wide), y + S(6));
            return p;
        }

        /// How much of each limit of the plan is used, below a thin line.
        int Bars(Picture p, List<Limit> limits, int line)
        {
            int y = line + S(13);
            p.Strokes.Add(g => g.FillRectangle(Brush(Box), S(16), line, S(Inner), S(1)));
            foreach (var l in limits)
            {
                string used = l.Used + "%";
                var track = new RectangleF(S(130), y + S(6), S(156), S(4));
                Write(p, l.Name, small, Faint, S(16), y, S(15));
                Fill(p, track, 2, Box);
                if (l.Used > 0) Fill(p, new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * l.Used / 100), track.Height), 2, l.Tight ? Orange : Filled);
                Write(p, used, small, l.Tight ? OrangeInk : Ink, S(328) - Width(used, small), y, S(15));
                y += S(24);
            }
            return y - S(1);
        }

        int RowAsk(Picture p, View v, Ask a, int y, int from, int to)
        {
            int x = S(42), w = S(286), top = y;
            if (!a.CanAnswer)
            {
                string words = a.Kind == AskKind.Question ? a.Text : a.Kind == AskKind.Plan ? "Has a plan to approve" : "Answer it in the session";
                Write(p, Cut(words, text, w), text, Faint, x, y - S(4), S(19));
                return y + S(19 + 6);
            }
            var lines = Lines(rowLines, a, 286);
            bool whole = lines.Count <= RowLines;
            string wants = Words.Wants(a.Tool);
            if (wants != "wants to run")  // a path alone does not say whether it is read or edited
            {
                Write(p, "W" + wants.Substring(1), small, Faint, x, y - S(4), S(15));
                y += S(17);
            }
            y += CodeBox(p, lines, x, y, w, RowLines, 0);
            if (!whole)
            {
                if (a.Allowed == null) Write(p, "Click the name to read all " + lines.Count + " lines", small, Faint, x, y + S(4), S(15));
                y += S(19);
            }
            y = Effect(p, a, x, y, w) + S(8);
            bool inView = top >= from && y + S(36) <= to;  // never allow a command that is scrolled out of sight
            Answers(p, v, a, x, y, w, whole && inView);
            return y + S(36 + 10);
        }

        // ---- pieces ----

        /// Reject is left and Allow right, as in Claude's own prompt. After a click, a bar in their place says which it was.
        void Answers(Picture p, View v, Ask a, int x, int y, int w, bool canAllow)
        {
            int half = (w - S(8)) / 2;
            var both = new Rectangle(x, y, w, S(36));
            if (a.Allowed == true) Plate(p, both, "Allowed", Ink, Surface);
            else if (a.Allowed == false) Plate(p, both, "Rejected", Box, Ink);
            else
            {
                Button(p, v, "reject", a.Id, "Reject", false, true, x, y, half);
                Button(p, v, "allow", a.Id, "Allow", true, canAllow, x + w - half, y, half);
            }
        }

        void Button(Picture p, View v, string action, string id, string label, bool primary, bool on, int x, int y, int w)
        {
            var hit = new Hit { Action = action, Id = id, Area = new Rectangle(x, y, w, S(36)) };
            bool hover = on && v.Hover == hit.Key;
            Plate(p, hit.Area, label, primary && on ? (hover ? Color.White : Ink) : hover ? BoxHover : Box, !on ? Grey : primary ? Surface : Ink);
            if (on) p.Hits.Add(hit);
        }

        void Plate(Picture p, Rectangle area, string label, Color fill, Color ink)
        {
            Fill(p, area, 8, fill);
            Write(p, label, strong, ink, area.X + (area.Width - Width(label, strong)) / 2, area.Y, area.Height);
        }

        void Link(Picture p, View v, string action, string id, string label, float x, int y)
        {
            var hit = new Hit { Action = action, Id = id, Area = new Rectangle((int)x - S(4), y, (int)Width(label, small) + S(8), S(28)) };
            Write(p, label, small, v.Hover == hit.Key ? Ink : Faint, x, y, S(28));
            p.Hits.Add(hit);
        }

        /// The command box with up to "most" lines. Returns its height.
        int CodeBox(Picture p, List<Line> lines, int x, int y, int w, int most, int scroll)
        {
            int line = S(19), shown = Math.Min(lines.Count, most), height = shown * line + S(16);
            int right = x + w - S(14) - (most == AlertLines && lines.Count > most ? S(BarRoom) : 0);
            Fill(p, new Rectangle(x, y, w, height), 7, Box);
            p.Strokes.Add(g =>
            {
                var state = g.Save();
                g.SetClip(new Rectangle(x, y + S(8), w, shown * line), CombineMode.Intersect);
                for (int i = scroll / line; i < lines.Count && i * line - scroll < shown * line; i++)
                    CodeLine(g, lines[i], x + S(10), y + S(8) + i * line - scroll, right);
                g.Restore(state);
            });
            return height;
        }

        /// The scroll bar of a long command. "at" is 0 at the start and 1 at the end. It can be grabbed in a strip much wider than itself.
        void ScrollBar(Picture p, View v, Rectangle box, int lines, double at)
        {
            var grab = new Hit { Action = "bar", Id = v.Ask.Id, Area = new Rectangle(box.Right - S(18), box.Y, S(28), box.Height) };
            p.Track = p.Thumb = new Rectangle(box.Right - S(10), box.Y + S(4), S(6), box.Height - S(8));
            p.Thumb.Height = Math.Max(S(32), p.Track.Height * AlertLines / lines);
            p.Thumb.Y += (int)Math.Round((p.Track.Height - p.Thumb.Height) * at);
            Fill(p, p.Track, 3, Surface);
            Fill(p, p.Thumb, 3, v.Hover == grab.Key ? Faint : Grey);
            p.Hits.Add(grab);  // before the text, because it lies on it
        }

        /// Characters are placed one by one where they were measured, so nothing can be reordered or run out of the box.
        void CodeLine(Graphics g, Line line, float x, int y, int right)
        {
            float top = y + (S(19) - code.GetHeight()) / 2;
            if (line.Continues) x += 2 * ElementWidth(" ", code);
            foreach (string e in TextLayout.Elements(line.Text))
            {
                if (e != " ") g.DrawString(e, code, Brush(Ink), x, top, format);
                x += ElementWidth(e, code);
            }
            if (line.WordGoesOn) g.DrawString("\u21A9", small, Brush(Grey), right, top, format);
        }

        List<Line> Lines(ConditionalWeakTable<Ask, List<Line>> known, Ask a, int width)
        {
            return known.GetValue(a, _ => TextLayout.Wrap(PlainText.Visible(a.Text ?? ""), S(width - 24), 2 * ElementWidth(" ", code), e => ElementWidth(e, code)));
        }

        void Mark(Picture p, State state, float x, float y)
        {
            p.Strokes.Add(g =>
            {
                float u = scale, cx = x + 7 * u, cy = y + 7 * u;
                if (state == State.NeedsYou) g.FillEllipse(Brush(Orange), cx - 6.5f * u, cy - 6.5f * u, 13 * u, 13 * u);
                else if (state == State.Idle) g.FillEllipse(Brush(Grey), cx - 2 * u, cy - 2 * u, 4 * u, 4 * u);
                else
                    using (var pen = new Pen(state == State.Working ? Blue : Ink, 2 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        if (state == State.Working) g.DrawEllipse(pen, cx - 4.5f * u, cy - 4.5f * u, 9 * u, 9 * u);
                        else g.DrawLines(pen, new[] { new PointF(x + 3 * u, y + 7.3f * u), new PointF(x + 6 * u, y + 10.2f * u), new PointF(x + 11.2f * u, y + 4.2f * u) });
                    }
            });
        }

        void Write(Picture p, string words, Font font, Color color, float x, float y, float height)
        {
            float top = y + (height - font.GetHeight()) / 2;
            p.Words.Add(words);
            p.Strokes.Add(g => g.DrawString(words, font, Brush(color), x, top, format));
        }

        void Fill(Picture p, RectangleF area, float radius, Color color)
        {
            p.Strokes.Add(g =>
            {
                float d = 2 * radius * scale;
                using (var path = new GraphicsPath())
                {
                    path.AddArc(area.X, area.Y, d, d, 180, 90);
                    path.AddArc(area.Right - d, area.Y, d, d, 270, 90);
                    path.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
                    path.AddArc(area.X, area.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    g.FillPath(Brush(color), path);
                }
            });
        }

        /// Add a part to the picture at height y, showing "height" pixels of it from "scroll" on.
        static void Put(Picture whole, Picture part, int y, int height, int scroll)
        {
            var window = new Rectangle(0, y, whole.Size.Width, height);
            whole.Strokes.Add(g =>
            {
                var state = g.Save();
                g.SetClip(window, CombineMode.Intersect);
                g.TranslateTransform(0, y - scroll);
                foreach (var stroke in part.Strokes) stroke(g);
                g.Restore(state);
            });
            whole.Words.AddRange(part.Words);
            if (!part.Thumb.IsEmpty)
            {
                whole.Track = part.Track; whole.Track.Offset(0, y - scroll);
                whole.Thumb = part.Thumb; whole.Thumb.Offset(0, y - scroll);
            }
            foreach (var h in part.Hits)
            {
                var area = h.Area;
                area.Offset(0, y - scroll);
                area.Intersect(window);
                if (area.Width > 0 && area.Height > 0) whole.Hits.Add(new Hit { Action = h.Action, Id = h.Id, Area = area });
            }
        }

        // ---- painting ----

        public Bitmap Render(Picture p, Edge edge) { return Render(p, edge, p.Size, Point.Empty); }

        /// The picture inside a shape, which starts at (Margin, Margin). While the notch opens or closes, the shape has
        /// another size than the picture, and the picture's corner is at "content" in it.
        public Bitmap Render(Picture p, Edge edge, Size shape, Point content)
        {
            var image = new Bitmap(shape.Width + 2 * Margin, shape.Height + 2 * Margin, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(image))
            using (var outline = Outline(edge, shape))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.TranslateTransform(Margin, Margin);
                g.FillPath(Brush(Surface), outline);
                if (shape != p.Size) g.SetClip(outline);
                g.TranslateTransform(content.X, content.Y);
                foreach (var stroke in p.Strokes) stroke(g);
            }
            return image;
        }

        /// Rounded away from the screen edge, with a curve outwards on both sides where it meets the edge.
        GraphicsPath Outline(Edge edge, Size size)
        {
            var path = new GraphicsPath();
            float r = 16 * scale, d = 2 * r;
            if (edge == Edge.Float)
            {
                path.AddArc(0, 0, d, d, 180, 90);
                path.AddArc(size.Width - d, 0, d, d, 270, 90);
                path.AddArc(size.Width - d, size.Height - d, d, d, 0, 90);
                path.AddArc(0, size.Height - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
            // Drawn as if at the top edge, then turned into place.
            bool upright = edge == Edge.Left || edge == Edge.Right;
            float along = upright ? size.Height : size.Width, deep = upright ? size.Width : size.Height, k = .45f * r;
            path.AddBezier(along + r, 0, along + k, 0, along, k, along, r);
            path.AddArc(along - d, deep - d, d, d, 0, 90);
            path.AddArc(0, deep - d, d, d, 90, 90);
            path.AddBezier(0, r, 0, k, -k, 0, -r, 0);
            path.CloseFigure();
            using (var turn = edge == Edge.Top ? new Matrix() : edge == Edge.Bottom ? new Matrix(1, 0, 0, -1, 0, size.Height)
                            : edge == Edge.Left ? new Matrix(0, 1, 1, 0, 0, 0) : new Matrix(0, 1, -1, 0, size.Width, 0))
                path.Transform(turn);
            return path;
        }

        public int ShadowMargin { get { return S(40); } }

        /// The soft shadow below the body. A blurred rectangle is the product of two one-way blurs, so this is quick.
        public Bitmap Shadow(Size body)
        {
            int m = ShadowMargin, w = body.Width + 2 * m, h = body.Height + 2 * m;
            double[] across = Blur(w, m, m + body.Width), down = Blur(h, m + 8 * scale, m + 8 * scale + body.Height);
            var pixels = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double a = .34 * across[x] * down[y];
                    pixels[y * w + x] = (int)(a * 255) << 24 | (int)(a * 8) << 16 | (int)(a * 22) << 8 | (int)(a * 22);
                }
            var image = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            image.UnlockBits(data);
            return image;
        }

        double[] Blur(int length, double from, double to)
        {
            Func<double, double> step = x => 1 / (1 + Math.Exp(-1.7 * x / (13 * scale)));  // close to a Gaussian edge
            return Enumerable.Range(0, length).Select(i => step(i + .5 - from) - step(i + .5 - to)).ToArray();
        }

        // ---- small helpers ----

        static Session Subject(View v) { return v.Ask != null ? v.Sessions.ById(v.Ask.SessionId) : v.Finished; }

        int S(double size) { return (int)Math.Round(size * scale); }

        static string Safe(string s) { return PlainText.Visible(s ?? ""); }

        string Cut(string s, Font font, float width) { return TextLayout.Cut(Safe(s), width, e => ElementWidth(e, font)); }

        float Width(string s, Font font) { return ruler.MeasureString(s, font, PointF.Empty, format).Width; }

        float ElementWidth(string e, Font font)
        {
            Dictionary<string, float> known;
            if (!widths.TryGetValue(font, out known)) widths[font] = known = new Dictionary<string, float>();
            float width;
            if (known.TryGetValue(e, out width)) return width;
            if (known.Count > 3000) known.Clear();
            return known[e] = Width(e, font);
        }

        Font Pick(float size, params string[] names)
        {
            foreach (string name in names)
            {
                var font = new Font(name, size * scale, GraphicsUnit.Pixel);
                if (font.Name == name) return font;
                font.Dispose();
            }
            return new Font(FontFamily.GenericSansSerif, size * scale, GraphicsUnit.Pixel);
        }

        static Color Hex(int rgb) { return Color.FromArgb(255, rgb >> 16, rgb >> 8 & 255, rgb & 255); }

        static readonly Dictionary<Color, SolidBrush> Brushes = new Dictionary<Color, SolidBrush>();

        static SolidBrush Brush(Color c)
        {
            SolidBrush brush;
            if (!Brushes.TryGetValue(c, out brush)) Brushes[c] = brush = new SolidBrush(c);
            return brush;
        }

        public void Dispose()
        {
            foreach (var o in new IDisposable[] { text, strong, small, code, format, ruler }) o.Dispose();
        }
    }
}
