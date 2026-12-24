using System;
using System.Collections.Generic;
using System.IO;

namespace SessionNotifier
{
    /// Connects the helpers with the notch: messages go in, and each answer goes back to the one helper that asked.
    sealed class Hub : IDisposable
    {
        public readonly Notch Notch;
        public readonly NotchWindow Window;

        readonly Dictionary<string, Caller> callers = new Dictionary<string, Caller>();  // the helpers that wait, by request
        readonly Dictionary<float, Painter> painters = new Dictionary<float, Painter>();
        readonly PipeServer server;

        public Hub(string pipe, string positionFile)
        {
            string saved = Quietly(() => File.ReadAllText(positionFile));
            Notch = new Notch(PainterFor, Positions.Parse(saved), Screens.All(), DateTime.UtcNow);
            Notch.Limits.On = Limits.WasOn(saved);
            Notch.Answered = (id, allow) => Tell(id, caller => caller.Answer(allow));
            Notch.Sessions.Settled = ask => Tell(ask.Id, caller => caller.End());
            Notch.OpenSession = id => SessionWindow.Show(Notch.Sessions.ById(id));
            Notch.Sessions.AppRuns = SessionWindow.AppRuns;
            Notch.Saved = text => Quietly(() => { File.WriteAllText(positionFile, text); return ""; });
            Window = new NotchWindow(Notch);
            server = new PipeServer(pipe, Take);
        }

        /// A message from a helper. Returns true if the helper should wait for an answer.
        bool Take(Dictionary<string, string> message, Caller caller)
        {
            Ask ask = null;
            Window.Do(now => ask = Notch.Event(message, now));
            if (ask == null) return false;
            callers[ask.Id] = caller;
            caller.Gone = ranOutOfTime =>
            {
                callers.Remove(ask.Id);
                Window.Do(now => Notch.HelperGone(ask.Id, ranOutOfTime, now));
            };
            return true;
        }

        void Tell(string askId, Action<Caller> what)
        {
            Caller caller;
            if (!callers.TryGetValue(askId, out caller)) return;  // it has left already
            callers.Remove(askId);
            what(caller);
        }

        Painter PainterFor(float scale)
        {
            Painter painter;
            if (!painters.TryGetValue(scale, out painter)) painters[scale] = painter = new Painter(scale);
            return painter;
        }

        /// The remembered position is not worth an error message.
        static string Quietly(Func<string> work)
        {
            try { return work(); }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        /// All waiting helpers end in silence.
        public void Dispose()
        {
            server.Dispose();
            Window.Dispose();
        }
    }
}
