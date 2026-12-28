using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using Pastel;

[assembly: System.Reflection.AssemblyVersion("0.4.*")]
namespace bits
{
    /// <summary>Shows what an input can mean and calculates.</summary>
    internal class bits
    {
        const string color1 = "bright-green";
        const string color2 = "green";

        static readonly Calculator calculator = new();

        // the same names on the command line and as commands
        static readonly string[][] options =
        {
            new[] { "all", "a", "show everything a number can mean, also what is not likely" },
            new[] { "short", "s", "only the result" },
            new[] { "hex", "x", "only the result in hex" },
            new[] { "decimal", "d", "only the result in decimal, fractions as a decimal number" },
            new[] { "octal", "o", "only the result in octal" },
            new[] { "binary", "b", "only the result in binary" },
            new[] { "grid", "g", "show the single bits with their numbers" },
            new[] { "no-rc", "", "do not read ~/.bitsrc" },
            new[] { "help", "h", "show this help" },
        };
        static string output = ""; // name of the option, "" for the normal output

        static int Main(string[] args) => ConsoleHelper.Run(() =>
        {
            Console.OutputEncoding = new UTF8Encoding(false); // √, ≈ and characters
            int result = 0;
            Exception error = null;
            // functions that call themselves need a large stack
            var thread = new Thread(() =>
            {
                try { result = MainCore(args); }
                catch (Exception ex) { error = ex; }
            }, 128 * 1024 * 1024);
            thread.Start();
            thread.Join();
            if (error != null)
                throw error;
            return result;
        });

        static int MainCore(string[] args)
        {
            var input = new List<string>();
            foreach (string arg in args)
            {
                string name = arg.StartsWith("--") && arg.Length > 2 && char.IsLetter(arg[2]) ? arg.Substring(2)
                    : arg.Length == 2 && arg[0] == '-' ? options.FirstOrDefault(o => o[1] == arg.Substring(1))?[0] : null;
                if (name == null)
                    input.Add(arg);
                else if (name == "no-rc")
                    useSettings = false;
                else if (!options.Any(o => o[0] == name))
                    throw new ArgumentException($"Unknown option {arg}, use --help");
                else if (name == "help")
                {
                    ShowHelp(true);
                    return 0;
                }
                else
                    Switch(name);
            }

            Settings();
            if (input.Count == 0)
                return Interactive();

            // several numbers are shown one by one, everything else belongs together: bits 0b1010 << 2
            bool single = input.Count > 1 && input.All(i => Input.Read(i) != null)
                && !(input.All(i => i.Length == 2) && input.Any(i => Input.Read(i).Kind == Kind.Hex)); // de ad 01 are bytes
            bool ok = true;
            var parts = single ? input : new List<string> { string.Join(" ", input) };
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0 && output.Length == 0)
                    Console.WriteLine();
                ok &= Evaluate(parts[i].Trim(), false);
            }
            return ok ? 0 : 255;
        }

        static void Switch(string name)
        {
            if (name == "all")
                Report.All = !Report.All;
            else if (name == "grid")
                Report.Grid = !Report.Grid;
            else
                output = output == name ? "" : name;
        }

        // ---- scripts and settings ---------------------------------------------------------------------

        static bool useSettings = true, saveHistory = true;
        static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static string HistoryFile => System.IO.Path.Combine(Home, ".bits_history");

        /// <summary>The options in ~/.bitsrc count at once, everything else when the first formula comes.</summary>
        static void Settings()
        {
            string own = Environment.GetEnvironmentVariable("BITSRC") is { Length: > 0 } other ? other : System.IO.Path.Combine(Home, ".bitsrc");
            var lines = useSettings && System.IO.File.Exists(own) ? System.IO.File.ReadAllLines(own) : Array.Empty<string>();
            bool chosen = output.Length > 0; // the command line wins
            foreach (string line in lines.Select(l => l.Trim()))
                if (line == "history off")
                    saveHistory = false;
                else if (line is "all" && !Report.All || line is "grid" && !Report.Grid || !chosen && IsSwitch(line) && line is not ("all" or "grid"))
                    Switch(line);

            calculator.LoadScripts = () =>
            {
                string directory = System.IO.Path.Combine(AppContext.BaseDirectory, "scripts", "bits");
                if (System.IO.Directory.Exists(directory))
                    foreach (string file in System.IO.Directory.GetFiles(directory, "*.bits").OrderByDescending(f => f, StringComparer.Ordinal)) // units before constants
                        RunScript(file, System.IO.File.ReadAllLines(file), 0);
                else
                    foreach (string file in new[] { "units.bits", "constants.bits" })
                        if (EmbeddedFiles.Read(file) is { } data)
                            RunScript(file, new System.IO.StreamReader(new System.IO.MemoryStream(data)).ReadToEnd().Split('\n'), 0);
                calculator.HideDefinitions();
                RunScript(own, lines, 0);
            };
        }

        static bool IsSwitch(string line) => line is not ("help" or "no-rc") && options.Any(o => o[0] == line);

        static void RunScript(string path, string[] lines, int depth)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                int comment = line.IndexOf(" # ", StringComparison.Ordinal);
                if (comment > 0)
                    line = line.Substring(0, comment).Trim();
                if (line.Length == 0 || line == "#" || line.StartsWith("# ") || line == "history off" || IsSwitch(line))
                    continue;
                try
                {
                    if (line.StartsWith("include "))
                    {
                        string file = line.Substring(8).Trim(' ', '"');
                        file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path) ?? "", file.StartsWith("~/") ? System.IO.Path.Combine(Home, file.Substring(2)) : file);
                        if (depth > 5) throw new CalcException("too many scripts inside of each other");
                        RunScript(file, System.IO.File.ReadAllLines(file), depth + 1);
                    }
                    else if (UnitTable.IsDefinition(line))
                        calculator.Table.Add(line);
                    else
                        calculator.Calculate(line);
                }
                catch (Exception ex) when (ex is CalcException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    ConsoleHelper.WriteError($"{path}, line {i + 1}: {ex.Message}");
                }
            }
        }

        static void LoadHistory()
        {
            try
            {
                if (useSettings && saveHistory && System.IO.File.Exists(HistoryFile))
                    ReadLine.AddHistory(System.IO.File.ReadAllLines(HistoryFile).TakeLast(500).ToArray());
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) { }
        }

        static void SaveHistory(string line)
        {
            if (!useSettings || !saveHistory)
                return;
            try { System.IO.File.AppendAllText(HistoryFile, line + "\n"); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) { saveHistory = false; }
        }

        static int Interactive()
        {
            bool terminal = !Console.IsInputRedirected;
            if (terminal)
            {
                ShowVersion();
                Console.WriteLine($"Numbers, text or formulas, {"help".Pastel(color1)} shows examples, {"quit".Pastel(color1)} ends.");
                ReadLine.HistoryEnabled = true;
                LoadHistory();
                ReadLine.RollingComplete = false; // like in a shell: the common part first, then a list
                ReadLine.AutoCompletionHandler = new Completion(options.Select(o => o[0]).Where(o => o != "no-rc").Concat(new[] { "vars", "units", "clear", "quit" }).ToArray(), () => calculator.Names, () => calculator.Table.Names);
            }
            bool ok = true;
            while (true)
            {
                string line = terminal ? ReadLine.Read("> ".Pastel(color1)) : Console.ReadLine();
                if (line == null) // end of the input
                    return ok ? 0 : 255;
                line = line.Trim();
                if (terminal && line.Length > 0)
                    SaveHistory(line);
                if (line == "units" || line.StartsWith("units "))
                {
                    ShowUnits(line.Substring(5).Trim());
                    continue;
                }
                switch (line)
                {
                    case "": continue;
                    case "quit": case "exit": return 0;
                    case "help": case "?": ShowHelp(false); continue;
                    case "clear": calculator.Clear(); continue;
                    case "vars":
                        foreach (string definition in calculator.Definitions)
                            Console.WriteLine(definition);
                        continue;
                }
                if (line != "no-rc" && options.Any(o => o[0] == line))
                {
                    Switch(line);
                    bool on = line == "all" ? Report.All : line == "grid" ? Report.Grid : output == line;
                    Console.WriteLine($"{line} {(on ? "on" : "off")}".Pastel(ColorTheme.DarkText));
                    continue;
                }
                ok &= Evaluate(line, true);
            }
        }

        /// <param name="interactive">Variables count before hex numbers.</param>
        static bool Evaluate(string text, bool interactive)
        {
            try
            {
                if (text.Length == 0)
                    throw new CalcException("the input is empty");
                if (UnitTable.IsDefinition(text) && text.Contains('='))
                {
                    calculator.Parse("0"); // loads the other units first
                    calculator.Table.Add(text);
                    return true;
                }
                bool isVariable = interactive && calculator.Knows(text);
                if (!isVariable && Input.Read(text) is { } number)
                {
                    calculator.Calculate(number.Value, number.InBits); // for %
                    if (Short(number.Value))
                        return true;
                    Report.Line("interpretation", number.Meaning);
                    Report.Number(number.Value, number.Kind, number.InBits, number.Digits);
                    return true;
                }
                if (!isVariable && Input.ReadDate(text) is { } date)
                {
                    if (!Short(new Num(new BigInteger(Math.Floor((date.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds)))))
                        Report.Date(date);
                    return true;
                }
                if (Input.ReadAddress(text) is { } address)
                {
                    var value = new Num(address);
                    if (Short(value))
                        return true;
                    Report.Line("interpretation", "IPv4 address");
                    Report.Number(value, Kind.Address);
                    return true;
                }
                if (Input.ReadBytes(text) is { } bytes)
                {
                    if (!Short(new Num(new BigInteger(bytes, true, true))))
                        Report.Bytes(bytes);
                    return true;
                }

                Expr formula = null;
                try { formula = calculator.Parse(text); }
                catch (CalcException ex) when (ex is not UnitException && !LooksLikeFormula(text)) { }
                if (formula == null || !isVariable && !LooksLikeFormula(text) && !IsFormula(formula, interactive))
                {
                    if (output.Length > 0)
                        throw new CalcException($"\"{text}\" is no number and no formula");
                    Report.Text(text);
                    return true;
                }

                var result = calculator.Calculate(formula);
                Show(result);
                return true;
            }
            catch (CalcException ex)
            {
                ConsoleHelper.WriteError(ex.Message);
                return false;
            }
        }

        // no letters except in numbers and functions with (: a mistake in it is an error and not a text
        static bool LooksLikeFormula(string text) =>
            text.Any(char.IsAsciiDigit) && !text.Any(char.IsLetter) && text.All(c => char.IsAsciiDigit(c) || char.IsWhiteSpace(c) || "+-*/^%()[]{}.,!<>=&|~".Contains(c));

        /// <summary>"hello-world" could be calculated, too, but is a text.</summary>
        static bool IsFormula(Expr e, bool interactive)
        {
            bool found = false;
            bool Check(Expr part)
            {
                switch (part)
                {
                    case Num or Str: found = true; return true;
                    case Fn { Name: "quantity" or "date" }: return found = true;
                    case Fn { Name: "in" } conversion:
                        if (conversion.Args[0] is Fn { Name: "*" } product && product.Args[0] is Num) // 5 foo in km
                            return found = true;
                        return Check(conversion.Args[0]);
                    case Sym s:
                        if (s.Name is "today" or "now" or "inf" or "pi" or "Pi" or "π" or "ans" or "true" or "false" || calculator.Knows(s.Name))
                            found = true;
                        else if (s.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Length > 1 && !interactive)
                            return false;
                        return true;
                    case Fn f:
                        if (f.Name is "=" or ":=")
                            return found = f.Args[0] is Sym or Fn;
                        bool known = (Functions.Resolve(f.Name) != null || Calculator.SpecialNames.Contains(f.Name.ToLowerInvariant()) || !char.IsLetter(f.Name[0]) || f.Name is "D" or "derive" or "neg" or "list" or "..") || calculator.Defines(f.Name);
                        found |= known || interactive;
                        return (known || interactive) && f.Args.All(Check);
                    default: return true;
                }
            }
            return e is Sym single ? single.Name is "today" or "now" or "pi" or "Pi" or "π" or "ans" || calculator.Knows(single.Name) : Check(e) && found;
        }

        // ---- output ---------------------------------------------------------------------------------

        /// <summary>For scripts: only the value. False if the normal output is wanted.</summary>
        static bool Short(Expr value)
        {
            if (output.Length == 0)
                return false;
            foreach (var part in value is Fn { Name: "list" } list ? list.Args : new[] { value })
            {
                if (output == "short")
                    Console.WriteLine(part);
                else if (output == "decimal")
                    Console.WriteLine(part is Num n ? n.ToDecimal(n.Decimals() is >= 0 and <= 1000 and var d ? d : 20) : Calculator.Approximate(part).ToString());
                else if (part is Num { IsInteger: true } i)
                    Console.WriteLine(Report.Digits(i.N, output == "hex" ? 16 : output == "octal" ? 8 : 2));
                else
                    throw new CalcException($"{part} can not be written in {output}");
            }
            return true;
        }

        static void Show(Result result)
        {
            if (result.IsDefinition)
            {
                if (output.Length == 0)
                    Console.WriteLine(result.Note.Pastel(ColorTheme.DarkText));
                return;
            }
            if (result.IsPlot)
            {
                Console.WriteLine(result.Text);
                return;
            }
            if (result.InBits != null && output == "short")
                result.Text = null;
            if (result.Text != null && !(result.Date != null && output.Length > 0 && output != "short"))
            {
                if (output == "short")
                    Console.WriteLine(result.Text);
                else if (output.Length > 0 && result.Number == null && output == "decimal")
                    Console.WriteLine(result.Text);
                else if (output.Length > 0)
                    Short(result.Number ?? throw new CalcException($"{result.Text} can not be written in {output}"));
                else
                {
                    Console.WriteLine((result.IsApproximate || result.Digits ? "≈ " : "= ").Pastel(color1) + result.Text + (result.Remark != null ? $" ({result.Remark})".Pastel(ColorTheme.DarkText) : ""));
                    if (result.Date != null)
                        Report.Date(result.Date.Value);
                    else if (result.InBits != null)
                        Report.Number((Num)result.Number, Kind.Calculated, result.InBits);
                }
                return;
            }
            if (result.Date != null)
            {
                Short(new Num(new BigInteger((result.Date.Value.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds)));
                return;
            }
            if (Short(result.InBits != null && result.Number != null ? result.Number : result.Value))
                return;

            string text = result.Value.ToString();
            Console.WriteLine("= ".Pastel(color1) + (text == "{}" ? "" : text) + (result.Note != null ? $" ({result.Note})".Pastel(ColorTheme.DarkText) : ""));
            if (result.Value is Num number)
                Report.Number(number, Kind.Calculated, result.InBits);
            else if (result.Value is not Real)
            {
                string approximate = Calculator.Approximate(result.Value).ToString();
                if (approximate != text && HasNumbers(result.Value))
                    Console.WriteLine("≈ ".Pastel(color1) + approximate);
            }
        }

        // decimals only help for roots, fractions and constants without a variable
        static bool HasNumbers(Expr e) => e switch
        {
            Fn { Name: "list" } list => list.Args.Any(HasNumbers),
            Fn { Name: "->" } rule => HasNumbers(rule.Args[1]),
            Num n => !n.IsInteger,
            _ => Numeric.TryEval(e, out _),
        };

        // ---- help -------------------------------------------------------------------------------------

        static void ShowHelp(bool commandLine)
        {
            if (commandLine)
            {
                ShowVersion();
                Console.WriteLine($"Usage: bits [{"Options".Pastel(color2)}] [number | text | formula]");
                Console.WriteLine("Without an input it asks for it. Put formulas in quotes, the shell uses characters like * and < itself.");
            }
            void Title(string text) => Console.WriteLine($"\n{text.Pastel(color2)}:");
            void Row(string left, string right) => Console.WriteLine($"  {left.PadRight(39).Pastel(color1)} {right}");

            Title(commandLine ? "Options" : "Commands");
            foreach (var o in options.Where(o => commandLine || o[0] != "no-rc"))
                Row(commandLine ? (o[1] == "" ? "    " : $"-{o[1]}, ") + "--" + o[0] : o[0], commandLine || o[0] == "help" ? o[2] : o[2] + ", on or off");
            if (!commandLine)
            {
                Row("vars, clear", "show or forget all variables and functions");
                Row("units, units mile", "show the units");
                Row("quit", "end");
                Row("Tab", "complete commands, functions and your own names");
            }

            Title("Numbers");
            Row("255 0xff #ff8800 ff 0b1010 0o755 0755", "decimal, hex, color, binary, octal");
            Row("10k 1,5MB 4GiB 100Mbit", "with a prefix, sizes in bytes and bits");
            Row("192.168.0.1  2026-12-27 18:30", "address, date");
            Row("de ad be ef", "bytes in hex");
            Title("Calculate");
            Row("+ - * / ^ ! mod(a, b) or a % b", "exact, also with fractions: 1/3 + 1/6");
            Row("& | xor ~ << >>", "with bits");
            Row("x = 5   f(x) = x^2 + 1   %", "variable, own function, the last result");
            Row("pi e i   sqrt(8)   sin(pi/3)", "constants, roots, functions");
            foreach (var group in Functions.Known)
                Console.WriteLine($"    {group[0].Pastel(ColorTheme.DarkText)}");
            Title("Units and dates");
            Row("5 km + 300 m   100 km/h in m/s", "calculate with units, convert with in or to (units: show all)");
            Row("72 °F in °C   100 GB / (50 Mbit/s)", "temperature, how long a download takes");
            Row("2026-12-27 + 90 days   today   now", "dates, their difference is a time");
            Row("unit league = 3 mi", "a new unit, also in ~/.bitsrc like everything that can be typed");
            Title("For programmers");
            Row("int8(200)   uint32(-1)   rol(1, 31)", "fixed sizes");
            Row("bits(x, 15..12)   fields(x, {4, 4, 8})", "single bits");
            Row("crc32(\"text\")   sha256(bytes(\"de ad\"))", "checksums");
            Title("Formulas");
            Row("solve(x^2 - x == 1, x)", "equation, x can be left out if it is the only one");
            Row("solve({x + y == 3, x - y == 1}, {x, y})", "several linear equations");
            Row("diff(x^3, x)   integrate(x^2, {x, 0, 1})", "derivative and integral");
            Row("expand((x+1)^3)   factor(x^2-1)", "multiply out, find factors");
            Row("simplify((x^2-1)/(x-1))   together", "the shortest form, a single fraction");
            Row("sum(i^2, {i, 1, 10})   product   table", "for each i");
            Row("taylor(sin(x), x, 0, 5)", "series");
            Row("N(pi)   N(pi, 50)", "as a decimal number, with 50 digits");
            Row("limit(sin(x)/x, x -> 0)", "limit, also x -> inf");
            Row("plot(sin(x), {x, 0, 10})", "draw, several with {sin(x), cos(x)}");
            Row("det({{1, 2}, {3, 4}})   dot(a, b)", "matrices");
            Row("mean({1, 2, 4})   median   stdev", "lists");
            Row("x^2 /. x -> 3   if(x > 0, 1, -1)", "insert, decide");
            Console.WriteLine("\nThe notation of Mathematica also works: Solve[x^2 == 2, x], Sin[Pi/3], f[x_] := x^2");
        }

        static void ShowUnits(string search)
        {
            calculator.Parse("0");
            foreach (var unit in calculator.Table.All)
                if (search.Length == 0 || unit.Names.Any(n => n.Contains(search, StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"  {string.Join(", ", unit.Names).PadRight(39).Pastel(color1)} {unit.Formula}");
        }

        static void ShowVersion()
        {
            string version = "v" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version + " ";
            Console.WriteLine(@"▄▄▄▄   ▀ ▄▄▄▄▄▄ ▄▄   ".Pastel(color1));
            Console.WriteLine(@"▐█ ▀█  ██  ██  ▐█ ▀  ".Pastel(color1));
            Console.WriteLine(@"▐█▀▀█▄ ▐█  ▐█  ▄▀▀▀█▄".Pastel(color2));
            Console.WriteLine(@"██▄ ▐█ ▐█▌ ▐█▌ ▐█▄ ▐█".Pastel(color2));
            Console.WriteLine((@"·▀▀▀▀  ▀▀▀ ▀▀▀  ▀▀▀▀ " + version).Pastel(color2));
            Console.WriteLine($"{"bits".Pastel(color1)} is part of " + ConsoleHelper.GetVersionString(color2, color2));
        }
    }
}
