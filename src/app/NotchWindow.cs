using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SessionNotifier
{
    /// The notch on the screen. It passes the pointer, the time and monitor changes on to Notch, and paints what Notch says.
    sealed class NotchWindow : LayeredWindow
    {
        const int WM_SETTINGCHANGE = 0x1A, WM_SETCURSOR = 0x20, WM_DISPLAYCHANGE = 0x7E, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201,
            WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A, WM_CAPTURECHANGED = 0x215, WM_MOUSELEAVE = 0x2A3, WM_DPICHANGED = 0x2E0;
        const double OpeningLasts = 150;  // milliseconds

        readonly Notch notch;
        readonly LayeredWindow shadow = new LayeredWindow("Session Notifier shadow", true), strip = new LayeredWindow("Session Notifier strip", true);
        readonly Timer alarm = new Timer(), frames = new Timer { Interval = 15 };
        readonly Stopwatch opening = new Stopwatch();
        readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        TaskbarWatch watch;
        Rectangle from, shape, shadowOf;  // the body when it began to open or close, now, and when its shadow was painted
        Mode mode;
        int painted = -1;
        bool tracking;

        /// Called after anything that happened, for the tray icon.
        public Action Changed = delegate { };

        public NotchWindow(Notch notch) : base("Session Notifier", false)
        {
            this.notch = notch;
            alarm.Tick += delegate { Do(notch.Tick); };
            frames.Tick += delegate { Draw(); };
        }

        /// Everything that happens goes through here: tell the notch, show the result, and set the alarm for what comes next.
        public void Do(Action<DateTime> what)
        {
            what(DateTime.UtcNow);
            if (notch.Version != painted) Present();

            alarm.Stop();
            if (notch.Due < DateTime.MaxValue)
            {
                alarm.Interval = (int)Math.Max(1, Math.Min(int.MaxValue, Math.Ceiling((notch.Due - DateTime.UtcNow).TotalMilliseconds)));
                alarm.Start();
            }
            Changed();
        }

        void Present()
        {
            painted = notch.Version;
            bool watching = notch.Visible && (notch.Edge == Edge.Bottom || notch.Dragging);
            if (watching != (watch != null)) Watch(watching);
            if (!notch.Visible)
            {
                StopOpening();
                foreach (var w in new[] { this, shadow, strip }) w.Hide();
                return;
            }

            bool wasShown = Shown;
            if (notch.Dragging) StopOpening();
            else if (wasShown && notch.Mode != mode && Screens.Animate)
            {
                from = shape;
                opening.Restart();
                frames.Start();
            }
            Draw();
            if (!wasShown || notch.Mode != mode) OnTop(shadow);
            mode = notch.Mode;
        }

        /// Paint the notch. While it opens or closes, its content is already in its final place and the shape grows or shrinks around it.
        void Draw()
        {
            double t = opening.IsRunning ? opening.ElapsedMilliseconds / OpeningLasts : 1;
            if (t >= 1) StopOpening();
            shape = t >= 1 ? notch.Body : Between(from, notch.Body, 1 - Math.Pow(1 - t, 3));

            var painter = notch.Painter;
            if (shape != shadowOf || !shadow.Shown)
                using (var picture = painter.Shadow(shape.Size)) shadow.Show(picture, shape.Location - new Size(painter.ShadowMargin, painter.ShadowMargin));
            shadowOf = shape;
            using (var picture = painter.Render(notch.Picture, notch.Edge, shape.Size, notch.Body.Location - (Size)shape.Location))
                Show(picture, shape.Location - new Size(painter.Margin, painter.Margin));
            if (t >= 1) notch.Painted(DateTime.UtcNow);

            if (notch.Strip.IsEmpty) strip.Hide();
            else
                using (var picture = new Bitmap(notch.Strip.Width, notch.Strip.Height, PixelFormat.Format32bppPArgb))
                using (var g = Graphics.FromImage(picture))
                {
                    g.Clear(Color.FromArgb(140, Color.White));
                    strip.Show(picture, notch.Strip.Location);
                }
        }

        void StopOpening()
        {
            opening.Reset();
            frames.Stop();
        }

        static Rectangle Between(Rectangle a, Rectangle b, double t)
        {
            Func<int, int, int> mix = (x, y) => (int)Math.Round(x + (y - x) * t);
            return Rectangle.FromLTRB(mix(a.Left, b.Left), mix(a.Top, b.Top), mix(a.Right, b.Right), mix(a.Bottom, b.Bottom));
        }

        void Watch(bool on)
        {
            if (watch != null) watch.Dispose();
            watch = on ? new TaskbarWatch(ReadScreens) : null;
        }

        void ReadScreens() { Do(now => notch.SetMonitors(Screens.All(), now)); }

        protected override void WndProc(ref Message m)
        {
            Point p = Corner + new Size((short)(long)m.LParam, (short)((long)m.LParam >> 16));  // for the mouse messages
            int wheel = (short)((long)m.WParam >> 16);
            bool left = m.Msg == WM_LBUTTONDOWN || m.Msg == WM_LBUTTONUP;
            switch (m.Msg)
            {
                case WM_MOUSEMOVE:
                    TellWhenPointerLeaves();
                    Do(now => notch.PointerMove(p, now));
                    return;
                case WM_LBUTTONDOWN:
                case WM_RBUTTONDOWN:
                    SetCapture(Handle);
                    int late = Math.Max(0, unchecked(Environment.TickCount - GetMessageTime()));  // if Windows was slow
                    Do(now => { notch.PointerMove(p, now); notch.PointerDown(now.AddMilliseconds(-late), left); });
                    return;
                case WM_LBUTTONUP:
                case WM_RBUTTONUP:
                    Do(now => { notch.PointerMove(p, now); notch.PointerUp(now, left); });
                    ReleaseCapture();
                    return;
                case WM_CAPTURECHANGED:
                    Do(notch.PointerCancel);
                    return;
                case WM_MOUSELEAVE:
                    tracking = false;
                    Do(notch.PointerLeave);
                    return;
                case WM_MOUSEWHEEL:
                    Do(now => notch.Wheel(wheel, now));
                    return;
                case WM_SETCURSOR:
                    Cursor.Current = Cursors.Arrow;
                    m.Result = (IntPtr)1;
                    return;
                case WM_DISPLAYCHANGE:
                case WM_SETTINGCHANGE:
                case WM_DPICHANGED:
                    ReadScreens();
                    break;
            }
            if (m.Msg == taskbarCreated)  // Explorer started again
            {
                if (watch != null) Watch(true);
                ReadScreens();
            }
            base.WndProc(ref m);
        }

        void TellWhenPointerLeaves()
        {
            if (tracking) return;
            var ask = new TrackMouse { Size = Marshal.SizeOf(typeof(TrackMouse)), Flags = 2, Window = Handle };  // 2 = when it leaves
            tracking = TrackMouseEvent(ref ask);
        }

        public override void Dispose()
        {
            alarm.Dispose();
            frames.Dispose();
            Watch(false);
            shadow.Dispose();
            strip.Dispose();
            base.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TrackMouse { public int Size, Flags; public IntPtr Window; public int HoverTime; }

        [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TrackMouse ask);
        [DllImport("user32.dll")] static extern int GetMessageTime();
        [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr window);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    }
}
