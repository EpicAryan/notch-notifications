using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SessionNotifier
{
    /// A window that shows one picture with soft edges. It stays above other windows and never takes the keyboard focus.
    class LayeredWindow : NativeWindow, IDisposable
    {
        const int Popup = unchecked((int)0x80000000);
        const int Topmost = 0x8, ClickThrough = 0x20, ToolWindow = 0x80, Layered = 0x80000, NoActivate = 0x8000000;
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, ShowNoActivate = 4, HideWindow = 0, UsePictureAlpha = 2;

        public Point Corner { get; private set; }  // on the screen
        public bool Shown { get; private set; }

        public LayeredWindow(string title, bool clickThrough)
        {
            CreateHandle(new CreateParams
            {
                Caption = title, Style = Popup,
                ExStyle = Topmost | ToolWindow | Layered | NoActivate | (clickThrough ? ClickThrough : 0)
            });
        }

        public void Show(Bitmap picture, Point corner)
        {
            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen);
            IntPtr bits = picture.GetHbitmap(Color.FromArgb(0)), before = SelectObject(memory, bits);
            var size = picture.Size;
            var origin = Point.Empty;
            var blend = new Blend { Alpha = 255, PerPixel = 1 };
            UpdateLayeredWindow(Handle, screen, ref corner, ref size, memory, ref origin, 0, ref blend, UsePictureAlpha);
            SelectObject(memory, before);
            DeleteObject(bits);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);

            Corner = corner;
            if (!Shown) ShowWindow(Handle, ShowNoActivate);
            Shown = true;
        }

        public void Hide()
        {
            if (Shown) ShowWindow(Handle, HideWindow);
            Shown = false;
        }

        /// Put this window above all others, and "below" right under it.
        protected void OnTop(LayeredWindow below)
        {
            const int NoSizeNoMoveNoActivate = 0x13;
            SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, NoSizeNoMoveNoActivate);
            SetWindowPos(below.Handle, Handle, 0, 0, 0, 0, NoSizeNoMoveNoActivate);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) m.Result = (IntPtr)MA_NOACTIVATE;  // a click must not move the focus here
            else base.WndProc(ref m);
        }

        public virtual void Dispose() { DestroyHandle(); }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Blend { public byte Operation, Flags, Alpha, PerPixel; }

        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr source, ref Point origin, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    }
}
