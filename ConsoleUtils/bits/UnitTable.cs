using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace bits
{
    /// <summary>
    /// The units from the scripts. Each only knows its way to the base units, which are symbols like [m]. A quantity is a normal formula
    /// with these symbols: 5 km is 5000*[m], so the calculator can work with it like with everything else.
    /// </summary>
    public class UnitTable
    {
        public class Unit
        {
            public string[] Names;
            public string Formula;
            public bool HasPrefixes, IsData;
            public Expr Factor;    // one unit in base units
            public Expr Function;  // for units with an own zero: the base value for x
            public bool Resolving;
        }

        static readonly string[] Short = { "Q", "R", "Y", "Z", "E", "P", "T", "G", "M", "k", "h", "da", "d", "c", "m", "µ", "u", "n", "p", "f", "a", "z", "y", "r", "q" };
        static readonly string[] Long = { "quetta", "ronna", "yotta", "zetta", "exa", "peta", "tera", "giga", "mega", "kilo", "hecto", "deca", "deci", "centi", "milli", "micro", "micro", "nano", "pico", "femto", "atto", "zepto", "yocto", "ronto", "quecto" };
        static readonly int[] Powers = { 30, 27, 24, 21, 18, 15, 12, 9, 6, 3, 2, 1, -1, -2, -3, -6, -6, -9, -12, -15, -18, -21, -24, -27, -30 };

        readonly Dictionary<string, Unit> _units = new(StringComparer.Ordinal);
        readonly List<Unit> _order = new();

        public IEnumerable<string> Names => _units.Keys;
        public IEnumerable<Unit> All => _order;

        public static bool IsDefinition(string line) => line.StartsWith("unit ") || line.StartsWith("prefix ") || line.StartsWith("data ");

        /// <summary>unit mi, mile = 1609.344 m</summary>
        public Unit Add(string line)
        {
            int space = line.IndexOf(' '), equal = line.IndexOf('=');
            string kind = line.Substring(0, space);
            string[] names = equal < 0 ? Array.Empty<string>() : line.Substring(space, equal - space).Split(',').Select(n => n.Trim()).ToArray();
            string formula = equal < 0 ? "" : line.Substring(equal + 1).Trim();
            if (names.Length == 0 || formula.Length == 0 || names.Any(n => n.Length == 0 || !n.All(IsNameChar)))
                throw new CalcException("a unit is defined like this: unit mi, mile = 1609.344 m");
            var unit = new Unit { Names = names, Formula = formula, HasPrefixes = kind != "unit", IsData = kind == "data" };
            if (formula == "base")
                unit.Factor = new Sym("[" + names[0] + "]");
            foreach (string name in names)
                _units[name] = unit;
            _order.Add(unit);
            return unit;
        }

        public static bool IsNameChar(char c) => char.IsLetter(c) || c == '°' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.CurrencySymbol;

        /// <summary>km is the unit m and the factor 1000.</summary>
        public Unit Find(string name, out Num factor)
        {
            factor = Num.One;
            if (_units.TryGetValue(name, out var unit))
                return unit;
            for (int i = 0; i < Short.Length; i++)
                foreach (string prefix in new[] { Long[i], Short[i] })
                    if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal) && _units.TryGetValue(name.Substring(prefix.Length), out unit) && unit.HasPrefixes
                        && (prefix.Length <= 2 || name.Length - prefix.Length > 2))
                    {
                        factor = (Num)Make.Pow(new Num(10), new Num(Powers[i]));
                        return unit;
                    }
            // KiB, kibibyte, KB
            for (int i = 0; i < Units.Letters.Length; i++)
            {
                string letter = Units.Letters[i].ToString().ToUpperInvariant();
                foreach (string prefix in new[] { letter + "i", Units.Binary[i], i == 0 ? "K" : letter })
                    if (name.StartsWith(prefix, StringComparison.Ordinal) && _units.TryGetValue(name.Substring(prefix.Length), out unit) && unit.IsData)
                    {
                        factor = new Num(BigInteger.Pow(prefix.Length == 1 ? 1000 : 1024, i + 1));
                        return unit;
                    }
            }
            return null;
        }

        /// <summary>Calculates the formula of a unit when it is needed for the first time.</summary>
        public void Resolve(Unit unit, Func<string, Expr> calculate)
        {
            if (unit.Factor != null)
                return;
            if (unit.Resolving)
                throw new CalcException($"the unit {unit.Names[0]} is defined with itself");
            unit.Resolving = true;
            try
            {
                var value = calculate(unit.Formula);
                if (Algebra.Contains(value, "x"))
                {
                    unit.Function = value;
                    // for J/°C only the difference counts
                    value = Algebra.Expand(Make.Sub(Algebra.Substitute(value, "x", Num.One), Algebra.Substitute(value, "x", Num.Zero)));
                }
                var names = new SortedSet<string>(StringComparer.Ordinal);
                Algebra.Variables(value, names);
                if (names.Count > 0)
                    throw new CalcException($"unknown unit {names.Min} in the definition of {unit.Names[0]}");
                unit.Factor = value;
            }
            finally { unit.Resolving = false; }
        }

        // ---- quantities -------------------------------------------------------------------------

        public static bool IsBase(Expr e) => e is Sym s && s.Name[0] == '[';

        public static bool HasUnits(Expr e) => IsBase(e) || e is Fn f && f.Args.Any(HasUnits);

        /// <summary>The unit of a formula: [m]/[s] for 5000*x*[m]/[s]. Different units in a sum are an error.</summary>
        public static Expr Dimension(Expr e)
        {
            switch (e)
            {
                case Fn { Name: "*" } product: return Make.Mul(product.Args.Select(Dimension));
                case Fn { Name: "^" } power when HasUnits(power.Args[0]) && !HasUnits(power.Args[1]): return Make.Pow(Dimension(power.Args[0]), power.Args[1]);
                case Fn { Name: "+" } sum when HasUnits(e):
                    var first = Dimension(sum.Args[0]);
                    foreach (var term in sum.Args.Skip(1))
                        if (!Dimension(term).Same(first))
                            throw new CalcException($"{Name(first)} and {Name(Dimension(term))} can not be added");
                    return first;
                case Fn { Name: "abs" or "min" or "max" } f when HasUnits(e): return Dimension(f.Args[0]);
                case Fn f when HasUnits(e): throw new CalcException($"{f.Name} needs a number without a unit");
                default: return IsBase(e) ? e : Num.One;
            }
        }

        static string Name(Expr dimension) => dimension.IsOne ? "a number" : dimension.ToString();
    }
}
