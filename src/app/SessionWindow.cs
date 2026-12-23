using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
            if (s == null) return;
            if (s.InClaudeApp)
            {
                BringForward("claude");
                if (Link(s) != null) Start(new ProcessStartInfo(Link(s)));  // Windows hands it to the Claude app, which goes to the session
            }
            else if (s.Place == "terminal")
            {
                BringForward("WindowsTerminal");
                if (FocusPane(s) != null) Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), FocusPane(s)) { UseShellExecute = false, CreateNoWindow = true });
            }
        }

        static void Start(ProcessStartInfo what)
        {
            try { using (Process.Start(what)) { } }
            catch (Win32Exception) { }  // the window is in front at least
        }

        /// The link that the Claude app itself gives for a session, or null. The id comes from outside, so it is checked here.
        public static string Link(Session s)
        {
            return Regex.IsMatch(s.AppId ?? "", @"\Alocal_[A-Za-z0-9-]{1,64}\z") ? "claude://claude.ai/epitaxy/" + s.AppId : null;
        }

        /// What wsl.exe has to run so that herdr, which keeps many terminals in one window, shows the pane of this session.
        /// Null outside herdr. Both names come from outside and end up in a command, so they are checked here.
        public static string FocusPane(Session s)
        {
            bool known = Regex.IsMatch(s.Pane ?? "", @"\Aw[A-Za-z0-9]{1,20}:p[A-Za-z0-9]{1,20}\z") && Regex.IsMatch(s.Distro ?? "", @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z");
            return known ? "-d " + s.Distro + " -e sh -lc \"herdr agent focus " + s.Pane + "\"" : null;
        }

        /// Is the Claude app running, with a window or only beside the clock?
        public static bool AppRuns()
        {
            var all = Process.GetProcessesByName("claude");
            foreach (var process in all) process.Dispose();
            return all.Length > 0;
        }

        /// If the program has several windows, this is the one that was used last.
        static void BringForward(string program)
        {
            foreach (var process in Process.GetProcessesByName(program))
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
