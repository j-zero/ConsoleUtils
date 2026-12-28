using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Pastel;

namespace events
{
    /// <summary>Shows the events of Windows as they arrive and writes them into a log file.</summary>
    internal sealed class Program : IOverlayHost
    {
        const int MaxRecent = 1000;
        static CmdParser cmd;

        readonly Settings settings = new Settings();
        // Each channel reports its events in a thread of its own. This is held for everything that is shown, written or remembered.
        readonly object gate = new object();
        readonly List<EventItem> recent = new List<EventItem>();
        readonly List<Action> waiting = new List<Action>();     // what is printed after the overlay is closed
        readonly List<EventLogWatcher> watchers = new List<EventLogWatcher>();
        readonly EventLogSession session = new EventLogSession();
        readonly string host = System.Net.Dns.GetHostName();
        string[] channels = Array.Empty<string>();
        bool overlayOpen;
        volatile bool paused = true;    // until all channels are attached

        public IReadOnlyList<EventItem> Recent => recent;
        public IReadOnlyList<string> Channels => channels;
        public int Attached => watchers.Count;
        public string LogPath { get; private set; }
        public bool Paused { get => paused; set => paused = value; }

        static int Main(string[] args) => ConsoleHelper.Run(() => new Program().Run(args));

        int Run(string[] args)
        {
            cmd = new CmdParser(args)
            {
                { "help", "h", CmdCommandTypes.FLAG, "Show this help." },
                { "xml", "x", CmdCommandTypes.FLAG, "Save XML." },
                { "append", "a", CmdCommandTypes.FLAG, "Append to Logfile" },
                { "overwrite", "o", CmdCommandTypes.FLAG, "Do not ask for overwriting files." },
                { "colored-log", "C", CmdCommandTypes.FLAG, "Colored log file" },
                { "query", "q", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } }, "Custom query (e.g. \"*[System[(EventID='15')]]\")" },
                { "level", "l", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.INT, 5 } },
                    "LogLevel 0-5 (Default: 5), 0 = LogAlways, 1 = Critical, 2 = Error, 3 = Warning, 4 = Info, 5 = Verbose" },
                { "channel", "c", CmdCommandTypes.MULTIPE_PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } },
                    "Channel(s) to open (Default: All; E.g: \"Application\", \"System\", \"Security\")" },
                { "filter", "F", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } },
                    "Only events that contain these words, a word with a minus in front must not be there (e.g. \"service -update\")" },
                { "view", "", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } }, "full (default) or line, one line for each event" },
                { "theme", "", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } }, "monokai (default) or terminal, the colors of your console" },
                { "file", "f", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } }, "File to write the log into (Default: a new file in the temp directory)" },
                { "disable-logging", "L", CmdCommandTypes.FLAG, "Disable logging into file" },
                { "no-rc", "", CmdCommandTypes.FLAG, "Do not read ~/.eventsrc" }
            };
            cmd.DefaultParameter = "channel";
            cmd.Parse();
            if (cmd.HasFlag("help"))
            {
                ShowHelp();
                return 0;
            }

            Console.OutputEncoding = new UTF8Encoding(false);
            if (!cmd.HasFlag("no-rc"))
                settings.Load(Settings.ConfigPath, ConsoleHelper.WriteError);
            ReadOptions();

            var theme = settings.Theme;
            string version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            Console.WriteLine(string.Concat("EVENTS".Select((c, i) => c.ToString().Pastel(theme.Banner[i]))) + $" {version} is part of ConsoleUtils (https://github.com/j-zero/ConsoleUtils)".Pastel(theme.Dim));
            Console.WriteLine(string.Join("  ", new[] { ("O", "settings"), ("0-5", "level"), ("P", "pause"), ("F", "log file on/off"), ("C", "clear"), ("Space", "print line"), ("Ctrl+C", "end") }
                .Select(k => k.Item1.Pastel(theme.Key) + " " + k.Item2.Pastel(theme.Dim))));

            if (!PrepareLogFile())
                return 0;
            channels = session.GetLogNames().OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (string name in settings.Channels)
                if (!channels.Contains(name, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException($"Can't find channel \"{name}\"");

            Console.CancelKeyPress += (_, _) => Environment.Exit(0);
            Attach();
            Note($"{Attached} of {channels.Length} channels attached, started {DateTime.Now.ToString("yyyy-MM-dd HH\\:mm\\:ss", CultureInfo.InvariantCulture)}");
            if (Attached == 0)
                ConsoleHelper.WriteError("No channel can be read. Maybe the query is wrong, or it needs administrator rights.");
            paused = false;

            if (Console.IsInputRedirected) // no keys, runs until it is stopped
                Thread.Sleep(Timeout.Infinite);
            while (true)
                HandleKey(Console.ReadKey(true));
        }

        void ReadOptions()
        {
            void Read(string option, string name)
            {
                if (cmd[option].WasUserSet && cmd[option].String is { } value)
                    settings.Set(name, value);
            }
            Read("level", "level");
            Read("query", "query");
            Read("filter", "filter");
            Read("view", "view");
            Read("theme", "theme");
            var names = cmd["channel"].Strings.Where(s => s != null).ToList();
            if (names.Count > 0)
                settings.Set("channel", string.Join(";", names));
            if (cmd.HasFlag("xml")) settings.LogFormat = "xml";
            else if (cmd.HasFlag("colored-log")) settings.LogFormat = "colored";
            if (cmd.HasFlag("disable-logging")) settings.Logging = false;
            else if (cmd["file"].StringIsNotNull) settings.Logging = true;
        }

        /// <summary>Returns false if an existing file should not be overwritten.</summary>
        bool PrepareLogFile()
        {
            bool own = cmd["file"].StringIsNotNull;
            LogPath = own ? Path.GetFullPath(cmd["file"].String) : Path.Combine(Path.GetTempPath(), "events." + DateTime.Now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + ".log");
            if (!settings.Logging)
                return true;
            if (own && File.Exists(LogPath) && !cmd.HasFlag("append"))
            {
                if (!cmd.HasFlag("overwrite"))
                {
                    if (!ConsoleHelper.IsInteractive)
                        throw new IOException($"File \"{LogPath}\" already exists, use --append or --overwrite.");
                    bool confirmed = ConsoleHelper.Confirm($"File \"{LogPath}\" already exists, would you like to overwrite it?", ConsoleHelper.ConfirmDefault.No);
                    Console.WriteLine();
                    if (!confirmed)
                        return false;
                }
                File.WriteAllText(LogPath, "");
            }
            else
                File.AppendAllText(LogPath, ""); // shows at once if this is not possible
            Note($"Logging to \"{LogPath}\"");
            return true;
        }

        // ---- keys ---------------------------------------------------------------------------------

        void HandleKey(ConsoleKeyInfo key)
        {
            if (key.KeyChar is >= '0' and <= '5')
            {
                settings.Level = key.KeyChar - '0';
                Note($"Log level set to {settings.Level} ({EventItem.LevelNames[settings.Level].Pastel(settings.Theme.Level(settings.Level))})");
                return;
            }
            switch (key.Key)
            {
                case ConsoleKey.O or ConsoleKey.F2: OpenOverlay(); break;
                case ConsoleKey.F:
                    settings.Logging = !settings.Logging;
                    Note(settings.Logging ? $"Logging to \"{LogPath}\"" : "Logging to file disabled");
                    break;
                case ConsoleKey.P or ConsoleKey.Pause:
                    paused = !paused;
                    Note(paused ? "Stopped." : "Started.");
                    break;
                case ConsoleKey.Enter: lock (gate) Console.WriteLine(); break;
                case ConsoleKey.C: lock (gate) ConsoleHelper.TryClear(); break;
                case ConsoleKey.Spacebar: lock (gate) Console.WriteLine(new string('\u2500', ConsoleHelper.Width - 1).Pastel(settings.Theme.Dim)); break;
            }
        }

        void OpenOverlay()
        {
            if (!ConsoleHelper.IsInteractive)
                return;
            lock (gate) overlayOpen = true;
            try
            {
                OverlayScreen.Run(new Overlay(settings, this, Settings.ConfigPath), gate);
            }
            finally
            {
                lock (gate)
                {
                    overlayOpen = false;
                    foreach (var print in waiting) print();
                    waiting.Clear();
                }
            }
            Note($"Level {settings.Level} ({EventItem.LevelNames[settings.Level]}), {(settings.Channels.Count == 0 ? "all channels" : string.Join(", ", settings.Channels))}"
                + (settings.Filter.Length > 0 ? $", filter: {settings.Filter}" : "") + (paused ? ", stopped" : ""));
        }

        // ---- events -------------------------------------------------------------------------------

        public void Attach()
        {
            // without the lock, because the threads of the old ones may wait for it
            foreach (var watcher in watchers)
                watcher.Dispose();
            watchers.Clear();

            foreach (string channel in settings.Channels.Count > 0 ? settings.Channels : (IEnumerable<string>)channels)
            {
                var query = settings.Query.Length > 0 ? new EventLogQuery(channel, PathType.LogName, settings.Query) : new EventLogQuery(channel, PathType.LogName);
                query.TolerateQueryErrors = true;
                query.Session = session;
                EventLogWatcher watcher = null;
                try
                {
                    watcher = new EventLogWatcher(query);
                    watcher.EventRecordWritten += OnEvent;
                    watcher.Enabled = true;
                    watchers.Add(watcher);
                }
                catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // many channels need more rights or are only for debugging
                    watcher?.Dispose();
                }
            }
        }

        void OnEvent(object sender, EventRecordWrittenEventArgs e)
        {
            if (paused)
                return;
            try
            {
                if (e.EventException != null)
                    throw e.EventException;
                using var record = e.EventRecord;
                if (record == null)
                    return;
                // this takes most of the time, so without the lock
                var item = new EventItem(record.TimeCreated ?? DateTime.Now, host, record.Level, record.LogName, record.ProviderName, record.ProcessId, record.Id,
                    GetUserName(record.UserId), GetDescription(record), settings.LogFormat == "xml" ? record.ToXml() : null);
                lock (gate)
                    Add(item);
            }
            catch (Exception ex)
            {
                Note(ex.Message.Pastel(settings.Theme.Error));
            }
        }

        void Add(EventItem item)
        {
            recent.Add(item);
            if (recent.Count > MaxRecent)
                recent.RemoveAt(0);
            if (!item.Matches(settings))
                return;
            if (overlayOpen) waiting.Add(() => Print(item));
            else Print(item);
            if (settings.Logging)
                Log(item);
        }

        void Print(EventItem item)
        {
            foreach (var line in item.Lines(settings.View, settings.Theme))
            {
                string text = string.Concat(line.Select(p => p.Text.Pastel(p.Color)));
                Console.WriteLine(settings.View == "line" && !Console.IsOutputRedirected ? text.TruncateVisible(ConsoleHelper.Width - 1) : text);
            }
        }

        void Log(EventItem item)
        {
            string text;
            if (settings.LogFormat == "xml")
                text = item.Xml ?? "";
            else
            {
                bool colors = ConsoleExtensions.Enabled;
                if (settings.LogFormat == "colored") ConsoleExtensions.Enable();
                else ConsoleExtensions.Disable();
                text = string.Join(Environment.NewLine, item.Lines("full", settings.Theme).SkipLast(1).Select(l => string.Concat(l.Select(p => p.Text.Pastel(p.Color))))) + Environment.NewLine + "---";
                if (colors) ConsoleExtensions.Enable();
                else ConsoleExtensions.Disable();
            }
            try
            {
                File.AppendAllText(LogPath, text + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                settings.Logging = false;
                Note($"{ex.Message} Logging to file disabled.".Pastel(settings.Theme.Error));
            }
        }

        static string GetDescription(EventRecord record)
        {
            try
            {
                if (record.FormatDescription() is { Length: > 0 } text)
                    return text;
            }
            catch (EventLogException) { }
            // the program that knows the text is not installed, then the values are better than nothing
            return string.Join("\n", record.Properties.Select(p => p.Value?.ToString()).Where(v => !string.IsNullOrEmpty(v)));
        }

        /// <summary>The account name, or the SID if the account does not exist any more.</summary>
        static string GetUserName(SecurityIdentifier sid)
        {
            if (sid == null)
                return "<null>";
            try { return sid.Translate(typeof(NTAccount)).ToString(); }
            catch (SystemException) { return sid.ToString(); }
        }

        // ---- output -------------------------------------------------------------------------------

        /// <summary>A message of the program itself, on stderr.</summary>
        void Note(string text)
        {
            lock (gate)
            {
                if (overlayOpen)
                {
                    waiting.Add(() => Note(text));
                    return;
                }
                string line = "[" + "!".Pastel(settings.Theme.Accent) + "] " + text.Pastel(settings.Theme.Text);
                Console.Error.WriteLine(Console.IsErrorRedirected ? line.Plain() : line);
            }
        }

        static void ShowHelp()
        {
            const string color1 = "red", color2 = "bright-red";
            Console.WriteLine($"{"events".Pastel(color1)} is part of {ConsoleHelper.GetVersionString(color2, color2)}");
            Console.WriteLine($"Usage: {"events".Pastel(color1)} [{"Options".Pastel(color2)}]");
            Console.WriteLine($"The key {"O".Pastel(color1)} opens the settings while it runs, they are saved in ~/.eventsrc.");
            Console.WriteLine($"\n{"Options".Pastel(color2)}:");
            foreach (CmdOption c in cmd.OrderBy(x => x.Name))
                Console.WriteLine($"  --{c.Name}".Pastel(color1) + (string.IsNullOrEmpty(c.ShortName) ? "" : $", {("-" + c.ShortName).Pastel(color1)}")
                    + (c.CmdType == CmdCommandTypes.FLAG ? "" : " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel(color2))) + ">") + ": " + c.Description);
        }
    }
}
