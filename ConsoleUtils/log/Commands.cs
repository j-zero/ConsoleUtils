using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Pastel;

namespace lognote
{
    /// <summary>The words of a command. In the shell quotes keep words together, the text of a note stays as it was typed.</summary>
    internal sealed class Words
    {
        readonly List<(string Text, int Start)> _words = new();
        readonly string _line;
        int _at;

        public Words(string line)
        {
            _line = line;
            foreach (Match m in Regex.Matches(line, @"""([^""]*)""|(\S+)"))
                _words.Add((m.Groups[1].Success ? m.Groups[1].Value : m.Value, m.Index));
        }

        /// <summary>The shell of the system has already split them.</summary>
        public Words(IEnumerable<string> words)
        {
            var line = new StringBuilder();
            foreach (string word in words)
            {
                _words.Add((word, line.Length));
                line.Append(word).Append(' ');
            }
            _line = line.ToString().TrimEnd(' ');
        }

        public bool IsEmpty => _at >= _words.Count;
        public string Peek => IsEmpty ? null : _words[_at].Text;
        public string Next() => IsEmpty ? null : _words[_at++].Text;
        public string Rest()
        {
            string rest = IsEmpty ? "" : _line.Substring(_words[_at].Start);
            _at = _words.Count;
            return rest;
        }
    }

    /// <summary>The commands of the shell, which are also those of the command line.</summary>
    internal sealed class Commands
    {
        public static readonly (string Name, string Arguments, string Text)[] All =
        {
            ("list", "", "the topics with the number of their notes"),
            ("cat", "[topic] [filter]", "show the notes; filter: today, yesterday, 2026-12-28, 7d, or 20 for the last 20"),
            ("today", "", "notes of today from all topics, also: yesterday"),
            ("yesterday", "", ""),
            ("show", "[number]", "one note with its images"),
            ("search", "<text>", "search in all topics"),
            ("tasks", "", "open tasks of all topics; a task is a note that begins with [ ]"),
            ("done", "[number]", "check a task, or uncheck it"),
            ("edit", "[number] [text]", "change a note"),
            ("delete", "[number]", "delete a note"),
            ("move", "[number] <topic>", "move a note into another topic"),
            ("undo", "", "take back the last change"),
            ("image", "[file] [text]", "add an image file, or the image on the clipboard"),
            ("iocs", "[topic]", "addresses, domains, hashes and CVEs in the notes"),
            ("export", "[topic] [filter] [file]", "make a document: .html with all images inside, .md, or - for the console"),
            ("view", "", "all topics and notes on the full screen (F2)"),
            ("open", "[number]", "open the folder of the topic, or the image of a note"),
            ("clear", "", "clear the screen"),
            ("help", "", "show this help"),
            ("quit", "", "quit (Ctrl+D)"),
        };

        static readonly Dictionary<string, string> Aliases = new() { ["?"] = "help", ["q"] = "quit", ["exit"] = "quit", ["l"] = "list", ["ls"] = "list", ["i"] = "image", ["u"] = "undo", ["ioc"] = "iocs" };
        static readonly string[] OnlyShell = { "undo", "clear", "quit", "help" };

        public static string Find(string name)
        {
            name = name.ToLowerInvariant();
            return Aliases.TryGetValue(name, out string other) ? other : All.Any(c => c.Name == name) ? name : null;
        }

        /// <summary>In the command line only the whole names, so that fewer notes look like a command.</summary>
        public static bool IsArgument(string name) => All.Any(c => c.Name == name) && !OnlyShell.Contains(name);

        readonly Store store;
        readonly Settings settings;
        readonly Func<ClipboardContent> clipboard;
        public string Topic { get; set; }
        public bool InShell { get; init; }

        public Commands(Store store, Settings settings, string topic, Func<ClipboardContent> clipboard) => (this.store, this.settings, Topic, this.clipboard) = (store, settings, topic, clipboard);

        /// <returns>The exit code. The shell does edit without a text, view, clear and quit itself.</returns>
        public int Run(string name, Words words)
        {
            switch (name)
            {
                case "list": return List();
                case "cat": return Cat(words);
                case "today": return Print(Between(store.All(), store.Now().Date, store.Now().Date.AddDays(1)), true);
                case "yesterday": return Print(Between(store.All(), store.Now().Date.AddDays(-1), store.Now().Date), true);
                case "show":
                    var shown = Target(words);
                    PrintNote(shown, false);
                    Preview(shown, ConsoleHelper.Width - 4, Math.Max(8, ConsoleHelper.Height - 6));
                    return 0;
                case "search":
                    string text = words.Rest();
                    if (text == "") throw new ArgumentException("search needs a text.");
                    return Print(store.All().Where(n => n.Text.Contains(text, StringComparison.CurrentCultureIgnoreCase)), true, text);
                case "tasks": return Print(store.All().Where(n => n.IsTask && !n.IsDone), true);
                case "done":
                    var task = Target(words, needsNumber: true);
                    PrintNote(store.Replace(task, task.Toggled), false);
                    return 0;
                case "edit":
                    var old = Target(words, needsNumber: true);
                    string changed = words.Rest();
                    if (changed == "") throw new ArgumentException("edit needs the new text.");
                    PrintNote(store.Replace(old, changed), false);
                    return 0;
                case "delete":
                    var deleted = Target(words, needsNumber: !InShell);
                    if (!words.IsEmpty) throw new ArgumentException("delete expects only a number. To save this as a note: log -- delete ...");
                    store.Delete(deleted);
                    PrintNote(deleted, false);
                    Info("deleted" + (InShell ? ", :undo brings it back" : ""));
                    return 0;
                case "move":
                    var note = Target(words, needsNumber: !InShell);
                    var moved = store.Move(note, words.Next() ?? throw new ArgumentException("move needs the other topic."));
                    Info($"moved to #{moved.Topic} as {moved.Number}");
                    return 0;
                case "undo":
                    Info(store.Undo() is { } what ? $"{what} is taken back" : "there is nothing to take back");
                    return 0;
                case "image": return Image(words);
                case "iocs": return ShowIndicators(words);
                case "export": return Export(words);
                case "open": return Open(words);
                case "help": ShowHelp(); return 0;
                default: throw new ArgumentException($"{name} only works in the shell.");
            }
        }

        // ---- arguments ----------------------------------------------------------------------------

        static bool IsNumber(string word, out int number)
        {
            number = 0;
            return word != null && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }

        /// <summary>[#topic] [number], without a number the last note.</summary>
        Note Target(Words words, bool needsNumber = false)
        {
            string topic = words.Peek?.StartsWith('#') == true ? store.TopicName(words.Next()) : Topic;
            if (IsNumber(words.Peek, out int number))
                words.Next();
            else if (needsNumber && !InShell)
                throw new ArgumentException("The number of the note is missing, log cat shows it.");
            else
                number = Math.Max(1, store.Read(topic).Count);
            return store.Get(topic, number);
        }

        public Note TargetOfEdit(Words words) => Target(words);

        static IEnumerable<Note> Between(IEnumerable<Note> notes, DateTime from, DateTime to) => notes.Where(n => n.Time >= from && n.Time < to);

        /// <summary>Applies today, yesterday, a date, 7d or a number. null if the word is something else.</summary>
        IEnumerable<Note> Filter(IEnumerable<Note> notes, string word)
        {
            var today = store.Now().Date;
            if (word == "today") return Between(notes, today, today.AddDays(1));
            if (word == "yesterday") return Between(notes, today.AddDays(-1), today);
            if (DateTime.TryParseExact(word, new[] { "yyyy-MM-dd", "d.M.yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return Between(notes, day, day.AddDays(1));
            if (Regex.IsMatch(word, @"^\d{1,4}d$")) return notes.Where(n => n.Time >= today.AddDays(1 - int.Parse(word.TrimEnd('d'))));
            if (IsNumber(word, out int count)) return notes.TakeLast(count);
            return null;
        }

        /// <summary>A topic that exists.</summary>
        string Existing(string word)
        {
            string topic = store.TopicName(word);
            return store.Topics().Any(t => t.Name == topic) ? topic : throw new ArgumentException($"There is no topic {topic}.");
        }

        // ---- output -------------------------------------------------------------------------------

        public static void Info(string text) => Console.WriteLine(text.Pastel(ColorTheme.DarkText));

        /// <summary>Text of the clipboard cannot control the terminal.</summary>
        public static string Printable(string text) => string.Concat(text.Select(c => c == '\t' ? ' ' : char.IsControl(c) ? '\u00b7' : c));

        int List()
        {
            var topics = store.Topics();
            if (topics.Count == 0)
                Info("There are no notes yet.");
            int width = topics.Select(t => t.Name.VisibleLength()).DefaultIfEmpty().Max();
            foreach (var topic in topics)
                Console.WriteLine($"{(topic.Name == Topic ? "*" : " ").Pastel("bright-yellow")} {topic.Name.PadRightVisible(width)}  {topic.Count,5}  {(topic.Last?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "").Pastel(ColorTheme.DarkText)}");
            return 0;
        }

        int Cat(Words words)
        {
            string topic = Topic;
            var filters = new List<string>();
            while (words.Next() is { } word)
                if (Filter(Array.Empty<Note>(), word) != null) filters.Add(word);
                else topic = Existing(word);
            return Print(filters.Aggregate((IEnumerable<Note>)store.Read(topic), Filter), false);
        }

        static int Print(IEnumerable<Note> notes, bool withTopic, string search = null)
        {
            bool any = false;
            foreach (var note in notes)
            {
                PrintNote(note, withTopic, search);
                any = true;
            }
            if (!any)
                ConsoleHelper.WriteError("Nothing found.");
            return any ? 0 : 1;
        }

        public static void PrintNote(Note note, bool withTopic, string search = null)
        {
            string color = note.IsDone ? ColorTheme.DarkText : ColorTheme.Text;
            string Paint(string line)
            {
                int hit = string.IsNullOrEmpty(search) ? -1 : line.IndexOf(search, StringComparison.CurrentCultureIgnoreCase);
                return hit < 0 || hit + search.Length > line.Length ? line.Pastel(color)
                    : line.Substring(0, hit).Pastel(color) + line.Substring(hit, search.Length).Pastel("reverse") + line.Substring(hit + search.Length).Pastel(color);
            }
            string[] lines = note.Text.Split('\n').Select(Printable).ToArray();
            Console.WriteLine($"{note.Number.ToString().PadLeft(4).Pastel(ColorTheme.DarkText)}  {note.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture).Pastel(ColorTheme.Default1)}  {(withTopic ? ("#" + note.Topic).Pastel(ColorTheme.HighLight1) + "  " : "")}{Paint(lines[0])}");
            foreach (string line in lines.Skip(1))
                Console.WriteLine("      " + Paint(line));
        }

        /// <summary>The images of a note, as well as a terminal can show them.</summary>
        public void Preview(Note note, int width, int height)
        {
            if (Console.IsOutputRedirected || Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 })
                return;
            foreach (string name in note.Images)
            {
                if (store.FindImage(note.Topic, name) is not { } path)
                    Info($"      {name} is missing");
                else if (ImageData.Load(path).Pixels() is { } image)
                    foreach (var line in image.ToBlocks(Math.Max(4, width), height))
                        Console.WriteLine("      " + string.Concat(line.Select(c => "\u2580".Pastel(c.Upper).PastelBg(c.Lower))));
            }
        }

        // ---- images, export -----------------------------------------------------------------------

        int Image(Words words)
        {
            var draft = new Draft(clipboard);
            string first = words.Peek;
            string path = first == null ? null : first.StartsWith("~/") ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), first.Substring(2)) : first;
            if (path != null && ImageData.IsImageFile(path))
            {
                words.Next();
                if (!File.Exists(path)) throw new FileNotFoundException($"{path} does not exist.");
                draft.Insert(ImageData.Load(path));
            }
            else
            {
                var content = clipboard();
                if (content.Images.Count == 0) throw new ArgumentException("There is no image on the clipboard.");
                content.Images.ForEach(draft.Insert);
            }
            string text = words.Rest();
            SaveNote(Topic, draft, text == "" ? draft.Editor.Text : text + "\n" + draft.Editor.Text);
            return 0;
        }

        public Note SaveNote(string topic, Draft draft, string text)
        {
            var note = store.Add(topic, draft == null ? text : draft.Finish(text, store, topic));
            if (InShell)
                PrintNote(note, topic != Topic);
            else
                Info($"saved in {topic} as {note.Number}");
            Preview(note, Math.Min(48, ConsoleHelper.Width - 8), 12);
            return note;
        }

        int ShowIndicators(Words words)
        {
            var found = Indicators.Find(words.IsEmpty ? store.Read(Topic) : store.Read(Existing(words.Next())));
            foreach (var (kind, value, first) in found)
                Console.WriteLine($"{kind,-8}  {Printable(Indicators.Defang(kind, value))}  {$"note {first.Number}".Pastel(ColorTheme.DarkText)}");
            if (found.Count == 0)
                ConsoleHelper.WriteError("Nothing found.");
            return found.Count > 0 ? 0 : 1;
        }

        int Export(Words words)
        {
            string topic = Topic, file = null, title = null;
            bool indicators = true, force = false;
            var filters = new List<string>();
            while (words.Next() is { } word)
                switch (word)
                {
                    case "--title": title = words.Next() ?? throw new ArgumentException("--title needs a text."); break;
                    case "--no-iocs": indicators = false; break;
                    case "--force": force = true; break;
                    case "-": file = word; break;
                    default:
                        if (Path.GetExtension(word).ToLowerInvariant() is ".html" or ".htm" or ".md") file = word;
                        else if (word.StartsWith('-')) throw new ArgumentException($"Unknown option {word}, export has --title, --no-iocs and --force.");
                        else if (Filter(Array.Empty<Note>(), word) != null) filters.Add(word);
                        else topic = Existing(word);
                        break;
                }
            var notes = filters.Aggregate((IEnumerable<Note>)store.Read(topic), Filter).ToList();
            if (notes.Count == 0)
                throw new ArgumentException($"There are no notes in {topic} for a document.");
            var report = new Report(store, notes, settings.Language) { Title = title ?? topic, Author = settings.Author, WithIndicators = indicators };
            if (file == "-")
            {
                Console.Write(report.ToMarkdown(p => p));
                return 0;
            }
            bool own = file == null;
            file = Path.GetFullPath(file ?? Path.Combine(store.FolderOf(topic), $"{topic}-{store.Now():yyyyMMdd-HHmmss}.html"));
            if (File.Exists(file) && !force && !own)
                throw new IOException($"{file} already exists, --force replaces it.");
            string text;
            if (Path.GetExtension(file).ToLowerInvariant() == ".md")
            {
                string folder = Path.GetFileNameWithoutExtension(file) + "-images", target = Path.Combine(Path.GetDirectoryName(file), folder);
                text = report.ToMarkdown(path => // the document can be moved together with its images
                {
                    Directory.CreateDirectory(target);
                    File.Copy(path, Path.Combine(target, Path.GetFileName(path)), true);
                    return folder + "/" + Path.GetFileName(path);
                });
            }
            else
                text = report.ToHtml();
            SafeFile.Write(file, new UTF8Encoding(false).GetBytes(text));
            Console.WriteLine(file);
            if (report.MissingImages > 0)
                ConsoleHelper.WriteError($"{report.MissingImages} image(s) are missing.");
            return 0;
        }

        int Open(Words words)
        {
            string path = store.FolderOf(Topic);
            if (!words.IsEmpty)
            {
                var note = Target(words);
                path = note.Images.Select(i => store.FindImage(note.Topic, i)).FirstOrDefault(p => p != null) ?? throw new ArgumentException($"Note {note.Number} has no image.");
            }
            else
                Directory.CreateDirectory(path);
            OpenPath(path);
            return 0;
        }

        public static void OpenPath(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception ex) { throw new IOException($"{path} cannot be opened: {ex.Message}"); }
        }

        void ShowHelp()
        {
            const string Color = "bright-yellow";
            foreach (var (keys, text) in new[]
            {
                ("any text", "save it as a note, with the time"),
                ("Ctrl+V, Alt+V", "paste a screenshot or text; Windows Terminal needs Alt+V for images"),
                ("Alt+Enter", "a new line"),
                ("#topic", "change the topic; #topic text saves one note there"),
                ("## heading", "a new section of the document"),
            })
                Console.WriteLine($"  {keys.PadRight(32).Pastel(Color)} {text}");
            Console.WriteLine();
            foreach (var (name, arguments, text) in All.Where(c => c.Text != ""))
                Console.WriteLine($"  {(":" + name).Pastel(Color)}{(" " + arguments).PadRight(31 - name.Length).Pastel(ColorTheme.DarkText)} {text}");
        }
    }
}
