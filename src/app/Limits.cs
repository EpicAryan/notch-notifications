using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SessionNotifier
{
    /// One limit of the plan that the sessions use.
    sealed class Limit
    {
        public string Name, Short;
        public int Used;        // in percent
        public DateTime Until;  // then it starts again
        public bool Tight { get { return Used >= 90; } }
    }

    /// How much of the plan's limits is used. The numbers come with the answers of the sessions, and the last answer counts.
    /// They are shown only if the user switched that on in the tray menu.
    sealed class Limits
    {
        const string Line = "limits=on";  // in the file that also remembers the place of the notch

        public bool On;
        List<Limit> last = new List<Limit>();

        public static bool WasOn(string saved) { return saved.Split('\n').Contains(Line); }

        public string Save(string places) { return On ? places + "\n" + Line : places; }

        /// The helper writes "five_hour 47 TICKS;seven_day 78 TICKS". Most messages have none, and then the last ones stay.
        public void Take(IDictionary<string, string> message)
        {
            string text, client;
            if (!message.TryGetValue("limits", out text) || text == "") return;
            string whose = message.TryGetValue("client", out client) && client != "" ? client + ", " : "";
            last = text.Split(';').Select(one => Regex.Match(one, @"\A(five_hour|seven_day) ([0-9]{1,3}) ([0-9]{1,18})\z")).Where(m => m.Success).Select(m =>
            {
                bool week = m.Groups[1].Value == "seven_day";
                return new Limit
                {
                    Name = whose + (week ? "week" : "5 hours"), Short = week ? "Week" : "5 h",
                    Used = int.Parse(m.Groups[2].Value), Until = new DateTime(long.Parse(m.Groups[3].Value), DateTimeKind.Utc)
                };
            }).ToList();
        }

        /// One that has started again since the last answer is left out: nobody knows its number yet.
        public List<Limit> Shown(DateTime now) { return On ? last.Where(l => l.Until > now).ToList() : new List<Limit>(); }
    }
}
