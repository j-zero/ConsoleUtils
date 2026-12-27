#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Git
{
    /// <summary>The settings of git, from the files of the system, the user and the repository.</summary>
    internal class GitConfig
    {
        readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        static string Home => Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home ? home : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        static string UserDirectory => Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(Home, ".config"), "git");

        public GitConfig(string repositoryFile)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM")))
                Read(OperatingSystem.IsWindows()
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "etc", "gitconfig")
                    : "/etc/gitconfig", 0);

            string global = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
            if (global != null)
                Read(global, 0);
            else
            {
                Read(Path.Combine(UserDirectory, "config"), 0);
                Read(Path.Combine(Home, ".gitconfig"), 0);
            }
            Read(repositoryFile, 0);
        }

        public string Get(string name) => _values.TryGetValue(name, out string value) ? value : null;

        public bool? GetBool(string name)
        {
            switch (Get(name)?.ToLowerInvariant())
            {
                case "true": case "yes": case "on": case "1": return true;
                case "false": case "no": case "off": case "0": case "": return false;
                default: return null;
            }
        }

        /// <summary>The user's own list of files to ignore.</summary>
        public string ExcludesFile => Get("core.excludesfile") is { Length: > 0 } file ? Expand(file) : Path.Combine(UserDirectory, "ignore");

        static string Expand(string path) => path.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(Home, path.Substring(2)) : path;

        void Read(string file, int depth)
        {
            if (file.Length == 0 || depth > 5 || !File.Exists(file))
                return;

            string section = "";
            string[] lines;
            try { lines = File.ReadAllLines(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return; }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith('['))
                {
                    int end = line.LastIndexOf(']');
                    if (end < 0)
                        continue;
                    section = line.Substring(1, end - 1).Replace(" \"", ".").Replace("\"", "");
                    line = line.Substring(end + 1).Trim();
                }
                if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                    continue;
                while (line.EndsWith('\\') && i + 1 < lines.Length)
                    line = line.Substring(0, line.Length - 1) + lines[++i].Trim();

                int equal = line.IndexOf('=');
                string name = section + "." + (equal < 0 ? line : line.Substring(0, equal).Trim());
                string value = equal < 0 ? "true" : Unquote(line.Substring(equal + 1).Trim());
                _values[name] = value;
                if (name.Equals("include.path", StringComparison.OrdinalIgnoreCase))
                    Read(Path.Combine(Path.GetDirectoryName(file) ?? "", Expand(value)), depth + 1);
            }
        }

        static string Unquote(string text)
        {
            var result = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                    quoted = !quoted;
                else if (c == '\\' && i + 1 < text.Length)
                    result.Append(text[++i] switch { 'n' => '\n', 't' => '\t', var other => other });
                else if (!quoted && (c == '#' || c == ';'))
                    break;
                else
                    result.Append(c);
            }
            return quoted ? result.ToString() : result.ToString().TrimEnd();
        }
    }
}
