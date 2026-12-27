using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace bits
{
    /// <summary>The part of the calculator for numbers with units and for dates.</summary>
    public partial class Calculator
    {
        public UnitTable Table { get; } = new();

        /// <summary>Loads the scripts, called before the first formula: numbers alone do not need them.</summary>
        public Action LoadScripts;

        static readonly Expr Second = new Sym("[s]"), DateMark = new Sym("[date]"), Bit = new Sym("[bit]");

        class TypedUnit
        {
            public string Text;
            public Expr Factor;
        }
        readonly List<TypedUnit> _typed = new();
        readonly HashSet<string> _names = new(); // names without a number in front
        int _algebra;
        bool _usedVariable;

        public Expr Parse(string text)
        {
            var load = LoadScripts;
            LoadScripts = null;
            load?.Invoke();
            return Parser.Parse(text, name => Table.Find(name, out _) != null);
        }

        // ---- values -----------------------------------------------------------------------------

        void CollectNames(Expr e)
        {
            if (e is Sym s)
                _names.Add(s.Name);
            else if (e is Fn f && f.Name is not ("unit" or "unit?"))
                foreach (var a in f.Args)
                    CollectNames(a);
        }

        UnitTable.Unit FindUnit(string name, out Num prefix)
        {
            var unit = Table.Find(name, out prefix) ?? throw new UnitException($"unknown unit {name}");
            Table.Resolve(unit, formula => AsUnits(new Calculator(this).Eval(Parser.Parse(formula, n => Table.Find(n, out _) != null), null)));
            return unit;
        }

        // for the formulas of units: the same units, but no variables
        Calculator(Calculator parent) { Table = parent.Table; }
        public Calculator() { }

        /// <summary>Names without a value become units: kg*m/s^2</summary>
        Expr AsUnits(Expr e)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            Algebra.Variables(e, names);
            foreach (string name in names)
                if (name != "x" && Table.Find(name, out _) != null)
                    e = Algebra.Substitute(e, name, Make.Mul(FindUnit(name, out var prefix).Factor, prefix));
            return e;
        }

        /// <summary>The value of a variable, or null if the name behind a number is a unit.</summary>
        Expr AsVariable(Fn unit, Dictionary<string, Expr> locals)
        {
            string name = ((Sym)unit.Args[0]).Name;
            if (locals != null && locals.TryGetValue(name, out var local))
                return local;
            if (_variables.TryGetValue(name, out var value))
                return value;
            return unit.Name == "unit?" && (_algebra > 0 || _names.Contains(name)) ? new Sym(name) : null;
        }

        static string UnitText(Expr e) => e is not Fn f ? e.ToString() : f.Name is "unit" or "unit?" ? f.Args[0].ToString()
            : UnitText(f.Args[0]) + f.Name + UnitText(f.Args[1]);

        Expr EvalUnit(Expr e, Dictionary<string, Expr> locals)
        {
            if (e is Fn { Name: "unit" or "unit?" } u)
            {
                if (AsVariable(u, locals) is { } value)
                {
                    _usedVariable = true;
                    return value;
                }
                return Make.Mul(FindUnit(((Sym)u.Args[0]).Name, out var prefix).Factor, prefix);
            }
            if (e is not Fn f)
                return e;
            var a = f.Args.Select(p => EvalUnit(p, locals)).ToArray();
            return f.Name == "*" ? Make.Mul(a) : f.Name == "/" ? Make.Div(a[0], a[1]) : Make.Pow(a[0], a[1]);
        }

        Expr Quantity(Expr number, Expr chain, Dictionary<string, Expr> locals)
        {
            var value = Eval(number, locals);
            if (chain is Fn { Name: "unit" or "unit?" } u && AsVariable(u, locals) == null)
            {
                var unit = FindUnit(((Sym)u.Args[0]).Name, out var prefix);
                if (unit.Function != null) // 20 °C
                    return Algebra.Expand(Algebra.Substitute(unit.Function, "x", Make.Mul(value, prefix)));
            }
            _usedVariable = false;
            var factor = EvalUnit(chain, locals);
            if (UnitTable.HasUnits(factor) && !_usedVariable)
                _typed.Add(new TypedUnit { Text = UnitText(chain), Factor = factor });
            return Make.Mul(value, factor);
        }

        // ---- output -----------------------------------------------------------------------------

        // the names for results, if no unit of this kind was typed
        static readonly string[] Preferred = { "N", "Pa", "J", "W", "V", "C", "Ω", "F", "H", "T", "Hz", "B", "m", "g", "s", "K", "A", "mol", "cd" };

        static Expr Coefficient(Expr value, Expr dimension) => Algebra.Expand(Make.Div(value, dimension));

        static string NumberText(Expr c, ref bool approximate)
        {
            if (c is Num n && n.Decimals() is >= 0 and <= 12 and var d)
                return n.ToDecimal(d);
            if (Numeric.TryEval(c, out var v))
            {
                approximate = true;
                return new Real(v).ToString();
            }
            return c is Fn { Name: "+" } ? "(" + c + ")" : c.ToString();
        }

        /// <summary>The value with the unit that was typed for this kind, otherwise with one that fits.</summary>
        string Format(Expr e, ref bool approximate)
        {
            if (e is Fn { Name: "list" } list)
            {
                var parts = new List<string>();
                foreach (var a in list.Args)
                    parts.Add(Format(a, ref approximate));
                return "{" + string.Join(", ", parts) + "}";
            }
            if (e is Fn { Name: "->" } rule)
                return rule.Args[0] + " -> " + Format(rule.Args[1], ref approximate);
            if (AsDate(e) is { } date)
                return DateText(date);
            if (!UnitTable.HasUnits(e))
                return e.ToString();

            var dimension = UnitTable.Dimension(e);
            var c = Coefficient(e, dimension);
            foreach (var typed in _typed)
            {
                var ratio = Coefficient(dimension, typed.Factor);
                if (!UnitTable.HasUnits(ratio))
                    return NumberText(Make.Mul(c, ratio), ref approximate) + " " + typed.Text;
            }

            Numeric.TryEval(c, out var size);
            double amount = Math.Abs(size.Real);
            if (dimension.Same(Second) && c is Num t && (t.N % 86400).IsZero && t.IsInteger && !t.IsZero)
                return NumberText(t / new Num(86400), ref approximate) + (BigInteger.Abs(t.N) == 86400 ? " day" : " days");
            foreach (string name in Preferred)
            {
                if (Table.Find(name, out _) == null)
                    continue;
                var unit = FindUnit(name, out _);
                var ratio = Coefficient(dimension, unit.Factor);
                if (UnitTable.HasUnits(ratio))
                    continue;
                Numeric.TryEval(ratio, out var r);
                amount *= r.Real;
                string prefix = "";
                Num factor = Num.One;
                if (amount > 0 && name is not ("K" or "B"))
                    foreach (var (p, power) in new[] { ("T", 12), ("G", 9), ("M", 6), ("k", 3), ("", 0), ("m", -3), ("µ", -6), ("n", -9), ("p", -12) })
                        if (amount >= Math.Pow(10, power) * (1 - 1e-12) && !(power > 0 && name is "s") && !(power > 3 && name is "m" or "g" && power > 3))
                        {
                            (prefix, factor) = (p, (Num)Make.Pow(new Num(10), new Num(-power)));
                            break;
                        }
                return NumberText(Make.Mul(c, ratio, factor), ref approximate) + " " + prefix + name;
            }

            // 100 km / 5 h = 20 km/h
            foreach (var above in _typed)
                foreach (var below in _typed)
                    if (above.Text.All(char.IsLetter) && below.Text.All(char.IsLetter) && Coefficient(dimension, Make.Div(above.Factor, below.Factor)) is var pair && !UnitTable.HasUnits(pair))
                        return NumberText(Make.Mul(c, pair), ref approximate) + " " + above.Text + "/" + below.Text;

            // a combination like m/s, for the mass with kg
            var gram = new Sym("[g]");
            var shown = Algebra.Substitute(dimension, "[g]", new Sym("[kg]"));
            var kilos = Coefficient(Algebra.Substitute(dimension, "[g]", Make.Mul(new Num(1000), gram)), dimension);
            return NumberText(Make.Div(c, kilos), ref approximate) + " " + shown;
        }

        /// <summary>5 km in mi. The text gets the result, the number stands alone.</summary>
        Expr Convert(Expr value, Expr chain)
        {
            string name = UnitText(chain);
            var unknown = new SortedSet<string>(StringComparer.Ordinal);
            Algebra.Variables(value, unknown);
            if (unknown.Count > 0)
                throw new UnitException($"unknown unit or variable {unknown.Min}");
            var unit = chain is Fn { Name: "unit" or "unit?" } u ? FindUnit(((Sym)u.Args[0]).Name, out var prefix) : null;
            var factor = EvalUnit(chain, new Dictionary<string, Expr>());
            if (!value.IsZero && !UnitTable.Dimension(value).Same(UnitTable.Dimension(factor)))
                throw new UnitException(UnitTable.HasUnits(value) ? $"{UnitTable.Dimension(value)} can not be converted into {name}" : $"the number has no unit, it can not be converted into {name}");
            if (unit?.Function == null)
                return Coefficient(value, factor);
            FindUnit(((Sym)((Fn)chain).Args[0]).Name, out var p);
            var solution = Algebra.Solve(new Fn("==", unit.Function, value), "x", out _).FirstOrDefault() ?? throw new UnitException($"no value in {name}");
            return Algebra.Expand(Make.Div(solution, p));
        }

        /// <summary>Prepares everything for the output that is more than a formula.</summary>
        void Describe(Result result)
        {
            var value = result.Value;
            if (value is Str || HasDate(value) || UnitTable.HasUnits(value))
            {
                bool approximate = false;
                result.Text = Format(value, ref approximate);
                result.IsApproximate = approximate;
                if (AsDate(value) is { } date)
                    result.Date = date;
                else if (!(value is Fn { Name: "list" or "->" }) && UnitTable.HasUnits(value))
                {
                    var dimension = UnitTable.Dimension(value);
                    var c = Coefficient(value, dimension);
                    if (dimension.Same(Bit) && c is Num bits)
                    {
                        result.InBits = _typed.Count > 0 && _typed.All(t => t.Text.ToLowerInvariant().EndsWith("bit") || t.Text.EndsWith('b') || !UnitTable.Dimension(t.Factor).Same(Bit));
                        result.Number = result.InBits == true ? bits : bits / new Num(8);
                        if (result.InBits == false)
                        {
                            result.IsApproximate = result.Number is Num n && n.Decimals() < 0;
                            bool a = false;
                            result.Text = NumberText(result.Number, ref a) + " B";
                        }
                    }
                    else if (dimension.Same(Second) && c is Num seconds)
                        result.Remark = Duration(seconds);
                }
            }
        }

        // 16000 s = 4 h 26 min 40 s
        static string Duration(Num seconds)
        {
            var all = seconds.Sign < 0 ? seconds * Num.MinusOne : seconds;
            if (all.CompareTo(new Num(60)) < 0)
                return null;
            var whole = all.Floor();
            var parts = new List<string>();
            foreach (var (name, length) in new[] { ("d", 86400), ("h", 3600), ("min", 60) })
                if (whole / length is { IsZero: false } count)
                {
                    parts.Add(count + " " + name);
                    whole %= length;
                }
            var rest = new Num(whole) + all - new Num(all.Floor());
            if (!rest.IsZero)
                parts.Add(rest.ToDecimal(3) + " s");
            return parts.Count < 2 ? null : (seconds.Sign < 0 ? "-(" : "") + string.Join(" ", parts) + (seconds.Sign < 0 ? ")" : "");
        }

        // ---- dates: [date] + seconds since 1970 -----------------------------------------------------

        static Expr FromSeconds(Expr seconds) => Make.Add(DateMark, Make.Mul(seconds, Second));
        static Expr FromDate(DateTime d) => FromSeconds(new Num((d.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond));

        static bool HasDate(Expr e) => e.Same(DateMark) || e is Fn f && f.Args.Any(HasDate);

        static DateTime? AsDate(Expr e)
        {
            if (!HasDate(e) || e is Fn { Name: "list" or "->" })
                return null;
            var seconds = Coefficient(Make.Sub(e, DateMark), Second);
            if (seconds is not Num n)
                throw new CalcException("with a date only a time can be added or subtracted");
            var ticks = (n * new Num(TimeSpan.TicksPerSecond)).Floor() + DateTime.UnixEpoch.Ticks;
            if (ticks < 0 || ticks > DateTime.MaxValue.Ticks)
                throw new CalcException("the date is out of range");
            return new DateTime((long)ticks);
        }

        static string DateText(DateTime d) => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        /// <summary>2026-01-31 + 1 month is the last day of February, not 30.4 days later.</summary>
        Expr AddMonths(Expr left, Expr right, int sign)
        {
            if (right is not Fn { Name: "quantity" } q || q.Args[1] is not Fn { Name: "unit" } u || ((Sym)u.Args[0]).Name is var name && name is not ("month" or "months" or "year" or "years" or "yr"))
                return null;
            if (!HasDate(left) || AsDate(left) is not { } date || Eval(q.Args[0], null) is not Num { IsInteger: true } count || BigInteger.Abs(count.N) > 10000)
                return null;
            try { return FromDate(date.AddMonths(sign * (int)count.N * (name.StartsWith('m') ? 1 : 12))); }
            catch (ArgumentOutOfRangeException) { throw new CalcException("the date is out of range"); }
        }

        /// <summary>abs, min, max and comparisons with units.</summary>
        public static int Order(Expr a, Expr b)
        {
            var difference = Make.Sub(a, b);
            if (difference.IsZero)
                return 0;
            return Numeric.TryEval(Coefficient(difference, UnitTable.Dimension(difference)), out var v) && v.Imaginary == 0
                ? Math.Sign(v.Real) : throw new CalcException("these values can not be compared");
        }
    }
}
