using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SessionNotifier
{
    /// The program a session runs in.
    static class SessionWindow
    {
        /// Go to a session there. Only called after a click on the notch.
        public static void Show(Session s)
        {
            if (s == null || !s.InClaudeApp) return;  // terminals follow in milestone 4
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

        /// Is the Claude app running, with a window or only beside the clock?
        public static bool AppRuns()
        {
            var all = Process.GetProcessesByName("claude");
            foreach (var process in all) process.Dispose();
            return all.Length > 0;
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
