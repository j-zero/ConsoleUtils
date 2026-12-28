using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace lognote
{
    /// <summary>~/.logrc with lines like "author = me".</summary>
    internal sealed class Settings
    {
        public string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify) is { Length: > 0 } documents ? documents : Home, "LogNote");
        public string Theme = "monokai", Author = "", Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en";

        static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string DefaultPath => Path.Combine(Home, ".logrc");

        public void Load(string path)
        {
            if (!File.Exists(path))
                return;
            foreach (var (line, number) in File.ReadLines(path).Select((l, i) => (l.Trim(), i + 1)))
            {
                if (line == "" || line[0] == '#')
                    continue;
                int equals = line.IndexOf('=');
                try
                {
                    if (equals < 0) throw new ArgumentException("this is no setting, write name = value");
                    Set(line.Substring(0, equals).Trim(), System.Text.RegularExpressions.Regex.Replace(line.Substring(equals + 1), @"\s#.*$", "").Trim()); // a comment behind it
                }
                catch (ArgumentException ex) { ConsoleHelper.WriteError($"{path}, line {number}: {ex.Message}"); }
            }
        }

        public void Set(string name, string value)
        {
            string OneOf(params string[] values) => values.Contains(value) ? value : throw new ArgumentException($"{name} expects {string.Join(" or ", values)}.");
            switch (name)
            {
                case "folder": Folder = value == "~" ? Home : value.StartsWith("~/") || value.StartsWith("~\\") ? Path.Combine(Home, value.Substring(2)) : value != "" ? value : throw new ArgumentException("folder needs a path."); break;
                case "theme": Theme = OneOf(ScreenTheme.Names); break;
                case "author": Author = value; break;
                case "language": Language = OneOf("en", "de"); break;
                default: throw new ArgumentException($"unknown setting {name}");
            }
        }
    }
}
