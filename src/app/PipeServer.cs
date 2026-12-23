using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace SessionNotifier
{
    /// A helper that is connected and waits for an answer.
    sealed class Caller
    {
        readonly NamedPipeServerStream pipe;
        bool done;

        public Caller(NamedPipeServerStream pipe) { this.pipe = pipe; }

        /// Called when the helper leaves without an answer. True if it ran out of time.
        public Action<bool> Gone = delegate { };

        public async void Answer(bool allow)
        {
            if (done) return;
            done = true;
            try { await pipe.WriteAsync(new[] { allow ? Wire.Allow : Wire.Reject }, 0, 1); }
            catch (IOException) { }  // it left at this very moment
            catch (ObjectDisposedException) { }
        }

        /// Let the helper go without an answer.
        public void End()
        {
            if (done) return;
            done = true;
            pipe.Dispose();
        }

        internal void Left(bool ranOutOfTime)
        {
            if (done) return;
            done = true;
            Gone(ranOutOfTime);
        }
    }

    /// Receives the messages of the helpers. Everything runs on the thread that created it, so nothing needs a lock.
    sealed class PipeServer : IDisposable
    {
        readonly string name;
        readonly Func<Dictionary<string, string>, Caller, bool> take;
        readonly List<NamedPipeServerStream> open = new List<NamedPipeServerStream>();
        bool closed;

        /// "take" gets each message, and returns true if the helper should wait for an answer.
        public PipeServer(string name, Func<Dictionary<string, string>, Caller, bool> take)
        {
            if (SynchronizationContext.Current == null) throw new InvalidOperationException("The pipe server needs a window thread");
            this.name = name;
            this.take = take;
            for (int i = 0; i < 3; i++) Listen();  // a few at a time, for events that come together
        }

        async void Listen()
        {
            while (!closed)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = Create();
                    open.Add(pipe);
                    await pipe.WaitForConnectionAsync();
                }
                catch (ObjectDisposedException) { return; }
                catch (IOException)
                {
                    if (pipe != null) { open.Remove(pipe); pipe.Dispose(); }
                    pipe = null;
                }
                if (pipe != null) Serve(pipe);
                else await Task.Delay(200);
            }
        }

        async void Serve(NamedPipeServerStream pipe)
        {
            var caller = new Caller(pipe);
            try
            {
                var message = Receive(pipe);
                if (await Task.WhenAny(message, Task.Delay(5000)) != message || !take(await message, caller)) return;

                bool ranOutOfTime = false;
                var last = new byte[1];
                try { ranOutOfTime = await pipe.ReadAsync(last, 0, 1) == 1 && last[0] == Wire.RanOutOfTime; }
                catch (IOException) { }
                caller.Left(ranOutOfTime);
            }
            catch (FormatException) { }  // not one of our messages
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                open.Remove(pipe);
                pipe.Dispose();
            }
        }

        static async Task<Dictionary<string, string>> Receive(Stream pipe)
        {
            int length = BitConverter.ToInt32(await Exactly(pipe, 4), 0);
            if (length < 4 || length > Wire.MaxBytes) throw new FormatException("A message of " + length + " bytes");
            return Wire.Unpack(await Exactly(pipe, length));
        }

        static async Task<byte[]> Exactly(Stream pipe, int count)
        {
            var bytes = new byte[count];
            for (int at = 0; at < count;)
            {
                int got = await pipe.ReadAsync(bytes, at, count - at);
                if (got == 0) throw new FormatException("The message ends too early");
                at += got;
            }
            return bytes;
        }

        /// Only this Windows user can connect, and only from this PC.
        NamedPipeServerStream Create()
        {
            var rules = new PipeSecurity();
            rules.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            rules.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                                             PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 16, rules);
        }

        /// Closing every pipe lets all waiting helpers end in silence.
        public void Dispose()
        {
            closed = true;
            foreach (var pipe in open.ToArray()) pipe.Dispose();
        }
    }
}
