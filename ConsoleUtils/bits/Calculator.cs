using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace bits
{
    /// <summary>What came out of a line.</summary>
    public class Result
    {
        public Expr Value;
        /// <summary>How the value is shown if that is more than the formula: with units, as a date or with many digits.</summary>
        public string Text;
        public bool IsApproximate;
        /// <summary>The number in front of the unit.</summary>
        public Expr Number;
        public DateTime? Date;
        /// <summary>The same in other words, e.g. 4 h 26 min for seconds.</summary>
        public string Remark;
        public bool IsPlot;
        /// <summary>N(x, digits)</summary>
        public bool Digits;
        /// <summary>true for bits, false for bytes, null if it is no size.</summary>
        public bool? InBits;
        /// <summary>A remark for the user, e.g. that there can be more solutions.</summary>
        public string Note;
        /// <summary>Something was defined, that needs no long output.</summary>
        public bool IsDefinition;
    }

    /// <summary>A small Mathematica: calculates formulas, with variables and own functions.</summary>
    public partial class Calculator
    {
        const int MaxSteps = 100_000; // of a sum or table

        class Function
        {
            public string[] Parameters;
            public Expr Body;
            public override string ToString() => string.Join(", ", Parameters);
        }

        readonly Dictionary<string, Expr> _variables = new();
        readonly Dictionary<string, Function> _functions = new();
        int _depth, _work;
        string _note, _plot;

        /// <summary>The own functions and variables, one per line.</summary>
        public IEnumerable<string> Definitions =>
            _variables.Where(v => v.Key != "ans" && !_hidden.Contains(v.Key)).OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key} = {Text(v.Value)}")
                .Concat(_functions.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}({f.Value}) = {Raw(f.Value.Body)}"));

        string Text(Expr value)
        {
            bool approximate = false;
            return Format(value, ref approximate);
        }

        /// <summary>For the completion: variables, and functions with a bracket.</summary>
        public IEnumerable<string> Names => _variables.Keys.Concat(_functions.Keys.Select(f => f + "("));

        public bool Knows(string name) => _variables.ContainsKey(name);
        public bool Defines(string function) => _functions.ContainsKey(function);

        readonly HashSet<string> _hidden = new();

        /// <summary>What was defined until now belongs to bits and not to the user.</summary>
        public void HideDefinitions()
        {
            _variables.Remove("ans");
            _hidden.UnionWith(_variables.Keys);
        }

        public void Clear()
        {
            foreach (string name in _variables.Keys.Where(n => !_hidden.Contains(n)).ToList())
                _variables.Remove(name);
            _functions.Clear();
        }

        public Result Calculate(string text) => Calculate(Parse(text));

        public Result Calculate(Expr formula, bool? inBits = null)
        {
            _depth = _work = 0;
            _note = _plot = null;
            _algebra = 0;
            _typed.Clear();
            _names.Clear();
            CollectNames(formula);
            var result = new Result { InBits = inBits };

            if (formula is Fn { Name: "in" } conversion)
            {
                result.Value = AsUnits(Eval(conversion.Args[0], null));
                result.Number = Convert(result.Value, conversion.Args[1]);
                result.Text = NumberText(result.Number, ref result.IsApproximate) + " " + UnitText(conversion.Args[1]);
                _variables["ans"] = result.Value;
                return result;
            }

            if (formula is Fn { Name: "=" or ":=" } assignment)
            {
                bool isFunction = assignment.Args[0] is Fn;
                if (isFunction && assignment.Args[0] is Fn f && Functions.Resolve(f.Name) == null && !IsSpecial(f.Name) && char.IsLetter(f.Name[0]) && f.Args.All(a => a is Sym))
                {
                    _functions[f.Name] = new Function { Parameters = f.Args.Select(a => ((Sym)a).Name).ToArray(), Body = assignment.Args[1] };
                    return new Result { Value = new Fn("list"), IsDefinition = true, Note = $"{f.Name}({string.Join(", ", (object[])f.Args)}) = {Raw(assignment.Args[1])}" };
                }
                if (assignment.Args[0] is Sym name)
                {
                    if (name.Name is "pi" or "e" or "i" or "ans" or "true" or "false" or "Pi" or "E" or "I")
                        throw new CalcException($"{name.Name} is fixed");
                    result.Value = Eval(assignment.Args[1], Hold(null, name.Name));
                    if (Algebra.Contains(result.Value, name.Name))
                        throw new CalcException($"{name.Name} can not contain itself");
                    _variables[name.Name] = result.Value;
                    _variables["ans"] = result.Value;
                    result.Note = _note;
                    Describe(result);
                    return result;
                }
                // x^2 = 4 is meant as an equation
                formula = new Fn("solve", new Fn("==", assignment.Args));
            }

            result.Value = Eval(formula, null);
            if (formula is Fn { Args.Length: 2 } n && Special(n.Name) == "n")
                (result.Digits, result.Text) = (true, WithDigits(result.Value, (int)((Num)Eval(n.Args[1], null)).N));
            result.Note = _note;
            if (_plot != null)
            {
                result.Text = _plot;
                result.IsPlot = true;
                return result;
            }
            _variables["ans"] = result.Value;
            if (result.Text == null)
                Describe(result);
            return result;
        }

        // ---- the structure as it was typed ------------------------------------------------------------

        static string Raw(Expr e)
        {
            if (e is not Fn f)
                return e.ToString();
            if (f.Name is "unit" or "unit?")
                return f.Args[0].ToString();
            if (f.Name == "quantity")
                return Raw(f.Args[0]) + " " + Raw(f.Args[1]);
            string Part(Expr a) => a is Fn { Name: "+" or "-" or "*" or "/" or "neg" or "mod" or "and" or "or" or "xor" or "shl" or "shr" or "==" or "<" or ">" } ? "(" + Raw(a) + ")" : Raw(a);
            string op = f.Name switch { "shl" => "<<", "shr" => ">>", "and" => "&", "or" => "|", _ => f.Name };
            if (f.Name == "list") return "{" + string.Join(", ", f.Args.Select(Raw)) + "}";
            if (f.Name == "neg") return "-" + Part(f.Args[0]);
            if (f.Name == "factorial") return Part(f.Args[0]) + "!";
            if (f.Args.Length == 2 && (!char.IsLetter(op[0]) || op is "xor" or "mod"))
                return f.Name is "+" or "-"
                    ? (f.Args[0] is Fn { Name: "*" or "/" or "+" or "-" } ? Raw(f.Args[0]) : Part(f.Args[0])) + " " + op + " " + (f.Args[1] is Fn { Name: "*" or "/" } ? Raw(f.Args[1]) : Part(f.Args[1]))
                    : f.Name is "*" or "/" or "^" ? Part(f.Args[0]) + op + Part(f.Args[1]) : Part(f.Args[0]) + " " + op + " " + Part(f.Args[1]);
            return f.Name + "(" + string.Join(", ", f.Args.Select(Raw)) + ")";
        }

        // ---- calculate ----------------------------------------------------------------------------

        // a name that stands for itself, also if there is a variable with this name
        static Dictionary<string, Expr> Hold(Dictionary<string, Expr> locals, string name, Expr value = null)
        {
            var result = locals == null ? new Dictionary<string, Expr>() : new Dictionary<string, Expr>(locals);
            result[name] = value ?? new Sym(name);
            return result;
        }

        static bool IsSpecial(string name) => Special(name) != null;

        /// <summary>Functions that do more than calculate with their arguments.</summary>
        public static readonly string[] SpecialNames = { "solve", "diff", "integrate", "simplify", "together", "expand", "factor", "sum", "product", "table", "taylor", "limit", "plot", "n", "if" };

        static string Special(string name)
        {
            string lower = name.ToLowerInvariant();
            return name == "D" || lower == "derive" ? "diff" : name is "n" ? null : SpecialNames.Contains(lower) ? lower : null; // N(x), n is a variable
        }

        Expr Eval(Expr e, Dictionary<string, Expr> locals)
        {
            if (++_depth > 20000)
                throw new CalcException("too many functions inside of each other");
            if (++_work > 5_000_000)
                throw new CalcException("this takes too long");
            try { return EvalCore(e, locals); }
            finally { _depth--; }
        }

        Expr EvalCore(Expr e, Dictionary<string, Expr> locals)
        {
            if (e is Sym s)
            {
                if (locals != null && locals.TryGetValue(s.Name, out var local))
                    return local;
                if (_variables.TryGetValue(s.Name, out var value))
                    return value;
                switch (s.Name)
                {
                    case "pi": case "Pi": case "PI": case "π": return Sym.Pi;
                    case "e": case "E": return Sym.E;
                    case "i": case "I": return Sym.I;
                    case "true": case "True": return Sym.True;
                    case "false": case "False": return Sym.False;
                    case "today": return FromDate(DateTime.Today);
                    case "now": return FromDate(DateTime.Now);
                    case "ans": throw new CalcException("there is no result yet");
                    default: return s;
                }
            }
            if (e is not Fn f)
                return e;

            string special = Special(f.Name);
            if (special != null && !_functions.ContainsKey(f.Name))
                return EvalSpecial(special, f.Args, locals);

            switch (f.Name)
            {
                case "quantity": return Quantity(f.Args[0], f.Args[1], locals);
                case "unit": case "unit?": return EvalUnit(f, locals);
            }

            var a = new Expr[f.Args.Length];
            for (int i = 0; i < a.Length; i++)
                a[i] = Eval(f.Args[i], locals);
            if (f.Name is "+" or "-" && AddMonths(a[0], f.Args[1], f.Name == "+" ? 1 : -1) is { } date)
                return date;

            switch (f.Name)
            {
                case "+": return Each(a, v => Make.Add(v));
                case "-": return Each(a, v => Make.Sub(v[0], v[1]));
                case "*": return Each(a, v => Make.Mul(v));
                case "/": return Each(a, v => Make.Div(v[0], v[1]));
                case "^": return Each(a, v => Make.Pow(v[0], v[1]));
                case "neg": return Each(a, v => Make.Neg(v[0]));
                case "mod" when a[1].IsZero: throw new CalcException("division by zero");
                case "list": return new Fn("list", a);
                case "->": case "..": return new Fn(f.Name, a);
                case "==": case "!=": case "<": case ">": case "<=": case ">=": return Compare(f.Name, a[0], a[1]);
                case "/.":
                    var replaced = a[0];
                    foreach (var rule in a[1] is Fn { Name: "list" } rules ? rules.Args : new[] { a[1] })
                        replaced = rule is Fn { Name: "->" } r && r.Args[0] is Sym old ? Algebra.Substitute(replaced, old.Name, r.Args[1])
                            : throw new CalcException("/. expects a rule like x -> 2");
                    return replaced;
            }

            if (_functions.TryGetValue(f.Name, out var own))
            {
                if (own.Parameters.Length != a.Length)
                    throw new CalcException($"{f.Name} expects {own.Parameters.Length} argument{(own.Parameters.Length == 1 ? "" : "s")}");
                var inner = new Dictionary<string, Expr>();
                for (int i = 0; i < a.Length; i++)
                    inner[own.Parameters[i]] = a[i];
                return Eval(own.Body, inner);
            }
            string name = Functions.Resolve(f.Name) ?? throw new CalcException($"unknown function {f.Name}");
            if (a.Any(UnitTable.HasUnits))
                switch (name)
                {
                    case "abs" when a.Length == 1: return Order(a[0], Make.Mul(Num.Zero, a[0])) < 0 ? Make.Neg(a[0]) : a[0];
                    case "min": case "max":
                        var all = a.Length == 1 && a[0] is Fn { Name: "list" } l ? l.Args : a;
                        return all.Aggregate((x, y) => Order(y, x) * (name == "min" ? 1 : -1) < 0 ? y : x);
                    case "unixtime" when AsDate(a[0]) is { } d: return new Num((d.ToUniversalTime().Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond);
                    case "weekday" when AsDate(a[0]) is { } day: _note = day.DayOfWeek.ToString(); return new Num(day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek);
                }
            if (name == "date")
                return UnitTable.HasUnits(a[0]) ? a[0] : FromSeconds(a[0]);
            return Functions.Apply(name, a);
        }

        // {1, 2, 3} * 2
        static Expr Each(Expr[] a, Func<Expr[], Expr> calculate)
        {
            int length = -1;
            foreach (var l in a.OfType<Fn>().Where(v => v.Name == "list"))
            {
                if (length >= 0 && length != l.Args.Length)
                    throw new CalcException("the lists do not have the same length");
                length = l.Args.Length;
            }
            return length < 0 ? calculate(a)
                : new Fn("list", Enumerable.Range(0, length).Select(i => Each(a.Select(v => v is Fn { Name: "list" } l ? l.Args[i] : v).ToArray(), calculate)).ToArray());
        }

        static Expr Compare(string op, Expr a, Expr b)
        {
            int? order = null;
            if (a is Num x && b is Num y)
                order = x.CompareTo(y);
            else if (a.Same(b))
                order = 0;
            else if ((UnitTable.HasUnits(a) || UnitTable.HasUnits(b)) && Coefficient(Make.Sub(a, b), UnitTable.Dimension(Make.Sub(a, b))) is var c && Numeric.TryEval(c, out _))
                order = Order(a, b);
            else if (Numeric.TryEval(a, out var u) && Numeric.TryEval(b, out var v) && u.Imaginary == 0 && v.Imaginary == 0)
                order = Math.Abs(u.Real - v.Real) <= 1e-12 * Math.Max(Math.Abs(u.Real), Math.Abs(v.Real)) ? 0 : u.Real.CompareTo(v.Real);
            if (order == null)
                return new Fn(op, a, b); // an equation
            bool result = op switch { "==" => order == 0, "!=" => order != 0, "<" => order < 0, ">" => order > 0, "<=" => order <= 0, _ => order >= 0 };
            return result ? Sym.True : Sym.False;
        }

        static string Variable(Expr e) => e is Sym s ? s.Name : throw new CalcException($"\"{e}\" is no variable");

        Expr EvalSpecial(string name, Expr[] args, Dictionary<string, Expr> locals)
        {
            // in formulas 2m is 2 times m, not 2 meters
            bool formula = name is not ("if" or "n");
            if (formula) _algebra++;
            try { return EvalSpecialCore(name, args, locals); }
            finally { if (formula) _algebra--; }
        }

        Expr EvalSpecialCore(string name, Expr[] args, Dictionary<string, Expr> locals)
        {
            if (args.Length == 0)
                throw new CalcException($"{name} needs arguments");
            switch (name)
            {
                case "if":
                    if (args.Length != 3)
                        throw new CalcException("if expects a condition and two values");
                    var condition = Eval(args[0], locals);
                    return condition == Sym.True ? Eval(args[1], locals) : condition == Sym.False ? Eval(args[2], locals)
                        : throw new CalcException($"{condition} is neither true nor false");

                case "n":
                    var value = Eval(args[0], locals);
                    if (args.Length < 2)
                        return Approximate(value);
                    if (Eval(args[1], locals) is not Num { IsInteger: true } digits || digits.N < 1 || digits.N > 10000)
                        throw new CalcException("the number of digits must be between 1 and 10000");
                    return Digits(value, (int)digits.N);

                case "simplify": return Lists(Eval(args[0], locals), Algebra.Simplify);
                case "together": return Lists(Eval(args[0], locals), Algebra.Together);
                case "expand": return Lists(Eval(args[0], locals), Algebra.Expand);
                case "factor": return Lists(Eval(args[0], locals), v => v is Num { IsInteger: true } n && n.N > 1 ? Functions.Apply("factors", n) : Algebra.Factor(v));

                case "solve": return Solve(args, locals);

                case "diff":
                {
                    string x = args.Length > 1 ? Variable(args[1]) : OnlyVariable(Eval(args[0], locals));
                    var f = Eval(args[0], Hold(locals, x));
                    int times = args.Length > 2 && Eval(args[2], locals) is Num { IsInteger: true, Sign: > 0 } n && n.N <= 100 ? (int)n.N
                        : args.Length > 2 ? throw new CalcException("the number of derivatives must be between 1 and 100") : 1;
                    for (int i = 0; i < times; i++)
                        f = Algebra.Derive(f, x);
                    f = Lists(f, Algebra.Simplify);
                    return locals != null && locals.TryGetValue(x, out var at) && !(at is Sym) ? Algebra.Substitute(f, x, at) : f;
                }

                case "integrate":
                {
                    Expr[] range = args.Length == 2 && args[1] is Fn { Name: "list" } r ? r.Args : args.Skip(1).ToArray();
                    string x = range.Length > 0 ? Variable(range[0]) : OnlyVariable(Eval(args[0], locals));
                    var f = Eval(args[0], Hold(locals, x));
                    if (range.Length == 3)
                        return Algebra.Simplify(Algebra.Integrate(f, x, Eval(range[1], locals), Eval(range[2], locals)));
                    if (range.Length > 1)
                        throw new CalcException("integrate expects a formula and {x, from, to}");
                    return Algebra.Simplify(Algebra.Integrate(f, x));
                }

                case "limit":
                {
                    string x;
                    Expr to;
                    if (args.Length == 2 && args[1] is Fn { Name: "->" } rule) (x, to) = (Variable(rule.Args[0]), rule.Args[1]);
                    else if (args.Length == 3) (x, to) = (Variable(args[1]), args[2]);
                    else throw new CalcException("limit expects a formula and x -> 0");
                    var limit = Extras.Limit(Eval(args[0], Hold(locals, x)), x, Eval(to, locals), out bool approximate);
                    if (approximate) _note = "approximate";
                    return limit;
                }

                case "plot":
                {
                    Expr[] range = args.Length == 2 && args[1] is Fn { Name: "list" } r ? r.Args : args.Skip(1).ToArray();
                    string x = range.Length > 0 ? Variable(range[0]) : OnlyVariable(Eval(args[0], locals));
                    if (range.Length != 3 && range.Length > 1)
                        throw new CalcException("plot expects a formula and {x, from, to}");
                    double Limit(int i, double missing) => range.Length < 3 ? missing
                        : Numeric.TryEval(Eval(range[i], locals), out var v) && v.Imaginary == 0 ? v.Real : throw new CalcException("the limits must be numbers");
                    double from = Limit(1, -10), to = Limit(2, 10);
                    if (from >= to)
                        throw new CalcException("the first limit must be smaller");
                    var functions = Eval(args[0], Hold(locals, x));
                    _plot = Plot.Draw(functions is Fn { Name: "list" } l ? l.Args : new[] { functions }, x, from, to, ConsoleHelper.Width);
                    return functions;
                }

                case "taylor":
                {
                    if (args.Length != 4)
                        throw new CalcException("taylor expects a formula, the variable, the point and the degree");
                    string x = Variable(args[1]);
                    var f = Eval(args[0], Hold(locals, x));
                    var point = Eval(args[2], locals);
                    if (Eval(args[3], locals) is not Num { IsInteger: true, Sign: >= 0 } degree || degree.N > 30)
                        throw new CalcException("the degree must be between 0 and 30");
                    var terms = new List<Expr>();
                    var factorial = BigInteger.One;
                    for (int i = 0; i <= (int)degree.N; i++)
                    {
                        terms.Add(Make.Mul(Algebra.Substitute(f, x, point), new Num(1, factorial), Make.Pow(Make.Add(Make.Sub(new Sym(x), point), Num.Zero), new Num(i))));
                        f = Algebra.Derive(f, x);
                        factorial *= i + 1;
                    }
                    return Make.Add(terms);
                }

                default: // sum, product, table: f, {i, from, to, step}
                {
                    Expr[] range = args.Length == 2 && args[1] is Fn { Name: "list" } r ? r.Args : args.Skip(1).ToArray();
                    if (range.Length < 2 || range.Length > 4)
                        throw new CalcException($"{name} expects a formula and {{i, from, to}}");
                    string i = Variable(range[0]);
                    var limits = range.Skip(1).Select(v => Eval(v, locals) as Num ?? throw new CalcException($"the limits of {name} must be exact numbers")).ToList();
                    Num from = limits.Count == 1 ? Num.One : limits[0], to = limits.Count == 1 ? limits[0] : limits[1], step = limits.Count == 3 ? limits[2] : Num.One;
                    if (step.IsZero || ((to - from) / step).CompareTo(new Num(MaxSteps)) > 0)
                        throw new CalcException($"more than {MaxSteps} steps");
                    var parts = new List<Expr>();
                    for (var at = from; step.Sign > 0 ? at.CompareTo(to) <= 0 : at.CompareTo(to) >= 0; at += step)
                        parts.Add(Eval(args[0], Hold(locals, i, at)));
                    return name == "table" ? new Fn("list", parts.ToArray()) : name == "sum" ? Make.Add(parts) : Make.Mul(parts);
                }
            }
        }

        static Expr Lists(Expr e, Func<Expr, Expr> change) =>
            e is Fn { Name: "list" or "==" } l ? new Fn(l.Name, l.Args.Select(a => Lists(a, change)).ToArray()) : change(e);

        static string OnlyVariable(Expr e)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            Algebra.Variables(e, names);
            return names.Count == 1 ? names.Min : throw new CalcException(names.Count == 0 ? "there is no variable" : $"which variable, {string.Join(" or ", names)}?");
        }

        Expr Solve(Expr[] args, Dictionary<string, Expr> locals)
        {
            if (args[0] is Fn { Name: "list" } several)
            {
                string[] names = args.Length > 1 ? (args[1] is Fn { Name: "list" } l ? l.Args : args.Skip(1)).Select(Variable).ToArray() : null;
                foreach (string n in names ?? Array.Empty<string>())
                    locals = Hold(locals, n);
                var equations = several.Args.Select(a => Eval(a, locals)).ToArray();
                if (names == null)
                {
                    var all = new SortedSet<string>(StringComparer.Ordinal);
                    foreach (var e in equations)
                        Algebra.Variables(e, all);
                    names = all.ToArray();
                }
                return Algebra.SolveSystem(equations, names);
            }

            string x = args.Length > 1 ? Variable(args[1]) : OnlyVariable(Eval(args[0], locals));
            var equation = Eval(args[0], Hold(locals, x));
            if (equation == Sym.True)
                throw new CalcException($"true for every {x}");
            var solutions = equation == Sym.False ? new List<Expr>() : Algebra.Solve(equation, x, out bool approximate) is var found && approximate ? Searched(found, equation) : found;
            if (solutions.Count == 0)
                _note ??= "no solution";
            return new Fn("list", solutions.Select(s => (Expr)new Fn("->", new Sym(x), s)).ToArray());
        }

        List<Expr> Searched(List<Expr> found, Expr equation)
        {
            var e = equation is Fn { Name: "==" } q ? Make.Sub(q.Args[0], q.Args[1]) : equation;
            var names = new SortedSet<string>();
            Algebra.Variables(e, names);
            bool polynomial = names.Count == 1 && Algebra.Polynomial(e, names.Min) != null;
            _note = polynomial ? "approximate" : found.Count == 0 ? "no solution found between -100 and 100" : "approximate, searched between -100 and 100";
            return found;
        }

        // ---- decimals ---------------------------------------------------------------------------

        public static Expr Approximate(Expr e)
        {
            if (Numeric.TryEval(e, out var value))
                return new Real(value);
            return e is Fn f && f.Name != "^" ? Functions.Rebuild(f.Name, f.Args.Select(Approximate).ToArray()) : e;
        }

        /// <summary>With as many digits as wanted, for that everything is calculated with whole numbers.</summary>
        static Expr Digits(Expr e, int digits)
        {
            if (e is Fn { Name: "list" or "->" } l)
                return new Fn(l.Name, l.Args.Select(a => a is Sym && l.Name == "->" ? a : Digits(a, digits)).ToArray());
            return Precise.Eval(e, digits + 10);
        }

        static string WithDigits(Expr e, int digits)
        {
            if (e is Fn { Name: "list" } l)
                return "{" + string.Join(", ", l.Args.Select(a => WithDigits(a, digits))) + "}";
            if (e is Fn { Name: "->" } rule)
                return rule.Args[0] + " -> " + WithDigits(rule.Args[1], digits);
            var number = (Num)e;
            int whole = number.IsZero ? 1 : (int)Math.Floor(BigInteger.Log10(BigInteger.Abs(number.N)) - BigInteger.Log10(number.D));
            return number.ToDecimal(Math.Max(0, digits - whole - 1));
        }
    }

    /// <summary>Calculates with any number of digits: the values are whole numbers times 10^-n.</summary>
    static class Precise
    {
        public static Num Eval(Expr e, int digits)
        {
            var one = BigInteger.Pow(10, digits + 10);
            return new Num(Value(e, one), one);
        }

        static BigInteger Value(Expr e, BigInteger one)
        {
            switch (e)
            {
                case Num number: return number.N * one / number.D;
                case Sym { Name: "pi" }: return 4 * (4 * AtanInverse(5, one) - AtanInverse(239, one));
                case Sym { Name: "e" }: return Exp(one, one);
                case Fn { Name: "+" } sum: return sum.Args.Aggregate(BigInteger.Zero, (s, a) => s + Value(a, one));
                case Fn { Name: "*" } product: return product.Args.Aggregate(one, (p, a) => p * Value(a, one) / one);
                case Fn { Name: "^" } p:
                    var b = Value(p.Args[0], one);
                    if (p.Args[1] is Num { IsInteger: true } n && BigInteger.Abs(n.N) <= 100000)
                    {
                        var result = one;
                        for (int i = 0; i < (int)BigInteger.Abs(n.N); i++) result = result * b / one;
                        return n.Sign > 0 ? result : one * one / result;
                    }
                    if (p.Args[1] is Num q && q.D < 100 && b.Sign > 0 && BigInteger.Abs(q.N) < 100)
                    {
                        int d = (int)q.D, m = (int)BigInteger.Abs(q.N);
                        var root = NumberTheory.IntegerRoot(BigInteger.Pow(b, m) * BigInteger.Pow(one, d - 1) / (m > 1 ? BigInteger.Pow(one, m - 1) : 1), d);
                        return q.Sign > 0 ? root : one * one / root;
                    }
                    if (b.Sign > 0)
                        return Exp(Value(p.Args[1], one) * Ln(b, one) / one, one);
                    break;
                case Fn { Name: "ln" } ln:
                    var x = Value(ln.Args[0], one);
                    if (x.Sign > 0)
                        return Ln(x, one);
                    break;
                case Fn { Name: "sin" } sin: return Sine(Value(sin.Args[0], one), one);
                case Fn { Name: "cos" } cos: return Sine(Value(cos.Args[0], one) + Value(Sym.Pi, one) / 2, one);
                case Fn { Name: "tan" } tan:
                    var t = Value(tan.Args[0], one);
                    return Sine(t, one) * one / Sine(t + Value(Sym.Pi, one) / 2, one);
            }
            throw new CalcException($"{e} is not possible with this number of digits, only N({e})");
        }

        static BigInteger AtanInverse(int x, BigInteger one)
        {
            BigInteger term = one / x, sum = term;
            for (int n = 3; !term.IsZero; n += 2)
            {
                term /= -x * x;
                sum += term / n;
            }
            return sum;
        }

        static BigInteger Exp(BigInteger x, BigInteger one)
        {
            if (BigInteger.Abs(x) > one * 20000)
                throw new CalcException("the result is too large");
            const int Halves = 16; // exp(x) = exp(x/2^16)^(2^16), with a few more digits
            var fine = one * BigInteger.Pow(10, 12);
            var small = (x * BigInteger.Pow(10, 12)) >> Halves;
            BigInteger term = fine, sum = fine;
            for (int n = 1; !term.IsZero; n++)
            {
                term = term * small / fine / n;
                sum += term;
            }
            for (int i = 0; i < Halves; i++)
                sum = sum * sum / fine;
            return sum / BigInteger.Pow(10, 12);
        }

        static BigInteger Ln(BigInteger x, BigInteger one)
        {
            // Newton, the start has the precision of a double
            double start = BigInteger.Log(x) - BigInteger.Log(one);
            var y = new BigInteger(start * 1e15) * one / 1_000_000_000_000_000;
            for (int correct = 14; ; correct *= 2)
            {
                var exp = Exp(y, one);
                y += 2 * one * (x - exp) / (x + exp);
                if (correct > (int)BigInteger.Log10(one) + 5)
                    return y;
            }
        }

        static BigInteger Sine(BigInteger x, BigInteger one)
        {
            var turn = 2 * Value(Sym.Pi, one);
            x %= turn;
            BigInteger term = x, sum = x;
            for (int n = 2; !term.IsZero; n += 2)
            {
                term = -term * x / one * x / one / (n * (n + 1));
                sum += term;
            }
            return sum;
        }
    }
}
