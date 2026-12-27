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
                    : arg.Length == 2 && arg[0] == '-' ? options.FirstOrDefault(o => o[1][0] == arg[1])?[0] : null;
                if (name == null)
                    input.Add(arg);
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
            else
                output = output == name ? "" : name;
        }

        static int Interactive()
        {
            bool terminal = !Console.IsInputRedirected;
            if (terminal)
            {
                ShowVersion();
                Console.WriteLine($"Numbers, text or formulas, {"help".Pastel(color1)} shows examples, {"quit".Pastel(color1)} ends.");
                ReadLine.HistoryEnabled = true;
                ReadLine.RollingComplete = false; // like in a shell: the common part first, then a list
                ReadLine.AutoCompletionHandler = new Completion(options.Select(o => o[0]).Concat(new[] { "vars", "clear", "quit" }).ToArray(), () => calculator.Names);
            }
            bool ok = true;
            while (true)
            {
                string line = terminal ? ReadLine.Read("> ".Pastel(color1)) : Console.ReadLine();
                if (line == null) // end of the input
                    return ok ? 0 : 255;
                line = line.Trim();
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
                if (options.Any(o => o[0] == line))
                {
                    Switch(line);
                    bool on = line == "all" ? Report.All : output == line;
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
                bool? inBits = null;
                try { formula = Parser.Parse(text, out inBits); }
                catch (CalcException) when (!LooksLikeFormula(text)) { }
                if (formula == null || !isVariable && !LooksLikeFormula(text) && !IsFormula(formula, interactive))
                {
                    if (output.Length > 0)
                        throw new CalcException($"\"{text}\" is no number and no formula");
                    Report.Text(text);
                    return true;
                }

                var result = calculator.Calculate(formula, inBits);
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
                    case Num: found = true; return true;
                    case Sym s:
                        if (s.Name is "pi" or "Pi" or "π" or "ans" or "true" or "false" || calculator.Knows(s.Name))
                            found = true;
                        else if (s.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Length > 1 && !interactive)
                            return false;
                        return true;
                    case Fn f:
                        if (f.Name is "=" or ":=")
                            return found = f.Args[0] is Sym or Fn;
                        bool known = Functions.Resolve(f.Name) != null || Calculator.SpecialNames.Contains(f.Name.ToLowerInvariant()) || !char.IsLetter(f.Name[0]) || f.Name is "D" or "derive" or "neg" or "list";
                        found |= known || interactive;
                        return (known || interactive) && f.Args.All(Check);
                    default: return true;
                }
            }
            return e is Sym single ? single.Name is "pi" or "Pi" or "π" or "ans" || calculator.Knows(single.Name) : Check(e) && found;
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
            if (result.Text != null && (output is "" or "short" or "decimal"))
            {
                if (output.Length == 0)
                    Console.Write("≈ ".Pastel(color1));
                Console.WriteLine(result.Text);
                return;
            }
            if (Short(result.Value))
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
            foreach (var o in options)
                Row(commandLine ? $"-{o[1]}, --{o[0]}" : o[0], commandLine || o[0] == "help" ? o[2] : o[2] + ", on or off");
            if (!commandLine)
            {
                Row("vars, clear", "show or forget all variables and functions");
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
            Title("Formulas");
            Row("solve(x^2 - x == 1, x)", "equation, x can be left out if it is the only one");
            Row("solve({x + y == 3, x - y == 1}, {x, y})", "several linear equations");
            Row("diff(x^3, x)   integrate(x^2, {x, 0, 1})", "derivative and integral");
            Row("expand((x+1)^3)   factor(x^2-1)", "multiply out, find factors");
            Row("simplify((x^2-1)/(x-1))   together", "the shortest form, a single fraction");
            Row("sum(i^2, {i, 1, 10})   product   table", "for each i");
            Row("taylor(sin(x), x, 0, 5)", "series");
            Row("N(pi)   N(pi, 50)", "as a decimal number, with 50 digits");
            Row("x^2 /. x -> 3   if(x > 0, 1, -1)", "insert, decide");
            Console.WriteLine("\nThe notation of Mathematica also works: Solve[x^2 == 2, x], Sin[Pi/3], f[x_] := x^2");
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
