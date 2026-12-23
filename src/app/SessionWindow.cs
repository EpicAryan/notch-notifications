using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SessionNotifier
{
    /// Shows a session in the program it runs in. Only called after a click on the notch.
    static class SessionWindow
    {
        public static void Show(Session s)
        {
            if (s == null || s.Client != "Claude" || s.Place != "desktop app") return;  // terminals follow in milestone 4
            BringForward();
            string link = Link(s);
            if (link == null) return;
            try { using (Process.Start(link)) { } }  // Windows hands it to the Claude app, which goes to the session
            catch (Win32Exception) { }               // nothing takes such links any more: the window is in front at least
        }

        /// The link that the Claude app itself gives for a session, or null. The id comes from outside, so it is checked here.
        public static string Link(Session s)
        {
            return Regex.IsMatch(s.AppId ?? "", @"\Alocal_[A-Za-z0-9-]{1,64}\z") ? "claude://claude.ai/epitaxy/" + s.AppId : null;
        }

        static void BringForward()
        {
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
