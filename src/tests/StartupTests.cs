using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SessionNotifier
{
    /// Starting with Windows. These tests have a start-up list of their own, and look at the real one only to see that it did not change.
    static partial class Tests
    {
        const string Programs = @"\Run", Switches = @"\Explorer\StartupApproved\Run", Us = "SessionNotifier";
        const string Installed = @"C:\Users\Some One\AppData\Local\SessionNotifier\notifier.exe";

        sealed class PretendList : IDisposable
        {
            public readonly string Root = @"Software\SessionNotifier.Test." + Guid.NewGuid().ToString("N");
            public readonly Startup Startup;

            public PretendList() { Startup = new Startup(Root, Installed); }

            public object this[string part, string name]
            {
                get { using (var key = Registry.CurrentUser.OpenSubKey(Root + part)) return key == null ? null : key.GetValue(name); }
                set { using (var key = Registry.CurrentUser.CreateSubKey(Root + part)) key.SetValue(name, value); }
            }

            public string Names(string part)
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Root + part)) return key == null ? "" : string.Join(", ", key.GetValueNames());
            }

            /// Do something while Windows refuses this kind of access to the list.
            public void Refusing(RegistryRights what, Action work)
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Root + Programs, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ReadKey | RegistryRights.ChangePermissions))
                {
                    var rules = key.GetAccessControl();
                    var no = new RegistryAccessRule(WindowsIdentity.GetCurrent().User, what, AccessControlType.Deny);
                    rules.AddAccessRule(no); key.SetAccessControl(rules);
                    try { work(); }
                    finally { rules.RemoveAccessRule(no); key.SetAccessControl(rules); }
                }
            }

            public void Dispose() { Registry.CurrentUser.DeleteSubKeyTree(Root, false); }
        }

        /// How Windows notes that the user switched a program on (2) or off (3) in its settings.
        static byte[] Switch(byte first) { return new byte[] { first, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }; }

        static string RealList()
        {
            var all = new List<string>();
            foreach (string part in new[] { Programs, Switches })
                using (var key = Registry.CurrentUser.OpenSubKey(Startup.Windows + part))
                    foreach (string name in key == null ? new string[0] : key.GetValueNames())
                        all.Add(name + "=" + (key.GetValue(name) is byte[] ? BitConverter.ToString((byte[])key.GetValue(name)) : key.GetValue(name)));
            return string.Join("\n", all);
        }

        /// What Windows does with the menu before it shows it.
        static void Open(ContextMenu menu)
        {
            typeof(ContextMenu).GetMethod("OnPopup", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(menu, new object[] { EventArgs.Empty });
        }

        /// A tray without an icon on the screen. What it says is kept, because a real message would stop the tests until someone clicks OK.
        static Tray TrayOf(PretendList list, List<string> said = null)
        {
            return new Tray(() => { }, list.Startup, () => { }) { Say = (said ?? new List<string>()).Add };
        }

        static MenuItem StartItem(Tray tray) { return tray.Menu.MenuItems.Cast<MenuItem>().Single(i => i.Text == "Start with Windows"); }

        static void StartupTests()
        {
            string real = RealList();

            Test("the notch starts with Windows only after the user says so, and Windows gets its full path in quotes", () =>
            {
                using (var list = new PretendList())
                {
                    Equal(false, list.Startup.On, "at first");
                    Equal(true, list.Startup.Set(true), "turning it on"); Equal(true, list.Startup.On, "after that");
                    Equal("\"" + Installed + "\"", list[Programs, Us]);  // without them, Windows may stop at the space
                }
            });

            Test("turned off again, nothing of it is left, and the other programs on the list stay", () =>
            {
                using (var list = new PretendList())
                {
                    list[Programs, "Other"] = @"C:\other.exe"; list[Switches, "Other"] = Switch(3);
                    list.Startup.Set(true); list[Switches, Us] = Switch(2);
                    Equal(true, list.Startup.Set(false), "turning it off"); Equal(false, list.Startup.On, "after that");
                    Equal("Other", list.Names(Programs)); Equal("Other", list.Names(Switches));
                    Equal(@"C:\other.exe", list[Programs, "Other"]); Equal((byte)3, ((byte[])list[Switches, "Other"])[0]);
                    Equal(true, list.Startup.Set(false), "turning it off twice");
                }
            });

            Test("switched off in Windows' settings counts as off, and it can be turned on again there and here", () =>
            {
                using (var list = new PretendList())
                {
                    list.Startup.Set(true);
                    list[Switches, Us] = Switch(3); Equal(false, list.Startup.On, "off there");
                    list[Switches, Us] = Switch(2); Equal(true, list.Startup.On, "on there");
                    list[Switches, Us] = Switch(3); Equal(true, list.Startup.Set(true), "turning it on here"); Equal(true, list.Startup.On, "on here");
                    list[Switches, Us] = new byte[0]; Equal(true, list.Startup.On, "a mark that says nothing");
                }
            });

            Test("an entry for a copy in another folder does not count, and turning it on puts this one there", () =>
            {
                using (var list = new PretendList())
                {
                    list[Programs, Us] = "\"C:\\old\\notifier.exe\""; Equal(false, list.Startup.On, "the other copy");
                    list.Startup.Set(true); Equal("\"" + Installed + "\"", list[Programs, Us]);
                    list[Programs, Us] = ("\"" + Installed + "\"").ToUpperInvariant(); Equal(true, list.Startup.On, "capital letters make no difference");
                }
            });

            Test("nothing is written while the notch starts or its menu opens", () =>
            {
                using (var list = new PretendList())
                using (var tray = TrayOf(list))
                {
                    Open(tray.Menu); Equal(false, list.Startup.On);
                    using (var key = Registry.CurrentUser.OpenSubKey(list.Root)) Equal(null, key, "the list");
                }
            });

            Test("if Windows refuses the change, that is reported and nothing breaks", () =>
            {
                using (var list = new PretendList())
                {
                    list[Programs, "Other"] = @"C:\other.exe";
                    list.Refusing(RegistryRights.SetValue, () => { Equal(false, list.Startup.Set(true), "turning it on"); Equal(false, list.Startup.On, "after that"); });
                    Equal("Other", list.Names(Programs)); Equal(true, list.Startup.Set(true), "once it is allowed");
                    list.Refusing(RegistryRights.SetValue, () => { Equal(false, list.Startup.Set(false), "turning it off"); Equal(true, list.Startup.On, "it is still on"); });
                }
            });

            Test("the user is told when Windows refuses a click, and only then", () =>
            {
                var said = new List<string>();
                using (var list = new PretendList())
                using (var tray = TrayOf(list, said))
                {
                    list[Programs, "Other"] = @"C:\other.exe";
                    list.Refusing(RegistryRights.SetValue, () => { Open(tray.Menu); StartItem(tray).PerformClick(); });
                    Equal("Windows did not accept the change. A security program may have blocked it.", string.Join(" | ", said));
                    Open(tray.Menu); StartItem(tray).PerformClick(); Equal(true, list.Startup.On, "a click that works"); Equal(1, said.Count, "messages");
                }
            });

            Test("if the list cannot even be read, the menu still opens, without a tick", () =>
            {
                using (var list = new PretendList())
                using (var tray = TrayOf(list))
                {
                    list.Startup.Set(true);
                    list.Refusing(RegistryRights.QueryValues, () => { Open(tray.Menu); Equal(false, list.Startup.On); Equal(false, list.Startup.Set(true), "turning it on"); });
                }
            });

            Test("the tray menu switches the limits on and off, and its tick says how it is", () =>
            {
                bool on = false;
                using (var tray = new Tray(() => { }, new Startup(@"Software\SessionNotifier.Test.Nothing", "x"), () => { }) { LimitsOn = () => on, ToggleLimits = () => on = !on })
                {
                    var item = tray.Menu.MenuItems.Cast<MenuItem>().SingleOrDefault(i => i.Text == "Show limits"); True(item != null, "there is no such entry");
                    Open(tray.Menu); Equal(false, item.Checked, "at first"); item.PerformClick(); Equal(true, on); Open(tray.Menu); Equal(true, item.Checked, "after a click");
                    item.PerformClick(); Equal(false, on); Open(tray.Menu); Equal(false, item.Checked, "after another one");
                }
            });

            Test("the tick in the tray menu is read each time the menu opens, and a click turns it on or off", () =>
            {
                using (var list = new PretendList())
                using (var tray = TrayOf(list))
                {
                    var item = StartItem(tray);
                    Open(tray.Menu); Equal(false, item.Checked, "at first");
                    item.PerformClick(); Equal(true, list.Startup.On, "after a click");
                    Open(tray.Menu); Equal(true, item.Checked, "opened again");
                    list[Switches, Us] = Switch(3); Open(tray.Menu); Equal(false, item.Checked, "switched off in Windows' settings");
                    item.PerformClick(); Open(tray.Menu); Equal(true, item.Checked, "clicked again");
                    item.PerformClick(); Equal(false, list.Startup.On, "and once more"); Equal("", list.Names(Programs));
                }
            });

            Test("the real start-up list did not change", () => True(real == RealList(), "something wrote to it"));
        }
    }
}
