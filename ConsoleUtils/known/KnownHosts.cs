using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace known
{
    /// <summary>
    /// One line of known_hosts. Lines that are no entries (comments, empty or damaged ones) are kept as they are.
    /// The text has one character for each byte, so nothing is lost.
    /// </summary>
    internal sealed class Line
    {
        static readonly char[] Blank = { ' ', '\t' };

        public string Raw { get; }
        /// <summary>LF, CRLF, or nothing at the end of the file.</summary>
        public string End { get; }
        /// <summary>The line of the file this one was made from, null for a new one.</summary>
        public Line Origin { get; }

        public bool IsEntry { get; }
        /// <summary>Has text, but ssh cannot use it.</summary>
        public bool IsDamaged { get; }
        public string Marker { get; } = "";
        public string Names { get; } = "";
        public string KeyType { get; } = "";
        public string Key { get; } = "";
        public string Comment { get; } = "";
        public byte[] Blob { get; }

        public Line(string raw, string end, Line origin = null, bool isNew = false)
        {
            Raw = raw;
            End = end;
            Origin = isNew ? null : origin ?? this;

            string rest = raw.Trim(Blank);
            if (rest.Length == 0 || rest[0] == '#')
                return;
            string Next()
            {
                int blank = rest.IndexOfAny(Blank);
                string field = blank < 0 ? rest : rest.Substring(0, blank);
                rest = blank < 0 ? "" : rest.Substring(blank).TrimStart(Blank);
                return field;
            }
            string names = Next(), marker = "";
            if (names[0] == '@')
                (marker, names) = (names, rest.Length > 0 ? Next() : "");
            string type = Next(), key = Next();
            byte[] blob = null;
            try { blob = Convert.FromBase64String(key); }
            catch (FormatException) { }
            if (names == "" || marker is not ("" or "@revoked" or "@cert-authority") || blob == null || KeyInfo.TypeOf(blob) != type)
            {
                IsDamaged = true;
                return;
            }
            (IsEntry, Marker, Names, KeyType, Key, Comment, Blob) = (true, marker, names, type, key, rest, blob);
        }

        /// <summary>The same entry with other values.</summary>
        public Line With(string marker = null, string names = null, string type = null, string key = null) =>
            new Line(string.Join(" ", new[] { marker ?? Marker, names ?? Names, type ?? KeyType, key ?? Key, Comment }.Where(f => f.Length > 0)), End, Origin, Origin == null);

        public bool IsHashed => Names.StartsWith("|1|", StringComparison.Ordinal);

        public string Fingerprint => KeyInfo.Fingerprint(Blob);

        /// <summary>The names without patterns, and without those that are hidden.</summary>
        public IEnumerable<string> PlainNames => IsHashed ? Enumerable.Empty<string>() : Names.Split(',').Where(n => n.Length > 0 && n.IndexOfAny(new[] { '*', '?', '!' }) < 0);

        /// <summary>Does ssh use this entry for the host? The name is written like in the file, see <see cref="HostName.Normalize"/>.</summary>
        public bool Matches(string host)
        {
            host = host.ToLowerInvariant();
            if (IsHashed)
            {
                string[] parts = Names.Split('|'); // "", "1", salt, hash
                try
                {
                    return parts.Length == 4 && HMACSHA1.HashData(Convert.FromBase64String(parts[2]), Encoding.UTF8.GetBytes(host)).AsSpan().SequenceEqual(Convert.FromBase64String(parts[3]));
                }
                catch (FormatException) { return false; }
            }
            bool found = false;
            foreach (string name in Names.Split(','))
            {
                bool not = name.StartsWith('!');
                if (!Regex.IsMatch(host, "^" + Regex.Escape(not ? name.Substring(1) : name).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    continue;
                if (not)
                    return false;
                found = true;
            }
            return found;
        }
    }

    internal static class HostName
    {
        /// <summary>user@host:2222 or ssh://host:2222 as it is written in the file: [host]:2222. Port 22 is left out.</summary>
        public static string Normalize(string text)
        {
            text = text.Trim();
            if (text.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(6).TrimEnd('/');
            text = text.Substring(text.LastIndexOf('@') + 1).ToLowerInvariant();
            var (host, port) = Split(text);
            return port == 22 ? host : $"[{host}]:{port}";
        }

        public static (string Host, int Port) Split(string name)
        {
            var match = Regex.Match(name, @"^(?:\[(?<host>[^\]]+)\](?::(?<port>\d+))?|(?<host>[^:]+):(?<port>\d+))$"); // a name with several colons is an IPv6 address
            return match.Success ? (match.Groups["host"].Value, int.TryParse(match.Groups["port"].Value, out int port) ? port : 22) : (name, 22);
        }
    }

    internal static class KeyInfo
    {
        public static string Fingerprint(byte[] blob) => "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');

        /// <summary>The fields of a key: each has its length in front.</summary>
        static List<byte[]> Fields(byte[] blob)
        {
            var result = new List<byte[]>();
            for (int at = 0; at + 4 <= blob.Length;)
            {
                uint length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(at));
                if (length > blob.Length - at - 4)
                    break;
                result.Add(blob.AsSpan(at + 4, (int)length).ToArray());
                at += 4 + (int)length;
            }
            return result;
        }

        public static string TypeOf(byte[] blob) => Fields(blob) is { Count: > 1 } fields ? Encoding.ASCII.GetString(fields[0]) : null;

        /// <summary>Bits of an RSA or DSA key, 0 for the others, which have fixed sizes.</summary>
        public static int Bits(byte[] blob)
        {
            var fields = Fields(blob);
            byte[] number = TypeOf(blob) switch { "ssh-rsa" when fields.Count > 2 => fields[2], "ssh-dss" => fields[1], _ => null };
            if (number == null)
                return 0;
            var digits = number.AsSpan().TrimStart((byte)0);
            return digits.Length == 0 ? 0 : digits.Length * 8 - System.Numerics.BitOperations.LeadingZeroCount((uint)digits[0]) + 24;
        }

        /// <summary>ED25519, RSA 3072, ECDSA 256 …</summary>
        public static string Name(byte[] blob)
        {
            string type = TypeOf(blob) ?? "?";
            int bits = Bits(blob);
            return type switch
            {
                "ssh-ed25519" => "ED25519",
                "ssh-rsa" => "RSA " + bits,
                "ssh-dss" => "DSA " + bits,
                _ when type.StartsWith("ecdsa-sha2-nistp", StringComparison.Ordinal) => "ECDSA " + type.Substring(16),
                "sk-ssh-ed25519@openssh.com" => "ED25519-SK",
                _ when type.StartsWith("sk-ecdsa", StringComparison.Ordinal) => "ECDSA-SK",
                _ => type
            };
        }
    }

    /// <summary>The file with its changes, which are only written by <see cref="Save"/>.</summary>
    internal sealed class KnownHosts
    {
        const UnixFileMode OnlyMe = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        readonly Stack<Line[]> _history = new Stack<Line[]>();
        Line[] _loaded = Array.Empty<Line>();

        public string Path { get; }
        public IReadOnlyList<Line> Lines { get; private set; } = Array.Empty<Line>();
        public IEnumerable<Line> Entries => Lines.Where(l => l.IsEntry);

        public static string DefaultPath => System.IO.Path.Combine(SshDirectory, "known_hosts");
        public static string SshDirectory => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");

        public KnownHosts(string path)
        {
            Path = path;
            Load();
        }

        public void Load()
        {
            _loaded = Read();
            Lines = _loaded;
            _history.Clear();
        }

        /// <summary>A missing file is an empty one, ssh makes it with the first host.</summary>
        Line[] Read()
        {
            if (!File.Exists(Path))
                return Array.Empty<Line>();
            string text = Encoding.Latin1.GetString(File.ReadAllBytes(Path));
            return Regex.Matches(text, @"([^\n]*?)(\r?\n|\z)").Where(m => m.Length > 0).Select(m => new Line(m.Groups[1].Value, m.Groups[2].Value)).ToArray();
        }

        // ---- changes ------------------------------------------------------------------------------

        public int Changes => _loaded.Except(Lines.Select(l => l.Origin)).Count() + Lines.Count(l => l.Origin != l);

        public void Remove(IEnumerable<Line> lines)
        {
            var remove = lines.ToHashSet();
            Change(Lines.Where(l => !remove.Contains(l)).ToArray());
        }

        public Line Replace(Line line, Line other)
        {
            Change(Lines.Select(l => l == line ? other : l).ToArray());
            return other;
        }

        public void Add(IEnumerable<string> lines)
        {
            string end = Lines.Count > 0 && Lines[0].End == "\r\n" ? "\r\n" : "\n";
            Change(Lines.Concat(lines.Select(l => new Line(l, end, isNew: true))).ToArray());
        }

        void Change(Line[] lines)
        {
            _history.Push(Lines.ToArray());
            Lines = lines;
        }

        /// <summary>Several changes that are undone together. If one fails, none is made.</summary>
        public void Atomic(Action changes)
        {
            int count = _history.Count;
            var before = Lines;
            try
            {
                changes();
            }
            catch
            {
                while (_history.Count > count) Undo();
                throw;
            }
            while (_history.Count > count) _history.Pop();
            if (Lines != before)
                _history.Push(before.ToArray());
        }

        public bool Undo()
        {
            if (_history.Count == 0)
                return false;
            Lines = _history.Pop();
            return true;
        }

        /// <summary>
        /// Writes the changes into the file as it is now, so that what ssh has added in the meantime stays.
        /// The old file is kept as known_hosts.old, like ssh-keygen does it.
        /// </summary>
        /// <returns>The number of changes that were not possible, because the line is not there any more.</returns>
        public int Save()
        {
            var now = Lines.Where(l => l.Origin != null).ToDictionary(l => l.Origin);
            var open = _loaded.ToList();
            var result = new List<Line>();
            foreach (var line in Read())
            {
                int index = open.FindIndex(l => l.Raw == line.Raw);
                if (index < 0)
                {
                    result.Add(line);
                    continue;
                }
                if (now.TryGetValue(open[index], out var changed))
                    result.Add(new Line(changed.Raw, line.End));
                open.RemoveAt(index);
            }
            int lost = open.Count(l => now.TryGetValue(l, out var changed) && changed != l);
            result.AddRange(Lines.Where(l => l.Origin == null));

            var text = new StringBuilder();
            for (int i = 0; i < result.Count; i++)
                text.Append(result[i].Raw).Append(result[i].End == "" && i < result.Count - 1 ? "\n" : result[i].End);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path)));
            string real = File.Exists(Path) && File.ResolveLinkTarget(Path, true) is { } target ? target.FullName : Path;
            SafeFile.Write(Path, Encoding.Latin1.GetBytes(text.ToString()), System.IO.Path.GetFullPath(real) + ".old", OnlyMe);
            Load();
            return lost;
        }

        // ---- problems -----------------------------------------------------------------------------

        /// <summary>What is wrong with the lines, those without a problem are missing.</summary>
        public Dictionary<Line, string> FindProblems()
        {
            var result = new Dictionary<Line, string>();
            foreach (var line in Duplicates())
                result[line] = "duplicate";
            var keys = new Dictionary<(string, string), Line>();
            foreach (var line in Lines)
            {
                if (line.IsDamaged)
                    result[line] = "ssh cannot read this line";
                if (!line.IsEntry || result.ContainsKey(line) || line.Marker != "")
                    continue;
                if (line.KeyType == "ssh-dss")
                    result[line] = "DSA is not supported any more";
                else if (line.KeyType == "ssh-rsa" && KeyInfo.Bits(line.Blob) < 2048)
                    result[line] = "the key is too short";
                foreach (string name in line.PlainNames)
                    if (!keys.TryAdd((name.ToLowerInvariant(), line.KeyType), line) && keys[(name.ToLowerInvariant(), line.KeyType)] is { } other && other.Key != line.Key)
                    {
                        result.TryAdd(other, "several keys for " + name);
                        result.TryAdd(line, "several keys for " + name);
                    }
            }
            return result;
        }

        /// <summary>Entries that say nothing new, because one before has the same key for all their names.</summary>
        public List<Line> Duplicates()
        {
            var result = new List<Line>();
            var seen = new Dictionary<(string, string), HashSet<string>>();
            foreach (var line in Entries)
            {
                var names = line.Names.ToLowerInvariant().Split(',');
                if (names.Any(n => n.StartsWith('!')))
                    names = new[] { line.Names.ToLowerInvariant() }; // only means something as a whole
                if (line.IsHashed)
                    names = new[] { line.Names };
                if (!seen.TryGetValue((line.Marker, line.Key), out var before))
                    seen[(line.Marker, line.Key)] = before = new HashSet<string>();
                if (names.All(before.Contains))
                    result.Add(line);
                before.UnionWith(names);
            }
            return result;
        }
    }
}
