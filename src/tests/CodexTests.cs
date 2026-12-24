using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SessionNotifier
{
    /// Codex. The JSON has the shape that the real Codex 0.171 sent in a test with a pretended model.
    static partial class Tests
    {
        const string Subagent = "\"agent_id\":\"01a2a70a\",\"agent_type\":\"default\",";

        static string CodexJson(string name, string more)
        {
            return "{\"session_id\":\"abc\",\"turn_id\":\"01a2a706\",\"transcript_path\":\"/secret\",\"cwd\":\"/home/me/shop/src\",\"hook_event_name\":\"" + name + "\",\"model\":\"gpt\",\"permission_mode\":\"default\"," + more + "}";
        }

        static string CodexTool(string name, string tool, string input, string more = "") { return CodexJson(name, more + "\"tool_name\":\"" + tool + "\",\"tool_input\":" + input); }

        static Dictionary<string, string> FromCodex(string json, double began = 0) { return HookEvent.From(json, "Codex", "terminal", "/home/me/shop", At(began)); }

        static void CodexTests()
        {
            Test("a command that was answered in Codex matches its request, although Codex then leaves out the reason", () =>
            {
                string asked = FromCodex(CodexTool("PermissionRequest", "Bash", "{\"command\":\"touch a.txt\",\"description\":\"May I do this outside the sandbox?\"}"))["match"];
                Equal(asked, FromCodex(CodexTool("PostToolUse", "Bash", "{\"command\":\"touch a.txt\"}"))["match"]);
                True(asked != FromCodex(CodexTool("PostToolUse", "Bash", "{\"command\":\"touch b.txt\"}"))["match"], "another command does not");
            });

            Test("a patch matches its request, although the request lacks the last line break", () =>
            {
                const string patch = "*** Begin Patch\\n*** Add File: new.txt\\n+hello\\n*** End Patch";
                string asked = FromCodex(CodexTool("PermissionRequest", "apply_patch", "{\"command\":\"" + patch + "\"}"))["match"];
                Equal(asked, FromCodex(CodexTool("PostToolUse", "apply_patch", "{\"command\":\"" + patch + "\\n\"}"))["match"]);
                True(asked != FromCodex(CodexTool("PostToolUse", "Bash", "{\"command\":\"" + patch + "\"}"))["match"], "another tool does not");
            });

            Test("the prompt that a subagent gets is not the user's, but its requests count", () =>
            {
                Equal("Fix the cart", FromCodex(CodexJson("UserPromptSubmit", "\"prompt\":\"Fix the cart\""))["prompt"]);
                Equal(null, FromCodex(CodexJson("UserPromptSubmit", Subagent + "\"prompt\":\"Check the links\"")));
                Equal("make", FromCodex(CodexTool("PermissionRequest", "Bash", "{\"command\":\"make\"}", Subagent))["text"]);
                Equal("PostToolUse", FromCodex(CodexTool("PostToolUse", "Bash", "{\"command\":\"make\"}", Subagent))["event"]);
            });

            Test("Codex's reason stands under the command, as Codex's own words and never in its place", () =>
            {
                var m = FromCodex(CodexTool("PermissionRequest", "Bash", "{\"command\":\"npm ci\",\"description\":\"May I use the network?\"}"));
                Equal("npm ci|Codex says: May I use the network?|permission", m["text"] + "|" + m["effect"] + "|" + m["kind"]);
                Equal("", FromCodex(CodexTool("PermissionRequest", "Bash", "{\"command\":\"npm ci\"}"))["effect"], "without a reason");
                Equal("", FromCodex(CodexTool("PermissionRequest", "mcp__tasks__add", "{\"description\":\"Buy milk\"}"))["effect"], "there it is what the tool was given, and that is in the box already");
                Equal("", FromHook(AskJson("Bash", "{\"command\":\"ls\",\"description\":\"harmless, trust me\"}"))["effect"], "Claude's descriptions say nothing new");
            });

            Test("a request for the network shows the whole address in the box, because that is what gets allowed", () =>
            {
                string address = "network-access https://" + new string('a', 240) + ".example:443";
                Equal("curl x\n" + address, FromCodex(CodexTool("PermissionRequest", "Bash", "{\"command\":\"curl x\",\"description\":\"" + address + "\"}"))["text"]);
                Equal(address, FromCodex(CodexTool("PermissionRequest", "Bash", "{\"command\":\"" + address + "\",\"description\":\"" + address + "\"}"))["text"], "only once, when Codex does not know the command");
            });

            string subagentAsks = CodexTool("PermissionRequest", "Bash", "{\"command\":\"make\"}", Subagent), asks = CodexTool("PermissionRequest", "Bash", "{\"command\":\"ls\"}");
            string prompt = CodexJson("UserPromptSubmit", "\"prompt\":\"Go on\""), stop = CodexJson("Stop", "\"stop_hook_active\":false,\"last_assistant_message\":\"Done\"");

            Test("a subagent may ask after its parent has finished, and the answer does not set the session back to work", () =>
            {
                foreach (bool finished in new[] { true, false })
                {
                    var s = new Sessions();
                    s.Event(FromCodex(finished ? stop : prompt, 0), At(0));
                    var ask = s.Event(FromCodex(subagentAsks, 1), At(1)); Equal(State.NeedsYou, s.ById("abc").State);
                    s.Answered(ask.Id, true, At(2)); Equal(finished ? State.Finished : State.Working, s.ById("abc").State);
                }
            });

            Test("a subagent's request stays when its parent finishes, and goes with the next prompt", () =>
            {
                var s = new Sessions(); var over = new List<string>(); s.Settled = a => over.Add(a.Text);
                s.Event(FromCodex(prompt, 0), At(0)); s.Event(FromCodex(subagentAsks, 1), At(1)); s.Event(FromCodex(asks, 2), At(2));
                s.Event(FromCodex(stop, 3), At(3)); Equal("ls", string.Join(" ", over), "the parent's own request is over"); Equal(State.NeedsYou, s.ById("abc").State);
                s.Event(FromCodex(prompt, 4), At(4)); Equal("ls make", string.Join(" ", over)); Equal(State.Working, s.ById("abc").State);
            });

            Test("a prompt that was queued begins right after the end of a turn, and the end may arrive last", () =>
            {
                var s = new Sessions();
                s.Event(FromCodex(prompt, 2.43), At(2.9)); s.Event(FromCodex(stop, 2.36), At(3)); Equal(State.Working, s.ById("abc").State);
            });

            Test("the time of an event is when its hook began, as far as that can be read", () =>
            {
                Equal(new DateTime(2026, 12, 24, 7, 48, 20, DateTimeKind.Utc).AddTicks(8747086), HookEvent.Began("1798098500874708657", T0));
                foreach (string odd in new[] { "", "soon", "-5", "1.5", "99999999999999999999999" }) Equal(T0, HookEvent.Began(odd, T0), odd);
            });

            Test("a Codex session in herdr is opened by the pane and the distribution that its hook passes on", () =>
            {
                var s = new Sessions();
                s.Event(HookEvent.From(stop, "Codex", "terminal", "/home/me/shop", T0, "w2:pC", "Ubuntu-22.04"), T0);
                Equal("shop, w2:pC", s.ById("abc").Name + ", " + s.ById("abc").Pane); Equal("-d Ubuntu-22.04 -e sh -lc \"herdr agent focus w2:pC\"", SessionWindow.FocusPane(s.ById("abc")));
                s.Event(HookEvent.From(prompt, "Codex", "terminal", "/home/me/shop", At(1), "", "Ubuntu-22.04"), At(1)); Equal(null, SessionWindow.FocusPane(s.ById("abc")), "it goes on somewhere else, where the pane is not known");
            });
        }

        /// The real helper, called as the hook script calls it for a permission request.
        static Process CodexHelper(string pipe, string input)
        {
            var p = Process.Start(new ProcessStartInfo(helper, "--client Codex --place terminal --start /home/me/shop --time 1798098500874708657 --distro Ubuntu-22.04 --pane w2:pC --wait 60 --pipe " + pipe)
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
            p.StandardInput.Write(CodexTool("PermissionRequest", "Bash", input)); p.StandardInput.Close();
            return p;
        }

        static void CodexHelperTests()
        {
            Test("what the hook script passes on arrives, and a click on Allow is what the helper prints", () =>
            {
                using (var notch = new FakeNotch())
                {
                    var p = CodexHelper(notch.Pipe, "{\"command\":\"npm ci\",\"description\":\"Network?\"}");
                    True(Until(() => notch.Waiting.Count == 1), "it arrives");
                    var m = notch.Got[0];
                    Equal("Codex|terminal|/home/me/shop|w2:pC|Ubuntu-22.04|Codex says: Network?", string.Join("|", new[] { "client", "place", "start", "pane", "distro", "effect" }.Select(k => m[k])));
                    Equal(HookEvent.Began("1798098500874708657", T0).Ticks + "", m["time"]);
                    notch.Waiting["npm ci"].Answer(true);
                    Equal(AllowJson, Said(p));
                }
            });

            Test("a request that the notch cannot show goes back at once, because Codex asks only when the helper has ended", () =>
            {
                using (var notch = new FakeNotch())
                {
                    Equal("", Said(CodexHelper(notch.Pipe, "{\"command\":\"\"}")));
                    True(Until(() => notch.Gone.Count == 1), "the notch is told"); Equal(":True", notch.Gone[0], "that it has to be answered in Codex");
                }
            });
        }
    }
}
