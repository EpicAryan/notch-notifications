using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace SessionNotifier
{
    /// Asks Windows about its monitors and taskbars.
    static class Screens
    {
        public static List<Monitor> All()
        {
            var bars = Taskbars().Where(IsWindowVisible).Select(AreaOf).ToList();
            var all = new List<Monitor>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, dc, area, data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (!GetMonitorInfo(monitor, ref info)) return true;
                int dpi, same;
                if (GetDpiForMonitor(monitor, 0, out dpi, out same) != 0) dpi = 96;
                Rectangle whole = info.Area.ToRectangle();
                all.Add(new Monitor { Area = whole, Usable = Place.Above(whole, info.Work.ToRectangle(), bars), Main = (info.Flags & 1) != 0, Scale = dpi / 96f });
                return true;
            }, IntPtr.Zero);

            // With no monitor connected at all, pretend there is one until Windows reports a change.
            if (all.Count == 0) all.Add(new Monitor { Area = new Rectangle(0, 0, 1024, 768), Usable = new Rectangle(0, 0, 1024, 768), Main = true });
            return all;
        }

        /// One for each monitor, or only the main one.
        public static List<IntPtr> Taskbars()
        {
            var found = new List<IntPtr>();
            foreach (string type in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (IntPtr w = IntPtr.Zero; (w = FindWindowEx(IntPtr.Zero, w, type, null)) != IntPtr.Zero;) found.Add(w);
            return found;
        }

        /// False if the user turned off "Animation effects" in Windows.
        public static bool Animate
        {
            get
            {
                const int GetClientAreaAnimation = 0x1042;
                bool on;
                return !SystemParametersInfo(GetClientAreaAnimation, 0, out on, 0) || on;
            }
        }

        static Rectangle AreaOf(IntPtr window)
        {
            Edges e;
            GetWindowRect(window, out e);
            return e.ToRectangle();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Edges
        {
            public int Left, Top, Right, Bottom;
            public Rectangle ToRectangle() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int Size; public Edges Area, Work; public int Flags; }

        delegate bool MonitorFound(IntPtr monitor, IntPtr dc, IntPtr area, IntPtr data);

        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorFound found, IntPtr data);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out int x, out int y);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges area);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int what, int size, out bool value, int flags);
    }

    /// Tells when a taskbar moves, for as long as it is not disposed. Windows sends no other sign when a
    /// taskbar that hides itself slides in.
    sealed class TaskbarWatch : IDisposable
    {
        const uint LocationChanged = 0x800B;
        readonly List<IntPtr> bars = Screens.Taskbars(), hooks = new List<IntPtr>();
        readonly WindowEvent onEvent;  // kept here, because Windows calls it later

        public TaskbarWatch(Action moved)
        {
            onEvent = (hook, what, window, part, child, thread, time) => { if (part == 0 && bars.Contains(window)) moved(); };
            foreach (IntPtr bar in bars)
            {
                int process, thread = GetWindowThreadProcessId(bar, out process);
                hooks.Add(SetWinEventHook(LocationChanged, LocationChanged, IntPtr.Zero, onEvent, process, thread, 0));
            }
        }

        public void Dispose() { foreach (IntPtr hook in hooks) UnhookWinEvent(hook); }

        delegate void WindowEvent(IntPtr hook, uint what, IntPtr window, int part, int child, int thread, int time);

        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WindowEvent call, int process, int thread, int flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    }
}
