using System;

namespace SessionNotifier
{
    /// The words the notch uses.
    static class Words
    {
        public static string Headline(int waiting, int all)
        {
            if (waiting == 0) return all == 1 ? "1 session" : all + " sessions";
            return waiting + " of " + all + (waiting == 1 ? " needs you" : " need you");
        }

        public static string Tray(int waiting)
        {
            return waiting == 0 ? "Nothing waiting" : waiting == 1 ? "1 session needs you" : waiting + " sessions need you";
        }

        public static string Age(TimeSpan t)
        {
            return t.TotalMinutes < 1 ? "now" : t.TotalHours < 1 ? (int)t.TotalMinutes + "m"
                 : t.TotalDays < 1 ? (int)t.TotalHours + "h" : (int)t.TotalDays + "d";
        }

        /// When Age will say something else.
        public static DateTime NextAge(DateTime since, DateTime now)
        {
            long unit = (now - since).TotalHours < 1 ? TimeSpan.TicksPerMinute : TimeSpan.TicksPerHour;
            return since.AddTicks(Math.Max(1, (now - since).Ticks / unit + 1) * unit);
        }

        public static string Where(Session s)
        {
            return (string.IsNullOrEmpty(s.Client) ? "Session" : s.Client) + (string.IsNullOrEmpty(s.Place) ? "" : ", " + s.Place);
        }

        public static string StateOf(Session s)
        {
            return s.State == State.NeedsYou ? "Needs you" : s.State == State.Working ? "Working"
                 : s.State == State.Idle ? "Idle" : s.Failed ? "Stopped" : "Finished";
        }

        /// What an alert's title says after the session's name.
        public static string Title(Ask a, Session s)
        {
            return a == null ? (s.Failed ? " stopped" : " finished") : a.Allowed != null ? "" : a.Kind == AskKind.Question ? " has a question"
                 : a.Kind == AskKind.Plan ? " has a plan to approve" : " needs you";
        }

        /// What a session wants to do with the command, file, address or tool shown below it.
        public static string Wants(string tool)
        {
            switch (tool)
            {
                case "Bash": case "PowerShell": case "Monitor": return "wants to run";
                case "Edit": case "Write": case "MultiEdit": case "NotebookEdit": case "apply_patch": return "wants to edit";
                case "Read": return "wants to read";
                case "WebFetch": return "wants to fetch";
                case "WebSearch": return "wants to search for";
                default: return "wants to use a tool";  // its name is in the box, where nothing is cut off
            }
        }
    }
}
