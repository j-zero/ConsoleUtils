using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Pastel;

namespace list
{
    /// <summary>One line of the list.</summary>
    internal class ListItem
    {
        public ListItem(FilesystemEntryInfo entry) { Entry = entry; }

        public FilesystemEntryInfo Entry { get; }
        /// <summary>The path as it was given on the command line, null for the content of a directory.</summary>
        public string Path { get; set; }
        /// <summary>The lines in front of the name in a tree.</summary>
        public string TreeLine { get; set; } = "";
        /// <summary>For the order.</summary>
        public long Key;
        public int Index;
    }

    // a class and not a tuple: lists of tuples would have to be compiled at every start
    internal class Column
    {
        public string Title;
        public bool Right;
        public Func<FilesystemEntryInfo, string> Cell;
        public string[] Cells;
        public int Width;
    }

    /// <summary>Writes entries as grid, lines or table, in the colors of eza.</summary>
    internal class ListView
    {
        public bool Long, OneLine, Info, Streams, Encoding, Header;
        /// <summary>--width, null for the width of the console.</summary>
        public int? FixedWidth;
        int Width => FixedWidth ??= ConsoleHelper.Width;

        readonly bool tree, across, binary, bytes, classify, absolute, icons, hyperlink, quotes;
        readonly bool permissions, size, user, git, repositories, repositoryStatus;
        readonly string timeStyle;
        readonly List<Column> times = new();
        DateTime now => _now ??= DateTime.Now;
        DateTime? _now;

        public ListView(CmdParser cmd)
        {
            tree = cmd.HasFlag("tree");
            across = cmd.HasFlag("across");
            binary = cmd.HasFlag("binary");
            bytes = cmd.HasFlag("bytes");
            classify = cmd.HasFlag("classify");
            absolute = cmd.HasFlag("absolute");
            icons = cmd.HasFlag("icons");
            hyperlink = cmd.HasFlag("hyperlink");
            quotes = !cmd.HasFlag("no-quotes") && !Console.IsOutputRedirected;
            permissions = !cmd.HasFlag("no-permissions");
            size = !cmd.HasFlag("no-filesize");
            user = !cmd.HasFlag("no-user");

            if (!cmd.HasFlag("no-git"))
            {
                git = cmd.HasFlag("git");
                repositoryStatus = cmd.HasFlag("git-repos");
                repositories = repositoryStatus || cmd.HasFlag("git-repos-no-status");
            }

            timeStyle = cmd["time-style"].String;
            if (timeStyle != "default")
                ListFormat.Time(now, timeStyle, now); // an unknown style is an error, even if there is nothing to show

            string time = cmd["time"].String;
            if (time != null && !new[] { "mod", "modified", "acc", "accessed", "cr", "created" }.Contains(time))
                throw new ArgumentException($"unknown time \"{time}\", use modified, accessed or created");
            bool accessed = cmd.HasFlag("accessed") || time == "acc" || time == "accessed";
            bool created = cmd.HasFlag("created") || time == "cr" || time == "created";
            bool modified = cmd.HasFlag("modified") || time == "mod" || time == "modified" || !accessed && !created;
            if (!cmd.HasFlag("no-time"))
            {
                if (modified) times.Add(new Column { Title = "Date Modified", Cell = e => Time(e, e.LastWriteTime) });
                if (created) times.Add(new Column { Title = "Date Created", Cell = e => Time(e, e.CreationTime) });
                if (accessed) times.Add(new Column { Title = "Date Accessed", Cell = e => Time(e, e.LastAccessTime) });
            }
        }

        public void Show(List<ListItem> items)
        {
            if (items.Count == 0)
                return;
            if (Long)
                Table(items);
            else if (OneLine || tree)
                foreach (var item in items)
                    Console.WriteLine(Name(item, true));
            else
                Grid(items);
        }

        void Grid(List<ListItem> items)
        {
            var names = new List<string>();
            var cells = new List<int>();
            foreach (var item in items)
            {
                string name = Name(item, false);
                names.Add(name);
                cells.Add(name.VisibleLength());
            }
            (int rows, int[] widths) = ListFormat.Grid(cells, Width, across);

            var line = new StringBuilder();
            for (int row = 0; row < rows; row++)
            {
                line.Clear();
                for (int column = 0; column < widths.Length; column++)
                {
                    int index = across ? row * widths.Length + column : column * rows + row;
                    int next = across ? index + 1 : index + rows;
                    if (index >= names.Count)
                        break;
                    line.Append(names[index]);
                    if (column < widths.Length - 1 && next < names.Count) // no spaces behind the last name
                        line.Append(' ', widths[column] - cells[index] + 2);
                }
                Console.WriteLine(line.ToString());
            }
        }

        void Table(List<ListItem> items)
        {
            // read owners/permissions in parallel (the output stays sequential), for a few files the start of the threads takes longer
            if (items.Count > 100 && (permissions || user))
                Parallel.ForEach(items, i => { try { i.Entry.Prefetch(); } catch { } });

            var columns = new List<Column>();
            if (permissions) columns.Add(new Column { Title = "Mode", Cell = Mode });
            if (size) columns.Add(new Column { Title = "Size", Cell = Size, Right = true });
            if (user) columns.Add(new Column { Title = "User", Cell = Owner });
            columns.AddRange(times);
            if (Encoding) columns.Add(new Column { Title = "Encoding", Cell = e => e.IsFile ? (e.Encoding ?? "").Pastel(ColorTheme.Comment) : "-".Pastel(ColorTheme.DarkText) });

            if (git && GitView.HasRepository(items)) columns.Add(new Column { Title = "Git", Cell = GitView.Status });
            if (repositories) columns.Add(new Column { Title = "Git Repo", Cell = e => GitView.Repository(e, repositoryStatus) });

            foreach (var column in columns)
            {
                column.Width = Header ? column.Title.Length : 0;
                column.Cells = new string[items.Count];
                for (int i = 0; i < items.Count; i++)
                {
                    column.Cells[i] = column.Cell(items[i].Entry);
                    column.Width = Math.Max(column.Width, column.Cells[i].VisibleLength());
                }
            }

            if (Header)
            {
                foreach (var column in columns)
                    Write(column, column.Title.Pastel("underline"));
                Console.WriteLine("Name".Pastel("underline"));
            }

            for (int row = 0; row < items.Count; row++)
            {
                foreach (var column in columns)
                    Write(column, column.Cells[row]);
                Console.Write(Name(items[row], true));
                if (Info)
                    ShowInfo(items[row].Entry);
                Console.WriteLine();
                if (Streams)
                    ShowStreams(items[row].Entry);
            }
        }

        static void Write(Column column, string cell) =>
            Console.Write((column.Right ? cell.PadLeftVisible(column.Width) : cell.PadRightVisible(column.Width)) + " ");

        string Time(FilesystemEntryInfo e, DateTime time) =>
            e.IsShare ? "-".Pastel(ColorTheme.DarkText) : ListFormat.Time(time, timeStyle, now).Pastel("blue");

        // ---- cells ------------------------------------------------------------------------------

        /*
            d - directory, l - symbolic link or junction
            a - archive
            r - read-only, W - no permission to write
            h - hidden
            s - system
            x - program
            ! - the permissions can not be read
        */
        string Mode(FilesystemEntryInfo e)
        {
            string minus = "-".Pastel(ColorTheme.DarkText);
            string mode = e.SymbolicTarget != null ? "l".Pastel(ColorTheme.Symlink) : e.IsDirectory || e.IsShare ? "d".Pastel(ColorTheme.Directory) : ".";
            mode += e.HasArchiveAttribute ? "a".Pastel("yellow") : minus;
            mode += e.IsShare ? minus : e.HasReadOnlyAttribute ? "r".Pastel("red") : !e.CanWrite ? "W".Pastel("bright-red") : minus;
            mode += e.HasHiddenAttribute ? "h".Pastel("magenta") : minus;
            mode += e.HasSystemAttribute ? "s".Pastel("cyan") : minus;
            mode += e.FileType == FileTypes.Executable ? "x".Pastel("green") : minus;
            mode += e.Owner.Length == 0 ? "!".Pastel("bright-red") : minus;
            return mode;
        }

        string Size(FilesystemEntryInfo e)
        {
            if (!e.IsFile || e.SymbolicTarget != null)
                return "-".Pastel(ColorTheme.DarkText);
            (string text, int power) = ListFormat.Size(e.Length, binary);
            if (bytes)
                text = e.Length.ToString("N0", CultureInfo.InvariantCulture);
            string[] colors = { "green", "bold green", "yellow", "red" };
            return text.Pastel(colors[Math.Min(power, colors.Length - 1)]);
        }

        string Owner(FilesystemEntryInfo e)
        {
            string owner = e.IsShare ? e.Owner : e.ShortOwner;
            return owner.Length == 0 ? "?".Pastel("bright-red") : owner.Pastel("bold yellow");
        }

        string Name(ListItem item, bool withTarget)
        {
            var e = item.Entry;
            string directory = "";
            string name = e.Name;

            if (absolute && !e.IsShare && e.FullPath != null)
            {
                directory = System.IO.Path.GetDirectoryName(e.FullPath) ?? "";
                if (directory.Length == 0)
                    name = e.FullPath; // root of a drive
            }
            else if (item.Path != null)
            {
                // like it was typed, "." stays "."
                name = System.IO.Path.GetFileName(item.Path.TrimEnd('\\'));
                directory = System.IO.Path.GetDirectoryName(item.Path.TrimEnd('\\')) ?? "";
                if (name.Length == 0)
                    (name, directory) = (item.Path, "");
            }
            if (directory.Length > 0 && !directory.EndsWith('\\'))
                directory += "\\";

            string color = e.ColorString ?? ColorTheme.File;
            string quote = quotes && (directory + name).Contains(' ') ? "'" : "";
            string text;
            if (e.IsShare && name.EndsWith('$'))
                text = name.Substring(0, name.Length - 1).Pastel(ColorTheme.DarkColor) + "$".Pastel(ColorTheme.HighLight1);
            else if (directory.Length > 0)
                text = quote.Pastel(color) + directory.Pastel(ColorTheme.Directory) + (name + quote).Pastel(color);
            else
                text = (quote + name + quote).Pastel(color);

            if (hyperlink && ConsoleExtensions.Enabled && e.FullPath != null)
                text = $"\u001b]8;;{new Uri(e.FullPath).AbsoluteUri}\u001b\\{text}\u001b]8;;\u001b\\";
            if (icons)
                text = Icon(e).Pastel(color) + " " + text;
            if (item.TreeLine.Length > 0)
                text = item.TreeLine.Pastel(ColorTheme.DarkText) + text;
            if (e.SymbolicTarget != null && withTarget)
                return text + Target(e);
            if (classify)
                text += e.SymbolicTarget != null ? "@" : e.IsDirectory ? "/" : e.FileType == FileTypes.Executable ? "*" : "";
            return text;
        }

        static string Target(FilesystemEntryInfo e)
        {
            string target = e.SymbolicTarget;
            string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(e.FullPath) ?? "", target);
            return File.Exists(path) || Directory.Exists(path)
                ? " -> ".Pastel(ColorTheme.DarkText) + target.Pastel(new FilesystemEntryInfo(path).ColorString)
                : " -> ".Pastel("red") + target.Pastel("underline red");
        }

        static string Icon(FilesystemEntryInfo e)
        {
            if (e.SymbolicTarget != null) return "\uf481";
            if (e.IsShare) return "\uf473";
            switch (e.FileType)
            {
                case FileTypes.Directory: return "\ue5ff";
                case FileTypes.Executable: return "\ueb44";
                case FileTypes.Libraries: return "\ueb9c";
                case FileTypes.Config: return "\ue615";
                case FileTypes.Script: return "\uf489";
                case FileTypes.Sourcecode: return "\uf121";
                case FileTypes.Image: return "\uf1c5";
                case FileTypes.Video: return "\uf03d";
                case FileTypes.Document: return "\uf15c";
                case FileTypes.Music: return "\uf001";
                case FileTypes.Archive: return "\uf410";
                case FileTypes.Cryptography: return "\uf43d";
                default: return "\uf15b";
            }
        }

        // ---- more about a file --------------------------------------------------------------------

        void ShowInfo(FilesystemEntryInfo e)
        {
            int filepos = 0;
            string prefix = "";
            int maxDescLength = Math.Max(20, Width - 4);

            if (!e.IsDirectory && !string.IsNullOrWhiteSpace(e.FileTypeDescription))
            {
                Console.WriteLine();
                ConsoleHelper.WriteSplittedText($"Additional information\n", maxDescLength, "", filepos, ColorTheme.Text);
                ConsoleHelper.WriteSplittedText($"Created: " + e.CreationTime.ToLongDateString() + ", " + e.CreationTime.ToLongTimeString() + "\n", maxDescLength - 2, prefix, filepos + 2, ColorTheme.Comment);
                ConsoleHelper.WriteSplittedText($"Modified: " + e.LastWriteTime.ToLongDateString() + ", " + e.LastWriteTime.ToLongTimeString() + "\n", maxDescLength - 2, prefix, filepos + 2, ColorTheme.Comment);
                ConsoleHelper.WriteSplittedText($"Last Access: " + e.LastAccessTime.ToLongDateString() + ", " + e.LastAccessTime.ToLongTimeString() + "\n", maxDescLength - 2, prefix, filepos + 2, ColorTheme.Comment);
                ConsoleHelper.WriteSplittedText($"MIME-Type: " + e.MIMEType + "\n", maxDescLength-2, prefix, filepos + 2, ColorTheme.Comment);
                ConsoleHelper.WriteSplittedText($"Encoding: " + e.Encoding + "\n", maxDescLength - 2, prefix, filepos + 2, ColorTheme.Comment);
                ConsoleHelper.WriteSplittedText("Description\n", maxDescLength, prefix, filepos, ColorTheme.Text);
                ConsoleHelper.WriteSplittedText(e.FileTypeDescription, maxDescLength-2, prefix, filepos+2, ColorTheme.Comment);

                var netVersion = AssemblyHelper.GetNETVersionFromAssembly(e.FullPath);
                if (netVersion != null)
                {
                    ConsoleHelper.WriteSplittedText("\n.NET Version\n", maxDescLength, prefix, filepos, ColorTheme.Text);
                    ConsoleHelper.WriteSplittedText(netVersion, maxDescLength - 2, prefix, filepos + 2, ColorTheme.Comment);
                }
            }

            if (!e.IsDirectory)
            {
                var cert = e.Certificate;
                if (cert != null)
                {
                    Console.WriteLine();
                    var dateColor = ColorTheme.Comment;

                    if (cert.NotAfter < DateTime.Now)
                        dateColor = ColorTheme.Error1;

                    ConsoleHelper.WriteSplittedText("Digital signature\n", maxDescLength, prefix, filepos, ColorTheme.Text);


                    ConsoleHelper.WriteSplittedText($"Signature algorithm: {cert.SignatureAlgorithm.FriendlyName}\n", maxDescLength, prefix, filepos + 2, ColorTheme.Comment);
                    ConsoleHelper.WriteSplittedText($"Not before: {cert.NotBefore.ToShortDateString()}\n", maxDescLength, prefix, filepos + 2, ColorTheme.Comment);
                    ConsoleHelper.WriteSplittedText($"Not after: {cert.NotAfter.ToShortDateString().Pastel(dateColor)}\n", maxDescLength, prefix, filepos + 2, ColorTheme.Comment);

                    ConsoleHelper.WriteSplittedText("Subject:\n", maxDescLength - 2, prefix, filepos + 2, ColorTheme.Comment);
                    ConsoleHelper.WriteSplittedText($"{cert.Subject}", maxDescLength - 4, prefix, filepos + 4, ColorTheme.Comment);

                }

            }
        }

        void ShowStreams(FilesystemEntryInfo e)
        {
            int filepos = 0;
            string prefix = "";
            int maxDescLength = Math.Max(20, Width - 4);

            if (e.CanRead)
            {
                if (e.AlternateDataStreams != null)
                {

                    if (e.AlternateDataStreams.Count() > 1)
                        ConsoleHelper.WriteSplittedText("Alternate Data Streams\n", maxDescLength, prefix, filepos, ColorTheme.Text);

                    try
                    {
                        foreach (var s in e.AlternateDataStreams)
                        {
                            if (s.Name != String.Empty)
                            {
                                string streamName = s.Name.Replace(":$DATA", "");
                                (string streamSize, string streamSizeSuffix) = UnitHelper.GetHumanReadableSize(s.Length);
                                Console.WriteLine(
                                                    $"  {e.Name.Pastel(e.ColorString)}{":".Pastel(ColorTheme.Text)}{streamName.Pastel(ColorTheme.Text)} (Size: {streamSize.Pastel(ColorTheme.Default1)}{streamSizeSuffix.Pastel(ColorTheme.Default2)})".Pastel(ColorTheme.Comment));

                                if (streamName == "Zone.Identifier")
                                {
                                    try
                                    {
                                        using (StreamReader reader = new StreamReader(s.OpenRead()))
                                        {
                                            string content = reader.ReadToEnd();

                                            string zoneID = null;
                                            string hostUrl = null;

                                            string zoneIdStr = null;

                                            var pattern = @"ZoneId=(\d)";
                                            var match = Regex.Match(content, pattern, RegexOptions.Multiline);
                                            if (match.Success)
                                            {
                                                zoneID = match.Groups[1].Value;
                                                switch (zoneID)
                                                {
                                                    case "0":
                                                        zoneIdStr = "local machine";
                                                        break;
                                                    case "1":
                                                        zoneIdStr = "local intranet";
                                                        break;
                                                    case "2":
                                                        zoneIdStr = "trusted sites";
                                                        break;
                                                    case "3":
                                                        zoneIdStr = "Internet";
                                                        break;
                                                    case "4":
                                                        zoneIdStr = "restricted sites";
                                                        break;
                                                    default:

                                                        break;

                                                }
                                            }

                                            pattern = @"HostUrl=(.*)";
                                            match = Regex.Match(content, pattern,RegexOptions.Multiline);

                                            if (match.Success)
                                                hostUrl = match.Groups[1].Value;

                                            if (zoneIdStr != null)
                                            {
                                                ConsoleHelper.WriteSplittedText($"Zone: {zoneID}, {zoneIdStr}", maxDescLength - 4, prefix, filepos + 4, ColorTheme.Comment);
                                                Console.WriteLine();
                                            }

                                            if (hostUrl != null)
                                                ConsoleHelper.WriteSplittedText($"Host URL: {hostUrl}", maxDescLength - 4, prefix, filepos + 4, ColorTheme.Comment);
                                            else
                                                ConsoleHelper.WriteSplittedText($"Host URL: <empty>", maxDescLength - 4, prefix, filepos + 4, ColorTheme.Comment);

                                            Console.WriteLine();
                                        }
                                    }
                                    catch
                                    {
                                        ; // Console.WriteLine("Empty Zone Identifier?!");
                                    }
                                }
                                else

                                if (Info)
                                {
                                    ConsoleHelper.WriteSplittedText(MIMEHelper.GetDescription(s.OpenRead()), maxDescLength - 4, "  ", filepos + 4, ColorTheme.Comment);
                                    Console.WriteLine();
                                }

                            }

                        }
                    }
                    catch
                    {
                        Console.WriteLine($"  {"Access denied".Pastel(ColorTheme.Error1)}");
                    }
                }
            }
        }
    }
}
