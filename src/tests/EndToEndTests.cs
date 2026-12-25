using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SessionNotifier
{
    /// These tests start the real helper program and talk to it through a real pipe.
    static partial class Tests
    {
        const string AllowJson = "{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":{\"behavior\":\"allow\"}}}";

        /// A notch without a window: it only remembers what arrived.
        sealed class FakeNotch : IDisposable
        {
            public readonly string Pipe = "SessionNotifier.Test." + Guid.NewGuid().ToString("N");
            public readonly List<Dictionary<string, string>> Got = new List<Dictionary<string, string>>();
            public readonly Dictionary<string, Caller> Waiting = new Dictionary<string, Caller>();  // by command
            public readonly List<string> Gone = new List<string>();
            public readonly List<int> Threads = new List<int>();
            readonly PipeServer server;

            public FakeNotch()
            {
                server = new PipeServer(Pipe, (m, caller) =>
                {
                    Threads.Add(Thread.CurrentThread.ManagedThreadId);
                    Got.Add(m);
                    if (!m.ContainsKey("id")) return false;
                    Waiting[m["text"]] = caller;
                    caller.Gone = ranOut => Gone.Add(m["text"] + ":" + ranOut);
                    return true;
                });
            }

            public void Dispose() { server.Dispose(); }
        }

        static string helper;  // a copy on the Windows disk, as when it is installed

        static Process Helper(string pipe, string input, string more = "")
        {
            var p = Process.Start(new ProcessStartInfo(helper, "--client Claude --place terminal --start /home/me/shop --pipe " + pipe + " " + more)
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
            byte[] bytes = Encoding.UTF8.GetBytes(input);
            try { p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length); p.StandardInput.Close(); } catch (IOException) { }
            return p;
        }

        static bool Until(Func<bool> done, int ms = 4000)
        {
            for (var watch = Stopwatch.StartNew(); watch.ElapsedMilliseconds < ms; Thread.Sleep(5))
            {
                Application.DoEvents();
                if (done()) return true;
            }
            return false;
        }

        /// What the helper printed, once it has ended. It must always end with code 0 and no error text.
        static string Said(Process p)
        {
            True(Until(() => p.HasExited), "the helper did not end");
            Equal(0, p.ExitCode, "exit code"); Equal("", p.StandardError.ReadToEnd(), "error text");
            return p.StandardOutput.ReadToEnd();
        }

        static string Bash(string command) { return AskJson("Bash", "{\"command\":\"" + command + "\"}"); }
        static string Event(string name, string session) { return "{\"session_id\":\"" + session + "\",\"hook_event_name\":\"" + name + "\"}"; }

        static void PrepareHelper()
        {
            WindowsFormsSynchronizationContext.AutoInstall = false;  // or each DoEvents removes the line below
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            helper = Path.Combine(Path.GetTempPath(), "notifier-hook-test-" + Process.GetCurrentProcess().Id + ".exe");
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "notifier-hook.exe"), helper, true);
        }

        static void RemoveHelper()
        {
            Until(() => { try { File.Delete(helper); return true; } catch (UnauthorizedAccessException) { return false; } });
        }

        static void EndToEndTests()
        {
            PrepareHelper();

            Test("without a running notch the helper ends quickly and says nothing", () =>
            {
                var watch = Stopwatch.StartNew();
                Equal("", Said(Helper("SessionNotifier.Test.nobody", Bash("ls"))));
                True(watch.ElapsedMilliseconds < 2000, "took " + watch.ElapsedMilliseconds + " ms");
            });

            Test("messages arrive on the thread that started the notch, and it does not start without one", () =>
            {
                using (var notch = new FakeNotch())
                {
                    for (int i = 0; i < 3; i++) Helper(notch.Pipe, Event("Stop", "s" + i));
                    True(Until(() => notch.Got.Count == 3), "they arrive");
                    Equal(Thread.CurrentThread.ManagedThreadId + "", string.Join(" ", notch.Threads.Distinct()));
                }
                var context = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(null);
                try { new PipeServer("SessionNotifier.Test.never", (m, c) => false).Dispose(); throw new CheckFailed("it started"); }
                catch (InvalidOperationException) { }
                finally { SynchronizationContext.SetSynchronizationContext(context); }
            });

            Test("the limits travel from a session to the notch, and after a restart it still knows that they are on", () =>
            {
                string pipe = "SessionNotifier.Test." + Guid.NewGuid().ToString("N"), file = Path.Combine(Path.GetTempPath(), pipe);
                string until = DateTime.UtcNow.AddHours(2).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                string stop = Event("Stop", "s1").Replace("{\"session_id\"", "{\"notch\":{\"limits\":[{\"kind\":\"five_hour\",\"percentUsed\":47,\"resetsAt\":\"" + until + "\"}]},\"session_id\"");
                Func<Hub, string> shown = hub => string.Join(" ", hub.Notch.Limits.Shown(DateTime.UtcNow).Select(l => l.Name + " " + l.Used));
                try
                {
                    using (var hub = Offstage(pipe))
                    {
                        Equal("", Said(Helper(pipe, stop))); True(Until(() => hub.Notch.Sessions.Count == 1), "the session arrives");
                        Equal("", shown(hub), "switched off"); hub.Window.Do(hub.Notch.ToggleLimits); Equal("Claude, 5 hours 47", shown(hub), "switched on");
                    }
                    using (var hub = Offstage(pipe))
                    {
                        Equal("", Said(Helper(pipe, stop.Replace("\"Stop\"", "\"Limits\"").Replace(":47,", ":48,")))); True(Until(() => shown(hub) == "Claude, 5 hours 48"), "in the middle of an answer: " + shown(hub));
                        Equal(0, hub.Notch.Sessions.Count, "it is no session");
                    }
                    using (var hub = Offstage(pipe)) { Equal(true, hub.Notch.Limits.On, "after a restart"); hub.Window.Do(hub.Notch.ToggleLimits); }
                    using (var hub = Offstage(pipe)) Equal(false, hub.Notch.Limits.On, "switched off again, after a restart");
                }
                finally { File.Delete(file); }
            });

            Test("with two requests waiting, each answer reaches only its own helper", () =>
            {
                using (var notch = new FakeNotch())
                {
                    var one = Helper(notch.Pipe, Bash("one")); var two = Helper(notch.Pipe, Bash("two"));
                    True(Until(() => notch.Waiting.Count == 2), "both arrive");
                    notch.Waiting["two"].Answer(true);
                    Equal(AllowJson, Said(two));
                    True(!one.HasExited, "the other one is still waiting");
                    notch.Waiting["one"].Answer(false);
                    var denied = (Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)Json.Parse(Said(one)))["hookSpecificOutput"])["decision"];
                    Equal("deny", denied["behavior"]);
                }
            });

            Test("letting a helper go without an answer means silence", () =>
            {
                using (var notch = new FakeNotch())
                {
                    var p = Helper(notch.Pipe, Bash("ls"));
                    True(Until(() => notch.Waiting.Count == 1), "it arrives");
                    notch.Waiting["ls"].End();
                    Equal("", Said(p));
                    notch.Waiting["ls"].Answer(true);  // a click that comes too late
                }
            });

            Test("closing the notch in the middle of a request means silence", () =>
            {
                Process p;
                using (var notch = new FakeNotch()) { p = Helper(notch.Pipe, Bash("ls")); True(Until(() => notch.Waiting.Count == 1), "it arrives"); }
                Equal("", Said(p));
            });

            Test("a helper that runs out of time says nothing and tells the notch", () =>
            {
                using (var notch = new FakeNotch())
                {
                    Equal("", Said(Helper(notch.Pipe, Bash("ls"), "--wait 1")));
                    True(Until(() => notch.Gone.Count == 1), "the notch is told");
                    Equal("ls:True", notch.Gone[0]);
                }
            });

            Test("an unexpected error inside the helper means silence", () =>
            {
                using (var notch = new FakeNotch()) Equal("", Said(Helper(notch.Pipe, Bash("ls"), "--wait -5")));  // it cannot wait for less than nothing
            });

            Test("a helper that is stopped is noticed at once", () =>
            {
                using (var notch = new FakeNotch())
                {
                    var p = Helper(notch.Pipe, Bash("ls"));
                    True(Until(() => notch.Waiting.Count == 1), "it arrives");
                    p.Kill();
                    True(Until(() => notch.Gone.Count == 1, 1500), "it is noticed");
                    Equal("ls:False", notch.Gone[0]);
                }
            });

            Test("an answer the helper does not know means silence", () =>
            {
                string pipe = "SessionNotifier.Test." + Guid.NewGuid().ToString("N");
                using (var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                {
                    var p = Helper(pipe, Bash("ls"));
                    True(server.WaitForConnectionAsync().Wait(3000), "the helper connects");
                    True(server.ReadAsync(new byte[4096], 0, 4096).Wait(3000), "and sends its message");
                    server.WriteByte((byte)'?');
                    Equal("", Said(p));
                }
            });

            Test("broken, empty and huge input means silence", () =>
            {
                using (var notch = new FakeNotch())
                {
                    foreach (string input in new[] { "", "not json", "{}", "\0\0", new string('[', 50000), new string('x', 20000000) }) Equal("", Said(Helper(notch.Pipe, input)));
                    Equal(0, notch.Got.Count);
                }
            });

            Test("nonsense sent straight to the pipe is refused, and the notch keeps working", () =>
            {
                using (var notch = new FakeNotch())
                {
                    foreach (byte[] junk in new[] { new byte[] { 1 }, BitConverter.GetBytes(-5), BitConverter.GetBytes(int.MaxValue), BitConverter.GetBytes(3).Concat(new byte[] { 9, 9, 9 }).ToArray(), new byte[0] })
                    {
                        using (var client = new NamedPipeClientStream(".", notch.Pipe, PipeDirection.InOut)) { client.Connect(3000); client.Write(junk, 0, junk.Length); }
                        Until(() => false, 50);  // this thread also runs the notch
                    }
                    Equal("", Said(Helper(notch.Pipe, Event("Stop", "a"))));
                    True(Until(() => notch.Got.Count == 1), "the real message arrives");
                }
            });

            Test("twenty events at once all arrive", () =>
            {
                using (var notch = new FakeNotch())
                {
                    var all = Enumerable.Range(0, 20).Select(i => Helper(notch.Pipe, Event("Stop", "s" + i))).ToList();
                    True(Until(() => notch.Got.Count == 20, 15000), "only " + notch.Got.Count + " arrived");
                    Equal(20, notch.Got.Select(m => m["session"]).Distinct().Count());
                    foreach (var p in all) Equal("", Said(p));
                }
            });

            Test("a command with unusual characters arrives unchanged", () =>
            {
                using (var notch = new FakeNotch())
                {
                    Helper(notch.Pipe, Bash("echo 'é 日本 😀 \\u202e' > ü.txt"));
                    True(Until(() => notch.Got.Count == 1), "it arrives");
                    Equal("echo 'é 日本 😀 \u202e' > ü.txt", notch.Got[0]["text"]);
                }
            });

            CodexHelperTests();

            RemoveHelper();
        }
    }
}
