using Pastel;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


namespace unpack
{
    internal class Program
    {
        static CmdParser cmd;
        static string color1 = "bright-magenta";
        static string color2 = "magenta";

        static string fullPath = "";
        static string relativePath = "";
        static int Main(string[] args) => ConsoleHelper.Run(() => { MainCore(args); return 0; });

        static void MainCore(string[] args)
        {
            cmd = new CmdParser(args)
            {
                { "help", "", CmdCommandTypes.FLAG, "Show this help." },
                { "verbose", "v", CmdCommandTypes.FLAG, "Verbose output" },
                { "overwrite", "O", CmdCommandTypes.FLAG, "Overwrite existing files" },
                { "list", "l", CmdCommandTypes.VERB, "List the entries of an archive." },
                { "extract", "x", CmdCommandTypes.VERB, "Extract an archive." },
                //{ "undo", "u", CmdCommandTypes.VERB, "Remove every file that is in the archive (dangerous)" },
                { "file", "f", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Archive file" },
                { "outdir", "o", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, "." }
                    }, "Output folder" },
                { "password", "p", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Password of an encrypted archive" },
            };

            cmd.DefaultParameter = "file";
            cmd.DefaultVerb = "list";
            cmd.Parse();

            relativePath = cmd["file"].String;

            if (cmd.HasFlag("help") || relativePath == null)
                ShowHelp();

            fullPath = Path.GetFullPath(relativePath);
            try
            {
                var archive = new Archive(fullPath, cmd["password"].String);
                bool verbose = cmd.HasFlag("verbose");
                if (verbose)
                    Console.WriteLine($"{"Size",10} {"Packed",10}  Name".Pastel(ColorTheme.DarkText));

                if (cmd.HasVerb("list"))
                    foreach (var entry in archive.Entries)
                        PrintEntry(entry, verbose, string.IsNullOrEmpty(entry.LinkTarget) ? null : "link to " + entry.LinkTarget);
                else if (cmd.HasVerb("extract"))
                    archive.Extract(cmd["outdir"].String, cmd.HasFlag("overwrite"), (entry, remark) => PrintEntry(entry, verbose, remark));
            }
            catch (Exception ex) when (ex is Archive.ArchiveError or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                ConsoleHelper.WriteErrorDog(ex.Message);
                Exit(1);
            }
            Exit(0);
        }

        static void PrintEntry(Archive.Entry entry, bool verbose, string remark)
        {
            string[] parts = entry.Name.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            string color = entry.IsDirectory ? ColorTheme.Directory : ColorTheme.GetColorByExtension(GetExtension(entry.Name)) ?? "default";
            string name = string.Join(Path.DirectorySeparatorChar, parts.Select((p, n) => p.Pastel(n == parts.Length - 1 ? color : ColorTheme.Directory)));
            if (remark != null)
                name += $" ({remark})".Pastel(ColorTheme.DarkText);
            if (verbose)
                name = $"{Size(entry.Size),10} {Size(entry.PackedSize),10}  {name}";
            Console.WriteLine(name);

            string Size(long? bytes) => entry.IsDirectory || bytes == null ? "-" : UnitHelper.CalculateHumanReadableSize((ulong)bytes.Value);
        }

        private static string GetExtension(string filename)
        {
            if (filename == null || !filename.Contains("."))
                return filename;
            return filename.Substring(filename.LastIndexOf("."));
        }
        static void ShowHelp()
        {
            ShowVersion();
            Console.WriteLine($"Usage: {AppDomain.CurrentDomain.FriendlyName.Replace(".exe","").Pastel(color1)} [{"Verb".Pastel(color1)}] [{"Options".Pastel(color1)}] {{[{"--file".Pastel(color1)}|{"-f".Pastel(color1)}] {"file".Pastel(color2)}}}");

            Console.WriteLine($"Verbs:");
            foreach (CmdOption c in cmd.SelectVerbs.OrderBy(x => x.Name))
            {
                string l = $"  {c.Name}".Pastel(color1) + (!string.IsNullOrEmpty(c.ShortName) ? $", {("" + c.ShortName).Pastel(color1)}" : "") + (c.Parameters.Count > 0 && c.CmdType != CmdCommandTypes.FLAG ? " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel(color2)).ToArray()) + ">" : "") + ": " + c.Description;
                Console.WriteLine(l);
            }
            Console.WriteLine($"Options:");
            foreach (CmdOption c in cmd.SelectOptions.OrderBy(x => x.Name))
            {
                string l = $"  --{c.Name}".Pastel(color1) + (!string.IsNullOrEmpty(c.ShortName) ? $", {("-" + c.ShortName).Pastel(color1)}" : "") + (c.Parameters.Count > 0 && c.CmdType != CmdCommandTypes.FLAG ? " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel(color2)).ToArray()) + ">" : "") + ": " + c.Description;
                Console.WriteLine(l);
            }
            //WriteError("Usage: subnet [ip/cidr|ip/mask|ip number_of_hosts]");
            Exit(0);
        }

        static void ShowVersion()
        {
            string version_string = ("v" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString() + " ").PadLeft(20);

            Console.WriteLine(@"  ▄      ▄   █ ▄▄  ██   ▄█▄    █  █▀ ".Pastel("magenta"));
            Console.WriteLine(@"   █      █  █   █ █ █  █▀ ▀▄  █▄█   ".Pastel("magenta"));
            Console.WriteLine(@"█   █ ██   █ █▀▀▀  █▄▄█ █   ▀  █▀▄   ".Pastel("magenta"));
            Console.WriteLine(@"█   █ █ █  █ █     █  █ █▄  ▄▀ █  █  ".Pastel("magenta"));
            Console.WriteLine(@"█▄ ▄█ █  █ █  █       █ ▀███▀    █   ".Pastel("bright-magenta"));
            Console.WriteLine(@" ▀▀▀  █   ██   ▀     █          ▀    ".Pastel("bright-magenta"));
            Console.WriteLine((version_string +    @"▀                ").Pastel("bright-magenta"));
            Console.WriteLine($"{"unpack".Pastel(color1)} is part of " + ConsoleHelper.GetVersionString(color2, color2));
        }
        static void Exit(int exitCode) 
        {
            windows.core.ConsoleWindow.PauseIfStartedFromExplorer();

            Environment.Exit(exitCode);
        }
    }
}
