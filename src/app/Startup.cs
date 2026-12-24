using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace SessionNotifier
{
    /// Does Windows start the notch when the user signs in? The notch's entry on Windows' own start-up list is the only setting.
    /// It is written only after a click, never while the notch starts: that would disturb the other programs on the list.
    sealed class Startup
    {
        public const string Windows = @"Software\Microsoft\Windows\CurrentVersion";  // where Windows keeps the list of this user
        const string Name = "SessionNotifier";
        readonly string programs, switches, entry;

        public Startup(string root, string program)
        {
            programs = root + @"\Run";
            switches = root + @"\Explorer\StartupApproved\Run";  // what the user switched on or off in Windows' settings
            entry = "\"" + program + "\"";  // in quotes, because the path can have spaces
        }

        public bool On
        {
            get
            {
                return Try(() =>
                {
                    using (var list = Registry.CurrentUser.OpenSubKey(programs))
                    using (var marks = Registry.CurrentUser.OpenSubKey(switches))
                    {
                        var mark = marks == null ? null : marks.GetValue(Name) as byte[];
                        if (mark != null && mark.Length > 0 && mark[0] % 2 == 1) return false;  // an odd number means off: not documented, but seen
                        return list != null && entry.Equals(list.GetValue(Name) as string, StringComparison.OrdinalIgnoreCase);
                    }
                });
            }
        }

        /// Returns false if Windows did not take the change.
        public bool Set(bool on)
        {
            return Try(() =>
            {
                using (var list = Registry.CurrentUser.CreateSubKey(programs))
                using (var marks = Registry.CurrentUser.OpenSubKey(switches, true))
                {
                    if (on) list.SetValue(Name, entry);
                    else list.DeleteValue(Name, false);
                    if (marks != null) marks.DeleteValue(Name, false);  // or Windows would still count it as switched off
                }
                return On == on;
            });
        }

        /// Windows, or a security program, can refuse access to the list. That must not stop the notch.
        static bool Try(Func<bool> work)
        {
            try { return work(); }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
            catch (IOException) { return false; }
        }
    }
}
