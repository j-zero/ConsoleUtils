using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace lognote
{
    /// <summary>One note. Its number is the position in the topic, so it changes when an older note is deleted.</summary>
    internal sealed record Note(string Topic, int Number, DateTime Time, string Text, string Raw)
    {
        static readonly Regex Task = new Regex(@"^\[([ xX])\](?=\s|$)");
        static readonly Regex Image = new Regex(@"\[image: (?<name>[^\]\r\n]+)\]|^Image from clipboard saved to: (?<name>.+?)\s*$", RegexOptions.Multiline);

        public bool IsTask => Task.IsMatch(Text);
        public bool IsDone => IsTask && Text[1] != ' ';
        public string Toggled => IsTask ? (IsDone ? "[ ]" : "[x]") + Text.Substring(3) : throw new ArgumentException($"Note {Number} is no task, those begin with [ ].");
        public IEnumerable<string> Images => ImagesOf(Text);

        public static IEnumerable<string> ImagesOf(string text) => Image.Matches(text).Select(m => m.Groups["name"].Value);
        public static string ReplaceImages(string text, Func<string, string> replace) => Image.Replace(text, m => replace(m.Groups["name"].Value));
        public static string ImageReference(string name) => $"[image: {name}]";
    }

    internal sealed record TopicInfo(string Name, int Count, DateTime? Last);

    /// <summary>
    /// The notes: a folder for each topic with a text file and the images. A note is a line with the time,
    /// then its lines, each with a space in front. Everything else in a file stays as it is.
    /// </summary>
    internal sealed class Store
    {
        const string TimeFormat = "yyyy-MM-dd HH:mm:ss", Extension = ".log", LockFile = ".lognote_lock";
        const int LockMs = 3000;

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        readonly Dictionary<string, (DateTime Time, long Length, List<Note> Notes)> _cache = new();
        readonly Stack<(string What, Action Do)> _undo = new();

        public string Folder { get; }
        public Func<DateTime> Now { get; init; } = () => DateTime.Now;

        public Store(string folder) => Folder = Path.GetFullPath(folder);

        // ---- topics -------------------------------------------------------------------------------

        /// <summary>The name as it is on the disk, or a new one in lower case.</summary>
        public string TopicName(string name)
        {
            name = name.Trim().TrimStart('#');
            if (name == "" || name.Length > 100 || name[0] == '.' || name[^1] == '.' || name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || "<>:\"/\\|?*#".Contains(c))
                || Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase))
                throw new ArgumentException($"\"{name}\" is no name for a topic. Use letters, numbers, - and _.");
            return Names().FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name.ToLowerInvariant();
        }

        IEnumerable<string> Names() => Directory.Exists(Folder)
            ? new DirectoryInfo(Folder).GetDirectories().Select(d => d.Name).Where(n => n[0] != '.').Order(StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<string>();

        public List<TopicInfo> Topics() => Names().Select(n => Read(n) is var notes && notes.Count > 0 ? new TopicInfo(n, notes.Count, notes.Max(x => x.Time)) : new TopicInfo(n, 0, null)).ToList();

        public string FolderOf(string topic) => Path.Combine(Folder, topic);
        string FileOf(string topic) => Path.Combine(Folder, topic, topic + Extension);

        // ---- reading ------------------------------------------------------------------------------

        public List<Note> Read(string topic)
        {
            var file = new FileInfo(FileOf(topic));
            if (!file.Exists)
                return new List<Note>();
            if (_cache.TryGetValue(topic, out var known) && known.Time == file.LastWriteTimeUtc && known.Length == file.Length)
                return known.Notes;
            var notes = Parse(topic, Load(topic)).Notes;
            _cache[topic] = (file.LastWriteTimeUtc, file.Length, notes);
            return notes;
        }

        public IEnumerable<Note> All() => Names().SelectMany(Read).OrderBy(n => n.Time);

        public Note Get(string topic, int number) => Read(topic) is var notes && number >= 1 && number <= notes.Count ? notes[number - 1]
            : throw new ArgumentException(notes.Count == 0 ? $"There are no notes in {topic}." : $"There is no note {number} in {topic}, it has 1 to {notes.Count}.");

        /// <summary>One character for each byte, so other bytes are not lost when the file is written again.</summary>
        string Load(string topic) => File.Exists(FileOf(topic)) ? Encoding.Latin1.GetString(File.ReadAllBytes(FileOf(topic))) : "";

        static (string Head, List<Note> Notes) Parse(string topic, string text)
        {
            var head = new StringBuilder();
            var raws = new List<(DateTime Time, StringBuilder Raw)>();
            foreach (Match line in Regex.Matches(text, @"[^\n]*(?:\n|\z)"))
            {
                if (line.Length == 0)
                    continue;
                string start = line.Value.TrimEnd('\n', '\r');
                if (raws.Count == 0 && start.StartsWith("\u00ef\u00bb\u00bf")) // the byte order mark of an editor
                {
                    start = start.Substring(3);
                    if (IsTime(start, out var first))
                    {
                        head.Append("\u00ef\u00bb\u00bf");
                        raws.Add((first, new StringBuilder(line.Value.Substring(3))));
                        continue;
                    }
                }
                if (IsTime(start, out var time)) raws.Add((time, new StringBuilder(line.Value)));
                else if (raws.Count > 0) raws[^1].Raw.Append(line.Value);
                else head.Append(line.Value);
            }
            return (head.ToString(), raws.Select((r, i) => new Note(topic, i + 1, r.Time, TextOf(r.Raw.ToString()), r.Raw.ToString())).ToList());
        }

        static bool IsTime(string line, out DateTime time) => DateTime.TryParseExact(line, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

        static string TextOf(string raw) => string.Join("\n", Utf8.GetString(Encoding.Latin1.GetBytes(raw)).TrimEnd('\n', '\r').Split('\n').Skip(1).Select(l => (l.StartsWith(' ') ? l.Substring(1) : l).TrimEnd('\r')));

        static string RawOf(DateTime time, string text) =>
            Encoding.Latin1.GetString(Utf8.GetBytes(time.ToString(TimeFormat, CultureInfo.InvariantCulture) + "\n" + string.Concat(text.Split('\n').Select(l => " " + l + "\n"))));

        /// <summary>Without colors of other programs and empty lines around it.</summary>
        public static string Clean(string text)
        {
            text = Pastel.AnsiText.Strip(text.Replace("\r\n", "\n").Replace('\r', '\n'));
            text = string.Concat(text.Where(c => c is '\n' or '\t' || !char.IsControl(c)));
            text = Regex.Replace(text, @"\A(?:[^\S\n]*\n)+", "").TrimEnd();
            return text == "" ? throw new ArgumentException("There is nothing to save.") : text;
        }

        // ---- changes ------------------------------------------------------------------------------

        public Note Add(string topic, string text)
        {
            var note = Insert(topic, RawOf(Now(), Clean(text)), atEnd: true);
            _undo.Push(("the new note", () => Take(note)));
            return note;
        }

        public Note Replace(Note note, string text)
        {
            text = Clean(text);
            if (text == note.Text)
                return note;
            var changed = Swap(note, RawOf(note.Time, text));
            _undo.Push(("the change", () => Swap(changed, note.Raw)));
            return changed;
        }

        public void Delete(Note note)
        {
            Take(note);
            _undo.Push(("the deleted note", () => Insert(note.Topic, note.Raw, atEnd: false, note.Number)));
        }

        /// <summary>Images stay where they are, they are found by their name.</summary>
        public Note Move(Note note, string topic)
        {
            topic = TopicName(topic);
            if (topic == note.Topic)
                throw new ArgumentException($"The note is already in {topic}.");
            var moved = Insert(topic, note.Raw, atEnd: false); // first the copy, so nothing gets lost
            Take(note);
            _undo.Push(("the move", () => { Insert(note.Topic, note.Raw, atEnd: false, note.Number); Take(moved); }));
            return moved;
        }

        /// <returns>What was undone, null if there is nothing.</returns>
        public string Undo()
        {
            if (_undo.Count == 0)
                return null;
            var (what, undo) = _undo.Pop();
            undo();
            return what;
        }

        Note Insert(string topic, string raw, bool atEnd, int number = 0) => Change(topic, notes =>
        {
            IsTime(raw.Substring(0, raw.IndexOf('\n')).TrimEnd('\r'), out var time);
            int index = atEnd ? notes.Count : number > 0 ? Math.Min(number - 1, notes.Count) : notes.FindLastIndex(n => n.Time <= time) + 1;
            notes.Insert(index, new Note(topic, 0, time, "", raw));
            return index;
        });

        void Take(Note note) => Change(note.Topic, notes =>
        {
            notes.RemoveAt(Find(notes, note));
            return -1;
        });

        Note Swap(Note note, string raw) => Change(note.Topic, notes =>
        {
            int index = Find(notes, note);
            notes[index] = notes[index] with { Raw = raw };
            return index;
        });

        static int Find(List<Note> notes, Note note)
        {
            if (note.Number >= 1 && note.Number <= notes.Count && notes[note.Number - 1].Raw == note.Raw)
                return note.Number - 1;
            int index = notes.FindIndex(n => n.Raw.TrimEnd('\n') == note.Raw.TrimEnd('\n'));
            return index >= 0 ? index : throw new IOException("Another program has changed this note in the meantime.");
        }

        /// <summary>Reads the file again, changes it and replaces it. Other logs wait so long.</summary>
        Note Change(string topic, Func<List<Note>, int> change)
        {
            Directory.CreateDirectory(FolderOf(topic));
            using var _ = Lock();
            var (head, notes) = Parse(topic, Load(topic));
            int index = change(notes);
            var text = new StringBuilder(head);
            foreach (var note in notes)
            {
                if (text.Length > 0 && text[^1] != '\n' && !(text.Length == 3 && head.Length == 3))
                    text.Append('\n');
                text.Append(note.Raw);
            }
            if (text.Length == 0)
                File.Delete(FileOf(topic));
            else
                SafeFile.Write(FileOf(topic), Encoding.Latin1.GetBytes(text.ToString()));
            _cache.Remove(topic);
            return index < 0 ? null : Read(topic)[index];
        }

        FileStream Lock()
        {
            string path = Path.Combine(Folder, LockFile);
            for (int waited = 0; ; waited += 20)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) when (waited < LockMs && Directory.Exists(Folder)) { Thread.Sleep(20); }
            }
        }

        // ---- images -------------------------------------------------------------------------------

        /// <returns>The name of the new file in the folder of the topic.</returns>
        public string SaveImage(string topic, byte[] data, string extension)
        {
            Directory.CreateDirectory(FolderOf(topic));
            string name = topic + "-" + Now().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            for (int i = 0; ; i++)
            {
                string file = name + (i == 0 ? "" : "-" + i) + extension;
                string path = Path.Combine(FolderOf(topic), file);
                if (File.Exists(path))
                    continue;
                using var stream = new FileStream(path, FileMode.CreateNew);
                stream.Write(data);
                return file;
            }
        }

        /// <summary>The path of an image, null if it is missing.</summary>
        public string FindImage(string topic, string name)
        {
            if (name != Path.GetFileName(name) || name.Contains('\\') || name is "." or ".." || !ImageData.IsImageFile(name))
                return null; // only inside of the notes
            return Names().OrderBy(n => n != topic).Select(n => Path.Combine(FolderOf(n), name)).FirstOrDefault(File.Exists);
        }

        // ---- last topic and history of the shell --------------------------------------------------

        public string LastTopic
        {
            get
            {
                try { return File.Exists(StatePath("thema")) ? TopicName(File.ReadLines(StatePath("thema")).FirstOrDefault("")) : "notes"; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return "notes"; }
            }
            set
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(StatePath("thema"), value + "\n");
            }
        }

        /// <summary>Lines of a note are separated by a character that nobody types.</summary>
        public List<string> History()
        {
            try { return File.Exists(StatePath("history")) ? File.ReadLines(StatePath("history")).Where(l => l != "").TakeLast(500).Select(l => l.Replace('\u2028', '\n')).ToList() : new List<string>(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new List<string>(); }
        }

        public void AddHistory(string line)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(StatePath("history"), line.Replace('\n', '\u2028') + "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the notes are more important
        }

        string StatePath(string name) => Path.Combine(Folder, ".lognote_" + name);
    }
}
