using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionNotifier
{
    static partial class Tests
    {
        static readonly DateTime T0 = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        static DateTime At(double seconds) { return T0.AddSeconds(seconds); }

        /// A message as the helper sends it: event, session, then name and value pairs.
        static Dictionary<string, string> Msg(string name, string session, params string[] more)
        {
            var m = new Dictionary<string, string> { { "event", name }, { "session", session }, { "client", "Claude" }, { "start", "/home/me/" + session } };
            for (int i = 0; i < more.Length; i += 2) m[more[i]] = more[i + 1];
            return m;
        }

        static Dictionary<string, string> AskMsg(string id, string session, string command, string kind = "permission")
        {
            return Msg("PermissionRequest", session, "id", id, "kind", kind, "tool", "Bash", "text", command, "match", "Bash:" + command);
        }

        static string Names(IEnumerable<Session> list) { return string.Join(" ", list.Select(s => s.Name)); }
        static string Asks(Sessions s) { return string.Join(" ", s.Ordered().SelectMany(x => x.Asks).Select(a => a.Id)); }

        static void SessionTests()
        {
            Test("a new session is idle and named after its start folder", () =>
            {
                var s = new Sessions();
                s.Event(Msg("SessionStart", "payments-api"), At(0));
                Equal("payments-api", s.Ordered().Single().Name);
                Equal(State.Idle, s.Ordered().Single().State);
            });

            Test("a prompt makes a session working, and the end of the turn makes it finished", () =>
            {
                var s = new Sessions();
                s.Event(Msg("UserPromptSubmit", "a"), At(0));
                Equal(State.Working, s.Ordered().Single().State);
                s.Event(Msg("Stop", "a", "summary", "All tests pass"), At(9));
                Equal(State.Finished, s.Ordered().Single().State);
                Equal("All tests pass", s.Ordered().Single().Summary);
            });

            Test("an error counts as finished, and an interrupt as idle", () =>
            {
                var s = new Sessions();
                s.Event(Msg("UserPromptSubmit", "a"), At(0));
                s.Event(Msg("StopFailure", "a", "summary", "Stopped: rate limit"), At(1));
                Equal(State.Finished, s.Ordered().Single().State);
                s.Event(Msg("UserPromptSubmit", "a"), At(2));
                s.Event(Msg("Interrupt", "a"), At(3));
                Equal(State.Idle, s.Ordered().Single().State);
            });

            Test("the list shows needs you, finished, working, then idle", () =>
            {
                var s = new Sessions();
                s.Event(Msg("SessionStart", "idle"), At(0));
                s.Event(Msg("UserPromptSubmit", "working"), At(1));
                s.Event(Msg("Stop", "finished"), At(2));
                s.Event(AskMsg("1", "asking", "ls"), At(3));
                Equal("asking finished working idle", Names(s.Ordered()));
            });

            Test("a title wins over the folder, and a changed folder does not rename", () =>
            {
                var s = new Sessions();
                s.Event(Msg("SessionStart", "a"), At(0));
                s.Event(Msg("UserPromptSubmit", "a", "start", "/home/me/a/deeper"), At(1));
                Equal("a", s.Ordered().Single().Name);
                s.Event(Msg("UserPromptSubmit", "a", "title", "Fix the refunds"), At(2));
                s.Event(Msg("Stop", "a"), At(3));
                Equal("Fix the refunds", s.Ordered().Single().Name);
            });

            Test("sessions with the same name are told apart, others are not marked", () =>
            {
                var s = new Sessions();
                s.Event(Msg("UserPromptSubmit", "1", "start", "/x/shop", "prompt", "Fix the cart"), At(0));
                s.Event(Msg("UserPromptSubmit", "2", "start", "/y/shop", "prompt", "Add a coupon"), At(1));
                s.Event(Msg("UserPromptSubmit", "3", "start", "/y/docs", "prompt", "Check links"), At(2));
                Equal("Fix the cart|Add a coupon|", string.Join("|", s.Ordered().Select(x => s.Hint(x))));
            });

            Test("requests queue oldest first, also two from one session", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "one"), At(0));
                s.Event(AskMsg("2", "b", "two"), At(1));
                s.Event(AskMsg("3", "a", "three"), At(2));
                Equal("1", s.NextAsk.Id);
                s.Answered("1", true, At(3));
                Equal("2", s.NextAsk.Id);
                s.Answered("2", false, At(4));
                Equal("3", s.NextAsk.Id);
            });

            Test("Later takes a request off the alert but keeps it waiting", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "ls"), At(0));
                s.Later("1");
                Equal(null, s.NextAsk);
                Equal("1", Asks(s));
                Equal(State.NeedsYou, s.Ordered().Single().State);
            });

            Test("Later on a Codex request hands it back to Codex", () =>
            {
                var s = new Sessions();
                var ended = new List<string>();
                s.Settled = a => ended.Add(a.Id);
                var m = AskMsg("1", "a", "ls"); m["client"] = "Codex";
                s.Event(m, At(0));
                s.Later("1");
                Equal("1", string.Join(" ", ended));
                Equal(AskKind.TimedOut, s.Ordered().Single().Asks.Single().Kind);
            });

            Test("the same command finishing settles only that request", () =>
            {
                var s = new Sessions();
                var ended = new List<string>();
                s.Settled = a => ended.Add(a.Id);
                s.Event(AskMsg("1", "a", "make"), At(0));
                s.Event(AskMsg("2", "a", "rm old"), At(1));
                s.Event(AskMsg("3", "b", "make"), At(2));
                s.Event(Msg("PostToolUse", "a", "match", "Bash:make"), At(5));
                Equal("2 3", Asks(s));
                s.Event(Msg("PostToolUseFailure", "a", "match", "Bash:rm old"), At(6));
                Equal("3", Asks(s));
                Equal("1 2", string.Join(" ", ended));
            });

            Test("a reminder, another command or an earlier command reporting late settles nothing", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "make"), At(10));
                s.Event(Msg("Notification", "a"), At(16));
                s.Event(Msg("PostToolUse", "a", "match", "Bash:ls"), At(17));
                s.Event(Msg("PostToolUse", "a", "match", "Bash:make", "time", At(9).Ticks.ToString()), At(18));
                s.Event(Msg("Stop", "a", "time", At(8).Ticks.ToString()), At(19));
                Equal("1", Asks(s));
                Equal(State.NeedsYou, s.Ordered().Single().State);
            });

            foreach (var ending in new[] { "Stop", "StopFailure", "Interrupt", "UserPromptSubmit", "SessionEnd" })
                Test(ending + " settles every request of that session and no other", () =>
                {
                    var s = new Sessions();
                    s.Event(AskMsg("1", "a", "one"), At(0));
                    s.Event(AskMsg("2", "a", "two"), At(1));
                    s.Event(AskMsg("3", "b", "three"), At(2));
                    s.Event(Msg(ending, "a"), At(3));
                    Equal("3", Asks(s));
                });

            Test("questions and plans cannot be answered on the notch", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "Tea or coffee?", "question"), At(0));
                s.Event(AskMsg("2", "b", "Refactor", "plan"), At(1));
                s.Event(AskMsg("3", "c", "ls"), At(2));
                Equal("False False True", string.Join(" ", s.Ordered().Select(x => x.Asks[0].CanAnswer)));
                Equal(null, s.Answered("1", true, At(3)));
                Equal("1 2 3", Asks(s));
            });

            Test("an unknown kind of request cannot be answered", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "ls", "something new"), At(0));
                Equal(false, s.NextAsk.CanAnswer);
            });

            Test("a helper that ran out of time leaves the session waiting without Allow", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "ls"), At(0));
                s.HelperGone("1", true);
                Equal(State.NeedsYou, s.Ordered().Single().State);
                Equal(false, s.NextAsk.CanAnswer);
                Equal(null, s.Answered("1", true, At(1)));
            });

            Test("a helper that was stopped takes its request with it", () =>
            {
                var s = new Sessions();
                s.Event(Msg("UserPromptSubmit", "a"), At(0));
                s.Event(AskMsg("1", "a", "ls"), At(1));
                s.HelperGone("1", false);
                Equal(null, s.NextAsk);
                Equal(State.Working, s.Ordered().Single().State);
            });

            Test("an answer goes to its own request only, and only once", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "one"), At(0));
                s.Event(AskMsg("2", "b", "two"), At(1));
                Equal("2", s.Answered("2", true, At(2)).Id);
                Equal("1", Asks(s));
                Equal(null, s.Answered("2", true, At(3)));
                Equal(State.Working, s.Ordered().Single(x => x.Id == "b").State);
            });

            Test("a finished alert lasts 6 seconds, and longer while the pointer is over it", () =>
            {
                var s = new Sessions();
                s.Event(Msg("Stop", "a"), At(0));
                s.Tick(At(5.9), false); Equal("a", s.JustFinished.Id);
                s.Tick(At(8), true); Equal("a", s.JustFinished.Id);
                s.Tick(At(8.1), false); Equal(null, s.JustFinished);
                Equal(State.Finished, s.Ordered().Single().State);
            });

            Test("a finished alert goes when its session starts working again or ends", () =>
            {
                var s = new Sessions();
                s.Event(Msg("Stop", "a"), At(0));
                s.Event(Msg("UserPromptSubmit", "a"), At(1));
                Equal(null, s.JustFinished);
                s.Event(Msg("Stop", "a"), At(2));
                s.Event(Msg("SessionEnd", "a"), At(3));
                Equal(null, s.JustFinished);
            });

            Test("Dismiss and Open session turn finished into idle", () =>
            {
                var s = new Sessions();
                s.Event(Msg("Stop", "a"), At(0));
                s.Event(Msg("Stop", "b"), At(1));
                s.Dismiss("a"); s.Opened("b");
                Equal("Idle Idle", string.Join(" ", s.Ordered().Select(x => x.State)));
                Equal(null, s.JustFinished);
            });

            Test("Open session folds a request but keeps it waiting", () =>
            {
                var s = new Sessions();
                s.Event(AskMsg("1", "a", "ls"), At(0));
                s.Opened("a");
                Equal(null, s.NextAsk);
                Equal("1", Asks(s));
            });

            Test("a session is forgotten after 12 silent hours, and its helper is let go", () =>
            {
                var s = new Sessions();
                var ended = new List<string>();
                s.Settled = a => ended.Add(a.Id);
                s.Event(AskMsg("1", "old", "ls"), At(0));
                s.Event(Msg("Stop", "new"), At(3600));
                s.Tick(At(12 * 3600 - 1), false);
                Equal(2, s.Ordered().Count);
                s.Tick(At(12 * 3600 + 1), false);
                Equal("new", Names(s.Ordered()));
                Equal("1", string.Join(" ", ended));
            });

            Test("for two seconds after a click it is known what was clicked", () =>
            {
                foreach (bool allow in new[] { true, false })
                {
                    var s = new Sessions();
                    s.Event(AskMsg("1", "a", "one"), At(0)); Equal(null, s.JustAnswered);
                    s.Answered("1", allow, At(1));
                    Equal("1", s.JustAnswered.Id); Equal(allow, s.JustAnswered.Allowed); Equal(At(3), s.Due(true));
                    s.Tick(At(2.9), true); Equal("1", s.JustAnswered.Id);
                    s.Tick(At(3), true); Equal(null, s.JustAnswered, "a resting pointer does not keep it"); Equal(1, s.Count);
                }
            });

            Test("a session known only from a held command stays until its answer was shown", () =>
            {
                foreach (bool ends in new[] { false, true })
                {
                    var s = new Sessions();
                    var m = AskMsg("1", "a", "ls"); m["brief"] = "yes"; s.Event(m, At(0));
                    s.Answered("1", false, At(1)); Equal(1, s.Count); Equal(false, s.JustAnswered.Allowed);
                    if (ends) s.Event(Msg("SessionEnd", "a"), At(1.5)); else s.Tick(At(3), true);
                    Equal(0, s.Count); Equal(null, s.JustAnswered);
                }
            });

            Test("a session known only from held commands leaves once none of them waits", () =>
            {
                Func<string, Dictionary<string, string>> held = id => { var m = AskMsg(id, "a", "rm -r old"); m["brief"] = "yes"; return m; };
                foreach (string end in new[] { "answered", "stopped", "out of time" })
                {
                    var s = new Sessions();
                    s.Event(held("1"), At(0)); s.Event(held("2"), At(1));
                    Action<string> settle = id => { if (end == "answered") { s.Answered(id, false, At(2)); s.Tick(At(4), false); } else s.HelperGone(id, end == "out of time"); };
                    settle("1"); Equal(1, s.Count, end + ", one still waits");
                    settle("2"); Equal(0, s.Count, end);
                }
            });

            Test("a session that also reports by itself stays after a held command", () =>
            {
                foreach (bool before in new[] { true, false })
                {
                    var s = new Sessions();
                    var m = AskMsg("1", "a", "rm -r old"); m["brief"] = "yes";
                    if (before) s.Event(Msg("UserPromptSubmit", "a"), At(0));
                    s.Event(m, At(1));
                    if (!before) s.Event(Msg("Notification", "a"), At(2));
                    s.Answered("1", true, At(3)); s.Tick(At(5), false); Equal(1, s.Count); Equal(State.Working, s.ById("a").State);
                }
            });

            Test("an event from before the last change does not bring the old state back", () =>
            {
                var s = new Sessions();
                s.Event(Msg("Stop", "a", "time", At(5).Ticks.ToString()), At(5.1));
                s.Event(Msg("UserPromptSubmit", "a", "time", At(4).Ticks.ToString()), At(5.2));
                Equal(State.Finished, s.Ordered().Single().State);
            });

            Test("a command that finishes late does not reopen a finished session", () =>
            {
                var s = new Sessions();
                s.Event(Msg("Stop", "a"), At(5));
                s.Event(Msg("PostToolUse", "a", "match", "Bash:ls"), At(6));
                Equal(State.Finished, s.Ordered().Single().State);
            });

            Test("a session first seen in the middle of its work counts as working", () =>
            {
                var s = new Sessions();
                s.Event(Msg("PostToolUse", "a", "match", "Bash:ls"), At(0));
                Equal(State.Working, s.Ordered().Single().State);
            });

            Test("rows keep their place while the pointer is over the list, and new ones go last", () =>
            {
                var s = new Sessions();
                s.Event(Msg("UserPromptSubmit", "a"), At(0));
                s.Event(Msg("UserPromptSubmit", "b"), At(1));
                var frozen = s.Ordered().Select(x => x.Id).ToList();
                s.Event(AskMsg("1", "c", "ls"), At(2));
                s.Event(AskMsg("2", "b", "ls"), At(3));
                Equal("a b c", Names(s.Ordered(frozen)));
                Equal("c b a", Names(s.Ordered()));
            });

            Test("a finished session stays when Claude pauses it, until the user has seen it", () =>
            {
                Func<Sessions> paused = () =>
                {
                    var p = new Sessions();
                    p.Event(Msg("Stop", "a", "place", "desktop app", "summary", "All done"), At(0));
                    p.Event(Msg("SessionEnd", "a", "reason", "other"), At(90));
                    Equal(State.Finished, p.Ordered().Single().State); return p;
                };
                var s = paused(); s.Dismiss("a"); Equal(0, s.Count, "dismissed");
                s = paused(); s.Opened("a"); Equal(0, s.Count, "opened on the notch");
                s = paused(); s.Event(Msg("UserPromptSubmit", "a"), At(200)); Equal(State.Working, s.Ordered().Single().State, "a new prompt");
                s = paused(); s.Event(Msg("SessionStart", "a"), At(200)); Equal(State.Idle, s.Ordered().Single().State, "opened in Claude, which starts it again");
                s.Event(Msg("SessionEnd", "a", "reason", "other"), At(300)); Equal(0, s.Count, "paused again, with nothing new to see");
                s = paused(); s.Tick(At(12 * 3600 + 91), false); Equal(0, s.Count, "after 12 hours");
            });

            Test("any other session goes as soon as it ends", () =>
            {
                foreach (string gone in new[] { "UserPromptSubmit|desktop app|other", "SessionStart|desktop app|other", "Interrupt|desktop app|other", "Stop|terminal|other",
                                                "Stop|desktop app|clear", "Stop|desktop app|prompt_input_exit", "Stop|desktop app|logout", "Stop|desktop app|resume", "Stop|desktop app|unload" })
                {
                    var part = gone.Split('|');  // the last thing it did, where it runs, why it ended
                    var s = new Sessions();
                    s.Event(Msg(part[0], "a", "place", part[1]), At(0)); s.Event(Msg("SessionEnd", "a", "reason", part[2]), At(1)); Equal(0, s.Count, gone);
                }
                var old = new Sessions();
                old.Event(Msg("Stop", "a", "place", "desktop app"), At(0)); old.Event(Msg("SessionEnd", "a"), At(1)); Equal(1, old.Count, "an older mod gives no reason");
            });

            Test("without the Claude app its paused sessions go too, and it is looked for once a minute at most", () =>
            {
                var s = new Sessions(); bool runs = true; int asked = 0; s.AppRuns = () => { asked++; return runs; };
                foreach (string id in new[] { "a", "b" }) s.Event(Msg("Stop", id, "place", "desktop app"), At(0));
                s.Tick(At(1), false); Equal(0, asked, "nothing is paused");
                s.Event(Msg("SessionEnd", "a", "reason", "other"), At(10)); s.Tick(At(10), false); Equal(2, s.Count); Equal(At(70), s.Due(false));
                s.Tick(At(69), false); Equal(1, asked);
                runs = false; s.Tick(At(70), false); Equal("b", Names(s.Ordered()));
            });

            Test("a session is opened by the id that the Claude app has for it, and only if it looks like one", () =>
            {
                var s = new Sessions();
                Func<string> link = () => SessionWindow.Link(s.ById("a"));
                s.Event(Msg("SessionStart", "a"), At(0)); Equal(null, link(), "no id yet");
                s.Event(Msg("UserPromptSubmit", "a", "app", "local_ab-1"), At(1)); Equal("claude://claude.ai/epitaxy/local_ab-1", link());
                s.Event(Msg("Stop", "a"), At(2)); Equal("claude://claude.ai/epitaxy/local_ab-1", link(), "still known");
                foreach (string odd in new[] { "local_", "local_a/../b", "local_a b", "local_a&b", "LOCAL_ab", "local_ab\n", "https://example.com", "local_" + new string('a', 65) })
                {
                    s.Event(Msg("Stop", "a", "app", odd), At(3)); Equal(null, link(), odd);
                }
            });

            Test("a terminal session in herdr is found by its pane, and only if pane and distribution look right", () =>
            {
                var s = new Sessions();
                Func<string, string, string> focus = (pane, distro) =>
                {
                    s.Event(Msg("SessionStart", "a", "place", "terminal", "pane", pane, "distro", distro), At(0));
                    s.Event(Msg("UserPromptSubmit", "a", "pane", "", "distro", ""), At(1));  // a message that does not say it changes nothing
                    return SessionWindow.FocusPane(s.ById("a"));
                };
                Equal("-d Ubuntu-22.04 -e sh -lc \"herdr agent focus w2:pC\"", focus("w2:pC", "Ubuntu-22.04"));
                Equal(null, focus("", "Ubuntu-22.04"), "started again outside herdr");
                foreach (string odd in new[] { "w2", "pC", "w2:pC;ls", "w2:pC ls", "w2:pC\n", "w2:pC\"", "$(ls):p1", "-h:p1", "w2:p\u00e9", "w2:p" + new string('1', 40) }) Equal(null, focus(odd, "Ubuntu-22.04"), odd);
                foreach (string odd in new[] { "", "-e", "--exec", "Ubuntu 22", "a\"b", "a\n", "a/b", new string('a', 70) }) Equal(null, focus("w2:pC", odd), odd);
            });

            Test("a message without a session or with an unknown event changes nothing", () =>
            {
                var s = new Sessions();
                s.Event(new Dictionary<string, string> { { "event", "Stop" } }, At(0));
                s.Event(new Dictionary<string, string>(), At(0));
                s.Event(Msg("SomethingNew", "a"), At(0));
                Equal(0, s.Ordered().Count);
            });
        }
    }
}
