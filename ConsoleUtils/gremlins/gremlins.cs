using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pastel;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

[assembly: System.Reflection.AssemblyVersion("0.3.*")]
namespace gremlins
{
    internal class gremlins
    {
        static CmdParser cmd;
        static int defaultLineCount = 10;

        static string outputFile = null;
        static Encoding encoding = null; // recognized

        static string color1 = "bright-green";
        static string color2 = "green";

        static bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        static void Main(string[] args)
        {
            cmd = new CmdParser()
            { 

                { "cut", "c", CmdCommandTypes.PARAMETER, 
                    new CmdParameters() {
                        { CmdParameterTypes.INT, 0},
                        { CmdParameterTypes.INT, 0},
                    }, 
                    "Look from here to there." 
                },

                { "head", "h", CmdCommandTypes.FLAG, $"Show first X lines, can be modified with {"--lines".Pastel(color1)}."},
                { "tail", "t", CmdCommandTypes.FLAG, $"Show last X lines, can be modified with {"--lines".Pastel(color1)}."},

                { "help", "", CmdCommandTypes.FLAG, "Show this help." },

                { "lines", "n", CmdCommandTypes.PARAMETER,
                    new CmdParameters() {
                        { CmdParameterTypes.INT, defaultLineCount},
                    },
                    $"Number of lines for head/tail. Default: {defaultLineCount}"
                },


                { "ignore-ascii", "I", CmdCommandTypes.FLAG, "Ignore visible characters up to 0xff, like ä" },
                { "no-empty-lines", "E", CmdCommandTypes.FLAG, "Don't parse empty lines as gremlins" },
                { "no-space-on-line-end", "S", CmdCommandTypes.FLAG, "Don't parse spaces on line end as gremlin" },

                { "crlf", "W", CmdCommandTypes.FLAG, "Force <CR><LF> as new line (Windows format)." },
                { "lf", "L", CmdCommandTypes.FLAG, "Force <LF> as new line (Unix/Linux format)." },

                { "all", "a", CmdCommandTypes.FLAG, "Show all lines" },
                { "invert", "v", CmdCommandTypes.FLAG, "Show all lines but no gremlins" },

                { "no-cr", "", CmdCommandTypes.FLAG, "Don't show <CR>" },
                { "no-lf", "", CmdCommandTypes.FLAG, "Don't show <LF>" },

                { "no-space", "", CmdCommandTypes.FLAG, "Don't mark spaces on line end" },
                { "no-tab", "", CmdCommandTypes.FLAG, "Don't mark tabulators" },
                { "no-colors", "", CmdCommandTypes.FLAG, "Don't color output" },
                { "no-line-numbers", "l", CmdCommandTypes.FLAG, "Don't show line numbers" },
                { "no-hex", "X", CmdCommandTypes.FLAG, "Write invisible characters as they are" },
                { "hex", "x", CmdCommandTypes.FLAG, "Show all gremlins as hex values: <00e4>" },
                { "dec", "", CmdCommandTypes.FLAG, "Show all gremlins as decimal values: <228>" },

                { "summary", "", CmdCommandTypes.FLAG, "Show the summary at the end also if the output is redirected" },

                { "plain", "p", CmdCommandTypes.FLAG, $"Write the original bytes without any marks. Combines {"--no-cr".Pastel(color1)}, {"--no-space".Pastel(color1)}, {"--no-tab".Pastel(color1)},{"--no-line-numbers".Pastel(color1)}, {"--no-colors".Pastel(color1)}, {"--no-hex".Pastel(color1)}" },

                { "regex", "r", CmdCommandTypes.MULTIPE_PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Additional regex for gremlin detection" },

                { "regex-only", "R", CmdCommandTypes.FLAG, "Only use regex detection" },

                { "file", "f", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "File to read" },

                { "output", "o", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Output file" },

                 { "encoding", "e", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, "auto" }
                  },   $"Encoding: {"auto".Pastel(color2)} (default, recognizes it), {"ascii".Pastel(color2)}, {"latin1".Pastel(color2)}, {"utf8".Pastel(color2)}, {"utf16".Pastel(color2)}, {"utf7".Pastel(color2)}, {"utf32".Pastel(color2)}, {"utf16be".Pastel(color2)} or <{"int".Pastel(color2)}> as codepage" },
                 //   }, "Force encoding. <string> could be \"utf8\" (default), \"ascii\", \"utf7\", \"utf16\", \"utf16be\",\"utf32le\", \"utf32be\"" },

                { "output-append", "A", CmdCommandTypes.FLAG, "Append to output file" },

                { "trim-end", "", CmdCommandTypes.FLAG, "Trim spaces at end of line for output" },
                { "trim-start", "", CmdCommandTypes.FLAG, "Trim spaces at start of line for output" },
                { "trim", "", CmdCommandTypes.FLAG, "Trim spaces at start/end of line for output" },

                { "remove-cr", "C", CmdCommandTypes.FLAG, "Write <LF> instead of <CR><LF> in output" }

            };
   
            cmd.DefaultParameter = "file";
            try
            {
                
                cmd.Parse();

                // HELP
                if (cmd.HasFlag("help"))
                {
                    ShowLongHelp();
                }

                

                if (cmd.HasFlag("no-colors") || cmd.HasFlag("plain") || cmd.HasFlag("output") || Console.IsOutputRedirected)
                    Pastel.ConsoleExtensions.Disable();

                long lineCount = cmd["lines"].Longs[0];

                long offset = cmd["cut"].Longs[0];
                long length = cmd["cut"].Longs[1];

                if (cmd.HasFlag("tail"))
                {
                    offset = lineCount * -1;
                    length = lineCount;
                }
                else if (cmd.HasFlag("head"))
                {
                    offset = 0;
                    length = lineCount;
                }

                if (cmd["encoding"].WasUserSet)
                {
                    // "utf8" (default), "ascii", "utf7", "utf16", "utf16be","utf32", "utf32be"
                    //encoding = EncodingHelper.GetEncodingFromName(cmd["encoding"].Strings[0]);
                    string str_encoding = cmd["encoding"].String.Trim().ToLower();

                    switch (str_encoding)
                    {
                        case "auto":
                            break;
                        case "latin1":
                            encoding = Encoding.Latin1;
                            break;
                        case "ascii":
                            encoding = Encoding.ASCII;
                            break;
                        case "utf8":
                            encoding = Encoding.UTF8;
                            break;
                        case "utf16":
                            encoding = Encoding.Unicode;
                            break;
                        case "utf7":
                            encoding = Encoding.UTF7;
                            break;
                        case "utf32":
                            encoding = Encoding.UTF32;
                            break;
                        case "utf16be":
                            encoding = Encoding.BigEndianUnicode;
                            break;
                        default:
                            int codepage = 0;
                            if (int.TryParse(str_encoding, out codepage))
                            {
                                try
                                {
                                    encoding = CodePagesEncodingProvider.Instance.GetEncoding(codepage) ?? Encoding.GetEncoding(codepage);
                                }
                                catch
                                {
                                    Die("Invalid codepage for " + "--encoding".Pastel("red") + ": \"" + str_encoding + "\"", 2);
                                }
                            }
                            else
                            {
                                Die("Unkown option for " + "--encoding".Pastel("red") + ": \"" + str_encoding + "\"", 2);
                            }
                            break;
                    }
                    
                }
                Console.OutputEncoding = new UTF8Encoding(false);

                // a given file comes first: in scripts stdin is often redirected without any data
                byte[] data = null;
                if (cmd["file"].StringIsNotNull)
                {
                    data = File.ReadAllBytes(cmd["file"].String);
                }
                else if (Console.IsInputRedirected)
                {
                    using (Stream s = Console.OpenStandardInput())
                    using (MemoryStream reader = new MemoryStream())
                    {
                        s.CopyTo(reader);
                        data = reader.ToArray();
                    }
                }
                else
                {
                    ShowHelp();
                    Exit(0);
                }

                bool plain = cmd.HasFlag("plain");
                if (cmd["output"].StringIsNotNull)
                    outputFile = cmd["output"].String;
                var options = new ViewOptions
                {
                    All = cmd.HasFlag("all"),
                    Invert = cmd.HasFlag("invert"),
                    Plain = plain,
                    Hex = cmd.HasFlag("hex"),
                    Decimal = cmd.HasFlag("dec"),
                    NoHex = cmd.HasFlag("no-hex"),
                    NoCr = cmd.HasFlag("no-cr"),
                    NoLf = cmd.HasFlag("no-lf"),
                    NoSpace = cmd.HasFlag("no-space"),
                    NoTab = cmd.HasFlag("no-tab"),
                    NoLineNumbers = cmd.HasFlag("no-line-numbers"),
                    Summary = cmd.HasFlag("summary") || !plain && outputFile == null && !Console.IsOutputRedirected,
                    IgnoreLatin = cmd.HasFlag("ignore-ascii"),
                    NoEmptyLines = cmd.HasFlag("no-empty-lines"),
                    NoSpaceOnLineEnd = cmd.HasFlag("no-space-on-line-end"),
                    RegexOnly = cmd.HasFlag("regex-only"),
                    CrLf = cmd.HasFlag("crlf") || !cmd.HasFlag("lf") && isWindows,
                    TrimStart = cmd.HasFlag("trim-start") || cmd.HasFlag("trim"),
                    TrimEnd = cmd.HasFlag("trim-end") || cmd.HasFlag("trim"),
                    RemoveCr = cmd.HasFlag("remove-cr")
                };
                if (cmd.Exists("regex"))
                    options.Patterns.AddRange(cmd["regex"].Strings.Where(p => p != null).Select(p => new Regex(p)));

                // written at the end, so the output can be the same file
                using var output = new MemoryStream();
                var decoder = TextDecoder.Create(data, encoding);
                bool converted = decoder == null; // utf7 and Asian code pages have no fixed units
                if (converted)
                {
                    data = Encoding.UTF8.GetBytes(encoding.GetString(data));
                    decoder = TextDecoder.Create(data, Encoding.UTF8);
                }
                new GremlinView(data, decoder, options, output).Run((int)offset, (int)length);
                byte[] result = output.ToArray();
                if (converted && plain)
                    result = encoding.GetBytes(Encoding.UTF8.GetString(result));

                if (outputFile != null)
                {
                    using var file = new FileStream(outputFile, cmd.HasFlag("output-append") ? FileMode.Append : FileMode.Create);
                    file.Write(result);
                }
                else if (plain || Console.IsOutputRedirected)
                {
                    using var stdout = Console.OpenStandardOutput();
                    stdout.Write(result);
                }
                else
                    Console.Write(Encoding.UTF8.GetString(result));
            }
            catch (Exception ex)
            {
                ConsoleHelper.WriteError(ex.Message);
                Exit(ex is IOException || ex is UnauthorizedAccessException ? 1 : 255);
            }

            Exit(0);
        }

        public static void Die(string msg, int errorcode)
        {
            ConsoleHelper.WriteError(msg);
            Environment.Exit(errorcode);
        }

        static void ShowHelp(bool more = true)
        {
            ShowVersion();
            Console.WriteLine($"Usage: {AppDomain.CurrentDomain.FriendlyName.Replace(".exe", "").Pastel(color1)} [{"Options".Pastel(color2)}] \"{"file".Pastel(color2)}\"");
            if (more)
                Console.WriteLine($"For more options, use {"--help".Pastel(color1)}");
        }
        static void ShowLongHelp()
        {
            ShowHelp(false);
            //Console.WriteLine($"gremlins, {ConsoleHelper.GetVersionString()}");
            Console.WriteLine($"\n{"Options".Pastel(color2)}:");
            foreach (CmdOption c in cmd.OrderBy(x => x.Name))
            {
                string l = $"  --{c.Name}".Pastel(color1) + (!string.IsNullOrEmpty(c.ShortName) ? $", {("-" + c.ShortName).Pastel(color1)}" : "") + (c.Parameters.Count > 0 && c.CmdType != CmdCommandTypes.FLAG ? " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel(color2)).ToArray()) + ">" : "") + ": " + c.Description;
                Console.WriteLine(l);
            }
            //WriteError("Usage: subnet [ip/cidr|ip/mask|ip number_of_hosts]");
            Exit(0);
        }

        static void ShowVersion()
        {
            Console.WriteLine(@"  ▄▀  █▄▄▄▄ ▄███▄   █▀▄▀█ █    ▄█    ▄      ▄▄▄▄▄   ".Pastel("bright-green"));
            Console.WriteLine(@"▄▀    █  ▄▀ █▀   ▀  █ █ █ █    ██     █    █     ▀▄ ".Pastel("bright-green"));
            Console.WriteLine(@"█ ▀▄  █▀▀▌  ██▄▄    █ ▄ █ █    ██ ██   █ ▄  ▀▀▀▀▄   ".Pastel("bright-green"));
            Console.WriteLine(@"█   █ █  █  █▄   ▄▀ █   █ ███▄ ▐█ █ █  █  ▀▄▄▄▄▀    ".Pastel("bright-green"));
            Console.WriteLine(@" ███    █   ▀███▀      █      ▀ ▐ █  █ █            ".Pastel("green"));
            Console.WriteLine(@"       ▀              ▀           █   ██ ".Pastel("green")+("v" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString()).Pastel("green"));
            Console.WriteLine($"{"gremlins".Pastel(color1)} is part of " + ConsoleHelper.GetVersionString(color2, color2));
        }

        static void Exit(int exitCode)
        {
            /* Todo Windows/Linux 
            windows.core.ConsoleWindow.PauseIfStartedFromExplorer();
            */
            Environment.Exit(exitCode);
        }
    }
}
