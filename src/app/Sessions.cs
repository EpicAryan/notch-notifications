using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SessionNotifier
{
    enum State { NeedsYou, Finished, Working, Idle }  // also the order of the list
    enum AskKind { Permission, Question, Plan, TimedOut }

    /// Something a session is waiting for.
    sealed class Ask
    {
        public string Id, SessionId, Tool, Text, Match;
        public string Effect;  // what it would change, if whoever holds the command has worked that out
        public AskKind Kind;
        public DateTime Since, SentAt;
        public bool SetAside;  // the user chose Later: no alert, but still waiting
        public bool Chosen;    // the user clicked its row: its alert comes before all others
        public bool EndSeen;   // the end of its text has been on screen, so Allow may be on
        public bool Side;      // a subagent asks, while its parent works or has already finished
        public bool? Allowed;  // what the user clicked here, null until then

        /// Only a permission request whose helper is still listening can be answered here.
        public bool CanAnswer { get { return Kind == AskKind.Permission; } }
    }

    sealed class Session
    {
        public string Id, Title, Folder, Prompt, Client, Place, Summary;
        public string AppId;             // the id that the Claude app has for it
        public string Pane, Distro;      // in a terminal: its pane in herdr, and its WSL distribution
        public DateTime Since, LastEvent, LastChange;
        public State Base = State.Idle;  // what it is doing, apart from any request
        public bool Failed;              // finished because of an error
        public bool Brief;               // known only from held commands: nothing will say what it does afterwards
        public readonly List<Ask> Asks = new List<Ask>();
        public bool Ended;               // its process has ended, but the user may not know yet that it finished
        public Ask Answered;             // the user just clicked Allow or Reject for this one, and the notch still says so
        public DateTime AnsweredAt;

        public bool InClaudeApp { get { return Client == "Claude" && Place == "desktop app"; } }
        public State State { get { return Asks.Count > 0 ? State.NeedsYou : Base; } }
        public DateTime StateSince { get { return Asks.Count > 0 ? Asks.Min(a => a.Since) : Since; } }

        public string Name
        {
            get { return !string.IsNullOrEmpty(Title) ? Title : !string.IsNullOrEmpty(Folder) ? Folder : "session"; }
        }
    }

    /// Every known session and what it waits for. Has no window and no clock: the caller passes the time.
    sealed class Sessions
    {
        static readonly TimeSpan FinishedAlertLasts = TimeSpan.FromSeconds(6), AnswerShows = TimeSpan.FromSeconds(2);
        static readonly TimeSpan ForgottenAfter = TimeSpan.FromHours(12), LookForApp = TimeSpan.FromMinutes(1);

        readonly List<Session> all = new List<Session>();  // in the order they appeared
        Session finished;
        DateTime finishedAt, lookForAppAt;

        /// Is the Claude app running? Asked once a minute while a paused session is shown, because without the app it goes too.
        public Func<bool> AppRuns = () => true;

        /// Called for each request that no longer needs an answer, so that its helper can end.
        public Action<Ask> Settled = delegate { };

        /// The request the alert should show: one whose row was clicked, or the oldest that was not set aside. Null if none.
        public Ask NextAsk
        {
            get { return all.SelectMany(s => s.Asks).Where(a => !a.SetAside).OrderBy(a => a.Chosen ? 0 : 1).ThenBy(a => a.Since).FirstOrDefault(); }
        }

        /// The session whose finished alert is showing. Null if none.
        public Session JustFinished { get { return finished; } }

        /// The request the user answered last, for as long as the notch says what was clicked. Null if none.
        public Ask JustAnswered
        {
            get { return all.Where(s => s.Answered != null).OrderByDescending(s => s.AnsweredAt).Select(s => s.Answered).FirstOrDefault(); }
        }

        public int Count { get { return all.Count; } }
        public int Waiting { get { return all.Count(s => s.State == State.NeedsYou); } }

        public Session ById(string id) { return all.FirstOrDefault(s => s.Id == id); }

        /// Sorted for the list. With an earlier order, rows keep their place and new ones go last.
        public List<Session> Ordered(IList<string> earlier = null)
        {
            var sorted = all.OrderBy(s => (int)s.State)
                            .ThenBy(s => s.Asks.Count > 0 ? s.StateSince : DateTime.MinValue).ToList();
            if (earlier == null) return sorted;
            return sorted.Where(s => earlier.Contains(s.Id)).OrderBy(s => earlier.IndexOf(s.Id))
                         .Concat(sorted.Where(s => !earlier.Contains(s.Id))).ToList();
        }

        /// The last prompt, but only when another session has the same name.
        public string Hint(Session s)
        {
            return all.Any(o => o != s && o.Name == s.Name) ? s.Prompt ?? "" : "";
        }

        /// Take in one message from a helper. Returns the new request if it was one.
        public Ask Event(IDictionary<string, string> e, DateTime now)
        {
            string name = Get(e, "event"), id = Get(e, "session");
            if (id == "" || !Known.Contains(name)) return null;

            var s = ById(id);
            if (name == "SessionEnd")
            {
                // The Claude app also ends the process of an idle session to save memory. If it had finished, the user should still see that.
                if (s != null && s.State == State.Finished && s.InClaudeApp && !EndedByUser.Contains(Get(e, "reason"))) s.Ended = true;
                else if (s != null) Remove(s);
                return null;
            }
            bool firstSeen = s == null;
            if (firstSeen)
            {
                s = new Session { Id = id, Since = now, Folder = LastPart(Get(e, "start")), Brief = true };
                all.Add(s);
            }
            if (Get(e, "brief") == "") s.Brief = false;
            s.Ended = false;
            s.LastEvent = now;
            if (Get(e, "title") != "") s.Title = Get(e, "title");
            if (Get(e, "client") != "") s.Client = Get(e, "client");
            if (Get(e, "place") != "") s.Place = Get(e, "place");
            // It may go on somewhere else. Codex does not say so, but each of its messages says anew where it is.
            if (name == "SessionStart" || Get(e, "client") == "Codex") s.AppId = s.Pane = s.Distro = null;
            if (Get(e, "app") != "") s.AppId = Get(e, "app");
            if (Get(e, "pane") != "") s.Pane = Get(e, "pane");
            if (Get(e, "distro") != "") s.Distro = Get(e, "distro");
            if (Get(e, "prompt") != "") s.Prompt = Get(e, "prompt");

            DateTime sent = SentAt(e, now);
            switch (name)
            {
                case "SessionStart":  // the user opened a paused session in Claude, which started it again
                    if (s.Base == State.Finished) Change(s, State.Idle, sent, now);
                    break;
                case "UserPromptSubmit":
                    Change(s, State.Working, sent, now);
                    break;
                case "Interrupt":
                    Change(s, State.Idle, sent, now);
                    break;
                case "Stop":
                case "StopFailure":
                    if (!Change(s, State.Finished, sent, now)) break;
                    s.Summary = Get(e, "summary");
                    s.Failed = name == "StopFailure";
                    finished = s;
                    finishedAt = now;
                    break;
                case "PostToolUse":
                case "PostToolUseFailure":
                    string match = Get(e, "match");
                    if (match != "") Settle(s, a => a.Match == match && a.SentAt <= sent);
                    if (firstSeen) s.Base = State.Working;
                    break;
                case "PermissionRequest":
                    return Add(s, e, sent, now);
            }
            return null;
        }

        /// The user clicked Allow or Reject. Returns the request, or null if it can no longer be answered.
        public Ask Answered(string askId, bool allow, DateTime now)
        {
            var a = Find(askId);
            if (a == null || !a.CanAnswer) return null;
            var s = ById(a.SessionId);
            s.Asks.Remove(a);
            a.Allowed = allow;
            s.Answered = a;
            s.AnsweredAt = now;
            if (a.Side) return a;  // its parent goes on with whatever it did
            s.Since = now;
            s.Base = State.Working;
            return a;
        }

        /// The helper disconnected. If it ran out of time, the session is still waiting in Claude itself.
        public void HelperGone(string askId, bool ranOutOfTime)
        {
            var a = Find(askId);
            if (a == null) return;
            var s = ById(a.SessionId);
            if (ranOutOfTime && !s.Brief) a.Kind = AskKind.TimedOut;
            else Drop(s, a);
        }

        /// Fold the alert. Codex shows its own prompt only once the helper ends, so there the request goes back.
        public void Later(string askId)
        {
            var a = Find(askId);
            if (a == null) return;
            a.SetAside = true;
            a.Chosen = false;
            if (ById(a.SessionId).Client != "Codex" || !a.CanAnswer) return;
            a.Kind = AskKind.TimedOut;
            Settled(a);
        }

        /// The user clicked a row. Returns false if that session waits for nothing.
        public bool Choose(string sessionId)
        {
            var s = ById(sessionId);
            if (s == null) return false;
            foreach (var a in s.Asks)
            {
                a.SetAside = false;
                a.Chosen = true;
            }
            return s.Asks.Count > 0;
        }

        public void Dismiss(string sessionId)
        {
            var s = ById(sessionId);
            if (s == null) return;
            if (s.Base == State.Finished) s.Base = State.Idle;
            if (finished == s) finished = null;
            if (s.Ended) Remove(s);
        }

        /// The user can already see that a session finished, so it needs no alert.
        public void SkipAlert() { finished = null; }

        /// The user went to the session itself: nothing more to announce, but its requests keep waiting.
        public void Opened(string sessionId)
        {
            var s = ById(sessionId);
            if (s == null) return;
            Dismiss(sessionId);
            foreach (var a in s.Asks.ToList()) Later(a.Id);
        }

        /// Let time pass: fold a finished alert, stop saying what was clicked, forget silent sessions.
        public void Tick(DateTime now, bool pointerOver)
        {
            foreach (var s in all.Where(s => s.Answered != null && now - s.AnsweredAt >= AnswerShows).ToList())
            {
                s.Answered = null;
                LeaveIfDone(s);
            }
            if (finished != null && !pointerOver && now - finishedAt >= FinishedAlertLasts) finished = null;
            if (now >= lookForAppAt && all.Any(s => s.Ended))
            {
                lookForAppAt = now + LookForApp;
                if (!AppRuns()) foreach (var s in all.Where(s => s.Ended).ToList()) Remove(s);
            }
            foreach (var s in all.Where(s => now - s.LastEvent >= ForgottenAfter).ToList()) Remove(s);
        }

        /// When Tick has something to do next.
        public DateTime Due(bool pointerOver)
        {
            var due = all.Select(s => s.LastEvent + ForgottenAfter).ToList();
            due.AddRange(all.Where(s => s.Answered != null).Select(s => s.AnsweredAt + AnswerShows));
            if (finished != null && !pointerOver) due.Add(finishedAt + FinishedAlertLasts);
            if (all.Any(s => s.Ended)) due.Add(lookForAppAt);
            return due.Count > 0 ? due.Min() : DateTime.MaxValue;
        }

        // ---- inside ----

        static readonly HashSet<string> Known = new HashSet<string>
        {
            "SessionStart", "SessionEnd", "UserPromptSubmit", "PermissionRequest", "PostToolUse",
            "PostToolUseFailure", "Notification", "Stop", "StopFailure", "Interrupt"
        };

        /// Why a session ended, if the user ended it or it goes on under another id.
        static readonly HashSet<string> EndedByUser = new HashSet<string> { "prompt_input_exit", "clear", "resume", "logout", "unload" };

        /// Move to another state, unless something newer has already happened.
        bool Change(Session s, State state, DateTime sent, DateTime now)
        {
            if (sent < s.LastChange) return false;
            s.LastChange = sent;
            Settle(s, a => a.SentAt <= sent && !(a.Side && state == State.Finished));  // a subagent can still wait then
            s.Base = state;
            s.Since = now;
            if (finished == s) finished = null;
            return true;
        }

        Ask Add(Session s, IDictionary<string, string> e, DateTime sent, DateTime now)
        {
            string id = Get(e, "id"), kind = Get(e, "kind");
            if (id == "" || Find(id) != null) return null;
            var a = new Ask
            {
                Id = id, SessionId = s.Id, Tool = Get(e, "tool"), Text = Get(e, "text"), Match = Get(e, "match"), Effect = Get(e, "effect"),
                Kind = kind == "permission" ? AskKind.Permission : kind == "question" ? AskKind.Question
                     : kind == "plan" ? AskKind.Plan : AskKind.TimedOut,  // unknown kinds are answered in Claude
                Since = now, SentAt = sent, Side = Get(e, "agent") != ""
            };
            s.Asks.Add(a);
            if (sent >= s.LastChange && !a.Side)
            {
                s.LastChange = sent;
                s.Base = State.Working;
            }
            return a;
        }

        void Drop(Session s, Ask a)
        {
            s.Asks.Remove(a);
            LeaveIfDone(s);
        }

        /// A session known only from held commands goes once none of them waits and the last answer was shown.
        void LeaveIfDone(Session s)
        {
            if (s.Brief && s.Asks.Count == 0 && s.Answered == null) Remove(s);
        }

        void Settle(Session s, Func<Ask, bool> which)
        {
            foreach (var a in s.Asks.Where(which).ToList())
            {
                s.Asks.Remove(a);
                Settled(a);
            }
        }

        void Remove(Session s)
        {
            Settle(s, a => true);
            all.Remove(s);
            if (finished == s) finished = null;
        }

        Ask Find(string askId) { return all.SelectMany(s => s.Asks).FirstOrDefault(a => a.Id == askId); }

        static string Get(IDictionary<string, string> e, string key)
        {
            string value;
            return e.TryGetValue(key, out value) && value != null ? value : "";
        }

        static DateTime SentAt(IDictionary<string, string> e, DateTime now)
        {
            long ticks;
            bool ok = long.TryParse(Get(e, "time"), NumberStyles.None, CultureInfo.InvariantCulture, out ticks);
            return ok && ticks <= now.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : now;
        }

        static string LastPart(string path)
        {
            return path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        }
    }
}
