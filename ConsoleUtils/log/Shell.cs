using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Pastel;

namespace lognote
{
    /// <summary>Keys of the console, with whole pasted texts instead of their single characters.</summary>
    internal static class Keys
    {
        /// <summary>Is there another key at once? Nobody types that fast, so it belongs to a pasted text.</summary>
        public static bool More()
        {
            for (int i = 0; i < 10 && !Console.KeyAvailable; i++)
                Thread.Sleep(1);
            return Console.KeyAvailable;
        }

        /// <summary>Reads on after Esc. The terminal puts ESC[200~ and ESC[201~ around a pasted text.</summary>
        /// <param name="pasted">The text, null for the key Esc or another sequence.</param>
        /// <returns>False if it was the key Esc.</returns>
        public static bool AfterEscape(Func<bool> more, Func<ConsoleKeyInfo> read, out string pasted)
        {
            pasted = null;
            if (!more())
                return false;
            string sequence = "";
            do
                sequence += read().KeyChar;
            while (sequence.Length < 10 && !(sequence.Length > 1 && sequence[^1] is >= '@' and <= '~') && more());
            if (sequence != "[200~")
                return true;
            const string End = "\u001b[201~";
            var text = new StringBuilder();
            while (!(text.Length >= End.Length && text[^1] == '~' && text.ToString(text.Length - End.Length, End.Length) == End))
            {
                var key = read();
                text.Append(key.Key == ConsoleKey.Enter || key.KeyChar == '\r' ? '\n' : key.KeyChar == '\0' && key.Key == ConsoleKey.Escape ? '\u001b' : key.KeyChar);
            }
            pasted = text.ToString(0, text.Length - End.Length).Replace("\0", "");
            return true;
        }

        /// <summary>A pasted output of several lines becomes a block, so the document keeps its columns.</summary>
        public static string AsBlock(string text, string before)
        {
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
            if (!text.Contains('\n') || text.Contains("```"))
                return text;
            return (before == "" || before.EndsWith('\n') ? "" : "\n") + "```\n" + text + "\n```\n";
        }

        public static bool IsNewLine(ConsoleKeyInfo key) => key.Key == ConsoleKey.Enter && key.Modifiers != 0 || key.Key == ConsoleKey.J && key.Modifiers == ConsoleModifiers.Control;
    }

    /// <summary>The line at the end of the normal screen. It can grow over several lines.</summary>
    internal sealed class Shell
    {
        enum Next { Submit, View, Quit }

        const string PasteOn = "\u001b[?2004h", PasteOff = "\u001b[?2004l";

        readonly Store store;
        readonly Commands commands;
        readonly ScreenTheme theme;
        readonly Func<ClipboardContent> clipboard;
        readonly Draft draft;
        readonly List<string> history;
        readonly Queue<ConsoleKeyInfo> waiting = new();
        Note edited;      // this note is changed, null for a new one
        int cursorRow;    // of the drawn lines, to find their beginning again
        int historyIndex;
        string typed = ""; // what was there before somebody looked into the history

        public Shell(Store store, Settings settings, string topic, Func<ClipboardContent> clipboard)
        {
            this.store = store;
            this.clipboard = clipboard;
            commands = new Commands(store, settings, topic, clipboard) { InShell = true };
            theme = new ScreenTheme(settings.Theme);
            draft = new Draft(clipboard);
            history = store.History();
        }

        public int Run()
        {
            bool before = Console.TreatControlCAsInput;
            Console.TreatControlCAsInput = true; // it clears the line, a half written note is not lost by accident
            AppDomain.CurrentDomain.ProcessExit += OnExit;
            Console.Out.Write(PasteOn);
            try
            {
                Commands.Info($"{store.Folder}\nWrite and press Enter. Alt+V pastes a screenshot, :help shows everything, F2 all notes.");
                while (true)
                {
                    var next = Read();
                    if (next == Next.Quit)
                        return 0;
                    try
                    {
                        if (next == Next.View)
                        {
                            View();
                            continue;
                        }
                        string line = draft.Editor.Text;
                        if (Submit(line))
                            return 0;
                        draft.Clear();
                        edited = null;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or System.ComponentModel.Win32Exception)
                    {
                        ConsoleHelper.WriteError(ex.Message); // the text stays in the line
                    }
                }
            }
            finally
            {
                AppDomain.CurrentDomain.ProcessExit -= OnExit;
                Console.Out.Write(PasteOff);
                Console.TreatControlCAsInput = before;
            }
        }

        static void OnExit(object sender, EventArgs e) => Console.Out.Write(PasteOff);

        void View()
        {
            Console.Out.Write(PasteOff);
            FullScreen.Run(new View(store, theme, commands.Topic, clipboard) { More = Keys.More }, new object());
            Console.Out.Write(PasteOn);
        }

        /// <returns>True to quit.</returns>
        bool Submit(string line)
        {
            if (line.Trim() == "")
                return false;
            if (edited != null)
            {
                Commands.PrintNote(store.Replace(edited, draft.Finish(line, store, edited.Topic)), edited.Topic != commands.Topic);
                return false;
            }
            bool isCommand = line[0] == ':' || line == "?";
            if (isCommand || !draft.HasImages) // an image is only there once
                Remember(line);
            if (isCommand)
            {
                string[] parts = (line == "?" ? "help" : line.Substring(1).TrimStart()).Split((char[])null, 2);
                string name = Commands.Find(parts[0]) ?? throw new ArgumentException($"Unknown command :{parts[0]}, :help shows all. Put a space in front to save it as a note.");
                var words = new Words(parts.Length > 1 ? parts[1] : "");
                switch (name)
                {
                    case "quit": return true;
                    case "view": View(); return false;
                    case "clear": ConsoleHelper.TryClear(); return false;
                    case "edit":
                        var note = commands.TargetOfEdit(words);
                        if (!words.IsEmpty)
                        {
                            Commands.PrintNote(store.Replace(note, words.Rest()), false);
                            return false;
                        }
                        draft.Clear();
                        draft.Editor.Set(note.Text);
                        edited = note;
                        var next = Read();
                        while (next == Next.View) next = Read();
                        if (next == Next.Submit && edited != null)
                            return Submit(draft.Editor.Text);
                        return next == Next.Quit;
                }
                commands.Run(name, words);
                return false;
            }
            if (line[0] == '#' && !line.StartsWith("## "))
            {
                string[] parts = line.Split((char[])null, 2);
                string topic = store.TopicName(parts[0]);
                if (parts.Length > 1 && parts[1].Trim() != "")
                    commands.SaveNote(topic, draft, parts[1]);
                else
                    store.LastTopic = commands.Topic = topic;
                return false;
            }
            commands.SaveNote(commands.Topic, draft, line);
            return false;
        }

        void Remember(string line)
        {
            if (history.Count > 0 && history[^1] == line)
                return;
            history.Add(line);
            store.AddHistory(line);
        }

        // ---- the line -----------------------------------------------------------------------------

        /// <summary>Reads until something has to be done. The drawn line is gone then.</summary>
        Next Read()
        {
            (historyIndex, cursorRow) = (history.Count, 0);
            ConsoleKeyInfo ReadKey() => waiting.Count > 0 ? waiting.Dequeue() : Console.ReadKey(true);
            bool More() => waiting.Count > 0 || Keys.More();
            var editor = draft.Editor;
            while (true)
            {
                if (waiting.Count == 0 && !Console.KeyAvailable) // a long text is only drawn once
                    Draw();
                var key = ReadKey();
                try
                {
                    if (key.Key == ConsoleKey.Escape)
                    {
                        if (!Keys.AfterEscape(More, ReadKey, out string pasted)) Cancel();
                        else if (pasted == "") draft.Paste(textFirst: false); // the terminal has no text, so it can be an image
                        else if (pasted != null) editor.Insert(Keys.AsBlock(pasted, editor.Text.Substring(0, editor.Cursor)));
                    }
                    else if (Draft.IsPaste(key, out bool textFirst)) draft.Paste(textFirst);
                    else if (Keys.IsNewLine(key)) editor.Insert("\n");
                    else if (key.Key == ConsoleKey.Enter)
                    {
                        if (More()) editor.Insert("\n");
                        else
                        {
                            Erase();
                            string text = editor.Text;
                            if (text.Trim() == "" || text[0] is ':' or '#' or '?')
                                Console.WriteLine(Prompt.Pastel(PromptColor) + string.Join("\n", text.Split('\n').Select(Commands.Printable))); // like a shell, notes are printed with their time
                            return Next.Submit;
                        }
                    }
                    else if (key.Key == ConsoleKey.F2 || key.Key == ConsoleKey.O && key.Modifiers == ConsoleModifiers.Control)
                    {
                        Erase();
                        return Next.View;
                    }
                    else if (key.Modifiers == ConsoleModifiers.Control && key.Key is ConsoleKey.C or ConsoleKey.D && key.Modifiers == ConsoleModifiers.Control)
                    {
                        if (editor.Text == "" && edited == null)
                        {
                            Erase();
                            return Next.Quit;
                        }
                        if (key.Key == ConsoleKey.C) Cancel();
                    }
                    else if (key.Key == ConsoleKey.L && key.Modifiers == ConsoleModifiers.Control)
                    {
                        ConsoleHelper.TryClear();
                        cursorRow = 0;
                    }
                    else if (key.Key == ConsoleKey.Tab) Complete();
                    else if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow)
                    {
                        int step = key.Key == ConsoleKey.UpArrow ? -1 : 1;
                        if (!editor.MoveLine(step)) MoveInHistory(step);
                    }
                    else editor.Handle(key);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or System.ComponentModel.Win32Exception)
                {
                    Erase();
                    ConsoleHelper.WriteError(ex.Message);
                }
            }
        }

        void Cancel()
        {
            draft.Clear();
            edited = null;
            historyIndex = history.Count;
        }

        void MoveInHistory(int step)
        {
            if (edited != null || draft.HasImages || historyIndex + step < 0 || historyIndex + step > history.Count)
                return;
            if (historyIndex == history.Count)
                typed = draft.Editor.Text;
            historyIndex += step;
            draft.Editor.Set(historyIndex == history.Count ? typed : history[historyIndex]);
        }

        string Prompt => edited != null ? $"edit {edited.Number} $ " : commands.Topic + " $ ";
        string PromptColor => edited != null ? "bright-cyan" : "bright-yellow";

        void Draw()
        {
            int indent = Math.Min(Prompt.VisibleLength(), Math.Max(0, ConsoleHelper.Width - 12));
            var (rows, row, column) = draft.Editor.Layout(ConsoleHelper.Width - indent - 1);
            int height = Math.Max(1, ConsoleHelper.Height - 1), first = rows.Count <= height ? 0 : Math.Clamp(row - height / 2, 0, rows.Count - height);
            int count = Math.Min(height, rows.Count - first);
            bool isCommand = draft.Editor.Text.StartsWith(':') || draft.Editor.Text == "?";

            var output = new StringBuilder("\u001b[?25l");
            AppendErase(output);
            for (int i = first; i < first + count; i++)
            {
                string text = rows[i];
                int topic = i == 0 && text.StartsWith('#') && !text.StartsWith("## ") ? text.IndexOf(' ') is >= 0 and var end ? end : text.Length : 0;
                output.Append(i == 0 ? Prompt.TruncateVisible(indent).Pastel(PromptColor) : new string(' ', indent))
                    .Append(text.Substring(0, topic).Pastel("bright-yellow")).Append(text.Substring(topic).Pastel(isCommand ? "bright-cyan" : "default"));
                if (i < first + count - 1)
                    output.Append("\r\n");
            }
            cursorRow = row - first;
            if (count - 1 - cursorRow > 0)
                output.Append($"\u001b[{count - 1 - cursorRow}A");
            output.Append('\r');
            if (indent + column > 0)
                output.Append($"\u001b[{indent + column}C");
            Console.Out.Write(output.Append("\u001b[?25h").ToString());
            Console.Out.Flush();
        }

        void AppendErase(StringBuilder output)
        {
            if (cursorRow > 0)
                output.Append($"\u001b[{cursorRow}A");
            output.Append("\r\u001b[J");
            cursorRow = 0;
        }

        void Erase()
        {
            var output = new StringBuilder();
            AppendErase(output);
            Console.Out.Write(output.ToString());
        }

        // ---- completion ---------------------------------------------------------------------------

        void Complete()
        {
            var editor = draft.Editor;
            var (start, words) = Completion.Find(editor.Text.Substring(0, editor.Cursor), store);
            if (words.Count == 0)
                return;
            string now = editor.Text.Substring(start, editor.Cursor - start), common = words[0];
            foreach (string word in words)
                while (!word.StartsWith(common, StringComparison.OrdinalIgnoreCase))
                    common = common.Substring(0, common.Length - 1);
            if (words.Count == 1)
                editor.ReplaceBefore(start, words[0] + (words[0].EndsWith('/') || words[0].EndsWith('\\') ? "" : " "));
            else if (common.Length > now.Length)
                editor.ReplaceBefore(start, common);
            else
            {
                Erase();
                Console.WriteLine(string.Join("  ", words.Take(100).Select(w => w.Pastel(ColorTheme.Default2))));
            }
        }
    }

    internal static class Completion
    {
        static readonly string[] WithTopic = { "cat", "export", "iocs", "move" }, Filters = { "today", "yesterday", "7d" };

        /// <returns>Where the word begins, and what can stand there.</returns>
        public static (int Start, List<string> Words) Find(string text, Store store)
        {
            int start = text.LastIndexOfAny(new[] { ' ', '\n' }) + 1;
            string word = text.Substring(start);
            List<string> Matching(IEnumerable<string> all, string part) => all.Where(w => w.StartsWith(part, StringComparison.OrdinalIgnoreCase)).ToList();
            var topics = store.Topics().Select(t => t.Name);
            if (start == 0 && word.StartsWith(':'))
                return (0, Matching(Commands.All.Select(c => ":" + c.Name), word));
            if (start == 0 && word.StartsWith('#'))
                return (0, Matching(topics.Select(t => "#" + t), word));
            if (text.StartsWith(':') && Commands.Find(text.Substring(1).Split(' ')[0]) is { } command)
            {
                if (word.StartsWith('#'))
                    return (start, Matching(topics.Select(t => "#" + t), word));
                if (command == "image")
                    return (start, ImageFiles(word));
                if (WithTopic.Contains(command))
                    return (start, Matching(command == "move" ? topics : topics.Concat(Filters), word));
            }
            return (start, new List<string>());
        }

        static List<string> ImageFiles(string word)
        {
            try
            {
                int slash = word.LastIndexOfAny(new[] { '/', Path.DirectorySeparatorChar }) + 1;
                string typed = word.Substring(0, slash), folder = typed.StartsWith("~/") ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), typed.Substring(2)) : typed == "" ? "." : typed;
                return new DirectoryInfo(folder).GetFileSystemInfos(word.Substring(slash) + "*").Where(f => !f.Name.Contains(' ') && f.Name[0] != '.' && (f is DirectoryInfo || ImageData.IsImageFile(f.Name)))
                    .Select(f => typed + f.Name + (f is DirectoryInfo ? "/" : "")).Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return new List<string>(); }
        }
    }
}
