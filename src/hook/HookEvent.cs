using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SessionNotifier
{
    /// Turns the JSON that Claude or Codex gives a hook into the message for the notch, with only what the notch needs.
    static class HookEvent
    {
        const int MostTextBytes = 200000;  // more than this cannot be read on the notch anyway

        /// Returns null if this is not a usable hook event.
        public static Dictionary<string, string> From(string json, string client, string place, string start, DateTime now)
        {
            object parsed;
            try { parsed = Json.Parse(json); }
            catch (FormatException) { return null; }

            var hook = parsed as Dictionary<string, object>;
            if (hook == null) return null;
            string name = Text(hook, "hook_event_name"), session = Text(hook, "session_id");
            if (name == "" || session == "") return null;

            // Not from Claude: what a mod adds for the notch.
            object value;
            var notch = (hook.TryGetValue("notch", out value) ? value as Dictionary<string, object> : null) ?? new Dictionary<string, object>();

            var m = new Dictionary<string, string>
            {
                { "event", name }, { "session", session }, { "client", client }, { "place", place },
                { "start", start != "" ? start : Text(hook, "cwd") }, { "title", Short(Text(hook, "session_title")) }, { "time", now.Ticks.ToString() },
                { "app", Text(notch, "app_session") }, { "pane", Text(notch, "pane") }, { "distro", Text(notch, "distro") }  // where to find the session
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
        static string Match(Dictionary<string, object> hook)
        {
            object input;
            hook.TryGetValue("tool_input", out input);
            using (var sha = SHA256.Create())
                return Text(hook, "tool_name") + ":" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Json.Write(input))));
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
