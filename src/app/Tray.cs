using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SessionNotifier
{
    /// The icon beside the clock. It says whether something waits, shows or hides the notch, and quits.
    sealed class Tray : IDisposable
    {
        readonly NotifyIcon icon = new NotifyIcon();
        readonly Icon calm = Draw(Color.FromArgb(0x6C, 0xB2, 0xFF)), waiting = Draw(Color.FromArgb(0xFF, 0x9F, 0x45));
        readonly MenuItem toggle = new MenuItem();

        public Tray(Action toggleHidden, Action quit)
        {
            toggle.Click += delegate { toggleHidden(); };
            icon.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left && toggle.Enabled) toggleHidden(); };
            icon.ContextMenu = new ContextMenu(new[] { toggle, new MenuItem("Quit", delegate { quit(); }) });
        }

        public void Show(int waitingSessions, int sessions, bool hidden)
        {
            toggle.Enabled = sessions > 0;
            toggle.Text = sessions == 0 ? "No sessions" : hidden ? "Show the notch" : "Hide the notch";
            string text = Words.Tray(waitingSessions);
            if (icon.Text == text && icon.Visible) return;
            icon.Text = text;
            icon.Icon = waitingSessions > 0 ? waiting : calm;
            icon.Visible = true;
        }

        /// A small notch with two dots, as in the design. Its drawing there is 22 units wide.
        static Icon Draw(Color dot)
        {
            Size size = SystemInformation.SmallIconSize;
            using (var picture = new Bitmap(size.Width, size.Height))
            using (var g = Graphics.FromImage(picture))
            using (var body = new Pen(Color.FromArgb(0x10, 0x12, 0x14), 14) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var brush = new SolidBrush(dot))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size.Width / 22f, size.Height / 22f);
                g.DrawLine(body, 8, 11, 14, 11);
                g.FillEllipse(Brushes.WhiteSmoke, 5, 9, 4, 4);
                g.FillEllipse(brush, 11.7f, 8.2f, 5.6f, 5.6f);
                return Icon.FromHandle(picture.GetHicon());
            }
        }

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
