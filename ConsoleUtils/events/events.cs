using System;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using Pastel;

namespace events
{
    public class events
    {
        static bool ask_to_close = false;
        static string color1 = "red";
        static string color2 = "bright-red";
        static bool DEBUG = false;
        static CmdParser cmd;
        static string full_log_path = null;
        static long current_log_level = 5;
        static bool log_enabled = true;
        static bool running = false;

        static int all_logs_counter = 0;
        static int attached_logs_counter = 0;

        static void ShowVersion()
        {
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string version_string = ("" + ver.Major + "." + ver.Minor + "").PadLeft(7);

            Console.WriteLine(@"███████ ██    ██ ███████ ███    ██ ████████ ███████".Pastel("red"));
            Console.WriteLine(@"██      ██    ██ ██      ████   ██    ██    ██      ".Pastel("red"));
            Console.WriteLine(@"█████   ██    ██ █████   ██ ██  ██    ██    ███████ ".Pastel("bright-red"));
            Console.WriteLine(@"██       ██  ██  ██      ██  ██ ██    ██         ██ ".Pastel("yellow"));
            Console.WriteLine((@"███████   ████   ███████ ██   ████    ██    " + (version_string).PastelBg("yellow").Pastel("red")).Pastel("yellow")); //███████ " + version_string).PastelBg("yellow"));
            Console.WriteLine("Part of " + GetURL());


        }

        public static void MainCore(string[] args)
        {
            //Console.Error.WriteLine("Hi!");
            Console.CancelKeyPress += Console_CancelKeyPress;

            cmd = new CmdParser(args)
            {
                { "help", "h", CmdCommandTypes.FLAG, "Show this help." },
                { "xml", "x", CmdCommandTypes.FLAG, "Save XML." },
                { "append", "a", CmdCommandTypes.FLAG, "Append to Logfile" },
                { "overwrite", "o", CmdCommandTypes.FLAG, "Do not ask for overwriting files." },
                { "colored-log", "C", CmdCommandTypes.FLAG, "Colored log file (experimental)" },

                { "query", "q", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, $"Custom query (e.g. \"{"*[System[(EventID='15')]]".Pastel(color2)}\"" },
                { "level", "l", CmdCommandTypes.PARAMETER,
                    new CmdParameters() {
                        { CmdParameterTypes.INT, 5},
                    },
                    "LogLevel 0-5 (Default: 5), 0 = LogAlways, 1 = Critical, 2 = Error, 3 = Warning, 4 = Info, 5 = Verbose"
                },
                { "channel", "c", CmdCommandTypes.MULTIPE_PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, $"Channel(s) to open (Default: All; E.g: \"{"Application".Pastel(color2)}\", \"{"System".Pastel(color2)}\", \"{"Security".Pastel(color2)}\")" },
                { "file", "f", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, GetTempLogFile() }
                    }, "File to write the log into (Default: a new file in the temp directory)" },

                { "disable-logging", "L", CmdCommandTypes.FLAG, "Disable logging into file" }
            };

            cmd.DefaultParameter = "channel";
            cmd.Parse();

            if (cmd.HasFlag("help"))
                ShowHelp();

            log_enabled = !cmd.HasFlag("disable-logging");

            current_log_level = cmd["level"].Int;

            if (args is null) throw new ArgumentNullException(nameof(args));

            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string version_string = ("" + ver.Major + "." + ver.Minor + "." + ver.Revision).PadLeft(7);

            WriteLine(("E".Pastel("red") +"V".Pastel("red") + "E".Pastel("bright-red") + "N".Pastel("yellow") + "T".Pastel("yellow") + "S".Pastel("yellow") + " " + version_string.Pastel("yellow") + " is part of " + GetURL()));
            

            WriteLine(($"Keys: " 
                + $"{(" 0..5".Pastel(color1) + " log level ".Pastel(EventColors.black)).PastelBg("white")} "
                + $"{(" P".Pastel(color1) + " pause ".Pastel(EventColors.black)).PastelBg("white")} "
                + $"{(" F".Pastel(color1) + " toggle > file ".Pastel(EventColors.black)).PastelBg("white")} "
                + $"{(" SPC".Pastel(color1) + " print line ".Pastel(EventColors.black)).PastelBg("white")} "));


            if (!cmd.HasFlag("disable-logging") && cmd["file"].StringIsNotNull)
            {
                var filePath = cmd["file"].String;
                full_log_path = Path.GetFullPath(filePath);
                if(!File.Exists(full_log_path))
                    File.Create(full_log_path).Dispose(); // an open file could not be written to

                else
                {
                    if (!cmd.HasFlag("overwrite") && !cmd.HasFlag("append"))
                    {
                        if (Confirm($"File \"{full_log_path}\" already exists, would you like to overwrite it?", ConfirmDefault.No))
                            TruncateLogFile();
                        else
                            Environment.Exit(0);
                    }
                    else if (cmd.HasFlag("overwrite"))
                    {
                        TruncateLogFile();
                    }
                    

                    
                }
                WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + $"Logging to \"{filePath}\"");
            }
            
            WriteError("[" + "!".Pastel(EventColors.purple) + "] " + $"Attaching to eventlog channels ... ");
            //Console.Error.Write("Getting logs  ... ");
            LoadEventLogs(cmd["channel"].Strings, cmd["query"].String);
            WriteErrorLine($"{attached_logs_counter}/{all_logs_counter} attached.");
            WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + $"Logging started: {DateTime.Now.ToString("yyyy-MM-dd HH\\:mm\\:ss.fff", CultureInfo.InvariantCulture).Pastel(EventColors.cyan)}\n");

            running = true;

            if (Console.IsInputRedirected) // no keys, runs until it is stopped
                System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);

            while (!ask_to_close)
            {
                try
                {
                    //System.Threading.Thread.Sleep(50);
                    KeyPressEvent(Console.ReadKey(true));
                    ;
                }
                catch
                {

                }
            }

        }

        static void KeyPressEvent(ConsoleKeyInfo keyInfo)
        {
            switch (keyInfo.Key)
            {
                case ConsoleKey.D0:
                    current_log_level = 0;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + "Log level set to 0 (" + "LogAlways".Pastel(GetLevelColor(current_log_level)) + ")");
                    break;
                case ConsoleKey.D1:
                    current_log_level = 1;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + "Log level set to 1 (" + "Critical".Pastel(GetLevelColor(current_log_level)) + ")");
                    break;
                case ConsoleKey.D2:
                    current_log_level = 2;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + "Log level set to 2 (" + "Error".Pastel(GetLevelColor(current_log_level)) + ")");
                    break;
                case ConsoleKey.D3:
                    current_log_level = 3;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + "Log level set to 3 (" + "Warning".Pastel(GetLevelColor(current_log_level)) + ")");
                    break;
                case ConsoleKey.D4:
                    current_log_level = 4;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + "Log level set to 4 (" + "Info".Pastel(GetLevelColor(current_log_level)) + ")");
                    break;
                case ConsoleKey.D5:
                    current_log_level = 5;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + "Log level set to 5 (" + "Verbose".Pastel(GetLevelColor(current_log_level)) + ")");
                    break;
                case ConsoleKey.F:
                    log_enabled = !log_enabled;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + $"Logging to file {(log_enabled ? "enabled" : "disabled")}");
                    break;
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    break;
                case ConsoleKey.C:
                    Console.WriteLine("".PadLeft(ConsoleHelper.Width, '-'));
                    Console.Clear();
                    break;
                case ConsoleKey.Spacebar:
                    Console.WriteLine("".PadLeft(ConsoleHelper.Width, '-'));
                    break;
                case ConsoleKey.P:
                case ConsoleKey.Pause:
                    running = !running;
                    WriteErrorLine("[" + "!".Pastel(EventColors.purple) + "] " + $"{(running ? "Started." : "Stopped.")}");
                    break;
                default:
                    break;
            }
        }

        static string GetTempLogFile() {
            return Path.Combine(Path.GetTempPath(), "events." + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".log");
        }

        static bool TruncateLogFile()
        {
            try
            {
                FileStream fileStream = new FileStream(full_log_path, FileMode.Truncate);
                //fileStream.SetLength(0);
                fileStream.Close();
            }
            catch (Exception ex)
            {
                WriteErrorLine(ex.Message);
                return false;
            }
            return true;
        }

        private static void Console_CancelKeyPress(object sender, ConsoleCancelEventArgs e)
        {
            //throw new NotImplementedException();
            ask_to_close = true;
            WriteError("[" + "!".Pastel(EventColors.purple) + "] " + $"User interrupt. Closing ...");

            Environment.Exit(0);
        }

        private static void LoadEventLogs(string[] logSources, string query = null)
        {
            EventLogSession session = new EventLogSession();
            var allLogs = session.GetLogNames().ToArray();
            all_logs_counter = allLogs.Length;

            /*
            foreach (string name in session.GetLogNames())
            {
                Console.WriteLine(name);
            }
            */

            if (logSources == null || cmd["channel"].String == null)
                logSources = allLogs;
            // logSources = new string[] { "Application", "System", "Security"};

            foreach (var logSource in logSources)
            {
                
                if (!allLogs.Contains(logSource))
                {
                    WriteErrorLine($"Error: Can't find channel \"{logSource}\"");
                    Environment.Exit(1);
                }
                EventLogWatcher logWatcher;

                if (query == null)
                    logWatcher = new EventLogWatcher(new EventLogQuery(logSource, PathType.LogName) { TolerateQueryErrors = true, Session = session });
                else
                    logWatcher = new EventLogWatcher(new EventLogQuery(logSource, PathType.LogName, query) { TolerateQueryErrors = true, Session = session });

                logWatcher.EventRecordWritten += new EventHandler<EventRecordWrittenEventArgs>(LogWatcher_EventRecordWritten);

                try
                {
                    logWatcher.Enabled = true;
                    attached_logs_counter++;
                }
                catch (System.Diagnostics.Eventing.Reader.EventLogException ele)
                {
                    if (DEBUG)
                        WriteErrorLine($"Error: Cannot listen to {logSource}".Pastel(EventColors.red));
                }
                catch (Exception ex)
                {
                    WriteErrorLine(ex.Message + Environment.NewLine + ex.InnerException + Environment.NewLine + ex.StackTrace);
                }
            }
        }

        static string GetLevelColor(byte? level)
        {
            if (level.HasValue)
                return GetLevelColor(level.Value);
            else
                return GetLevelColor(-1);
        }

        static string GetLevelColor(long level)
        {
            switch (level)
            {
                case 0: // LogAlways
                    return EventColors.fg;
                case 1: // Critical
                    return EventColors.dark_red;
                case 2: // Error
                    return EventColors.red;
                case 3: // Warning
                    return EventColors.yellow;
                case 4: // Informational
                    return EventColors.blue;
                case 5: // Verbose
                    return EventColors.cyan;
                default:
                    return EventColors.coral;
            }
        }

        private static void LogWatcher_EventRecordWritten(object sender, EventRecordWrittenEventArgs e)
        {
            if (!running)
                return;

            try
            {
                if (e.EventRecord.Level > current_log_level)
                    return;

               
                var hostname = System.Net.Dns.GetHostName();
                var time = e.EventRecord.TimeCreated.Value.ToString("yyyy-MM-dd HH\\:mm\\:ss.fff", CultureInfo.InvariantCulture);
                var source = e.EventRecord.ProviderName;

                var user = GetUserName(e.EventRecord.UserId);

                //string account = new System.Security.Principal.SecurityIdentifier(sid)
                var pid = e.EventRecord.ProcessId.ToString();
                //var processName = e.EventRecord.ProcessId.HasValue ? System.Diagnostics.Process.GetProcessById(e.EventRecord.ProcessId.Value).ProcessName : "<null>";

                var id = e.EventRecord.Id.ToString();
                var logname = e.EventRecord.LogName;
                //var level = e.EventRecord.LevelDisplayName;
                var task = e.EventRecord.TaskDisplayName ?? "<null>";
                var opCode = e.EventRecord.OpcodeDisplayName;
                var mname = e.EventRecord.MachineName;
                var description = e.EventRecord.FormatDescription();
                var xml = e.EventRecord.ToXml();


                var levelColor = GetLevelColor(e.EventRecord.Level);
                var levelText = e.EventRecord.LevelDisplayName;
                switch (e.EventRecord.Level)
                {
                    case 0: // LogAlways
                        levelText = "Log";
                        break;
                    case 1: // Critical
                        levelText = "Critical";
                        break;
                    case 2: // Error
                        levelText = "Error";
                        break;
                    case 3: // Warning
                        levelText = "Warning";
                        break;
                    case 4: // Informational
                        levelText = "Info";
                        break;
                    case 5: // Verbose
                        levelText = "Verbose";
                        break;
                    default:
                        levelText = "Unknown";
                        break;
                }
                
                WriteLine($"{time.Pastel(EventColors.cyan)}, {hostname}, {levelText.Pastel(levelColor)}, {logname.Pastel(EventColors.fg)}:{source.Pastel(EventColors.fg)} (Pid: {pid}), Event-ID: {id.Pastel(EventColors.fg)}, User: {user.Pastel(EventColors.fg)}:".Pastel(EventColors.lighter_grey));
                WriteLine($"{description.Pastel(EventColors.light_grey)}\n");
                if (full_log_path != null)
                {
                    if (cmd.HasFlag("xml"))
                    {
                        WriteLogLine(xml, full_log_path);
                    }
                    else
                    {
                        bool colors = ConsoleExtensions.Enabled;
                        if (cmd.HasFlag("colored-log"))
                            ConsoleExtensions.Enable();
                        else
                            ConsoleExtensions.Disable();

                        WriteLogLine($"{time.Pastel(EventColors.green)}, {hostname}, {levelText.Pastel(levelColor)}, {logname.Pastel(EventColors.fg)}:{source.Pastel(EventColors.fg)} (Pid: {pid}), Event-ID: {id.Pastel(EventColors.fg)}, User: {user.Pastel(EventColors.fg)}:\n{description}\n---".Pastel(EventColors.lighter_grey), full_log_path);
                        
                        if (colors)
                            ConsoleExtensions.Enable();
                        else
                            ConsoleExtensions.Disable();
                    }
                }
            }
            catch (Exception ex)
            {
                var time = DateTime.Now.ToString("yyyy-MM-dd HH\\:mm\\:ss.fff", CultureInfo.InvariantCulture);
                WriteErrorLine($"{time.Pastel(EventColors.green)}, {"Exception".Pastel(EventColors.purple)}".Pastel(EventColors.light_grey));
                WriteErrorLine($"{ex.Message.Pastel(EventColors.light_grey)}");
                WriteErrorLine($"{ex.StackTrace.Pastel(EventColors.grey)}");
            }

        }

        /// <summary>The account name, or the SID if the account does not exist any more.</summary>
        static string GetUserName(System.Security.Principal.SecurityIdentifier sid)
        {
            if (sid == null)
                return "<null>";
            try { return sid.Translate(typeof(System.Security.Principal.NTAccount)).ToString(); }
            catch (System.Security.Principal.IdentityNotMappedException) { return sid.ToString(); }
        }

        static void Write(string text)
        {
            Console.Write(text.Pastel(EventColors.lighter_grey));
        }

        static void WriteLine(string text)
        {
            Write(text + Environment.NewLine);
        }

        static void WriteError(string text)
        {
            text = text.Pastel(EventColors.lighter_grey);
            Console.Error.Write(Console.IsErrorRedirected ? text.Plain() : text);
        }

        static void WriteErrorLine(string text) { WriteError(text + Environment.NewLine); }

        static void WriteLogLine(string text, string path)
        {
            if (log_enabled)
            {
                try
                {
                    System.IO.File.AppendAllText(path, text + Environment.NewLine);
                }
                catch (Exception ex)
                {
                    WriteError(ex.Message + Environment.NewLine);
                    Environment.Exit(1);
                }
            }
        }
        public enum ConfirmDefault
        {
            None, Yes, No
        }
        public static bool Confirm(string title, ConfirmDefault confirmDefault = ConfirmDefault.None)
        {
            ConsoleKey response;

            switch (confirmDefault)
            {
                case ConfirmDefault.Yes:
                    do
                    {
                        Console.Write($"{title} [Y/n] ");
                        response = Console.ReadKey(false).Key;
                        if (response == ConsoleKey.Enter)
                        {
                            Console.WriteLine();
                            return true;
                        }
                    } while (response != ConsoleKey.Y && response != ConsoleKey.N);
                    break;
                case ConfirmDefault.No:
                    do
                    {
                        Console.Write($"{title} [y/N] ");
                        response = Console.ReadKey(false).Key;
                        if (response == ConsoleKey.Enter)
                        {
                            Console.WriteLine();
                            return false;
                        }
                    } while (response != ConsoleKey.Y && response != ConsoleKey.N);
                    break;
                default:
                    do
                    {
                        Console.Write($"{title} [y/n] ");
                        response = Console.ReadKey(false).Key;
                        Console.WriteLine();
                    } while (response != ConsoleKey.Y && response != ConsoleKey.N);
                    break;

            }
            return (response == ConsoleKey.Y);
        }

        static void ShowHelp()
        {
            ShowVersion();
            Console.WriteLine($"\nUsage: {AppDomain.CurrentDomain.FriendlyName.Pastel(color1)} [{"Options".Pastel(color2)}]");
            Console.WriteLine($"{"Options".Pastel(color2)}:");
            foreach (CmdOption c in cmd.OrderBy(x => x.Name))
            {
                if (c.CmdType == CmdCommandTypes.HIDDEN_FLAG) 
                    continue;

                string l = $"  --{c.Name}".Pastel(color1) + (!string.IsNullOrEmpty(c.ShortName) ? $", {("-" + c.ShortName).Pastel(color1)}" : "") + (c.Parameters.Count > 0 && c.CmdType != CmdCommandTypes.FLAG ? " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel(color2)).ToArray()) + ">" : "") + ": " + c.Description;
                Console.WriteLine(l);
            }
            //WriteError("Usage: subnet [ip/cidr|ip/mask|ip number_of_hosts]");
            System.Environment.Exit(0);
        }

        static string GetURL()
        {
            return ("ConsoleUtils".Pastel(color1) + " (" + "https://github.com/j-zero/ConsoleUtils".Pastel(color2) + ")");
        }



        private static Assembly OnResolveAssembly(object sender, ResolveEventArgs args)
        {
            Assembly executingAssembly = Assembly.GetExecutingAssembly();
            AssemblyName assemblyName = new AssemblyName(args.Name);

            string path = assemblyName.Name + ".dll";
            if (assemblyName.CultureInfo.Equals(CultureInfo.InvariantCulture) == false)
            {
                path = String.Format(@"{0}\{1}", assemblyName.CultureInfo, path);
            }

            using (Stream stream = executingAssembly.GetManifestResourceStream(path))
            {
                if (stream == null)
                    return null;

                byte[] assemblyRawBytes = new byte[stream.Length];
                stream.Read(assemblyRawBytes, 0, assemblyRawBytes.Length);
                return Assembly.Load(assemblyRawBytes);
            }
        }
    }
}
