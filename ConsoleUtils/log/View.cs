using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace lognote
{
    /// <summary>All notes on the full screen: the topics on the left, the notes on the right, the selected one below. Changes are saved at once and can be taken back.</summary>
    internal sealed class View : IScreenView
    {
        enum Mode { Topics, Notes, Search, Write, Move }

        static readonly string[] Filters = { "all", "today", "7 days", "open tasks" };

        readonly Store store;
        readonly ScreenTheme theme;
        readonly Func<ClipboardContent> clipboard;
        readonly string startTopic;

        Mode mode = Mode.Notes;
        List<TopicInfo> topics = new();
        List<Note> notes = new();
        int topicRow, topicTop, row, top, filter;
        int listRows = 10;
        string search = "", message = "";
        bool isError;
        TextInput input;
        Draft draft;
        Note edited; // null for a new note
        (string Path, PixelImage Image) preview;

        public bool Closed { get; private set; }
        /// <summary>Is there another key at once, because a text is pasted?</summary>
        public Func<bool> More { get; init; } = () => false;
        /// <summary>For the tests, nothing is opened there.</summary>
        public Action<string> OpenPath { get; init; } = Commands.OpenPath;

        public View(Store store, ScreenTheme theme, string topic, Func<ClipboardContent> clipboard)
        {
            (this.store, this.theme, this.clipboard, startTopic) = (store, theme, clipboard, topic);
            Load();
            topicRow = Math.Max(0, topics.FindIndex(t => t.Name == topic) + 1);
            Load();
            row = Math.Max(0, notes.Count - 1);
        }

        /// <summary>The first row are all topics.</summary>
        string Topic => topicRow == 0 || topicRow > topics.Count ? null : topics[topicRow - 1].Name;
        Note Current => row >= 0 && row < notes.Count ? notes[row] : null;

        void Load(Note select = null)
        {
            string topic = Topic;
            topics = store.Topics();
            if (topic != null)
                topicRow = topics.FindIndex(t => t.Name == topic) + 1;
            var today = store.Now().Date;
            notes = (Topic == null ? store.All() : store.Read(Topic))
                .Where(n => filter == 0 || filter == 1 && n.Time >= today || filter == 2 && n.Time >= today.AddDays(-6) || filter == 3 && n.IsTask && !n.IsDone)
                .Where(n => search == "" || n.Text.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
            int found = select == null ? -1 : notes.FindIndex(n => n.Topic == select.Topic && n.Raw == select.Raw && n.Number == select.Number);
            row = found >= 0 ? found : Math.Clamp(row, 0, Math.Max(0, notes.Count - 1));
        }

        void Say(string text, bool error = false) => (message, isError) = (text, error);

        // ---- keys ---------------------------------------------------------------------------------

        public void Handle(ConsoleKeyInfo key)
        {
            Say("");
            try
            {
                if (key.Key == ConsoleKey.C && key.Modifiers == ConsoleModifiers.Control)
                    Closed = true;
                else if (mode == Mode.Search) HandleSearch(key);
                else if (mode == Mode.Write) HandleWrite(key);
                else if (mode == Mode.Move) HandleMove(key);
                else HandleList(key);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or System.ComponentModel.Win32Exception)
            {
                Say(ex.Message, true);
                if (mode is Mode.Topics or Mode.Notes)
                    Load(Current);
            }
        }

        void HandleList(ConsoleKeyInfo key)
        {
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: Step(-1); return;
                case ConsoleKey.DownArrow: Step(1); return;
                case ConsoleKey.PageUp: Step(-listRows); return;
                case ConsoleKey.PageDown: Step(listRows); return;
                case ConsoleKey.Home: Step(-1000000); return;
                case ConsoleKey.End: Step(1000000); return;
                case ConsoleKey.Tab: mode = mode == Mode.Topics ? Mode.Notes : Mode.Topics; return;
                case ConsoleKey.LeftArrow: mode = Mode.Topics; return;
                case ConsoleKey.RightArrow: mode = Mode.Notes; return;
                case ConsoleKey.Enter: if (mode == Mode.Topics) mode = Mode.Notes; else Edit(Current); return;
                case ConsoleKey.Delete: Delete(); return;
                case ConsoleKey.Spacebar: Toggle(); return;
                case ConsoleKey.F2: Closed = true; return;
                case ConsoleKey.Escape:
                    if (search != "" || filter != 0)
                    {
                        (search, filter) = ("", 0);
                        Load(Current);
                    }
                    else Closed = true;
                    return;
            }
            if (Draft.IsPaste(key, out bool textFirst))
            {
                Edit(null);
                try { draft.Paste(textFirst); }
                catch
                {
                    mode = Mode.Notes;
                    throw;
                }
                return;
            }
            switch (char.ToLowerInvariant(key.KeyChar))
            {
                case '/': (mode, input) = (Mode.Search, new TextInput(search)); break;
                case 'n': Edit(null); break;
                case 'e': Edit(Current); break;
                case 'd': Delete(); break;
                case 'm': if (Current != null) (mode, input) = (Mode.Move, new TextInput()); break;
                case 'f':
                    filter = (filter + 1) % Filters.Length;
                    Load(Current);
                    break;
                case 'o':
                    OpenPath(Current?.Images.Select(i => store.FindImage(Current.Topic, i)).FirstOrDefault(p => p != null) ?? throw new ArgumentException("This note has no image."));
                    break;
                case 'u':
                    string what = store.Undo();
                    Load(Current);
                    Say(what == null ? "There is nothing to take back." : $"Taken back: {what}.");
                    break;
                case 'q': Closed = true; break;
            }
        }

        void Step(int step)
        {
            if (mode == Mode.Topics)
            {
                topicRow = Math.Clamp(topicRow + step, 0, topics.Count);
                Load();
                row = Math.Max(0, notes.Count - 1);
            }
            else
                row = Math.Clamp(row + step, 0, Math.Max(0, notes.Count - 1));
        }

        void Delete()
        {
            if (mode == Mode.Topics || Current is not { } note)
                return;
            store.Delete(note);
            Load();
            Say("Deleted, U brings it back.");
        }

        void Toggle()
        {
            if (mode == Mode.Notes && Current is { } note)
                Load(store.Replace(note, note.Toggled));
        }

        void Edit(Note note)
        {
            draft = new Draft(clipboard);
            draft.Editor.Set(note?.Text ?? "");
            (edited, mode) = (note, Mode.Write);
        }

        void HandleWrite(ConsoleKeyInfo key)
        {
            if (key.Key == ConsoleKey.Escape) mode = Mode.Notes;
            else if (Draft.IsPaste(key, out bool textFirst)) draft.Paste(textFirst);
            else if (Keys.IsNewLine(key) || key.Key == ConsoleKey.Enter && More()) draft.Editor.Insert("\n");
            else if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow) draft.Editor.MoveLine(key.Key == ConsoleKey.UpArrow ? -1 : 1);
            else if (key.Key != ConsoleKey.Enter) draft.Editor.Handle(key);
            else
            {
                string topic = edited?.Topic ?? Topic ?? startTopic, text = draft.Finish(draft.Editor.Text, store, topic);
                var saved = edited == null ? store.Add(topic, text) : store.Replace(edited, text);
                mode = Mode.Notes;
                Load(saved);
            }
        }

        void HandleSearch(ConsoleKeyInfo key)
        {
            if (key.Key is ConsoleKey.Enter or ConsoleKey.DownArrow) mode = Mode.Notes;
            else if (key.Key == ConsoleKey.Escape)
            {
                (mode, search) = (Mode.Notes, "");
                Load(Current);
            }
            else
            {
                input.Handle(key);
                search = input.Text;
                Load(Current);
            }
        }

        void HandleMove(ConsoleKeyInfo key)
        {
            if (key.Key == ConsoleKey.Escape) mode = Mode.Notes;
            else if (key.Key == ConsoleKey.Tab)
            {
                if (topics.Select(t => t.Name).FirstOrDefault(t => t.StartsWith(input.Text.TrimStart('#'), StringComparison.OrdinalIgnoreCase)) is { } name)
                    input = new TextInput(name);
            }
            else if (key.Key != ConsoleKey.Enter) input.Handle(key);
            else
            {
                var moved = store.Move(Current, input.Text);
                mode = Mode.Notes;
                Load();
                Say($"Moved to {moved.Topic}, U takes it back.");
            }
        }

        // ---- drawing ------------------------------------------------------------------------------

        public void Render(Canvas canvas)
        {
            int width = canvas.Width, height = canvas.Height;
            for (int y = 0; y < height; y++)
                canvas.Fill(y, theme.Text, theme.Background);
            int panel = height < 12 ? (mode == Mode.Write ? Math.Max(0, height - 2) : 0) : Math.Max(7, height / 2 - 1);
            listRows = Math.Max(1, height - 2 - panel);
            int left = width < 60 ? 0 : Math.Clamp(topics.Select(t => t.Name.Length).DefaultIfEmpty().Max() + 10, 18, 30);

            DrawTitle(canvas);
            if (left > 0)
                DrawTopics(canvas, left);
            DrawNotes(canvas, left);
            if (panel > 0)
            {
                if (mode == Mode.Write) DrawEditor(canvas, height - 1 - panel, panel);
                else DrawNote(canvas, height - 1 - panel, panel);
            }
            DrawKeys(canvas);
        }

        void DrawTitle(Canvas canvas)
        {
            canvas.Fill(0, theme.Text, theme.Bar);
            int x = canvas.Write(1, 0, "log  ", theme.Accent, theme.Bar);
            if (message != "")
            {
                canvas.Write(x, 0, Commands.Printable(message), isError ? theme.Error : theme.Value, theme.Bar);
                return;
            }
            x = canvas.Write(x, 0, Topic ?? "all topics", theme.Text, theme.Bar);
            x = canvas.Write(x, 0, $"  {notes.Count} notes", theme.Text, theme.Bar);
            if (filter != 0) x = canvas.Write(x, 0, ", " + Filters[filter], theme.Key, theme.Bar);
            if (search != "" && mode != Mode.Search) canvas.Write(x, 0, $", search: {search}", theme.Value, theme.Bar);
        }

        void DrawTopics(Canvas canvas, int width)
        {
            topicTop = Math.Clamp(topicTop, Math.Max(0, topicRow - listRows + 1), topicRow);
            for (int i = 0; i < listRows && topicTop + i <= topics.Count; i++)
            {
                int index = topicTop + i, y = 1 + i;
                bool current = index == topicRow;
                string bg = current ? theme.Selection : theme.Background;
                canvas.Write(0, y, new string(' ', width - 1), theme.Text, bg);
                canvas.Write(1, y, current && mode == Mode.Topics ? "\u203a" : " ", theme.Accent, bg);
                string name = index == 0 ? "all" : topics[index - 1].Name, count = (index == 0 ? topics.Sum(t => t.Count) : topics[index - 1].Count).ToString();
                canvas.Write(3, y, Cut(name, width - 6 - count.Length), index == 0 ? theme.Dim : theme.Key, bg);
                canvas.Write(width - 2 - count.Length, y, count, theme.Dim, bg);
            }
        }

        void DrawNotes(Canvas canvas, int left)
        {
            top = Math.Clamp(top, Math.Max(0, row - listRows + 1), row);
            top = Math.Max(0, Math.Min(top, notes.Count - listRows));
            for (int i = 0; i < listRows && top + i < notes.Count; i++)
            {
                var note = notes[top + i];
                int y = 1 + i;
                bool current = top + i == row;
                string bg = current ? theme.Selection : theme.Background;
                if (current)
                    canvas.Write(left, y, new string(' ', Math.Max(0, canvas.Width - left)), theme.Text, bg);
                canvas.Write(left + 1, y, current && mode != Mode.Topics ? "\u203a" : " ", theme.Accent, bg);
                int x = canvas.Write(left + 3, y, note.Time.ToString("yyyy-MM-dd HH:mm  ", CultureInfo.InvariantCulture), theme.Dim, bg);
                if (Topic == null)
                    x = canvas.Write(x, y, note.Topic + "  ", theme.Key, bg);
                string[] lines = note.Text.Split('\n');
                string first = Commands.Printable(lines.FirstOrDefault(l => l.Trim() != "" && !l.StartsWith("```"), "")) + (lines.Length > 1 ? "  \u2026" : "");
                canvas.Write(x, y, first, note.IsDone ? theme.Dim : note.Text.StartsWith("## ") ? theme.Accent : theme.Text, bg);
            }
            if (notes.Count == 0)
                canvas.Write(left + 3, 1, search != "" || filter != 0 ? "Nothing found." : "There are no notes yet, N writes one.", theme.Dim, theme.Background);
        }

        static string Cut(string text, int width) => text.Length <= width ? text : text.Substring(0, Math.Max(0, width - 1)) + "\u2026";

        void DrawPanelTitle(Canvas canvas, int y, string title, string text)
        {
            canvas.Fill(y, theme.Text, theme.Bar);
            canvas.Write(canvas.Write(1, y, title + "  ", theme.Accent, theme.Bar), y, text, theme.Text, theme.Bar);
        }

        void DrawNote(Canvas canvas, int y, int panel)
        {
            DrawPanelTitle(canvas, y, "Note", Current == null ? "" : $"{Current.Number} in {Current.Topic}, {Current.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            if (Current is not { } note)
                return;
            int width = canvas.Width - 5;
            if (Image(note) is { } image && canvas.Width >= 40)
            {
                var blocks = image.ToBlocks(canvas.Width / 2 - 2, panel - 2, theme.Background ?? "000000");
                int x = canvas.Width - 2 - blocks[0].Length;
                for (int line = 0; line < blocks.Count; line++)
                    for (int i = 0; i < blocks[line].Length; i++)
                        canvas.Write(x + i, y + 1 + line, "\u2580", blocks[line][i].Upper, blocks[line][i].Lower);
                width = x - 5;
            }
            var text = new TextEditor();
            text.Set(note.Text);
            var rows = text.Layout(width).Rows;
            for (int i = 0; i < Math.Min(rows.Count, panel - 1); i++)
                if (i == panel - 2 && rows.Count > panel - 1) canvas.Write(3, y + 1 + i, $"\u2026 {rows.Count - i} more lines, Enter shows them", theme.Dim, theme.Background);
                else canvas.Write(3, y + 1 + i, rows[i], rows[i].StartsWith("```") ? theme.Dim : theme.Text, theme.Background);
        }

        /// <summary>The first image, read only once.</summary>
        PixelImage Image(Note note)
        {
            string path = note.Images.Select(i => store.FindImage(note.Topic, i)).FirstOrDefault(p => p != null);
            if (path != preview.Path)
            {
                preview = (path, null);
                try { if (path != null) preview = (path, ImageData.Load(path).Pixels()); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return preview.Image;
        }

        void DrawEditor(Canvas canvas, int y, int panel)
        {
            DrawPanelTitle(canvas, y, edited == null ? "New note" : "Change note", $"in {edited?.Topic ?? Topic ?? startTopic}");
            var (rows, cursorRow, cursorColumn) = draft.Editor.Layout(canvas.Width - 5);
            int visible = panel - 1, first = Math.Clamp(cursorRow - visible / 2, 0, Math.Max(0, rows.Count - visible));
            for (int i = 0; i < visible && first + i < rows.Count; i++)
                canvas.Write(3, y + 1 + i, rows[first + i], theme.Value, theme.Background);
            // the character under the cursor
            string text = rows[cursorRow], under = " ";
            int column = 0;
            for (var e = StringInfo.GetTextElementEnumerator(text); e.MoveNext();)
            {
                if (column == cursorColumn) { under = e.GetTextElement(); break; }
                System.Text.Rune.DecodeFromUtf16(e.GetTextElement(), out var rune, out _);
                column += Math.Max(1, TextDecoder.Width(rune.Value));
            }
            canvas.Write(3 + cursorColumn, y + 1 + cursorRow - first, under, "reverse " + theme.Value, theme.Background);
        }

        void DrawKeys(Canvas canvas)
        {
            int y = canvas.Height - 1, x = 1;
            canvas.Fill(y, theme.Text, theme.Bar);
            if (mode is Mode.Search or Mode.Move)
            {
                input.Draw(canvas, canvas.Write(x, y, mode == Mode.Search ? "Search: " : "Move to: ", theme.Key, theme.Bar), y, theme.Value, theme.Bar);
                return;
            }
            var keys = mode == Mode.Write ? new[] { ("Enter", "save"), ("Alt+Enter", "new line"), ("Alt+V", "paste"), ("Esc", "back") }
                : mode == Mode.Topics ? new[] { ("Enter", "notes"), ("N", "new"), ("/", "search"), ("F", "filter"), ("U", "undo"), ("Esc", "end") }
                : new[] { ("N", "new"), ("Alt+V", "paste"), ("Enter", "change"), ("Del", "delete"), ("U", "undo"), ("/", "search"), ("Esc", "end"), ("Tab", "topics"), ("F", "filter"), ("M", "move"), ("Space", "done"), ("O", "image") };
            foreach (var (key, text) in keys)
            {
                x = canvas.Write(x, y, key, theme.Key, theme.Bar);
                x = canvas.Write(x, y, " " + text + "  ", theme.Text, theme.Bar);
            }
        }
    }
}
