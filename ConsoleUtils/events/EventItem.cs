using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace events
{
    /// <summary>One event with everything that is shown, so it can be drawn again later.</summary>
    internal record EventItem(DateTime Time, string Host, int? Level, string Channel, string Provider, int? Pid, int Id, string User, string Description, string Xml = null)
    {
        public static readonly string[] LevelNames = { "Log", "Critical", "Error", "Warning", "Info", "Verbose" };

        public string LevelName => Level is >= 0 and <= 5 ? LevelNames[Level.Value] : "Unknown";

        /// <summary>Events without a level and those that are always logged (0, like the audits in Security) pass each level.</summary>
        public bool Matches(Settings settings)
        {
            if (Level > settings.Level)
                return false;
            if (settings.Channels.Count > 0 && !settings.Channels.Contains(Channel, StringComparer.OrdinalIgnoreCase))
                return false;
            foreach (string word in settings.Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                bool not = word.Length > 1 && word[0] == '-';
                if (Contains(not ? word.Substring(1) : word) == not)
                    return false;
            }
            return true;
        }

        bool Contains(string word) =>
            new[] { Description, Provider, Channel, User, Id.ToString(CultureInfo.InvariantCulture) }
                .Any(t => t != null && t.Contains(word, StringComparison.OrdinalIgnoreCase));

        public string TimeText => Time.ToString("yyyy-MM-dd HH\\:mm\\:ss.fff", CultureInfo.InvariantCulture);

        /// <summary>The lines to show, each with its colored parts.</summary>
        public List<List<Part>> Lines(string view, Theme theme)
        {
            var result = new List<List<Part>>();
            string[] description = Clean(Description).Split('\n');
            if (view == "line")
            {
                result.Add(new List<Part>
                {
                    new(Time.ToString("HH\\:mm\\:ss ", CultureInfo.InvariantCulture), theme.Time),
                    new(LevelName.PadRight(9), theme.Level(Level)),
                    new(Clean(Provider), theme.Provider), new(" ", theme.Text), new(Id.ToString(CultureInfo.InvariantCulture), theme.Id), new("  ", theme.Text),
                    new(string.Join(" ", description.Select(l => l.Trim()).Where(l => l.Length > 0)), theme.Text)
                });
                return result;
            }

            result.Add(new List<Part>
            {
                new(TimeText, theme.Time), new(", ", theme.Dim), new(Host, theme.Dim), new(", ", theme.Dim), new(LevelName, theme.Level(Level)), new(", ", theme.Dim),
                new(Clean(Channel), theme.Channel), new(":", theme.Dim), new(Clean(Provider), theme.Provider), new(" (Pid: ", theme.Dim), new(Pid?.ToString(CultureInfo.InvariantCulture) ?? "", theme.Text),
                new("), Event-ID: ", theme.Dim), new(Id.ToString(CultureInfo.InvariantCulture), theme.Id), new(", User: ", theme.Dim), new(User, theme.User), new(":", theme.Dim)
            });
            foreach (string line in description)
                result.Add(new List<Part> { new(line, theme.Text) });
            result.Add(new List<Part>());
            return result;
        }

        /// <summary>The text of events comes from any program, so it must not control the terminal.</summary>
        static string Clean(string text) =>
            string.Concat((text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Select(c => char.IsControl(c) && c != '\n' && c != '\t' ? '\u00b7' : c)).TrimEnd();
    }

    internal record Part(string Text, string Color);
}
