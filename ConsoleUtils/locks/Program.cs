using System.Text;
using Pastel;

namespace locks;

/// <summary>Shows which programs use a file or directory, and ends them on request.</summary>
internal static class Program
{
    const string Color1 = "bright-green", Color2 = "green";
    const int Free = 0, Used = 10;

    static int Main(string[] args) => ConsoleHelper.Run(() => MainCore(args));

    static int MainCore(string[] args)
    {
        bool kill = false, yes = false, onlyPaths = false;
        var paths = new List<string>();
        foreach (string arg in args)
        {
            if (onlyPaths || !arg.StartsWith('-')) paths.Add(arg);
            else if (arg == "--") onlyPaths = true;
            else if (arg is "-k" or "--kill") kill = true;
            else if (arg is "-y" or "--yes") yes = true;
            else if (arg is "-h" or "--help")
            {
                ShowHelp();
                return 0;
            }
            else throw new ArgumentException($"Unknown option {arg}, see locks --help.");
        }
        if (paths.Count == 0)
        {
            ShowHelp();
            return 1;
        }

        Console.OutputEncoding = new UTF8Encoding(false);
        var programs = ProcessInfo.All();
        var found = new SortedDictionary<int, ProcessInfo>();
        bool failed = false;
        foreach (string path in paths)
        {
            string full = Path.GetFullPath(path);
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                ConsoleHelper.WriteError($"{path}: No such file or directory.");
                failed = true;
                continue;
            }
            foreach (var use in Finder.Find(full, programs))
            {
                found.TryAdd(use.Program.Id, use.Program);
                found[use.Program.Id].Uses.AddRange(use.Reasons);
            }
        }

        foreach (var program in found.Values)
            Show(program);
        if (found.Count == 0)
        {
            if (!failed)
                Console.WriteLine("No program uses this.".Pastel(ColorTheme.DarkText));
            int hidden = programs.Values.Count(p => !p.Readable && p.Session != 0);
            if (hidden > 0 && paths.Any(Directory.Exists))
                Console.WriteLine($"{hidden} program(s) with more rights could not be asked for their current directory, sudo locks can.".Pastel(ColorTheme.DarkText));
            return failed ? 1 : Free;
        }
        if (!kill)
            return failed ? 1 : Used;
        return Kill(found.Values, yes) && !failed ? Free : 1;
    }

    static void Show(ProcessInfo program)
    {
        Console.WriteLine($"{program.Id.ToString().PadLeft(6).Pastel(ColorTheme.Default1)}  {program.Name.Pastel(ColorTheme.Text)}"
            + (program.Service != null ? $"  service {program.Service}".Pastel(ColorTheme.HighLight1) : "")
            + (program.Start != default ? $"  since {program.Start:yyyy-MM-dd HH:mm}".Pastel(ColorTheme.DarkText) : ""));
        if (!string.IsNullOrEmpty(program.CommandLine))
            Console.WriteLine("        " + program.CommandLine.Pastel(ColorTheme.Comment));
        var uses = program.Uses.Distinct().ToList();
        foreach (string use in uses.Take(10))
            Console.WriteLine("        " + use.Pastel(ColorTheme.HighLight2));
        if (uses.Count > 10)
            Console.WriteLine($"        and {uses.Count - 10} more".Pastel(ColorTheme.DarkText));
    }

    static bool Kill(IEnumerable<ProcessInfo> programs, bool yes)
    {
        if (!yes && !ConsoleHelper.IsInteractive)
            throw new InvalidOperationException("Nobody can answer here, use --kill --yes to end the programs without a question.");

        var parents = ProcessInfo.Parents();
        bool all = true;
        foreach (var program in programs)
        {
            // the shell this was started from, services and Windows itself stay
            string reason = parents.Contains(program.Id) ? "locks was started from it"
                : program.Service != null ? "it is a service, stop it with: sc stop " + program.Service
                : program.IsCritical || program.Session == 0 ? "it belongs to Windows" : null;
            if (reason != null)
            {
                ConsoleHelper.WriteError($"{program.Name} ({program.Id}) is not ended, {reason}.");
                all = false;
                continue;
            }
            if (!yes)
            {
                bool confirmed = ConsoleHelper.Confirm($"End {program.Name} ({program.Id})? Unsaved work is lost.", ConsoleHelper.ConfirmDefault.No);
                Console.WriteLine();
                if (!confirmed)
                {
                    all = false;
                    continue;
                }
            }
            try
            {
                bool ended = program.Kill();
                Console.WriteLine($"{program.Name} ({program.Id}) {(ended ? "ended" : "had already ended")}.");
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                ConsoleHelper.WriteError($"{program.Name} ({program.Id}): {ex.Message}");
                all = false;
            }
        }
        return all;
    }

    static void ShowHelp()
    {
        Console.WriteLine($"{"locks".Pastel(Color1)} is part of {ConsoleHelper.GetVersionString(Color2, Color2)}");
        Console.WriteLine($"Usage: {"locks".Pastel(Color1)} [{"options".Pastel(Color2)}] <{"file or directory".Pastel(Color2)}> [...]");
        Console.WriteLine();
        Console.WriteLine("Shows the programs that use a file, or a directory and anything in it, also as their current directory.");
        Console.WriteLine();
        Console.WriteLine($"  {"-k, --kill".Pastel(Color1)}  end these programs, asks for each one");
        Console.WriteLine($"  {"-y, --yes".Pastel(Color1)}   do not ask");
        Console.WriteLine($"  {"-h, --help".Pastel(Color1)}  show this help");
        Console.WriteLine();
        Console.WriteLine($"Exit code: {Free} nothing uses it, {Used} it is used, 1 error");
    }
}
