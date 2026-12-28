using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace events
{
    /// <summary>The settings of the overlay. ~/.eventsrc has the same names, one "name = value" in each line.</summary>
    internal class Settings
    {
        public static readonly string[] Names = { "level", "channel", "filter", "query", "view", "logging", "log-format", "theme" };
        public static readonly string[] Views = { "full", "line" }, LogFormats = { "text", "colored", "xml" };

        public int Level = 5;
        /// <summary>Empty means all.</summary>
        public List<string> Channels = new List<string>();
        /// <summary>Words that an event has to contain, or must not contain with a minus in front.</summary>
        public string Filter = "";
        public string Query = "";
        public string View = "full";
        public bool Logging = true;
        public string LogFormat = "text";
        public string ThemeName = "monokai";

        public Theme Theme => Theme.Get(ThemeName);

        public void Set(string name, string value)
        {
            value = value.Trim();
            switch (name.Trim().ToLowerInvariant())
            {
                case "level":
                    Level = int.TryParse(value, out int level) && level is >= 0 and <= 5 ? level
                        : throw new ArgumentException($"level expects a number from 0 to 5, not \"{value}\".");
                    break;
                case "channel":
                    Channels = value.ToLowerInvariant() is "" or "all" ? new List<string>()
                        : value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    break;
                case "filter": Filter = value; break;
                case "query": Query = value; break;
                case "view": View = OneOf(name, value, Views); break;
                case "logging": Logging = OneOf(name, value, new[] { "on", "off" }) == "on"; break;
                case "log-format": LogFormat = OneOf(name, value, LogFormats); break;
                case "theme": ThemeName = OneOf(name, value, Theme.Names); break;
                default: throw new ArgumentException($"Unknown setting \"{name}\". Use {string.Join(", ", Names)}.");
            }
        }

        static string OneOf(string name, string value, string[] values) =>
            values.Contains(value.ToLowerInvariant()) ? value.ToLowerInvariant()
                : throw new ArgumentException($"{name} expects {string.Join(" or ", values)}, not \"{value}\".");

        public string Get(string name) => name switch
        {
            "level" => Level.ToString(),
            "channel" => Channels.Count == 0 ? "all" : string.Join("; ", Channels),
            "filter" => Filter,
            "query" => Query,
            "view" => View,
            "logging" => Logging ? "on" : "off",
            "log-format" => LogFormat,
            _ => ThemeName
        };

        // ---- ~/.eventsrc --------------------------------------------------------------------------

        /// <summary>~/.eventsrc, or the file named by the environment variable EVENTSRC.</summary>
        public static string ConfigPath => Environment.GetEnvironmentVariable("EVENTSRC") is { Length: > 0 } other ? other
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".eventsrc");

        static bool Split(string line, out string name, out string value)
        {
            int equals = line.IndexOf('=');
            name = (equals < 0 ? line : line.Substring(0, equals)).Trim().ToLowerInvariant();
            value = equals < 0 ? "" : line.Substring(equals + 1).Trim();
            return name.Length > 0 && name[0] != '#';
        }

        /// <summary>Wrong lines are reported and skipped, a missing file is fine.</summary>
        public void Load(string path, Action<string> warn)
        {
            if (!File.Exists(path))
                return;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!Split(lines[i], out string name, out string value))
                    continue;
                try { Set(name, value); }
                catch (ArgumentException ex) { warn($"{path}:{i + 1}: {ex.Message}"); }
            }
        }

        /// <summary>Writes all settings, comments and unknown lines of the file are kept.</summary>
        public void Save(string path)
        {
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string> { "# settings of events, change them there with the key O" };
            var written = new HashSet<string>();
            for (int i = 0; i < lines.Count; i++)
                if (Split(lines[i], out string name, out _) && Names.Contains(name))
                {
                    lines[i] = $"{name} = {Get(name)}";
                    written.Add(name);
                }
            lines.AddRange(Names.Where(n => !written.Contains(n)).Select(n => $"{n} = {Get(n)}"));

            string temp = path + ".tmp";
            File.WriteAllLines(temp, lines, new UTF8Encoding(false));
            File.Move(temp, path, true);
        }
    }
}
