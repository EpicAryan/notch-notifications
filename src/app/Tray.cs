using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SessionNotifier
{
    /// The icon beside the clock. It says whether something waits. Its menu shows or hides the notch and the limits, lets it start with Windows, and quits.
    sealed class Tray : IDisposable
    {
        readonly NotifyIcon icon = new NotifyIcon();
        readonly Icon calm = Draw(Color.FromArgb(0x6C, 0xB2, 0xFF)), waiting = Draw(Color.FromArgb(0xFF, 0x9F, 0x45));
        readonly MenuItem toggle = new MenuItem(), start = new MenuItem("Start with Windows"), limits = new MenuItem("Show limits");

        public ContextMenu Menu { get { return icon.ContextMenu; } }

        /// Tell the user that something went wrong. Not with a Windows notification, because those can be switched off,
        /// and not with the MessageBox of WinForms, because the notch would not react to clicks while it is open.
        public Action<string> Say = text => ShowMessage(IntPtr.Zero, text, "Session Notifier", WarningOnTop);

        /// Are the limits of the plan shown, and what a click on their entry does.
        public Func<bool> LimitsOn = () => false;
        public Action ToggleLimits = delegate { };

        public Tray(Action toggleHidden, Startup startup, Action quit)
        {
            toggle.Click += delegate { toggleHidden(); };
            start.Click += delegate
            {
                if (!startup.Set(!start.Checked)) Say("Windows did not accept the change. A security program may have blocked it.");
            };
            limits.Click += delegate { ToggleLimits(); };
            icon.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left && toggle.Enabled) toggleHidden(); };
            icon.ContextMenu = new ContextMenu(new[] { toggle, start, limits, new MenuItem("Quit", delegate { quit(); }) });
            icon.ContextMenu.Popup += delegate { limits.Checked = LimitsOn(); };
            icon.ContextMenu.Popup += delegate { start.Checked = startup.On; };  // it can also be changed in Windows' settings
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

        const int WarningOnTop = 0x40030;
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")] static extern int ShowMessage(IntPtr owner, string text, string title, int kind);
    }
}
