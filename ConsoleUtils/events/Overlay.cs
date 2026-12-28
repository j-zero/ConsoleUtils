using System;
using System.Collections.Generic;
using System.Linq;

namespace events
{
    /// <summary>What the overlay needs from the program.</summary>
    internal interface IOverlayHost
    {
        /// <summary>The last events, whether they match the settings or not.</summary>
        IReadOnlyList<EventItem> Recent { get; }
        /// <summary>All channels of this computer.</summary>
        IReadOnlyList<string> Channels { get; }
        int Attached { get; }
        string LogPath { get; }
        bool Paused { get; set; }
        /// <summary>Listens to the channels of the settings.</summary>
        void Attach();
    }

    /// <summary>
    /// The settings, over the lower part of the screen like the lists of hexe. The events go on above them, and each change
    /// can be seen there at once.
    /// </summary>
    internal class Overlay
    {
        class Row
        {
            public string Name, Title, Hint;
            /// <summary>What the arrow keys go through, null for texts.</summary>
            public string[] Values;
        }

        static readonly Row[] Rows =
        {
            new Row { Name = "level", Title = "Level", Hint = "up to this level, also with 0 to 5", Values = new[] { "0", "1", "2", "3", "4", "5" } },
            new Row { Name = "channel", Title = "Channels", Hint = "Enter chooses" },
            new Row { Name = "filter", Title = "Filter", Hint = "words the event has to contain, -word must not be there" },
            new Row { Name = "query", Title = "Query", Hint = "XPath, for example *[System[(EventID='15')]]" },
            new Row { Name = "view", Title = "View", Hint = "full text or one line for each event", Values = Settings.Views },
            new Row { Name = "logging", Title = "Log file", Values = new[] { "off", "on" } },
            new Row { Name = "log-format", Title = "Log format", Hint = "of what is written from now on", Values = Settings.LogFormats },
            new Row { Name = "theme", Title = "Colors", Hint = "terminal uses the colors of your console", Values = Theme.Names }
        };

        readonly Settings settings;
        readonly IOverlayHost host;
        readonly string configPath;

        int row;
        string message = "";
        bool messageIsError;

        string edit;            // the text while it is typed
        int editCursor;

        List<string> chosen;    // the channels while the list is open
        string search = "";
        int channelRow, channelTop;

        public bool Closed { get; private set; }

        public Overlay(Settings settings, IOverlayHost host, string configPath)
        {
            this.settings = settings;
            this.host = host;
            this.configPath = configPath;
        }

        // ---- keys ---------------------------------------------------------------------------------

        public void Handle(ConsoleKeyInfo key)
        {
            message = "";
            messageIsError = false;
            try
            {
                if (chosen != null) HandleChannels(key);
                else if (edit != null) HandleEdit(key);
                else HandleRows(key);
            }
            catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
            {
                message = ex.Message;
                messageIsError = true;
            }
        }

        void HandleRows(ConsoleKeyInfo key)
        {
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: row = (row + Rows.Length - 1) % Rows.Length; return;
                case ConsoleKey.DownArrow or ConsoleKey.Tab: row = (row + 1) % Rows.Length; return;
                case ConsoleKey.Home: row = 0; return;
                case ConsoleKey.End: row = Rows.Length - 1; return;
                case ConsoleKey.LeftArrow: Change(-1); return;
                case ConsoleKey.RightArrow: Change(1); return;
                case ConsoleKey.Enter or ConsoleKey.Spacebar: Open(); return;
                case ConsoleKey.Escape or ConsoleKey.F2: Closed = true; return;
            }
            switch (char.ToLowerInvariant(key.KeyChar))
            {
                case >= '0' and <= '5': settings.Set("level", key.KeyChar.ToString()); row = 0; break;
                case 'o' or 'q': Closed = true; break;
                case 'p': host.Paused = !host.Paused; break;
                case 's':
                    settings.Save(configPath);
                    message = "Saved in " + configPath;
                    break;
            }
        }

        void Change(int step)
        {
            var values = Rows[row].Values;
            if (values == null)
                return;
            int index = Array.IndexOf(values, settings.Get(Rows[row].Name));
            settings.Set(Rows[row].Name, values[(index + step + values.Length) % values.Length]);
        }

        void Open()
        {
            if (Rows[row].Values != null)
                Change(1);
            else if (Rows[row].Name == "channel")
            {
                // the names as Windows writes them
                chosen = settings.Channels.Select(c => host.Channels.FirstOrDefault(h => h.Equals(c, StringComparison.OrdinalIgnoreCase)) ?? c).ToList();
                search = "";
                channelRow = channelTop = 0;
            }
            else
            {
                edit = settings.Get(Rows[row].Name);
                editCursor = edit.Length;
            }
        }

        void HandleEdit(ConsoleKeyInfo key)
        {
            switch (key.Key)
            {
                case ConsoleKey.Escape: edit = null; return;
                case ConsoleKey.Enter:
                    string name = Rows[row].Name, text = edit;
                    bool changed = settings.Get(name) != text.Trim();
                    edit = null;
                    settings.Set(name, text);
                    if (changed && name == "query")
                        Attach();
                    return;
                case ConsoleKey.LeftArrow: editCursor = Math.Max(0, editCursor - 1); return;
                case ConsoleKey.RightArrow: editCursor = Math.Min(edit.Length, editCursor + 1); return;
                case ConsoleKey.Home: editCursor = 0; return;
                case ConsoleKey.End: editCursor = edit.Length; return;
                case ConsoleKey.Backspace: if (editCursor > 0) edit = edit.Remove(--editCursor, 1); return;
                case ConsoleKey.Delete: if (editCursor < edit.Length) edit = edit.Remove(editCursor, 1); return;
            }
            if (!char.IsControl(key.KeyChar))
                edit = edit.Insert(editCursor++, key.KeyChar.ToString());
        }

        void Attach()
        {
            host.Attach();
            message = $"{host.Attached} channel(s) attached.";
            messageIsError = host.Attached == 0;
        }

        /// <summary>The channels to show; most have long names, so the ones that everybody knows come first.</summary>
        List<string> VisibleChannels()
        {
            string[] first = { "Application", "System", "Security", "Setup" };
            var all = host.Channels.OrderBy(c => Array.IndexOf(first, c) is var i && i < 0 ? first.Length : i).ThenBy(c => c, StringComparer.OrdinalIgnoreCase);
            return all.Where(c => c.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        void HandleChannels(ConsoleKeyInfo key)
        {
            var visible = VisibleChannels();
            int last = visible.Count; // row 0 is "all"
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: channelRow--; break;
                case ConsoleKey.DownArrow: channelRow++; break;
                case ConsoleKey.PageUp: channelRow -= 8; break;
                case ConsoleKey.PageDown: channelRow += 8; break;
                case ConsoleKey.Home: channelRow = 0; break;
                case ConsoleKey.End: channelRow = last; break;
                case ConsoleKey.Escape: chosen = null; return;
                case ConsoleKey.Enter:
                    bool changed = !chosen.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(settings.Channels);
                    settings.Channels = chosen;
                    chosen = null;
                    if (changed)
                        Attach();
                    return;
                case ConsoleKey.Spacebar:
                    if (channelRow == 0) chosen.Clear();
                    else if (channelRow <= visible.Count && !chosen.Remove(visible[channelRow - 1])) chosen.Add(visible[channelRow - 1]);
                    return;
                case ConsoleKey.Backspace:
                    if (search.Length > 0) search = search.Substring(0, search.Length - 1);
                    channelRow = 0;
                    return;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        search += key.KeyChar;
                        channelRow = VisibleChannels().Count > 0 ? 1 : 0;
                    }
                    return;
            }
            channelRow = Math.Clamp(channelRow, 0, last);
        }

        // ---- drawing ------------------------------------------------------------------------------

        public void Render(Canvas canvas)
        {
            var theme = settings.Theme;
            // title, rows, line with the keys
            int panel = Math.Min(canvas.Height, Math.Max(Rows.Length + 2, chosen == null ? 0 : canvas.Height / 2));
            int top = canvas.Height - panel;
            DrawEvents(canvas, top, theme);

            canvas.Fill(top, theme.Text, theme.Bar);
            string summary = chosen != null ? (chosen.Count == 0 ? "all" : chosen.Count.ToString()) + $" of {host.Channels.Count} chosen" + (search == "" ? ", type to search" : ", search: " + search)
                : message != "" ? message
                : (host.Paused ? "paused, " : "") + $"{host.Attached} of {host.Channels.Count} channels attached";
            int x = canvas.Write(1, top, chosen != null ? "Channels  " : "Settings  ", theme.Accent, theme.Bar);
            canvas.Write(x, top, summary, messageIsError ? theme.Error : theme.Text, theme.Bar);

            for (int y = top + 1; y < canvas.Height - 1; y++)
                canvas.Fill(y, theme.Text, theme.Background);
            if (chosen != null)
                DrawChannels(canvas, top + 1, panel - 2, theme);
            else
                for (int i = 0; i < Rows.Length && i < panel - 2; i++)
                    DrawRow(canvas, top + 1 + i, i, theme);
            DrawKeys(canvas, theme);
        }

        void DrawEvents(Canvas canvas, int height, Theme theme)
        {
            for (int y = 0; y < height; y++)
                canvas.Fill(y, theme.Text, theme.Background);
            int bottom = height;
            for (int i = host.Recent.Count - 1; i >= 0 && bottom > 0; i--)
            {
                if (!host.Recent[i].Matches(settings))
                    continue;
                var lines = host.Recent[i].Lines(settings.View, theme);
                bottom -= lines.Count;
                for (int l = 0; l < lines.Count; l++)
                {
                    int x = 0;
                    foreach (var part in lines[l])
                        x = canvas.Write(x, bottom + l, part.Text, part.Color, theme.Background);
                }
            }
            if (bottom == height && height > 0)
                canvas.Write(1, height - 1, host.Recent.Count == 0 ? "No events yet." : "No event matches these settings.", theme.Dim, theme.Background);
        }

        void DrawRow(Canvas canvas, int y, int index, Theme theme)
        {
            const int ValueColumn = 16;
            var item = Rows[index];
            bool current = index == row;
            string bg = current ? theme.Selection : theme.Background;
            if (current)
                canvas.Fill(y, theme.Text, bg);
            canvas.Write(1, y, current ? "\u203a" : " ", theme.Accent, bg);
            canvas.Write(3, y, item.Title, theme.Text, bg);

            if (current && edit != null)
            {
                // the part around the cursor
                int room = Math.Max(1, canvas.Width - ValueColumn - 3), from = Math.Max(0, editCursor - room + 1);
                string shown = edit.Substring(from) + " ";
                int cursor = editCursor - from;
                int end = canvas.Write(ValueColumn + 2, y, shown.Substring(0, cursor), theme.Value, bg);
                end = canvas.Write(end, y, shown.Substring(cursor, 1), "reverse " + theme.Value, bg);
                canvas.Write(end, y, shown.Substring(cursor + 1), theme.Value, bg);
                return;
            }

            string value = item.Name switch
            {
                "level" => $"{settings.Level} {EventItem.LevelNames[settings.Level]}",
                "channel" => settings.Channels.Count == 0 ? "all" : string.Join(", ", settings.Channels),
                _ => settings.Get(item.Name) is { Length: > 0 } text ? text : "none"
            };
            string color = item.Name == "level" ? theme.Level(settings.Level) : value == "none" ? theme.Dim : theme.Value;
            int x = canvas.Write(ValueColumn, y, current && item.Values != null ? "\u2039 " : "  ", theme.Key, bg);
            x = canvas.Write(x, y, value, color, bg);
            x = canvas.Write(x, y, current && item.Values != null ? " \u203a" : "  ", theme.Key, bg);
            string hint = item.Name == "logging" ? host.LogPath ?? "" : item.Hint;
            canvas.Write(Math.Max(x + 1, 34), y, hint, current ? theme.Text : theme.Dim, bg);
        }

        void DrawChannels(Canvas canvas, int y, int rows, Theme theme)
        {
            var visible = VisibleChannels();
            channelRow = Math.Clamp(channelRow, 0, visible.Count);
            channelTop = Math.Max(channelRow - rows + 1, Math.Min(channelTop, channelRow));
            for (int i = 0; i < rows && channelTop + i <= visible.Count; i++)
            {
                int index = channelTop + i;
                bool current = index == channelRow, marked = index == 0 ? chosen.Count == 0 : chosen.Contains(visible[index - 1]);
                string bg = current ? theme.Selection : theme.Background;
                if (current)
                    canvas.Fill(y + i, theme.Text, bg);
                int x = canvas.Write(1, y + i, current ? "\u203a " : "  ", theme.Accent, bg);
                x = canvas.Write(x, y + i, marked ? "[x] " : "[ ] ", marked ? theme.Key : theme.Dim, bg);
                canvas.Write(x, y + i, index == 0 ? "all channels" : visible[index - 1], marked ? theme.Value : theme.Text, bg);
            }
        }

        void DrawKeys(Canvas canvas, Theme theme)
        {
            int y = canvas.Height - 1, x = 1;
            canvas.Fill(y, theme.Text, theme.Bar);
            var keys = chosen != null ? new[] { ("Space", "choose"), ("a-z", "search"), ("Enter", "use"), ("Esc", "cancel") }
                : edit != null ? new[] { ("Enter", "use"), ("Esc", "cancel") }
                : new[] { ("\u2191\u2193", "select"), ("\u2190\u2192", "change"), ("Enter", "edit"), ("P", host.Paused ? "go on" : "pause"), ("S", "save as default"), ("Esc", "close") };
            foreach (var (key, text) in keys)
            {
                x = canvas.Write(x, y, key, theme.Key, theme.Bar);
                x = canvas.Write(x, y, " " + text + "   ", theme.Text, theme.Bar);
            }
        }
    }
}
