using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace known
{
    /// <summary>
    /// The list of hosts on the full screen. Details, the check of a server and the keys of ssh-agent lie over its lower part,
    /// like the lists of hexe.
    /// </summary>
    internal sealed class Editor : IScreenView
    {
        enum Mode { List, Search, Edit, Connect, Question, Server, Agent }

        readonly KnownHosts file;
        readonly ScreenTheme theme;
        readonly string sshDirectory;
        readonly Func<string, IReadOnlyList<Line>, Task<ServerKeys>> ask;
        readonly Func<List<(byte[] Blob, string Comment)>> listAgent;
        readonly Action<byte[]> removeFromAgent;

        Mode mode;
        int row, top, listRows = 10;
        string search = "";
        bool onlyProblems;
        string message = "";
        bool isError;
        TextInput input;

        string question;
        Action yes, no;
        Mode afterQuestion;

        Task<ServerKeys> asking;
        string asked;
        ServerKeys server;

        List<AgentKey> agentKeys;
        int agentRow, agentTop;
        Action outside;

        // the visible lines, only computed again after a change
        (IReadOnlyList<Line>, string, bool) shownFor;
        List<Line> shown = new List<Line>();
        Dictionary<Line, string> problems = new Dictionary<Line, string>();

        public bool Closed { get; private set; }

        public Editor(KnownHosts file, ScreenTheme theme, string sshDirectory = null, Func<string, IReadOnlyList<Line>, Task<ServerKeys>> ask = null,
            Func<List<(byte[] Blob, string Comment)>> listAgent = null, Action<byte[]> removeFromAgent = null)
        {
            this.file = file;
            this.theme = theme;
            this.sshDirectory = sshDirectory ?? KnownHosts.SshDirectory;
            this.ask = ask ?? ServerKeys.Ask;
            this.listAgent = listAgent ?? Agent.List;
            this.removeFromAgent = removeFromAgent ?? Agent.Remove;
        }

        public Action TakeOutside()
        {
            var action = outside;
            outside = null;
            return action;
        }

        // ---- the visible lines --------------------------------------------------------------------

        void Refresh()
        {
            if (shownFor == (file.Lines, search, onlyProblems))
                return;
            shownFor = (file.Lines, search, onlyProblems);
            problems = file.FindProblems();
            string host = HostName.Normalize(search);
            shown = file.Lines.Where(l => (l.IsEntry || l.IsDamaged) && (!onlyProblems || problems.ContainsKey(l)) && (search == "" || IsFound(l, search, host))).ToList();
            row = Math.Clamp(row, 0, Math.Max(0, shown.Count - 1));
        }

        /// <summary>Hidden names and patterns are only found by the whole name.</summary>
        public static bool IsFound(Line line, string text, string host) => line.IsDamaged
            ? line.Raw.Contains(text, StringComparison.OrdinalIgnoreCase)
            : !line.IsHashed && line.Names.Contains(text, StringComparison.OrdinalIgnoreCase) || line.Matches(host) || line.Fingerprint.Contains(text, StringComparison.Ordinal)
                || line.Marker.Contains(text, StringComparison.OrdinalIgnoreCase) || KeyInfo.Name(line.Blob).Contains(text, StringComparison.OrdinalIgnoreCase) || line.Comment.Contains(text, StringComparison.OrdinalIgnoreCase);

        Line Current => row < shown.Count ? shown[row] : null;

        void Say(string text, bool error = false) => (message, isError) = (text, error);

        // ---- keys ---------------------------------------------------------------------------------

        public void Handle(ConsoleKeyInfo key)
        {
            Say("");
            Refresh();
            try
            {
                switch (mode)
                {
                    case Mode.Search: HandleSearch(key); break;
                    case Mode.Edit: HandleEdit(key); break;
                    case Mode.Connect: HandleConnect(key); break;
                    case Mode.Question: HandleQuestion(key); break;
                    case Mode.Server: HandleServer(key); break;
                    case Mode.Agent: HandleAgent(key); break;
                    default: HandleList(key); break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                Say(ex.Message, true);
            }
            Refresh();
        }

        void HandleList(ConsoleKeyInfo key)
        {
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: Move(-1); return;
                case ConsoleKey.DownArrow: Move(1); return;
                case ConsoleKey.PageUp: Move(-listRows); return;
                case ConsoleKey.PageDown: Move(listRows); return;
                case ConsoleKey.Home: row = 0; return;
                case ConsoleKey.End: Move(shown.Count); return;
                case ConsoleKey.Delete: Delete(); return;
                case ConsoleKey.Enter: OpenConnect(); return;
                case ConsoleKey.Escape:
                    if (search != "" || onlyProblems) (search, onlyProblems) = ("", false);
                    else Close();
                    return;
            }
            switch (char.ToLowerInvariant(key.KeyChar))
            {
                case '/': mode = Mode.Search; input = new TextInput(search); break;
                case 'd': Delete(); break;
                case 'e': Edit(); break;
                case 'r': Revoke(); break;
                case 'x': onlyProblems = !onlyProblems; row = 0; break;
                case 'c': Clean(); break;
                case 'k': AskServer(); break;
                case 'a': OpenAgent(); break;
                case 'u': Say(file.Undo() ? "Undone." : "Nothing to undo."); break;
                case 's': Save(); break;
                case 'q': Close(); break;
            }
        }

        void Move(int step) => row = Math.Clamp(row + step, 0, Math.Max(0, shown.Count - 1));

        void Delete()
        {
            if (Current == null)
                return;
            file.Remove(new[] { Current });
            Say("Removed, U brings it back.");
        }

        void Clean()
        {
            var lines = file.Duplicates();
            if (lines.Count > 0)
                file.Remove(lines);
            Say(lines.Count == 0 ? "There are no duplicates." : $"{lines.Count} duplicate(s) removed, U brings them back.");
        }

        void Revoke()
        {
            if (Current is not { IsEntry: true } line)
                return;
            if (line.Marker == "@cert-authority")
                throw new InvalidOperationException("This is the key of a certification authority, delete the entry if it is not trusted any more.");
            file.Replace(line, line.With(marker: line.Marker == "" ? "@revoked" : ""));
            Say(line.Marker == "" ? "ssh does not accept this key any more." : "ssh accepts this key again.");
        }

        void Edit()
        {
            if (Current is not { IsEntry: true } line)
                return;
            mode = Mode.Edit;
            input = new TextInput(line.IsHashed ? "" : line.Names);
        }

        void HandleEdit(ConsoleKeyInfo key)
        {
            if (key.Key == ConsoleKey.Escape)
                mode = Mode.List;
            else if (key.Key != ConsoleKey.Enter)
                input.Handle(key);
            else if (Current is { } line)
            {
                string names = input.Text.Trim();
                if (names == "" || names.Any(char.IsWhiteSpace) || names[0] is '@' or '#' or '|' || names.Any(c => c > 0x7e) || names.Split(',').Contains(""))
                    throw new ArgumentException("Names are separated by commas, without spaces: host,192.0.2.7,[host]:2222");
                if (line.IsHashed && !names.Split(',').Any(n => line.Matches(n)))
                    throw new ArgumentException("This is not the hidden name of the entry.");
                mode = Mode.List;
                if (names != line.Names)
                    file.Replace(line, line.With(names: names));
            }
        }

        void HandleSearch(ConsoleKeyInfo key)
        {
            if (key.Key is ConsoleKey.Enter or ConsoleKey.DownArrow)
                mode = Mode.List;
            else if (key.Key == ConsoleKey.Escape)
                (mode, search) = (Mode.List, "");
            else
            {
                input.Handle(key);
                (search, row) = (input.Text.Trim(), 0);
            }
        }

        // ---- questions ----------------------------------------------------------------------------

        void Ask(string text, Action onYes, Action onNo = null)
        {
            (question, yes, no, afterQuestion, mode) = (text, onYes, onNo, mode, Mode.Question);
        }

        void HandleQuestion(ConsoleKeyInfo key)
        {
            char c = char.ToLowerInvariant(key.KeyChar);
            if (c is not ('y' or 'n') && key.Key != ConsoleKey.Escape)
                return;
            mode = afterQuestion;
            if (c == 'y') yes();
            else if (c == 'n') no?.Invoke();
        }

        void Save()
        {
            if (file.Changes == 0)
            {
                Say("There is nothing to save.");
                return;
            }
            int lost = file.Save();
            Say(lost == 0 ? "Saved, the old file is known_hosts.old.".Replace("known_hosts", Path.GetFileName(file.Path))
                : $"Saved, but {lost} change(s) were not possible, because another program has changed these lines.", lost > 0);
        }

        void Close()
        {
            if (file.Changes == 0)
                Closed = true;
            else
                Ask($"Save {file.Changes} change(s)?", () => { Save(); Closed = !isError; }, () => Closed = true);
        }

        // ---- check of a server --------------------------------------------------------------------

        /// <summary>The server of the selected entry. A hidden name is only known if somebody has searched for it.</summary>
        string CurrentHost
        {
            get
            {
                string searched = search == "" ? null : HostName.Normalize(search);
                if (Current is not { IsEntry: true } line)
                    return shown.Count == 0 ? searched : null;
                return line.PlainNames.FirstOrDefault() ?? (searched != null && line.Matches(searched) ? searched : null);
            }
        }

        void AskServer()
        {
            string host = CurrentHost ?? throw new InvalidOperationException("The name of the server is not known here. Search for it with / first.");
            asked = host;
            server = null;
            asking = ask(host, file.Lines.ToList());
            mode = Mode.Server;
        }

        /// <summary>Has the server answered?</summary>
        void CheckAnswer()
        {
            if (asking is not { IsCompleted: true })
                return;
            var done = asking;
            asking = null;
            if (done.IsCompletedSuccessfully)
                server = done.Result;
            else
            {
                if (mode == Mode.Server)
                    mode = Mode.List;
                Say(done.Exception?.InnerException?.Message ?? "Canceled.", true);
            }
        }

        void HandleServer(ConsoleKeyInfo key)
        {
            if (key.Key == ConsoleKey.Escape)
            {
                (asking, server, mode) = (null, null, Mode.List);
                return;
            }
            if (key.Key != ConsoleKey.Enter || server == null || server.Keys.All(k => k.State == KeyState.Same))
                return;
            void Accept()
            {
                mode = Mode.List;
                var accepted = server;
                server = null;
                file.Atomic(() => accepted.Accept(file));
                Say("The keys of the server are in the list, S saves them.");
            }
            if (server.IsChanged)
                Ask("The key is a DIFFERENT one. Did the administrator change it, and is the fingerprint right?", Accept);
            else
                Accept();
        }

        // ---- connection ---------------------------------------------------------------------------

        void OpenConnect()
        {
            if (Current == null && CurrentHost == null)
                return;
            mode = Mode.Connect;
            var (host, port) = HostName.Split(CurrentHost ?? "");
            input = new TextInput(port == 22 ? host : host.Contains(':') ? $"[{host}]:{port}" : $"{host}:{port}", atStart: true); // to type user@ in front of it
        }

        void HandleConnect(ConsoleKeyInfo key)
        {
            if (key.Key == ConsoleKey.Escape)
                mode = Mode.List;
            else if (key.Key != ConsoleKey.Enter)
                input.Handle(key);
            else
            {
                string[] arguments = OpenSsh.ConnectArguments(input.Text, Path.GetFullPath(file.Path) == KnownHosts.DefaultPath ? null : Path.GetFullPath(file.Path));
                mode = Mode.List;
                void Start() => outside = () => Connect(arguments);
                if (file.Changes == 0)
                    Start();
                else // ssh reads the file, not what is only changed here
                    Ask($"ssh does not know your {file.Changes} change(s) yet. Save first?", () => { Save(); if (!isError) Start(); }, Start);
            }
        }

        void Connect(string[] arguments)
        {
            try
            {
                Console.WriteLine("ssh " + string.Join(" ", arguments));
                int exitCode = OpenSsh.Run("ssh", arguments);
                if (exitCode == 255) // the message of ssh would be gone with the next screen
                {
                    Console.WriteLine();
                    Console.Write("The connection failed or was lost. Press a key to go back to known.");
                    Console.ReadKey(true);
                    Console.WriteLine();
                }
                if (file.Changes == 0) // ssh may have added keys
                {
                    string selected = Current?.Raw;
                    file.Load();
                    Refresh();
                    row = Math.Max(0, shown.FindIndex(l => l.Raw == selected));
                }
                Say(exitCode == 255 ? "The connection failed or was lost." : "The connection is closed.", exitCode == 255);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Say(ex.Message, true);
            }
        }

        // ---- ssh-agent ----------------------------------------------------------------------------

        void OpenAgent()
        {
            // loaded keys come first, so a key can move; the same one stays selected
            byte[] selected = agentKeys != null && agentRow < agentKeys.Count ? agentKeys[agentRow].Blob : null;
            agentKeys = Agent.All(listAgent(), sshDirectory);
            if (selected != null && agentKeys.FindIndex(k => k.Blob.AsSpan().SequenceEqual(selected)) is >= 0 and var index)
                agentRow = index;
            agentRow = Math.Clamp(agentRow, 0, Math.Max(0, agentKeys.Count - 1));
            mode = Mode.Agent;
        }

        void HandleAgent(ConsoleKeyInfo key)
        {
            switch (key.Key)
            {
                case ConsoleKey.Escape: mode = Mode.List; return;
                case ConsoleKey.UpArrow: agentRow = Math.Max(0, agentRow - 1); return;
                case ConsoleKey.DownArrow: agentRow = Math.Min(Math.Max(0, agentKeys.Count - 1), agentRow + 1); return;
                case ConsoleKey.Enter or ConsoleKey.Spacebar: break;
                default:
                    if (key.KeyChar is 'a' or 'A') mode = Mode.List;
                    return;
            }
            if (agentRow >= agentKeys.Count)
                return;
            var chosen = agentKeys[agentRow];
            if (!chosen.Loaded)
                outside = () => Load(chosen.File);
            else if (chosen.File == null) // Windows keeps the keys, so this may be the only place
                Ask("This key is no file in ~/.ssh, maybe the agent has the only copy. Remove it?", () => Remove(chosen));
            else
                Remove(chosen);
        }

        void Remove(AgentKey key)
        {
            removeFromAgent(key.Blob);
            OpenAgent();
            Say("Removed from ssh-agent.");
        }

        /// <summary>ssh-add asks for the passphrase itself, so this program never sees it.</summary>
        void Load(string path)
        {
            try
            {
                int exitCode = OpenSsh.Run("ssh-add", path);
                OpenAgent();
                Say(exitCode == 0 ? "Added to ssh-agent." : "ssh-add did not add the key.", exitCode != 0);
            }
            catch (IOException ex)
            {
                Say(ex.Message, true);
            }
        }

        // ---- drawing ------------------------------------------------------------------------------

        public void Render(Canvas canvas)
        {
            CheckAnswer();
            Refresh();
            int height = canvas.Height;
            for (int y = 0; y < height; y++)
                canvas.Fill(y, theme.Text, theme.Background);
            int panel = height < 12 ? 0 : mode == Mode.Agent ? Math.Max(8, height / 2) : mode == Mode.Server || server != null ? 10 : 7;
            if (panel == 0 && mode is Mode.Server or Mode.Agent)
                panel = Math.Max(0, height - 2);
            listRows = Math.Max(1, height - 2 - panel);

            DrawTitle(canvas);
            DrawList(canvas);
            if (panel > 0)
            {
                int y = height - 1 - panel;
                if (mode == Mode.Agent || mode == Mode.Question && afterQuestion == Mode.Agent) DrawAgent(canvas, y, panel);
                else if (mode == Mode.Server || mode == Mode.Question && afterQuestion == Mode.Server) DrawServer(canvas, y, panel);
                else DrawDetails(canvas, y);
            }
            DrawKeys(canvas);
        }

        void DrawTitle(Canvas canvas)
        {
            canvas.Fill(0, theme.Text, theme.Bar);
            int x = canvas.Write(1, 0, "known  ", theme.Accent, theme.Bar);
            if (message != "")
            {
                canvas.Write(x, 0, message, isError ? theme.Error : theme.Value, theme.Bar);
                return;
            }
            x = canvas.Write(x, 0, file.Path, theme.Text, theme.Bar);
            string counts = $"  {file.Entries.Count()} entries" + (problems.Count > 0 ? $", {problems.Count} with a problem" : "") + (onlyProblems ? ", only these are shown" : "");
            x = canvas.Write(x, 0, counts, theme.Text, theme.Bar);
            if (search != "" && mode != Mode.Search)
                x = canvas.Write(x, 0, $", search: {search}", theme.Value, theme.Bar);
            if (file.Changes > 0)
                canvas.Write(x, 0, $", {file.Changes} not saved", theme.Key, theme.Bar);
        }

        void DrawList(Canvas canvas)
        {
            top = Math.Max(row - listRows + 1, Math.Min(top, row));
            top = Math.Max(0, Math.Min(top, shown.Count - listRows));
            int typeColumn = Math.Clamp(canvas.Width - 72, 24, 50), keyColumn = typeColumn + 12, problemColumn = keyColumn + 22;
            for (int i = 0; i < listRows && top + i < shown.Count; i++)
            {
                var line = shown[top + i];
                int y = 1 + i;
                bool current = top + i == row;
                string bg = current ? theme.Selection : theme.Background;
                if (current)
                    canvas.Fill(y, theme.Text, bg);
                canvas.Write(1, y, current ? "\u203a" : " ", theme.Accent, bg);
                bool changed = line.Origin != line;
                if (line.IsDamaged)
                    canvas.Write(3, y, Cut(Printable(line.Raw), problemColumn - 5), theme.Dim, bg);
                else
                {
                    string names = line.IsHashed ? (search != "" && line.Matches(HostName.Normalize(search)) ? HostName.Normalize(search) + " (hidden)" : "(hidden name)") : line.Names;
                    canvas.Write(3, y, Cut(names, typeColumn - 5), changed ? theme.Key : line.IsHashed ? theme.Dim : theme.Text, bg);
                    canvas.Write(typeColumn, y, KeyInfo.Name(line.Blob), theme.Value, bg);
                    canvas.Write(keyColumn, y, Cut(line.Fingerprint.Substring(7), 20), theme.Dim, bg);
                }
                string note = problems.TryGetValue(line, out string problem) ? problem : line.Marker == "@revoked" ? "revoked" : line.Marker == "@cert-authority" ? "certification authority" : "";
                canvas.Write(problemColumn, y, note, problem != null ? theme.Error : theme.Key, bg);
            }
            if (shown.Count == 0)
                canvas.Write(3, 1, search != "" ? $"Nothing found for {search}, K asks this server for its keys." : onlyProblems ? "There are no problems." : "There are no hosts yet.", theme.Dim, theme.Background);
        }

        static string Cut(string text, int width) => text.Length <= width ? text : text.Substring(0, Math.Max(0, width - 1)) + "\u2026";

        /// <summary>The bytes of the file as text that cannot control the terminal.</summary>
        internal static string Printable(string bytes) =>
            string.Concat(Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(bytes)).Select(c => char.IsControl(c) || TextDecoder.IsInvisible(c) && c != ' ' ? '\u00b7' : c));

        void DrawPanelTitle(Canvas canvas, int y, string title, string text)
        {
            canvas.Fill(y, theme.Text, theme.Bar);
            canvas.Write(canvas.Write(1, y, title + "  ", theme.Accent, theme.Bar), y, text, theme.Text, theme.Bar);
        }

        void DrawDetails(Canvas canvas, int y)
        {
            DrawPanelTitle(canvas, y, "Details", Current == null ? "" : Current.Origin == null ? "new" : "line " + (file.Lines.ToList().IndexOf(Current) + 1));
            if (Current is not { } line)
                return;
            void Row(int index, string title, string text, string color)
            {
                canvas.Write(3, y + index, title, theme.Text, theme.Background);
                canvas.Write(16, y + index, text, color, theme.Background);
            }
            if (line.IsDamaged)
            {
                Row(1, "Line", Printable(line.Raw), theme.Dim);
                Row(2, "Problem", problems.GetValueOrDefault(line, ""), theme.Error);
                return;
            }
            Row(1, "Names", line.IsHashed ? "hidden, / finds them by the whole name" : line.Names, line.IsHashed ? theme.Dim : theme.Value);
            Row(2, "Key", $"{KeyInfo.Name(line.Blob)}  {line.KeyType}", theme.Value);
            Row(3, "Fingerprint", line.Fingerprint, theme.Value);
            Row(4, "Comment", line.Comment == "" ? "none" : Printable(line.Comment), line.Comment == "" ? theme.Dim : theme.Value);
            if (problems.TryGetValue(line, out string problem)) Row(5, "Problem", problem, theme.Error);
            else if (line.Marker == "@revoked") Row(5, "Revoked", "ssh never accepts this key", theme.Key);
            else if (line.Marker != "") Row(5, "Authority", "ssh trusts the certificates of this key", theme.Key);
        }

        void DrawServer(Canvas canvas, int y, int panel)
        {
            DrawPanelTitle(canvas, y, "Server", asked + (server == null ? " \u2013 waiting for the answer \u2026" : ""));
            if (server == null)
                return;
            int at = y + 1;
            string[] words = { "the same", "new", "CHANGED", "REVOKED" };
            string[] colors = { theme.Good, theme.Key, theme.Error, theme.Error };
            foreach (var (state, now, known) in server.Keys)
            {
                if (at > y + panel - 3)
                    break;
                int x = canvas.Write(3, at, words[(int)state].PadRight(10), colors[(int)state], theme.Background);
                x = canvas.Write(x, at, KeyInfo.Name(now.Blob).PadRight(12), theme.Text, theme.Background);
                canvas.Write(x, at++, now.Fingerprint, theme.Value, theme.Background);
                if (state == KeyState.Changed)
                    canvas.Write(x, at++, known.Fingerprint + "  in the file", theme.Dim, theme.Background);
            }
            string advice = server.IsChanged ? "Either the server has new keys, or somebody pretends to be it. Compare the fingerprint with the administrator."
                : server.Keys.All(k => k.State == KeyState.Same) ? "Everything is as it should be."
                : server.IsNew ? "Nobody has checked these keys. Compare the fingerprint with the administrator before you accept them."
                : "The server also has keys that are not in the file. One known key is enough for ssh.";
            canvas.Write(3, y + panel - 1, advice, server.IsChanged ? theme.Error : theme.Dim, theme.Background);
        }

        void DrawAgent(Canvas canvas, int y, int panel)
        {
            DrawPanelTitle(canvas, y, "ssh-agent", $"{agentKeys.Count(k => k.Loaded)} of your keys are loaded");
            int rows = panel - 1;
            agentTop = Math.Max(agentRow - rows + 1, Math.Min(agentTop, agentRow));
            for (int i = 0; i < rows && agentTop + i < agentKeys.Count; i++)
            {
                var key = agentKeys[agentTop + i];
                bool current = agentTop + i == agentRow;
                string bg = current ? theme.Selection : theme.Background;
                if (current)
                    canvas.Fill(y + 1 + i, theme.Text, bg);
                int x = canvas.Write(1, y + 1 + i, current ? "\u203a " : "  ", theme.Accent, bg);
                x = canvas.Write(x, y + 1 + i, key.Loaded ? "[x] " : "[ ] ", key.Loaded ? theme.Key : theme.Dim, bg);
                x = canvas.Write(x, y + 1 + i, Cut(key.File == null ? "(no file)" : Path.GetFileName(key.File), 22).PadRight(24), key.Loaded ? theme.Value : theme.Text, bg);
                x = canvas.Write(x, y + 1 + i, KeyInfo.Name(key.Blob).PadRight(12), theme.Text, bg);
                x = canvas.Write(x, y + 1 + i, Cut(KeyInfo.Fingerprint(key.Blob).Substring(7), 20).PadRight(22), theme.Dim, bg);
                canvas.Write(x, y + 1 + i, string.Concat(key.Comment.Where(c => !char.IsControl(c))), theme.Dim, bg);
            }
            if (agentKeys.Count == 0)
                canvas.Write(3, y + 1, "There are no keys, neither in the agent nor in ~/.ssh.", theme.Dim, theme.Background);
        }

        void DrawKeys(Canvas canvas)
        {
            int y = canvas.Height - 1, x = 1;
            canvas.Fill(y, theme.Text, theme.Bar);
            if (mode == Mode.Question)
            {
                x = canvas.Write(x, y, question + "  ", theme.Value, theme.Bar);
                DrawKeys(canvas, x, y, ("Y", "yes"), ("N", "no"), ("Esc", "back"));
            }
            else if (mode is Mode.Search or Mode.Edit or Mode.Connect)
                input.Draw(canvas, canvas.Write(x, y, mode == Mode.Search ? "Search: " : mode == Mode.Edit ? "Names: " : "Connect to [user@]host: ", theme.Key, theme.Bar), y, theme.Value, theme.Bar);
            else if (mode == Mode.Server)
                DrawKeys(canvas, x, y, server != null && server.Keys.Any(k => k.State != KeyState.Same) ? new[] { ("Enter", "accept the keys"), ("Esc", "back") } : new[] { ("Esc", "back") });
            else if (mode == Mode.Agent)
                DrawKeys(canvas, x, y, ("Enter", agentRow < agentKeys.Count && agentKeys[agentRow].Loaded ? "remove from the agent" : "add to the agent"), ("Esc", "back"));
            else
                DrawKeys(canvas, x, y, ("/", "search"), ("Enter", "connect"), ("E", "names"), ("Del", "delete"), ("U", "undo"), ("S", "save"), ("Esc", "end"), ("K", "check"), ("A", "agent"), ("R", "revoke"), ("X", "problems"), ("C", "clean"));
        }

        void DrawKeys(Canvas canvas, int x, int y, params (string Key, string Text)[] keys)
        {
            foreach (var (key, text) in keys)
            {
                x = canvas.Write(x, y, key, theme.Key, theme.Bar);
                x = canvas.Write(x, y, " " + text + "  ", theme.Text, theme.Bar);
            }
        }
    }
}
