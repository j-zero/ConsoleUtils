using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Pastel;

namespace known
{
    /// <summary>Editor for ~/.ssh/known_hosts, with a view of the keys in ssh-agent.</summary>
    internal static class Program
    {
        const string Color1 = "bright-green", Color2 = "green";
        const int Ok = 0, Error = 1, Different = 10, Unknown = 11;

        static int Main(string[] args) => ConsoleHelper.Run(() => MainCore(args));

        static int MainCore(string[] args)
        {
            string path = KnownHosts.DefaultPath, theme = "monokai";
            bool names = false;
            var words = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
                switch (args[i])
                {
                    case "-h" or "--help": ShowHelp(); return Ok;
                    case "-f" or "--file": path = Value(); break;
                    case "--theme":
                        theme = Value();
                        if (!ScreenTheme.Names.Contains(theme)) throw new ArgumentException($"--theme expects {string.Join(" or ", ScreenTheme.Names)}.");
                        break;
                    case "--names": names = true; break;
                    case { } option when option.StartsWith('-'): throw new ArgumentException($"Unknown option {option}, see known --help.");
                    default: words.Add(args[i]); break;
                }
            }
            Console.OutputEncoding = new UTF8Encoding(false);
            string command = words.Count > 0 ? words[0] : ConsoleHelper.IsInteractive && !names ? "edit" : "list";
            words = words.Skip(1).ToList();
            var file = new KnownHosts(path);
            switch (command)
            {
                case "edit":
                    if (!ConsoleHelper.IsInteractive)
                        throw new InvalidOperationException("The editor needs a console, use list, check or remove here.");
                    FullScreen.Run(new Editor(file, new ScreenTheme(theme)), new object());
                    return Ok;
                case "list": return List(file, string.Join(" ", words), names);
                case "check": return Check(file, words);
                case "remove": return Remove(file, words);
                case "agent":
                    foreach (var (blob, comment) in Agent.List())
                        Console.WriteLine($"{KeyInfo.Name(blob),-12} {KeyInfo.Fingerprint(blob).Pastel(ColorTheme.DarkText)}  {string.Concat(comment.Where(c => !char.IsControl(c)))}");
                    return Ok;
                default: throw new ArgumentException($"Unknown command {command}, see known --help.");
            }
        }

        static int List(KnownHosts file, string text, bool names)
        {
            string host = HostName.Normalize(text);
            var lines = file.Lines.Where(l => l.IsEntry && (text == "" || Editor.IsFound(l, text, host))).ToList();
            if (names) // for scripts, only what somebody can connect to
            {
                foreach (string name in lines.Where(l => l.Marker == "").SelectMany(l => l.PlainNames).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
                    Console.WriteLine(name);
                return Ok;
            }
            var problems = file.FindProblems();
            int width = Math.Min(50, lines.Select(l => l.IsHashed ? 13 : l.Names.Length).DefaultIfEmpty().Max());
            foreach (var line in lines)
            {
                string note = problems.TryGetValue(line, out string problem) ? problem.Pastel(ColorTheme.Error1) : line.Marker.Pastel(ColorTheme.HighLight2);
                Console.WriteLine($"{(line.IsHashed ? "(hidden name)" : Editor.Printable(line.Names)).PadRight(width)}  {KeyInfo.Name(line.Blob).PadRight(12).Pastel(ColorTheme.HighLight1)} {line.Fingerprint.Pastel(ColorTheme.DarkText)}  {note}".TrimEnd());
            }
            foreach (var line in file.Lines.Where(l => l.IsDamaged && text == ""))
                ConsoleHelper.WriteError($"Line {file.Lines.ToList().IndexOf(line) + 1}: {problems[line]}");
            return text != "" && lines.Count == 0 ? Error : Ok;
        }

        static int Check(KnownHosts file, List<string> hosts)
        {
            if (hosts.Count == 0)
                throw new ArgumentException("check needs the name of a server.");
            int result = Ok;
            foreach (string host in hosts)
            {
                var server = ServerKeys.Ask(HostName.Normalize(host), file.Lines).GetAwaiter().GetResult();
                foreach (var (state, now, known) in server.Keys)
                {
                    Console.WriteLine($"{server.Host}  {KeyInfo.Name(now.Blob),-12} {now.Fingerprint}  " + state switch
                    {
                        KeyState.Same => "the same".Pastel("green"),
                        KeyState.New => "not in the file".Pastel(ColorTheme.HighLight2),
                        KeyState.Changed => "CHANGED".Pastel(ColorTheme.Error1) + $", the file has {known.Fingerprint}",
                        _ => "REVOKED".Pastel(ColorTheme.Error1)
                    });
                }
                result = server.IsChanged ? Different : result == Ok && server.IsNew ? Unknown : result;
            }
            return result;
        }

        static int Remove(KnownHosts file, List<string> hosts)
        {
            if (hosts.Count == 0)
                throw new ArgumentException("remove needs the name of a host.");
            int result = Ok;
            foreach (string host in hosts)
            {
                string name = HostName.Normalize(host);
                // patterns may be for other hosts, too
                var lines = file.Entries.Where(l => l.Marker == "" && (l.IsHashed ? l.Matches(name) : l.PlainNames.Contains(name, StringComparer.OrdinalIgnoreCase))).ToList();
                if (lines.Count == 0)
                {
                    ConsoleHelper.WriteError($"{name} is not in {file.Path}.");
                    result = Error;
                }
                foreach (var line in lines)
                {
                    var others = line.IsHashed ? Array.Empty<string>() : line.Names.Split(',').Where(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (others.Length > 0) file.Replace(line, line.With(names: string.Join(",", others)));
                    else file.Remove(new[] { line });
                    Console.WriteLine($"{name}  {KeyInfo.Name(line.Blob),-12} {line.Fingerprint}  removed" + (others.Length > 0 ? $", kept for {string.Join(",", others)}" : ""));
                }
            }
            if (file.Changes > 0)
                file.Save();
            return result;
        }

        static void ShowHelp()
        {
            Console.WriteLine($"{"known".Pastel(Color1)} is part of {ConsoleHelper.GetVersionString(Color2, Color2)}");
            Console.WriteLine($"Usage: {"known".Pastel(Color1)} [{"command".Pastel(Color2)}] [{"options".Pastel(Color2)}]");
            Console.WriteLine();
            Console.WriteLine("Editor for the servers in ~/.ssh/known_hosts, with a view of the keys in ssh-agent.");
            Console.WriteLine();
            foreach (var (name, text) in new[]
            {
                ("edit", "the editor, also without a command"),
                ("list [text]", "show the entries, only those with this text"),
                ("check <host> [...]", $"compare the keys of a server; exit code {Ok} the same, {Different} changed or revoked, {Unknown} not in the file"),
                ("remove <host> [...]", "remove a host, the old file is kept as known_hosts.old"),
                ("agent", "list the keys in ssh-agent"),
                ("", ""),
                ("-f, --file <file>", "another file"),
                ("--names", "list only the names, for scripts"),
                ("--theme <name>", "monokai (default) or terminal, the colors of your console"),
                ("-h, --help", "show this help")
            })
                Console.WriteLine($"  {name.PadRight(21).Pastel(Color1)} {text}".TrimEnd());
            Console.WriteLine();
            Console.WriteLine("Hosts with another port are written as host:2222 or [host]:2222.");
        }
    }
}
