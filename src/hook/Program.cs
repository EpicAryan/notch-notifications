using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace SessionNotifier
{
    /// notifier-hook.exe: hands a hook event to the notch and, for a permission request, waits for the answer.
    ///
    /// Whatever goes wrong, it prints nothing and ends with code 0. That means "no decision", so Claude or Codex
    /// asks in its own window. The only way to print Allow is a click on Allow in the notch.
    static class Program
    {
        const int MostInput = 16 * 1024 * 1024, FileNotFound = 2;

        static int Main(string[] args)
        {
            try { Run(args); }
            catch (Exception) { }  // silence, never Allow
            return 0;
        }

        static void Run(string[] args)
        {
            string json = ReadInput();
            if (json == null) return;
            var began = HookEvent.Began(Option(args, "--time"), DateTime.UtcNow);
            var message = HookEvent.From(json, Option(args, "--client"), Option(args, "--place"), Option(args, "--start"), began, Option(args, "--pane"), Option(args, "--distro"));
            if (message == null) return;

            string name = Option(args, "--pipe");
            if (name == "") name = Wire.PipeName;
            if (!WaitNamedPipe(@"\\.\pipe\" + name, 1) && Marshal.GetLastWin32Error() == FileNotFound) return;  // no notch running

            using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                pipe.Connect(3000);
                if (!OwnedByMe(pipe)) return;
                byte[] body = Wire.Pack(message), all = BitConverter.GetBytes(body.Length).Concat(body).ToArray();
                if (!pipe.WriteAsync(all, 0, all.Length).Wait(3000) || !message.ContainsKey("id")) return;

                int seconds;
                if (!int.TryParse(Option(args, "--wait"), out seconds)) seconds = 540;  // less than the 10 minutes a hook gets
                if (message["client"] == "Codex" && message["kind"] != "permission") seconds = 0;  // Codex itself asks only once this has ended
                var answer = new byte[1];
                var reading = pipe.ReadAsync(answer, 0, 1);
                if (!reading.Wait(TimeSpan.FromSeconds(seconds)))
                {
                    pipe.WriteAsync(new[] { Wire.RanOutOfTime }, 0, 1).Wait(1000);
                    return;
                }
                if (reading.Result != 1) return;  // the notch let go or was closed
                if (answer[0] == Wire.Allow) Say("{\"behavior\":\"allow\"}");
                if (answer[0] == Wire.Reject) Say("{\"behavior\":\"deny\",\"message\":\"The user rejected this in the session notifier.\"}");
            }
        }

        static void Say(string decision)
        {
            byte[] bytes = Encoding.UTF8.GetBytes("{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":" + decision + "}}");
            using (var output = Console.OpenStandardOutput()) output.Write(bytes, 0, bytes.Length);
        }

        /// Everything on standard input as UTF-8, or null if it is unreasonably large.
        static string ReadInput()
        {
            var all = new MemoryStream();
            var part = new byte[65536];
            using (var input = Console.OpenStandardInput())
                for (int got; (got = input.Read(part, 0, part.Length)) > 0;)
                {
                    all.Write(part, 0, got);
                    if (all.Length > MostInput) return null;
                }
            return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
        }

        /// Another program could have made a pipe with this name. Only trust one made by the same Windows user.
        static bool OwnedByMe(NamedPipeClientStream pipe)
        {
            return WindowsIdentity.GetCurrent().User.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
        }

        static string Option(string[] args, string name)
        {
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : "";
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool WaitNamedPipe(string name, int milliseconds);
    }
}
