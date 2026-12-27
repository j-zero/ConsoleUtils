using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Pastel;

namespace list
{
    /// <summary>Lists files. Options and output are those of eza (https://eza.rocks), plus some for Windows.</summary>
    internal class list
    {
        static CmdParser cmd;

        static readonly string color1 = "bright-magenta";
        static readonly string color2 = "magenta";

        static StreamWriter stdout;
        static ListView view;

        static bool showHidden;
        static bool failed;
        static Regex[] ignored; // --ignore-glob
        static bool gitIgnore;
        static int maxLevel = int.MaxValue;

        static void FlushOutput()
        {
            try { stdout?.Flush(); } catch { }
        }

        static void Main(string[] args)
        {
            windows.core.ConsoleWindow.UseUtf8();

            // buffered output: one write call instead of hundreds of tiny console writes
            stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 64 * 1024) { AutoFlush = false };
            Console.SetOut(stdout);
            AppDomain.CurrentDomain.ProcessExit += (sender, e) => FlushOutput();

            // "C:\some dir\" arrives with a quote at the end, because \" is an escaped quote
            cmd = new CmdParser(args.Select(a => a.EndsWith('"') ? a.TrimEnd('"') + "\\" : a).ToArray())
            {
                {"help", "", CmdCommandTypes.FLAG, "show list of command-line options" },

                {"oneline","1", CmdCommandTypes.FLAG, "display one entry per line" },
                {"long","l", CmdCommandTypes.FLAG, "display extended file metadata as a table" },
                {"grid","G", CmdCommandTypes.FLAG, "display entries as a grid (default)" },
                {"across","x", CmdCommandTypes.FLAG, "sort the grid across, rather than downwards" },
                {"recurse","R", CmdCommandTypes.FLAG, "recurse into directories" },
                {"tree","T", CmdCommandTypes.FLAG, "recurse into directories as a tree" },
                {"level","L", CmdCommandTypes.PARAMETER, String(null), "limit the depth of recursion" },
                {"width","w", CmdCommandTypes.PARAMETER, String(null), "set the width of the screen in columns" },

                {"classify","F", CmdCommandTypes.FLAG, "show the type behind the name (/ directory, * program, @ link)" },
                {"absolute","", CmdCommandTypes.FLAG, "show the absolute path" },
                {"color","", CmdCommandTypes.PARAMETER, String("auto"), "when to use colors (always, auto, never)" },
                {"icons","", CmdCommandTypes.FLAG, "show icons, needs a Nerd Font" },
                {"hyperlink","", CmdCommandTypes.FLAG, "show the entries as links" },
                {"no-quotes","", CmdCommandTypes.FLAG, "do not quote names with spaces" },

                {"all","a", CmdCommandTypes.FLAG, "show hidden files and names that start with a dot" },
                {"treat-dirs-as-files","d", CmdCommandTypes.FLAG, "list directories themselves, not their content" },
                {"only-dirs","D", CmdCommandTypes.FLAG, "list only directories" },
                {"only-files","f", CmdCommandTypes.FLAG, "list only files" },
                {"no-symlinks","", CmdCommandTypes.FLAG, "do not show symbolic links" },
                {"ignore-glob","I", CmdCommandTypes.PARAMETER, String(null), "patterns of names to ignore, separated by |" },

                {"sort","s", CmdCommandTypes.PARAMETER, String("name"), "sort field (name, Name, .name, .Name, size, extension, modified, age, accessed, created, type, none)" },
                {"reverse","r", CmdCommandTypes.FLAG, "reverse the sort order" },
                {"group-directories-first","", CmdCommandTypes.FLAG, "list directories before other files" },
                {"group-directories-last","", CmdCommandTypes.FLAG, "list directories after other files" },

                {"header","h", CmdCommandTypes.FLAG, "add a header line" },
                {"binary","b", CmdCommandTypes.FLAG, "sizes with binary prefixes (1 Ki = 1024 bytes)" },
                {"bytes","B", CmdCommandTypes.FLAG, "sizes in bytes" },
                {"time","t", CmdCommandTypes.PARAMETER, String(null), "which time to show (modified, accessed, created)" },
                {"modified","m", CmdCommandTypes.FLAG, "show the time of the last change (default)" },
                {"accessed","u", CmdCommandTypes.FLAG, "show the time of the last access" },
                {"created","U", CmdCommandTypes.FLAG, "show the time of creation" },
                {"time-style","", CmdCommandTypes.PARAMETER, String("default"), "how to show times (default, iso, long-iso, full-iso, relative, \"+%Y-%m-%d\")" },
                {"no-permissions","", CmdCommandTypes.FLAG, "leave out the attributes" },
                {"no-filesize","", CmdCommandTypes.FLAG, "leave out the size" },
                {"no-user","", CmdCommandTypes.FLAG, "leave out the owner" },
                {"no-time","", CmdCommandTypes.FLAG, "leave out the time" },
                {"extended","@", CmdCommandTypes.FLAG, "show NTFS alternate data streams" },

                {"git","", CmdCommandTypes.FLAG, "show the state in git: first the index, then the file (N new, M modified, D deleted, T type, I ignored, U conflict)" },
                {"git-ignore","", CmdCommandTypes.FLAG, "leave out what .gitignore excludes" },
                {"git-repos","", CmdCommandTypes.FLAG, "show the branch of repositories and if there are changes (| no, + yes)" },
                {"git-repos-no-status","", CmdCommandTypes.FLAG, "show only the branch of repositories, faster" },
                {"no-git","", CmdCommandTypes.FLAG, "switch the options for git off" },

                {"streams","", CmdCommandTypes.FLAG, "same as --extended" },
                {"encoding","", CmdCommandTypes.FLAG, "show the text encoding" },
                {"info","i", CmdCommandTypes.FLAG, "show file type, times, .NET version and digital signature" },
                {"full","", CmdCommandTypes.FLAG, "show everything there is" },

                {"path", "p", CmdCommandTypes.MULTIPE_PARAMETER, String(null), "files, directories, patterns or \\\\server" }
            };
            cmd.DefaultParameter = "path";

            try
            {
                cmd.Parse();
                if (cmd.HasFlag("help"))
                {
                    ShowHelp();
                    return;
                }
                Run();
            }
            catch (Exception ex)
            {
                FlushOutput();
                ConsoleHelper.WriteError(ex);
                Environment.Exit(1);
            }

            FlushOutput();
            if (windows.core.ConsoleWindow.IsStartedFromExplorer())
            {
                Console.WriteLine("\nPress any key to exit.");
                FlushOutput();
                Console.ReadKey();
            }
            if (failed)
                Environment.Exit(1);
        }

        static CmdParameters String(string value) => new CmdParameters() { { CmdParameterTypes.STRING, value } };

        static int? Number(string option)
        {
            string value = cmd[option].String;
            if (value == null)
                return null;
            if (!int.TryParse(value, out int number) || number < 1)
                throw new ArgumentException($"--{option} expects a number from 1 on, not \"{value}\"");
            return number;
        }

        static void Run()
        {
            switch (cmd["color"].String)
            {
                case "always": ConsoleExtensions.Enable(); break;
                case "never": ConsoleExtensions.Disable(); break;
                case "auto": break;
                default: throw new ArgumentException($"unknown value \"{cmd["color"].String}\" for --color, use always, auto or never");
            }

            bool full = cmd.HasFlag("full");
            showHidden = cmd.HasFlag("all") || full;
            gitIgnore = cmd.HasFlag("git-ignore") && !cmd.HasFlag("no-git");
            maxLevel = Number("level") ?? int.MaxValue;
            if (cmd["ignore-glob"].String != null)
                ignored = cmd["ignore-glob"].String.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(ListFormat.Wildcard).ToArray();
            Order(new List<ListItem>()); // an unknown sort field is an error, even if there is nothing to sort

            int? width = Number("width");
            view = new ListView(cmd)
            {
                Info = cmd.HasFlag("info") || full,
                Streams = cmd.HasFlag("extended") || cmd.HasFlag("streams") || full,
                Encoding = cmd.HasFlag("encoding"),
                Header = cmd.HasFlag("header"),
                FixedWidth = width,
            };
            view.Long = cmd.HasFlag("long") || view.Info || view.Streams || view.Encoding || view.Header;
            // like eza: one name per line for the next program in a pipe
            view.OneLine = cmd.HasFlag("oneline") || (Console.IsOutputRedirected && !cmd.HasFlag("grid") && !cmd.HasFlag("across") && width == null);

            string[] paths = cmd["path"].Strings.Where(p => p != null).ToArray();
            if (paths.Length == 0)
                paths = new[] { "." };

            var files = new List<ListItem>();
            var directories = new List<ListItem>();
            bool asFiles = cmd.HasFlag("treat-dirs-as-files");
            int shareLists = 0;

            foreach (string argument in paths)
            {
                string path = argument.Replace('/', '\\');

                if (path.StartsWith(@"\\") && path.Trim('\\').Length > 0 && !path.Trim('\\').Contains('\\')) // \\server
                {
                    var shares = FileAndDirectoryFilter.GetFilesFromFilter(path).Where(s => showHidden || !s.HasHiddenAttribute).ToList();
                    if (shares.Count == 0)
                        Error($"No shares found on \"{argument}\"");
                    if (paths.Length > 1 && shares.Count > 0)
                        Heading(argument, shareLists++ == 0);
                    view.Show(shares.OrderBy(s => s.Name, new NaturalComparer()).Select(s => new ListItem(s)).ToList());
                    continue;
                }

                var matches = path.IndexOfAny(new[] { '*', '?' }) >= 0
                    ? Expand(path)
                    : File.Exists(path) || Directory.Exists(path) ? new List<string> { path } : new List<string>();
                if (matches.Count == 0)
                    Error($"No files found for \"{argument}\"");

                foreach (string match in matches)
                {
                    var entry = new FilesystemEntryInfo(match);
                    if (entry.IsDirectory && !asFiles && !cmd.HasFlag("tree"))
                        directories.Add(new ListItem(entry) { Path = match });
                    else
                        files.Add(new ListItem(entry) { Path = match });
                }
            }

            if (files.Count > 0)
            {
                Order(files);
                if (cmd.HasFlag("tree") && !asFiles)
                    files = files.SelectMany(f => Tree(f, "", "", 0)).ToList();
                view.Show(files);
            }

            bool first = files.Count == 0 && shareLists == 0;
            bool headings = directories.Count > 1 || !first;
            Order(directories);
            foreach (var directory in directories)
            {
                ShowDirectory(directory.Path, headings, first, 1);
                first = false;
            }
        }

        static void Heading(string path, bool first)
        {
            if (!first)
                Console.WriteLine();
            Console.WriteLine($"{path}:");
        }

        static void ShowDirectory(string path, bool heading, bool first, int level)
        {
            if (heading)
                Heading(path, first);

            var entries = Read(path);
            view.Show(entries.Where(IsWanted).ToList());

            if (cmd.HasFlag("recurse") && level < maxLevel)
                foreach (var e in entries.Select(i => i.Entry).Where(e => e.IsDirectory && e.SymbolicTarget == null))
                    ShowDirectory(System.IO.Path.Combine(path == "." ? @".\" : path, e.Name), true, false, level + 1);
        }

        static IEnumerable<ListItem> Tree(ListItem item, string line, string indent, int level)
        {
            item.TreeLine = line;
            yield return item;

            var e = item.Entry;
            if (!e.IsDirectory || level >= maxLevel || (level > 0 && e.SymbolicTarget != null))
                yield break;

            var children = Read(e.FullPath).Where(c => IsWanted(c) || c.Entry.IsDirectory && cmd.HasFlag("only-files")).ToList();
            for (int i = 0; i < children.Count; i++)
            {
                bool last = i == children.Count - 1;
                foreach (var child in Tree(children[i], indent + (last ? "└── " : "├── "), indent + (last ? "    " : "│   "), level + 1))
                    yield return child;
            }
        }

        /// <summary>The visible content of a directory, sorted.</summary>
        static List<ListItem> Read(string path)
        {
            var entries = new List<ListItem>();
            try
            {
                foreach (FileSystemInfo info in new DirectoryInfo(path).EnumerateFileSystemInfos())
                {
                    if (!showHidden && (info.Name.StartsWith('.') || (info.Attributes & FileAttributes.Hidden) != 0))
                        continue;
                    if (IsIgnored(info.Name) || gitIgnore && GitView.IsIgnored(info))
                        continue;
                    entries.Add(new ListItem(new FilesystemEntryInfo(info)));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                Error(ex is UnauthorizedAccessException ? $"Access denied: \"{path}\"" : $"{path}: {ex.Message}");
            }
            Order(entries);
            return entries;
        }

        // --only-dirs, --only-files, --no-symlinks: what is shown, not where the recursion goes
        static bool IsWanted(ListItem item) =>
            !(cmd.HasFlag("only-dirs") && !item.Entry.IsDirectory)
            && !(cmd.HasFlag("only-files") && item.Entry.IsDirectory)
            && !(cmd.HasFlag("no-symlinks") && item.Entry.SymbolicTarget != null);

        static bool IsIgnored(string name) => ignored != null && ignored.Any(i => i.IsMatch(name));

        static void Error(string message)
        {
            FlushOutput(); // so that the message stands where it belongs
            ConsoleHelper.WriteError(message);
            failed = true;
        }

        /// <summary>The paths that match a pattern like "src\*.cs" or "**\*.txt", ** stands for any number of directories.</summary>
        static List<string> Expand(string path)
        {
            string root = System.IO.Path.GetPathRoot(path);
            var found = new List<string> { root };
            string[] parts = path.Substring(root.Length).Split('\\', StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                bool last = i == parts.Length - 1;
                var next = new List<string>();
                foreach (string directory in found)
                {
                    if (part == "**" && !last)
                    {
                        next.Add(directory);
                        AddDirectories(directory, next);
                    }
                    else if (part.IndexOfAny(new[] { '*', '?' }) < 0)
                    {
                        string p = System.IO.Path.Combine(directory, part);
                        if (Directory.Exists(p) || last && File.Exists(p))
                            next.Add(p);
                    }
                    else
                    {
                        var pattern = ListFormat.Wildcard(part);
                        foreach (var info in Content(directory))
                            if (pattern.IsMatch(info.Name) && (last || info is DirectoryInfo) && (showHidden || part.StartsWith('.') || !IsHidden(info)))
                                next.Add(System.IO.Path.Combine(directory, info.Name));
                    }
                }
                found = next;
            }
            return found.Where(f => !IsIgnored(System.IO.Path.GetFileName(f))).ToList();
        }

        static bool IsHidden(FileSystemInfo info) => info.Name.StartsWith('.') || (info.Attributes & FileAttributes.Hidden) != 0;

        static void AddDirectories(string directory, List<string> result)
        {
            foreach (var info in Content(directory))
            {
                if (info is not DirectoryInfo || (info.Attributes & FileAttributes.ReparsePoint) != 0 || !showHidden && IsHidden(info))
                    continue;
                string path = System.IO.Path.Combine(directory, info.Name);
                result.Add(path);
                AddDirectories(path, result);
            }
        }

        static List<FileSystemInfo> Content(string directory)
        {
            try
            {
                return new DirectoryInfo(directory.Length == 0 ? "." : directory).EnumerateFileSystemInfos().ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                Error(ex is UnauthorizedAccessException ? $"Access denied: \"{directory}\"" : $"{directory}: {ex.Message}");
                return new List<FileSystemInfo>();
            }
        }

        // ---- order ------------------------------------------------------------------------------

        static void Order(List<ListItem> items)
        {
            string field = cmd["sort"].String;
            NaturalComparer names;
            switch (field)
            {
                case "Name": names = new NaturalComparer(ignoreCase: false); break;
                case ".name": names = new NaturalComparer(ignoreDot: true); break;
                case ".Name": names = new NaturalComparer(ignoreCase: false, ignoreDot: true); break;
                default: names = new NaturalComparer(); break;
            }

            Func<FilesystemEntryInfo, long> number = null;
            StringComparer extensions = null;
            switch (field)
            {
                case "name": case "Name": case ".name": case ".Name": case "none": break;
                case "size": case "filesize": number = e => e.Length; break;
                case "ext": case "extension": extensions = StringComparer.OrdinalIgnoreCase; break;
                case "Ext": case "Extension": extensions = StringComparer.Ordinal; break;
                case "type": number = e => (long)e.FileType; break;
                case "date": case "time": case "mod": case "modified": case "new": case "newest": number = e => e.LastWriteTime.Ticks; break;
                case "age": case "old": case "oldest": number = e => -e.LastWriteTime.Ticks; break;
                case "acc": case "accessed": number = e => e.LastAccessTime.Ticks; break;
                case "cr": case "created": number = e => e.CreationTime.Ticks; break;
                default:
                    throw new ArgumentException($"Unknown sort field \"{field}\". Use one of: name, Name, .name, .Name, size, extension, modified, age, accessed, created, type, none");
            }

            for (int i = 0; i < items.Count; i++)
            {
                items[i].Index = i;
                if (number != null)
                    items[i].Key = number(items[i].Entry);
            }

            int reverse = cmd.HasFlag("reverse") ? -1 : 1;
            int directories = cmd.HasFlag("group-directories-first") || cmd.HasFlag("full") ? -1 : cmd.HasFlag("group-directories-last") ? 1 : 0;
            items.Sort((a, b) =>
            {
                if (directories != 0 && a.Entry.IsDirectory != b.Entry.IsDirectory)
                    return a.Entry.IsDirectory ? directories : -directories;
                int c = a.Key.CompareTo(b.Key);
                if (c == 0 && extensions != null)
                    c = extensions.Compare(a.Entry.Extension ?? "", b.Entry.Extension ?? "");
                if (c == 0 && field != "none")
                    c = names.Compare(a.Entry.Name, b.Entry.Name);
                if (c == 0)
                    c = a.Index.CompareTo(b.Index);
                return c * reverse;
            });
        }

        // ---- help -------------------------------------------------------------------------------

        static void ShowHelp()
        {
            string version = ("v" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version + " ");
            Console.WriteLine(@"█    ▄█    ▄▄▄▄▄      ▄▄▄▄▀ ".Pastel(color1));
            Console.WriteLine(@"█    ██   █     ▀▄ ▀▀▀ █    ".Pastel(color1));
            Console.WriteLine(@"█    ██ ▄  ▀▀▀▀▄       █    ".Pastel(color1));
            Console.WriteLine(@"███▄ ▐█  ▀▄▄▄▄▀       █     ".Pastel(color2));
            Console.WriteLine((@"    ▀ ▐              ▀  " + version).Pastel(color2));
            Console.WriteLine();
            Console.WriteLine("list is part of " + ConsoleHelper.GetVersionString(color1, color2));
            Console.WriteLine($"Usage: list [{"Options".Pastel(color2)}] [path ...]");
            Console.WriteLine($"\n{"Options".Pastel(color2)}:");
            foreach (CmdOption c in cmd)
            {
                if (c.Name == "path")
                    continue;
                string left = (string.IsNullOrEmpty(c.ShortName) ? "    " : $"-{c.ShortName}, ") + $"--{c.Name}" + (c.CmdType == CmdCommandTypes.FLAG ? "" : " <value>");
                Console.WriteLine($"  {left.PadRight(33).Pastel(color1)} {c.Description}");
            }
        }
    }
}
