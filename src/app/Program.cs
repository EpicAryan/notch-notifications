using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Session Notifier")]  // the name in Windows' settings, under Apps, Startup

namespace SessionNotifier
{
    /// notifier.exe: the notch and its tray icon. Only one copy runs. Starting it again shows a hidden notch.
    ///   --quit   ask the running copy to close and wait for it (0 = it closed, 1 = none was running, 2 = it did not close)
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool quit = args.Contains("--quit");
            using (var running = new Mutex(false, "SessionNotifier.Running"))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "SessionNotifier.Show"))
            using (var close = new EventWaitHandle(false, EventResetMode.AutoReset, "SessionNotifier.Quit"))
            {
                bool other = !Take(running, 0);
                if (other) (quit ? close : show).Set();
                if (other && (!quit || !Take(running, 10000))) return quit ? 2 : 0;
                try
                {
                    if (!quit) Run(show, close);
                    return quit && !other ? 1 : 0;
                }
                finally { running.ReleaseMutex(); }
            }
        }

        static bool Take(Mutex mutex, int milliseconds)
        {
            try { return mutex.WaitOne(milliseconds); }
            catch (AbandonedMutexException) { return true; }  // the other copy ended without tidying up
        }

        static void Run(WaitHandle show, WaitHandle close)
        {
            var ui = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);  // brings pipe messages to this thread
            using (var hub = new Hub(Wire.PipeName, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "position.txt")))
            using (var tray = new Tray(() => hub.Window.Do(hub.Notch.ToggleHidden), new Startup(Startup.Windows, Application.ExecutablePath), Application.ExitThread)
                              { LimitsOn = () => hub.Notch.Limits.On, ToggleLimits = () => hub.Window.Do(hub.Notch.ToggleLimits) })
            {
                hub.Window.Changed = () => tray.Show(hub.Notch.Sessions.Waiting, hub.Notch.Sessions.Count, hub.Notch.Hidden);
                hub.Window.Do(hub.Notch.Tick);
                WhenSet(show, ui, () => { if (hub.Notch.Hidden) hub.Window.Do(hub.Notch.ToggleHidden); });
                WhenSet(close, ui, Application.ExitThread);
                Application.Run();
            }
        }

        static void WhenSet(WaitHandle signal, SynchronizationContext ui, Action what)
        {
            ThreadPool.RegisterWaitForSingleObject(signal, delegate { ui.Post(delegate { what(); }, null); }, null, -1, false);
        }
    }
}
