#nullable disable
using System;
using System.Collections.Generic;
using System.IO;

namespace Git
{
    /// <summary>A line of .gitignore or .gitattributes.</summary>
    internal class GitPattern
    {
        public readonly bool Negated, OnlyDirectories;
        readonly bool _ignoreCase;
        readonly string[] _parts; // the pattern between the slashes
        readonly bool _onlyName;  // no slash: counts in every directory

        public GitPattern(string pattern, bool ignoreCase)
        {
            _ignoreCase = ignoreCase;
            if (pattern.StartsWith('!'))
            {
                Negated = true;
                pattern = pattern.Substring(1);
            }
            if (pattern.EndsWith('/'))
            {
                OnlyDirectories = true;
                pattern = pattern.Substring(0, pattern.Length - 1);
            }
            _onlyName = !pattern.Contains('/');
            _parts = pattern.TrimStart('/').Split('/');
        }

        /// <param name="path">Path relative to the directory of the pattern, with /.</param>
        public bool IsMatch(string path, bool isDirectory)
        {
            if (OnlyDirectories && !isDirectory)
                return false;
            if (_onlyName)
                return MatchName(_parts[0], path.Substring(path.LastIndexOf('/') + 1));

            // ** stands for any number of directories
            string[] names = path.Split('/');
            int p = 0, n = 0, retryPart = -1, retryName = 0;
            while (n < names.Length)
            {
                if (p < _parts.Length && _parts[p] == "**")
                {
                    if (p == _parts.Length - 1)
                        return true; // everything below
                    retryPart = ++p;
                    retryName = n;
                }
                else if (p < _parts.Length && MatchName(_parts[p], names[n]))
                {
                    p++;
                    n++;
                }
                else if (retryPart >= 0)
                {
                    p = retryPart;
                    n = ++retryName;
                }
                else
                    return false;
            }
            return p == _parts.Length;
        }

        bool Same(char a, char b) => a == b || _ignoreCase && char.ToLowerInvariant(a) == char.ToLowerInvariant(b);

        // *, ?, [a-z] and \ inside of a name
        bool MatchName(string pattern, string name)
        {
            int p = 0, n = 0, retryPattern = -1, retryName = 0;
            while (n < name.Length)
            {
                if (p < pattern.Length && pattern[p] == '*')
                {
                    retryPattern = ++p;
                    retryName = n;
                    continue;
                }

                int next = p;
                if (p < pattern.Length && MatchCharacter(pattern, ref next, name[n]))
                {
                    p = next;
                    n++;
                }
                else if (retryPattern >= 0)
                {
                    p = retryPattern;
                    n = ++retryName;
                }
                else
                    return false;
            }
            while (p < pattern.Length && pattern[p] == '*')
                p++;
            return p == pattern.Length;
        }

        bool MatchCharacter(string pattern, ref int p, char c)
        {
            char wanted = pattern[p++];
            if (wanted == '?')
                return true;
            if (wanted == '\\')
                return p < pattern.Length && Same(pattern[p++], c);
            if (wanted != '[')
                return Same(wanted, c);

            bool negated = p < pattern.Length && (pattern[p] == '!' || pattern[p] == '^');
            if (negated)
                p++;
            bool found = false;
            for (bool first = true; ; first = false)
            {
                if (p >= pattern.Length)
                    return false; // without an end it matches nothing
                char from = pattern[p++];
                if (from == ']' && !first)
                    break;
                if (from == '[' && p < pattern.Length && pattern[p] == ':' && pattern.IndexOf(":]", p, StringComparison.Ordinal) is int end && end > 0)
                {
                    found |= IsInClass(pattern.Substring(p + 1, end - p - 1), c);
                    p = end + 2;
                    continue;
                }
                if (from == '\\' && p < pattern.Length)
                    from = pattern[p++];
                char to = from;
                if (p + 1 < pattern.Length && pattern[p] == '-' && pattern[p + 1] != ']')
                {
                    to = pattern[p + 1];
                    p += 2;
                    if (to == '\\' && p < pattern.Length)
                        to = pattern[p++];
                }
                found |= c >= from && c <= to
                    || _ignoreCase && (char.ToLowerInvariant(c) >= from && char.ToLowerInvariant(c) <= to || char.ToUpperInvariant(c) >= from && char.ToUpperInvariant(c) <= to);
            }
            return found != negated;
        }

        static bool IsInClass(string name, char c)
        {
            switch (name)
            {
                case "alpha": return char.IsAsciiLetter(c);
                case "digit": return char.IsAsciiDigit(c);
                case "alnum": return char.IsAsciiLetterOrDigit(c);
                case "upper": return char.IsAsciiLetterUpper(c);
                case "lower": return char.IsAsciiLetterLower(c);
                case "xdigit": return char.IsAsciiHexDigit(c);
                case "space": return c == ' ' || c >= '\t' && c <= '\r';
                case "punct": return c > ' ' && c < 127 && !char.IsAsciiLetterOrDigit(c);
                default: return false;
            }
        }
    }

    /// <summary>The rules of one .gitignore and of all above it.</summary>
    internal class IgnoreRules
    {
        readonly IgnoreRules _parent;
        readonly int _baseLength; // of the directory with the file, with the / at the end
        readonly List<GitPattern> _patterns = new();

        public IgnoreRules(IgnoreRules parent, string file, string directory, bool ignoreCase)
        {
            _parent = parent;
            _baseLength = directory.Length == 0 ? 0 : directory.Length + 1;
            foreach (string text in GitObjects.ReadLines(file, !Path.GetFileName(file).StartsWith(".git", StringComparison.Ordinal)))
            {
                string line = text;
                while (line.EndsWith(' ') && !line.EndsWith("\\ ", StringComparison.Ordinal))
                    line = line.Substring(0, line.Length - 1);
                if (line.Length > 0 && line[0] != '#' && line != "/" && line != "!")
                    _patterns.Add(new GitPattern(line, ignoreCase));
            }
        }

        /// <summary>The last matching line counts, a file further down before one further up.</summary>
        public bool IsIgnored(string path, bool isDirectory)
        {
            for (var rules = this; rules != null; rules = rules._parent)
            {
                if (rules._patterns.Count == 0)
                    continue;
                string relative = path.Substring(rules._baseLength);
                for (int i = rules._patterns.Count - 1; i >= 0; i--)
                    if (rules._patterns[i].IsMatch(relative, isDirectory))
                        return !rules._patterns[i].Negated;
            }
            return false;
        }
    }

    /// <summary>What .gitattributes says about the line ends of a file.</summary>
    internal class GitAttributes
    {
        class Line
        {
            public GitPattern Pattern;
            public string[] Attributes;
            public int BaseLength;
        }

        readonly List<Line> _lines = new();
        readonly bool _ignoreCase;

        public GitAttributes(bool ignoreCase) { _ignoreCase = ignoreCase; }

        public void Add(string file, string directory)
        {
            foreach (string text in GitObjects.ReadLines(file, !Path.GetFileName(file).StartsWith(".git", StringComparison.Ordinal)))
            {
                string[] words = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 1 && words[0][0] != '#' && words[0][0] != '[')
                    _lines.Add(new Line { Pattern = new GitPattern(words[0], _ignoreCase), Attributes = words, BaseLength = directory.Length == 0 ? 0 : directory.Length + 1 });
            }
        }

        /// <summary>Text: "set", "unset", "auto" or null. Filter: its name or null.</summary>
        public void Get(string path, out string text, out string filter)
        {
            text = filter = null;
            foreach (var line in _lines)
            {
                if (!line.Pattern.IsMatch(path.Substring(line.BaseLength), false))
                    continue;
                for (int i = 1; i < line.Attributes.Length; i++)
                {
                    string a = line.Attributes[i];
                    if (a == "text" || a == "crlf") text = "set";
                    else if (a == "-text" || a == "binary" || a == "-crlf") text = "unset";
                    else if (a == "!text") text = null;
                    else if (a == "text=auto") text = "auto";
                    else if (a.StartsWith("eol=", StringComparison.Ordinal) && text == null) text = "set";
                    else if (a == "-filter" || a == "!filter") filter = null;
                    else if (a.StartsWith("filter=", StringComparison.Ordinal)) filter = a.Substring(7);
                }
            }
        }
    }
}
