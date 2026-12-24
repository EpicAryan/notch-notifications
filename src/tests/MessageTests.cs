using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SessionNotifier
{
    static partial class Tests
    {
        static bool Refuses(Action action)
        {
            try { action(); return false; }
            catch (FormatException) { return true; }
        }

        static Dictionary<string, string> FromHook(string json) { return HookEvent.From(json, "Claude", "terminal", "/home/me/shop", T0); }

        static string AskJson(string tool, string input)
        {
            return "{\"session_id\":\"abc\",\"cwd\":\"/home/me/shop/src\",\"hook_event_name\":\"PermissionRequest\",\"tool_name\":\"" + tool + "\",\"tool_input\":" + input + "}";
        }

        static void MessageTests()
        {
            Test("JSON is read, with nesting, escapes and numbers", () =>
            {
                var o = (Dictionary<string, object>)Json.Parse(" {\"a\": [1, -2.5e2, true, null], \"b\": {\"c\": \"x\\n\\u00e9\\\"\\/\\ud83d\\ude00\"}} ");
                Equal("1 -250 True ", string.Join(" ", (List<object>)o["a"]));
                Equal("x\né\"/😀", ((Dictionary<string, object>)o["b"])["c"]);
            });

            Test("anything that is not exactly JSON is refused", () =>
            {
                foreach (string bad in new[] { "", " ", "{", "[1,]", "{\"a\":1,}", "{\"a\" 1}", "{a:1}", "\"open", "\"a\nb\"", "\"\\x\"", "\"\\u12\"", "01", "1.", "+1", "tru", "nul", "{} {}", "{\"a\":1,\"a\":2}", "'a'", new string('[', 100000) })
                    True(Refuses(() => Json.Parse(bad)), "accepted: " + (bad.Length > 40 ? bad.Substring(0, 40) : bad));
            });

            Test("the same content is written the same way, whatever its order", () =>
                Equal(Json.Write(Json.Parse("{\"b\":[1,\"x\\n\"],\"a\":{\"d\":null,\"c\":false}}")), Json.Write(Json.Parse("{ \"a\":{\"c\":false,\"d\":null}, \"b\":[1.0,\"x\\u000a\"] }"))));

            Test("a message survives the pipe format", () =>
            {
                var m = new Dictionary<string, string> { { "text", "rm -rf ./a\nb é 日本 😀" }, { "empty", "" }, { "long", new string('x', 100000) } };
                var back = Wire.Unpack(Wire.Pack(m));
                Equal(3, back.Count);
                foreach (var pair in m) Equal(pair.Value, back[pair.Key]);
            });

            Test("a damaged message is refused and never crashes", () =>
            {
                byte[] good = Wire.Pack(new Dictionary<string, string> { { "event", "Stop" }, { "session", "abc" } });
                for (int cut = 0; cut < good.Length; cut++) True(Refuses(() => Wire.Unpack(good.Take(cut).ToArray())), "accepted when cut at " + cut);
                True(Refuses(() => Wire.Unpack(good.Concat(new byte[] { 1 }).ToArray())), "accepted with an extra byte");
                var random = new Random(3);
                for (int i = 0; i < 3000; i++)
                {
                    byte[] bytes = (byte[])good.Clone();
                    for (int n = random.Next(1, 5); n > 0; n--) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
                    try { Wire.Unpack(bytes); } catch (FormatException) { }
                }
            });

            Test("a hook event becomes a message without private extras", () =>
            {
                var m = FromHook("{\"session_id\":\"abc\",\"cwd\":\"/home/me/shop/src\",\"hook_event_name\":\"Stop\",\"session_title\":\"Shop work\",\"transcript_path\":\"/secret\",\"last_assistant_message\":\"\\n## **Done.** All `42` tests pass\\nMore text\"}");
                Equal("Stop|abc|Claude|terminal|/home/me/shop|Shop work|Done. All 42 tests pass", string.Join("|", new[] { "event", "session", "client", "place", "start", "title", "summary" }.Select(k => m[k])));
                True(!m.Values.Any(v => v.Contains("secret") || v.Contains("More text")), "only what is needed is sent");
            });

            Test("a prompt is shortened to its beginning, and an error says what it was", () =>
            {
                Equal(200, FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"UserPromptSubmit\",\"prompt\":\"" + new string('p', 5000) + "\"}")["prompt"].Length);
                Equal("Stopped by an error: rate limit", FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"StopFailure\",\"error\":\"rate_limit\"}")["summary"]);
                Equal("Stopped by an error", FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"StopFailure\"}")["summary"]);
                Equal("other", FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"SessionEnd\",\"reason\":\"other\"}")["reason"]);
            });

            Test("each tool shows what it is about to do", () =>
            {
                Func<string, string, string> shown = (tool, input) => FromHook(AskJson(tool, input))["text"];
                Equal("ls -la\npwd", shown("Bash", "{\"command\":\"ls -la\\npwd\",\"description\":\"harmless, trust me\"}"));
                Equal("/a/b.ts", shown("Edit", "{\"file_path\":\"/a/b.ts\",\"old_string\":\"x\",\"new_string\":\"y\"}"));
                Equal("/a/n.ipynb", shown("NotebookEdit", "{\"notebook_path\":\"/a/n.ipynb\"}"));
                Equal("https://x.example/a", shown("WebFetch", "{\"url\":\"https://x.example/a\",\"prompt\":\"read\"}"));
                Equal("mcp__mail__send\n{\"body\":\"hi\",\"to\":\"bob\"}", shown("mcp__mail__send", "{\"to\":\"bob\",\"body\":\"hi\"}"), "with the whole name of the tool, however long");
                Equal("{\"file\":1}", shown("Edit", "{\"file\":1}"));
            });

            Test("permission, question and plan are told apart, and each request has its own ID", () =>
            {
                var a = FromHook(AskJson("Bash", "{\"command\":\"ls\"}")); var b = FromHook(AskJson("Bash", "{\"command\":\"ls\"}"));
                Equal("permission", a["kind"]); True(a["id"] != b["id"] && a["id"].Length >= 32, "IDs differ");
                var q = FromHook(AskJson("AskUserQuestion", "{\"questions\":[{\"question\":\"Tea or coffee?\",\"options\":[]}]}"));
                Equal("question|Tea or coffee?", q["kind"] + "|" + q["text"]);
                var p = FromHook(AskJson("ExitPlanMode", "{\"plan\":\"# Move refunds\\n1. Do it\"}"));
                Equal("plan|Move refunds", p["kind"] + "|" + p["text"]);
            });

            Test("a request that cannot be shown in full can only be answered in Claude", () =>
            {
                foreach (string input in new[] { "{\"command\":\"\"}", "{\"command\":\"" + new string('x', 200001) + "\"}", "{}", "null", "\"text\"" })
                    Equal("unclear", FromHook(AskJson("Bash", input))["kind"], input.Length > 50 ? "very long" : input);
                Equal("unclear", FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"PermissionRequest\"}")["kind"]);
            });

            Test("the limits of the plan are passed on in a fixed order, and anything unclear about them is left out", () =>
            {
                Func<string, string> limits = list => { string said; FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"Stop\",\"notch\":{\"limits\":" + list + "}}").TryGetValue("limits", out said); return said; };
                Func<string, string, string, string> one = (kind, used, until) => "{\"kind\":\"" + kind + "\",\"percentUsed\":" + used + ",\"resetsAt\":" + until + "}";
                string at = "\"2026-12-24T22:50:00.000Z\"", ticks = new DateTime(2026, 12, 24, 22, 50, 0, DateTimeKind.Utc).Ticks.ToString();
                Equal("five_hour 47 " + ticks + ";seven_day 78 " + ticks, limits("[" + one("seven_day", "78", at) + "," + one("five_hour", "47.4", at) + "]"));
                Equal("five_hour 47 " + ticks, limits("[" + one("five_hour", "47", "\"2026-12-25T04:20:00+05:30\"") + "]"), "another time zone");
                Equal("five_hour 100 " + ticks, limits("[" + one("five_hour", "130", at) + "]"), "past the limit");
                foreach (string odd in new[] { "[]", "null", "5", "{}", "[5,null,\"x\",{}]", "[" + one("spend_limit", "5", at) + "]", "[" + one("five_hour", "\"47\"", at) + "]",
                                               "[" + one("five_hour", "-1", at) + "]", "[" + one("five_hour", "47", "\"soon\"") + "]", "[" + one("five_hour", "47", "null") + "]" })
                    Equal("", limits(odd), odd);
                Equal("", FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"Stop\"}")["limits"], "without a word about limits");
            });

            Test("a mod that holds a command can say what it would change, and that it reports nothing else", () =>
            {
                Func<string, Dictionary<string, string>> held = notch => FromHook(AskJson("Bash", "{\"command\":\"rm -r old\"}").Replace("{\"session_id\"", "{\"notch\":" + notch + ",\"session_id\""));
                var m = held("{\"effect\":\"Guard: would delete 3 files\",\"brief\":true}");
                Equal("Guard: would delete 3 files|yes|rm -r old|permission", m["effect"] + "|" + m["brief"] + "|" + m["text"] + "|" + m["kind"]);
                string cut = held("{\"effect\":\"" + new string('x', 999) + "\"}")["effect"];
                True(cut.Length <= 400 && cut.EndsWith("…"), "a cut can be seen");
                foreach (string odd in new[] { "5", "null", "{}", "{\"effect\":5,\"brief\":\"no\"}", "[true]" })
                    Equal("|", held(odd)["effect"] + "|" + held(odd)["brief"], odd);
            });

            Test("the id that the Claude app has for a session is passed on, so that the session can be opened", () =>
            {
                Func<string, string> app = notch => FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"SessionStart\",\"notch\":" + notch + "}")["app"];
                Equal("local_ab-1", app("{\"app_session\":\"local_ab-1\"}"));
                foreach (string odd in new[] { "{}", "null", "7", "{\"app_session\":7}" }) Equal("", app(odd), odd);
            });

            Test("the pane and the distribution of a terminal session are passed on, so that it can be found", () =>
            {
                var m = FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"Stop\",\"notch\":{\"pane\":\"w2:pC\",\"distro\":\"Ubuntu-22.04\"}}"); Equal("w2:pC in Ubuntu-22.04", m["pane"] + " in " + m["distro"]);
                m = FromHook("{\"session_id\":\"a\",\"hook_event_name\":\"Stop\"}"); Equal(" in ", m["pane"] + " in " + m["distro"]);
            });

            Test("a command that would leave the sandbox says so", () =>
            {
                Func<string, string> effect = input => FromHook(AskJson("Bash", input))["effect"];
                Equal("Would run outside the sandbox", effect("{\"command\":\"ls\",\"dangerouslyDisableSandbox\":true}"));
                foreach (string usual in new[] { "{\"command\":\"ls\"}", "{\"command\":\"ls\",\"dangerouslyDisableSandbox\":false}" }) Equal("", effect(usual), usual);
            });

            Test("a finished command matches its own request and no other", () =>
            {
                string ask = FromHook(AskJson("Bash", "{\"command\":\"make\",\"description\":\"Build\"}"))["match"];
                Func<string, string, string> done = (tool, input) => FromHook(AskJson(tool, input).Replace("PermissionRequest", "PostToolUse"))["match"];
                Equal(ask, done("Bash", "{\"description\":\"Build\",\"command\":\"make\"}"));
                True(ask != done("Bash", "{\"command\":\"make all\",\"description\":\"Build\"}") && ask != done("PowerShell", "{\"command\":\"make\",\"description\":\"Build\"}"), "others differ");
                True(!ask.Contains("make"), "the command itself is not repeated");
            });

            Test("input that is not a usable hook event is ignored", () =>
            {
                foreach (string bad in new[] { "", "not json", "[]", "null", "{}", "{\"hook_event_name\":\"Stop\"}", "{\"session_id\":\"a\"}", "{\"session_id\":5,\"hook_event_name\":\"Stop\"}" })
                    Equal(null, FromHook(bad), bad);
            });

            CodexTests();
        }
    }
}
