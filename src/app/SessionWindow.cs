using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SessionNotifier
{
    /// Brings the program a session runs in to the front. Only called after a click on the notch.
    static class SessionWindow
    {
        public static void Show(Session s)
        {
            if (s == null || s.Client != "Claude" || s.Place != "desktop app") return;  // terminals follow in milestone 4
            foreach (var process in Process.GetProcessesByName("claude"))
                using (process)
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        const int Restore = 9;
                        if (IsIconic(process.MainWindowHandle)) ShowWindow(process.MainWindowHandle, Restore);
                        SetForegroundWindow(process.MainWindowHandle);  // Windows allows this because the user just clicked the notch
                        return;
                    }
        }

        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    }
}
