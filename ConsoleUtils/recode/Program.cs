using System.Text;
using Pastel;

namespace recode;

/// <summary>Converts the encoding and the line ends of text files. Without a change to make it only names them.</summary>
internal static class Program
{
    const string Color1 = "bright-green", Color2 = "green";

    static int Main(string[] args) => ConsoleHelper.Run(() => MainCore(args));

    static int MainCore(string[] args)
    {
        var job = new Job();
        var files = new List<string>();
        string output = null;
        bool onlyFiles = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i], value = null;
            if (onlyFiles || arg == "-" || !arg.StartsWith('-'))
            {
                files.Add(arg);
                continue;
            }
            int equals = arg.StartsWith("--") ? arg.IndexOf('=') : -1;
            if (equals > 0)
                (arg, value) = (arg[..equals], arg[(equals + 1)..]);
            string Value() => value ?? (i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{arg} needs a value."));

            switch (arg)
            {
                case "--": onlyFiles = true; break;
                case "-t" or "--to": job.To = Target.Parse(Value()); break;
                case "-f" or "--from": job.From = ParseSource(Value()); break;
                case "-L" or "--lf": job.LineEnd = "\n"; break;
                case "-W" or "--crlf": job.LineEnd = "\r\n"; break;
                case "--bom": job.Bom = true; break;
                case "--no-bom": job.Bom = false; break;
                case "-n" or "--dry-run": job.DryRun = true; break;
                case "--replace": job.Replace = true; break;
                case "-o" or "--output": output = Value(); break;
                case "-h" or "--help": ShowHelp(); return 0;
                default: throw new ArgumentException($"Unknown option {arg}, see recode --help.");
            }
        }

        Console.OutputEncoding = new UTF8Encoding(false);
        if (files.Count == 0)
        {
            if (!Console.IsInputRedirected)
            {
                ShowHelp();
                return 1;
            }
            files.Add("-");
        }
        files = files.SelectMany(Expand).ToList();
        if (output != null && files.Count != 1)
            throw new ArgumentException("--output takes exactly one file to convert.");
        if (output != null && !job.Changes)
            throw new ArgumentException("--output needs something to convert, like --to utf8 or --lf.");

        int result = 0;
        foreach (string file in files)
        {
            try
            {
                Convert(file, output, job);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ConsoleHelper.WriteError($"{file}: {ex.Message}");
                result = 1;
            }
        }
        return result;
    }

    static void Convert(string file, string output, Job job)
    {
        bool stdin = file == "-";
        byte[] data = stdin ? ReadStdin() : File.ReadAllBytes(file);
        var text = SourceText.Read(data, job.From);

        if (!job.Changes)
        {
            Console.WriteLine($"{(stdin ? "stdin" : file)}: {text.Describe().Pastel(ColorTheme.DarkText)}");
            return;
        }

        byte[] converted = job.Convert(text, out string description);
        bool toStdout = output == "-" || stdin && output == null;
        if (toStdout && !job.DryRun)
        {
            using var stdout = Console.OpenStandardOutput();
            stdout.Write(converted);
            return;
        }

        // written first, so the message is true
        bool same = output == null && converted.AsSpan().SequenceEqual(data);
        if (!same && !job.DryRun)
            WriteSafely(output ?? file, converted);
        Console.WriteLine($"{(stdin ? "stdin" : file)}: " + (same
            ? (text.Describe() + ", nothing to do").Pastel(ColorTheme.DarkText)
            : $"{text.Describe().Pastel(ColorTheme.DarkText)} → {description.Pastel(Color2)}{(job.DryRun ? " (not written)".Pastel(ColorTheme.DarkText) : "")}"));
        if (!same && text.Guessed)
            Console.WriteLine("    " + text.Sample().Pastel(ColorTheme.HighLight1) + "  is this right? If not, give the encoding with --from.".Pastel(ColorTheme.DarkText));
    }

    static byte[] ReadStdin()
    {
        using var stdin = Console.OpenStandardInput();
        using var memory = new MemoryStream();
        stdin.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>The file is either the old or the new one, never a half of it.</summary>
    static void WriteSafely(string path, byte[] data)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, data);
            return;
        }
        if (File.ResolveLinkTarget(path, true) is { } target) // keep the link
            path = target.FullName;
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            throw new UnauthorizedAccessException("The file is read-only.");

        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = File.GetUnixFileMode(path);
            using (var stream = new FileStream(temp, options))
                stream.Write(data);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, File.GetUnixFileMode(path)); // without the umask
            File.Replace(temp, path, null, ignoreMetadataErrors: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>The shells of Windows leave wildcards to the programs.</summary>
    static IEnumerable<string> Expand(string file)
    {
        string name = Path.GetFileName(file), directory = Path.GetDirectoryName(file);
        if (file == "-" || name.IndexOfAny(['*', '?']) < 0 || File.Exists(file))
            return [file];
        string[] found = Directory.GetFiles(string.IsNullOrEmpty(directory) ? "." : directory, name);
        if (found.Length == 0)
            throw new FileNotFoundException($"No file matches {file}.");
        Array.Sort(found, StringComparer.OrdinalIgnoreCase);
        return found.Select(f => Path.Combine(directory ?? "", Path.GetFileName(f)));
    }

    static Encoding ParseSource(string name) => name.ToLowerInvariant() == "auto" ? null : Target.Parse(name).Encoding;

    static void ShowHelp()
    {
        Console.WriteLine($"{"recode".Pastel(Color1)} is part of {ConsoleHelper.GetVersionString(Color2, Color2)}");
        Console.WriteLine($"Usage: {"recode".Pastel(Color1)} [{"options".Pastel(Color2)}] <{"file".Pastel(Color2)}> [...]");
        Console.WriteLine();
        Console.WriteLine("Converts the encoding and the line ends of text files. The files are changed in place, stdin is written to stdout.");
        Console.WriteLine("Without --to, --lf, --crlf, --bom or --no-bom it only shows what the files have.");
        Console.WriteLine();
        foreach (var (option, text) in new[]
        {
            ("-t, --to <encoding>", "utf8, utf8bom, utf16, utf16be, utf32, latin1, ascii, a name like windows-1252 or the number of a code page"),
            ("-f, --from <encoding>", "encoding of the files, recognized by default"),
            ("-L, --lf", "line ends of Unix/Linux"),
            ("-W, --crlf", "line ends of Windows"),
            ("--bom, --no-bom", "with or without byte order mark"),
            ("-o, --output <file>", "write into another file, - for stdout"),
            ("-n, --dry-run", "only show what would change"),
            ("--replace", "write ? for characters that the new encoding does not have, and \ufffd for invalid bytes, instead of an error"),
            ("-h, --help", "show this help")
        })
            Console.WriteLine($"  {option.PadRight(23).Pastel(Color1)} {text}");
    }
}
