using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SessionNotifier
{
    /// Turns the JSON that Claude or Codex gives a hook into the message for the notch, with only what the notch needs.
    static class HookEvent
    {
        const int MostTextBytes = 200000;  // more than this cannot be read on the notch anyway

        /// Returns null if this is not a usable hook event. Pane and distribution say where a terminal session is. A mod puts them
        /// into the JSON, a hook of Codex cannot do that and passes them as arguments.
        public static Dictionary<string, string> From(string json, string client, string place, string start, DateTime now, string pane = "", string distro = "")
        {
            object parsed;
            try { parsed = Json.Parse(json); }
            catch (FormatException) { return null; }

            var hook = parsed as Dictionary<string, object>;
            if (hook == null) return null;
            string name = Text(hook, "hook_event_name"), session = Text(hook, "session_id");
            if (name == "" || session == "") return null;
            if (name == "UserPromptSubmit" && Text(hook, "agent_id") != "") return null;  // for a subagent, but under the id of its parent

            // Not from Claude: what a mod adds for the notch.
            object value;
            var notch = (hook.TryGetValue("notch", out value) ? value as Dictionary<string, object> : null) ?? new Dictionary<string, object>();

            var m = new Dictionary<string, string>
            {
                { "event", name }, { "session", session }, { "client", client }, { "place", place },
                { "start", start != "" ? start : Text(hook, "cwd") }, { "title", Short(Text(hook, "session_title")) }, { "time", now.Ticks.ToString() },
                { "app", Text(notch, "app_session") }, { "pane", pane != "" ? pane : Text(notch, "pane") },  // where to find the session
                { "distro", distro != "" ? distro : Text(notch, "distro") }, { "agent", Text(hook, "agent_id") },
                { "limits", Limits(notch) }
            };
            if (name == "UserPromptSubmit") m["prompt"] = Short(Text(hook, "prompt"));
            if (name == "SessionEnd") m["reason"] = Text(hook, "reason");
            if (name == "Stop") m["summary"] = FirstLine(Text(hook, "last_assistant_message"));
            string error = Short(Text(hook, "error").Replace('_', ' '));
            if (name == "StopFailure") m["summary"] = "Stopped by an error" + (error == "" ? "" : ": " + error);
            if (name == "PostToolUse" || name == "PostToolUseFailure") m["match"] = Match(hook);
            if (name == "PermissionRequest") AddRequest(m, hook, notch);
            return m;
        }

        /// How much of the plan's limits is used, and when each starts again: "five_hour 47 TICKS;seven_day 78 TICKS". Anything unclear is left out.
        static string Limits(Dictionary<string, object> notch)
        {
            object value, used;
            DateTime until;
            var all = (notch.TryGetValue("limits", out value) ? value as List<object> : null) ?? new List<object>();
            var parts = new List<string>();
            foreach (string kind in new[] { "five_hour", "seven_day" })
            {
                var one = all.OfType<Dictionary<string, object>>().FirstOrDefault(l => Text(l, "kind") == kind);
                if (one == null || !one.TryGetValue("percentUsed", out used) || !(used is double) || (double)used < 0) continue;
                if (!DateTime.TryParse(Text(one, "resetsAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out until)) continue;
                parts.Add(kind + " " + (int)Math.Round(Math.Min(100, (double)used)) + " " + until.Ticks);
            }
            return string.Join(";", parts);
        }

        /// When a hook began, in nanoseconds since 1970, as "date +%s%N" gives it. Codex can start two hooks so close together
        /// that their helpers arrive in the wrong order.
        public static DateTime Began(string nanoseconds, DateTime now)
        {
            long since1970;
            bool known = long.TryParse(nanoseconds, NumberStyles.None, CultureInfo.InvariantCulture, out since1970);
            return known ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(since1970 / 100) : now;
        }

        static void AddRequest(Dictionary<string, string> m, Dictionary<string, object> hook, Dictionary<string, object> notch)
        {
            string tool = Text(hook, "tool_name"), kind = "permission", text = "";
            object value;
            var input = hook.TryGetValue("tool_input", out value) ? value as Dictionary<string, object> : null;

            if (tool == "AskUserQuestion")
            {
                kind = "question";
                var questions = input != null && input.TryGetValue("questions", out value) ? value as List<object> : null;
                var first = questions == null ? null : questions.FirstOrDefault() as Dictionary<string, object>;
                text = first == null ? "" : Text(first, "question");
            }
            else if (tool == "ExitPlanMode")
            {
                kind = "plan";
                text = input == null ? "" : FirstLine(Text(input, "plan"));
            }
            else if (input != null) text = What(tool, input);

            // Codex says why it asks. These are its own words, so they stand below the command and never in its place.
            // For access to the network the address is what gets allowed, so it is in the box too, where nothing is cut off.
            string reason = m["client"] == "Codex" && tool == "Bash" && input != null ? Text(input, "description").Trim() : "";
            if (reason.StartsWith("network-access ", StringComparison.Ordinal) && !text.Contains(reason)) text += "\n" + reason;

            bool tooLong = Encoding.UTF8.GetByteCount(text) > MostTextBytes;
            if (kind == "permission" && (tooLong || text.Trim() == "")) kind = "unclear";  // no Allow for what cannot be shown in full
            m["id"] = Guid.NewGuid().ToString("N");
            m["kind"] = kind;
            m["tool"] = tool;
            m["text"] = tooLong ? Short(text) + "\n(too long to show here)" : text;
            m["match"] = Match(hook);

            // A mod that holds a command says what the command would change, and that nothing else
            // will be heard from the session ("brief").
            string effect = Text(notch, "effect").Trim();
            bool unboxed = input != null && input.TryGetValue("dangerouslyDisableSandbox", out value) && value is bool && (bool)value;
            if (effect == "" && unboxed) effect = "Would run outside the sandbox";
            if (effect == "" && reason != "") effect = "Codex says: " + reason;
            m["effect"] = effect.Length <= 300 ? effect : effect.Substring(0, char.IsHighSurrogate(effect[298]) ? 298 : 299) + "…";
            m["brief"] = notch.TryGetValue("brief", out value) && value is bool && (bool)value ? "yes" : "";
        }

        /// The full command, or the file or address a tool affects, or else the tool's name and everything it was given.
        static string What(string tool, Dictionary<string, object> input)
        {
            string field = null;
            switch (tool)
            {
                case "Bash": case "PowerShell": case "Monitor": case "apply_patch": return Text(input, "command");
                case "Edit": case "Write": case "MultiEdit": case "Read": field = "file_path"; break;
                case "NotebookEdit": field = "notebook_path"; break;
                case "WebFetch": field = "url"; break;
                case "WebSearch": field = "query"; break;
                default: return tool + "\n" + Json.Write(input);
            }
            string text = Text(input, field);
            return text != "" ? text : Json.Write(input);
        }

        /// The same for a request and for the event that says it was carried out. A hash, so the command is not repeated.
        /// A command counts alone: Codex gives its reason only with the request, and may leave out a last line break there.
        static string Match(Dictionary<string, object> hook)
        {
            object input;
            hook.TryGetValue("tool_input", out input);
            string tool = Text(hook, "tool_name"), command = "";
            var fields = input as Dictionary<string, object>;
            if (fields != null && (tool == "Bash" || tool == "apply_patch")) command = Text(fields, "command").Trim();
            using (var sha = SHA256.Create())
                return tool + ":" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(command != "" ? command : Json.Write(input))));
        }

        static string Text(Dictionary<string, object> o, string key)
        {
            object value;
            return o.TryGetValue(key, out value) ? value as string ?? "" : "";
        }

        /// The first line that says something, without Markdown signs.
        static string FirstLine(string text)
        {
            return Short(text.Split('\n').Select(l => l.Replace("**", "").Replace("`", "").Trim().TrimStart('#', '>', '-', '*', ' ')).FirstOrDefault(l => l != "") ?? "");
        }

        static string Short(string text)
        {
            text = text.Trim();
            return text.Length <= 200 ? text : text.Substring(0, char.IsHighSurrogate(text[199]) ? 199 : 200);
        }
    }
}
