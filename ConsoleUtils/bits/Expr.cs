using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace bits
{
    /// <summary>A mistake with a unit, the input was meant as a formula for sure.</summary>
    public class UnitException : CalcException
    {
        public UnitException(string message) : base(message) { }
    }

    /// <summary>Something that can not be calculated, the message is for the user.</summary>
    public class CalcException : Exception
    {
        public CalcException(string message) : base(message) { }
    }

    /// <summary>A formula. The classes never change after they were made.</summary>
    public abstract class Expr
    {
        string _text;
        /// <summary>The formula as text. Equal formulas have equal texts, so it is also used to compare.</summary>
        public override string ToString() => _text ??= Printer.Print(this);
        public bool Same(Expr other) => ToString() == other.ToString();

        public bool IsZero => this is Num { N.IsZero: true };
        public bool IsOne => this is Num n && n.N.IsOne && n.D.IsOne;
    }

    /// <summary>An exact number, a fraction in lowest terms.</summary>
    public sealed class Num : Expr
    {
        public readonly BigInteger N, D;
        public static readonly Num Zero = new Num(0), One = new Num(1), MinusOne = new Num(-1), Half = new Num(1, 2);

        public Num(BigInteger n) { N = n; D = BigInteger.One; }

        public Num(BigInteger n, BigInteger d)
        {
            if (d.IsZero)
                throw new CalcException("division by zero");
            var gcd = BigInteger.GreatestCommonDivisor(n, d);
            if (d.Sign < 0)
                gcd = -gcd;
            N = n / gcd;
            D = d / gcd;
        }

        public bool IsInteger => D.IsOne;
        public int Sign => N.Sign;

        public static Num operator +(Num a, Num b) => new Num(a.N * b.D + b.N * a.D, a.D * b.D);
        public static Num operator -(Num a, Num b) => new Num(a.N * b.D - b.N * a.D, a.D * b.D);
        public static Num operator *(Num a, Num b) => new Num(a.N * b.N, a.D * b.D);
        public static Num operator /(Num a, Num b) => new Num(a.N * b.D, a.D * b.N);
        public int CompareTo(Num b) => (N * b.D).CompareTo(b.N * D);

        public BigInteger Floor() => N.Sign >= 0 || D.IsOne ? N / D : -((-N + D - 1) / D);

        public double ToDouble()
        {
            // numerator and denominator can be too large for a double, the fraction not
            int shift = (int)Math.Max(N.GetBitLength(), D.GetBitLength()) - 1000;
            if (shift <= 0)
                return (double)N / (double)D;
            var n = N >> shift;
            var d = D >> shift;
            return d.IsZero ? (N.Sign > 0 ? double.PositiveInfinity : double.NegativeInfinity) : (double)n / (double)d;
        }

        /// <summary>The number of decimals if it can be written without an endless fraction, otherwise -1.</summary>
        public int Decimals()
        {
            var d = D;
            int twos = 0, fives = 0;
            while (d.IsEven) { d >>= 1; twos++; }
            while ((d % 5).IsZero) { d /= 5; fives++; }
            return d.IsOne ? Math.Max(twos, fives) : -1;
        }

        /// <summary>With a fixed number of decimals, rounded, without zeros at the end.</summary>
        public string ToDecimal(int decimals)
        {
            var scaled = BigInteger.Abs(N) * BigInteger.Pow(10, decimals) * 2 + D;
            string digits = (scaled / (D * 2)).ToString().PadLeft(decimals + 1, '0');
            string whole = digits.Substring(0, digits.Length - decimals), fraction = digits.Substring(digits.Length - decimals).TrimEnd('0');
            string text = whole + (fraction.Length > 0 ? "." + fraction : "");
            return N.Sign < 0 && text != "0" ? "-" + text : text;
        }
    }

    /// <summary>A number that is only approximately known.</summary>
    public sealed class Real : Expr
    {
        public readonly Complex Value;
        public Real(Complex value)
        {
            if (Complex.IsNaN(value) || Complex.IsInfinity(value))
                throw new CalcException("the result is not a number or too large");
            // calculating with complex numbers leaves tiny rests
            double size = Complex.Abs(value);
            Value = new Complex(Math.Abs(value.Real) < size * 1e-14 ? 0 : value.Real, Math.Abs(value.Imaginary) < size * 1e-14 ? 0 : value.Imaginary);
        }
    }

    public sealed class Sym : Expr
    {
        public readonly string Name;
        public Sym(string name) { Name = name; }
        public static readonly Sym Pi = new Sym("pi"), E = new Sym("e"), I = new Sym("i"), True = new Sym("true"), False = new Sym("false");
    }

    /// <summary>Text or bytes, for checksums.</summary>
    public sealed class Str : Expr
    {
        public readonly byte[] Data;
        public readonly bool IsHex; // the bytes are the result
        public Str(byte[] data, bool isHex = false) { Data = data; IsHex = isHex; }
    }

    /// <summary>A function or an operator with its arguments.</summary>
    public sealed class Fn : Expr
    {
        public readonly string Name;
        public readonly Expr[] Args;
        public Fn(string name, params Expr[] args) { Name = name; Args = args; }
    }

    /// <summary>Puts formulas together and brings them into one form: like terms collected, numbers calculated, everything sorted.</summary>
    public static class Make
    {
        const int MaxBits = 1_000_000;

        public static Expr Number(BigInteger n) => new Num(n);
        public static Expr Neg(Expr a) => Mul(Num.MinusOne, a);
        public static Expr Sub(Expr a, Expr b) => Add(a, Neg(b));
        public static Expr Div(Expr a, Expr b) => Mul(a, Pow(b, Num.MinusOne));
        public static Expr Sqrt(Expr a) => Pow(a, Num.Half);

        // ---- sums -------------------------------------------------------------------------------

        public static Expr Add(params Expr[] terms) => Add((IEnumerable<Expr>)terms);

        public static Expr Add(IEnumerable<Expr> terms)
        {
            var number = Num.Zero;
            Complex? real = null;
            var index = new Dictionary<string, int>();
            var rests = new List<Expr>();
            var factors = new List<Expr>();

            void Collect(Expr term)
            {
                if (term is Fn { Name: "+" } sum)
                    foreach (var t in sum.Args)
                        Collect(t);
                else if (term is Num n)
                    number += n;
                else if (term is Real r)
                    real = (real ?? 0) + r.Value;
                else
                {
                    (Expr factor, Expr rest) = SplitFactor(term);
                    string key = rest.ToString();
                    if (index.TryGetValue(key, out int i))
                        factors[i] = factor is Num a && factors[i] is Num b ? a + b : new Real(Numeric.Eval(factor) + Numeric.Eval(factors[i]));
                    else
                    {
                        index[key] = rests.Count;
                        rests.Add(rest);
                        factors.Add(factor);
                    }
                }
            }
            foreach (var term in terms)
                Collect(term);

            var result = new List<Expr>();
            for (int i = 0; i < rests.Count; i++)
                if (!factors[i].IsZero)
                    result.Add(factors[i].IsOne ? rests[i] : Mul(factors[i], rests[i]));
            result.Sort(CompareTerms);
            if (real != null)
                result.Add(new Real(real.Value + number.ToDouble()));
            else if (!number.IsZero)
                result.Insert(result.Count == 1 && IsComplex(result[0], out _, out _) ? 0 : result.Count, number); // 3 + 2*i
            return result.Count == 0 ? Num.Zero : result.Count == 1 ? result[0] : new Fn("+", result.ToArray());
        }

        /// <summary>3*x*y is 3 and x*y.</summary>
        static (Expr, Expr) SplitFactor(Expr term)
        {
            if (term is Fn { Name: "*" } product && product.Args[0] is Num or Real)
            {
                var p = (Fn)term;
                return (p.Args[0], p.Args.Length == 2 ? p.Args[1] : new Fn("*", p.Args.Skip(1).ToArray()));
            }
            return (Num.One, term);
        }

        // highest power first, then by name
        static int CompareTerms(Expr a, Expr b)
        {
            int c = Degree(b).CompareTo(Degree(a));
            return c != 0 ? c : string.CompareOrdinal(SplitFactor(a).Item2.ToString(), SplitFactor(b).Item2.ToString());
        }

        static double Degree(Expr e)
        {
            switch (e)
            {
                case Sym s: return s == Sym.Pi || s == Sym.E || s == Sym.I ? 0 : 1;
                case Fn { Name: "*" } product: return product.Args.Sum(Degree);
                case Fn { Name: "^" } power: return power.Args[1] is Num n ? Degree(power.Args[0]) * n.ToDouble() : 0;
                case Fn { Name: "+" } sum: return sum.Args.Max(Degree);
                default: return 0;
            }
        }

        // ---- complex numbers: a + b*i ------------------------------------------------------------

        static bool IsComplex(Expr e, out Num re, out Num im)
        {
            re = im = Num.Zero;
            if (e is Num n) { re = n; return true; }
            if (e == Sym.I) { im = Num.One; return true; }
            if (e is Fn { Name: "*" } p && p.Args.Length == 2 && p.Args[0] is Num factor && p.Args[1] == Sym.I) { im = factor; return true; }
            return e is Fn { Name: "+" } s && s.Args.Length == 2 && (IsComplex(s.Args[0], out re, out var a) & IsComplex(s.Args[1], out var b, out im))
                && a.IsZero && b.IsZero;
        }

        static Expr FromComplex(Num re, Num im) => Add(re, im.IsZero ? im : im.IsOne ? Sym.I : new Fn("*", im, Sym.I));

        // ---- products ---------------------------------------------------------------------------

        public static Expr Mul(params Expr[] factors) => Mul((IEnumerable<Expr>)factors);

        public static Expr Mul(IEnumerable<Expr> factors)
        {
            var number = Num.One;
            Complex? real = null;
            var index = new Dictionary<string, int>();
            var bases = new List<Expr>();
            var exponents = new List<Expr>();

            Num re = Num.One, im = Num.Zero;

            void Collect(Expr factor)
            {
                if (factor is not Num && IsComplex(factor, out var c, out var d))
                    (re, im) = (re * c - im * d, re * d + im * c);
                else if (factor is Fn { Name: "*" } product)
                    foreach (var f in product.Args)
                        Collect(f);
                else if (factor is Num n)
                    number *= n;
                else if (factor is Real r)
                    real = (real ?? 1) * r.Value;
                else
                {
                    var power = factor as Fn;
                    bool isPower = power?.Name == "^";
                    Expr @base = isPower ? power.Args[0] : factor, exponent = isPower ? power.Args[1] : Num.One;
                    // sqrt(2)*sqrt(6) = sqrt(12)
                    string key = isPower && @base is Num && exponent is Num ? "^" + exponent : @base.ToString();
                    if (!index.TryGetValue(key, out int i))
                    {
                        index[key] = bases.Count;
                        bases.Add(@base);
                        exponents.Add(exponent);
                    }
                    else if (key[0] == '^')
                        bases[i] = (Num)bases[i] * (Num)@base;
                    else
                        exponents[i] = Add(exponents[i], exponent);
                }
            }
            foreach (var factor in factors)
                Collect(factor);

            if (number.IsZero)
                return Num.Zero;
            var result = new List<Expr>();
            if (!im.IsZero)
            {
                if (bases.Count == 0 && real == null)
                    return re.IsZero && (number * im).IsOne ? Sym.I : re.IsZero ? new Fn("*", number * im, Sym.I) : FromComplex(re * number, im * number);
                if (real != null)
                    real *= new Complex(re.ToDouble(), im.ToDouble());
                else if (re.IsZero)
                {
                    number *= im;
                    result.Add(Sym.I);
                }
                else
                    result.Add(FromComplex(re, im));
            }
            else
                number *= re;
            bool again = false;
            for (int i = 0; i < bases.Count; i++)
            {
                var power = Pow(bases[i], exponents[i]);
                if (power is Num n)
                    number *= n;
                else if (power is Real r)
                    real = (real ?? 1) * r.Value;
                else
                {
                    again |= power is Fn { Name: "*" };
                    result.Add(power);
                }
            }
            if (again) // a power became a product, e.g. sqrt(12) = 2*sqrt(3)
                return Mul(result.Prepend(real != null ? new Real(real.Value * number.ToDouble()) : number));

            if (real == null && number.IsOne && result.Count == 1)
                return result[0];
            result.Sort((a, b) => string.CompareOrdinal(SortKey(a), SortKey(b)));
            Expr first = real != null ? new Real(real.Value * number.ToDouble()) : number;
            if (result.Count == 0)
                return first;
            if (first is Real { Value: var v } && v == Complex.Zero)
                return Num.Zero;
            if (first is Num && first.Same(Num.MinusOne) && result.Count == 1 && result[0] is Fn { Name: "+" } sum)
                return Add(sum.Args.Select(Neg)); // -(a + b) = -a - b
            if (!first.IsOne)
                result.Insert(0, first);
            return result.Count == 1 ? result[0] : new Fn("*", result.ToArray());
        }

        // roots, constants, variables, functions, sums
        static string SortKey(Expr e)
        {
            var b = e is Fn { Name: "^" } p ? p.Args[0] : e;
            string group = b is Num ? "0" : b == Sym.Pi || b == Sym.E || b == Sym.I ? "1" : b is Sym ? "2" : b is Fn { Name: "+" } ? "4" : "3";
            return group + b;
        }

        // ---- powers -----------------------------------------------------------------------------

        public static Expr Pow(Expr b, Expr exponent)
        {
            if (exponent.IsZero)
                return b.IsZero ? throw new CalcException("0^0 is not defined") : Num.One;
            if (exponent.IsOne)
                return b;
            if (b.IsOne)
                return b;
            if (b.IsZero && exponent is Num z)
                return z.Sign > 0 ? b : throw new CalcException("division by zero");
            if (b is Real && Numeric.TryEval(exponent, out _) || exponent is Real && Numeric.TryEval(b, out _))
                return new Real(Numeric.Power(Numeric.Eval(b), exponent));

            if (exponent is Num n)
            {
                if (b is Num x)
                    return n.IsInteger ? PowInteger(x, n.N) : Root(x, n);
                if (n.IsInteger)
                {
                    if (b == Sym.I)
                    {
                        int rest = (int)(((n.N % 4) + 4) % 4);
                        return rest == 0 ? Num.One : rest == 1 ? Sym.I : rest == 2 ? Num.MinusOne : Neg(Sym.I);
                    }
                    if (IsComplex(b, out var re, out var im) && BigInteger.Abs(n.N) <= 1000)
                    {
                        if (n.Sign < 0) // 1/(a + b*i) = (a - b*i)/(a^2 + b^2)
                            return Pow(FromComplex(re / (re * re + im * im), Num.Zero - im / (re * re + im * im)), new Num(-n.N));
                        Expr all = Num.One;
                        for (int i = 0; i < (int)n.N; i++)
                            all = Mul(all, b);
                        return all;
                    }
                    if (b is Fn { Name: "*" } product)
                        return Mul(product.Args.Select(f => Pow(f, n)));
                    if (b is Fn { Name: "^" } power)
                        return Pow(power.Args[0], Mul(power.Args[1], n));
                }
                else if (b is Fn { Name: "*" } product && product.Args.Any(IsPositive))
                    return Mul(product.Args.Where(IsPositive).Select(f => Pow(f, n)).Append(Pow(Mul(product.Args.Where(f => !IsPositive(f))), n))); // sqrt(4*x) = 2*sqrt(x)
                else if (b is Fn { Name: "^" } inner && UnitTable.IsBase(inner.Args[0]))
                    return Pow(inner.Args[0], Mul(inner.Args[1], n)); // sqrt(m^2) = m
            }
            if (b == Sym.E)
            {
                if (exponent is Fn { Name: "ln" } ln)
                    return ln.Args[0];
                if (exponent is Fn { Name: "*" } p && p.Args.Length == 2 && p.Args[0] is Num && p.Args[1] is Fn { Name: "ln" } ln2)
                    return Pow(ln2.Args[0], p.Args[0]);
            }
            return new Fn("^", b, exponent);
        }

        static bool IsPositive(Expr e) => e is Num { Sign: > 0 } || UnitTable.IsBase(e) || e is Fn { Name: "^" } p && UnitTable.IsBase(p.Args[0]);

        static Num PowInteger(Num x, BigInteger n)
        {
            var size = BigInteger.Abs(n);
            if (!(BigInteger.Abs(x.N).IsOne && x.D.IsOne) && size * Math.Max(x.N.GetBitLength(), x.D.GetBitLength()) > MaxBits)
                throw new CalcException("the result is too large");
            int e = size > int.MaxValue ? (int)(size % 2) + 2 : (int)size; // only for 1 and -1
            return n.Sign > 0 ? new Num(BigInteger.Pow(x.N, e), BigInteger.Pow(x.D, e)) : new Num(BigInteger.Pow(x.D, e), BigInteger.Pow(x.N, e));
        }

        /// <summary>sqrt(8) = 2*sqrt(2), 8^(2/3) = 4, sqrt(-4) = 2*i</summary>
        static Expr Root(Num x, Num exponent)
        {
            if (x.Sign < 0)
            {
                if (exponent.D == 2)
                    return Mul(Pow(Sym.I, new Num(exponent.N)), Pow(new Num(-x.N, x.D), exponent));
                if (exponent.D.IsEven)
                    return new Fn("^", x, exponent);
                return Mul(exponent.N.IsEven ? Num.One : Num.MinusOne, Pow(new Num(-x.N, x.D), exponent)); // the real root
            }
            if (!x.D.IsOne)
                return Mul(Pow(new Num(x.N), exponent), Pow(new Num(x.D), exponent * Num.MinusOne));

            var whole = exponent.Floor();
            if (!whole.IsZero)
                return Mul(PowInteger(x, whole), Pow(x, exponent - new Num(whole))); // so that the rest is between 0 and 1
            if (exponent.D > 1000 || x.N.GetBitLength() * (long)exponent.N > 20000)
                return new Fn("^", x, exponent);

            int root = (int)exponent.D;
            var inside = BigInteger.Pow(x.N, (int)exponent.N);
            var outside = BigInteger.One;
            var exact = NumberTheory.IntegerRoot(inside, root);
            if (BigInteger.Pow(exact, root) == inside)
                return new Num(exact);
            for (int p = 2; p < 2000; p++)
            {
                var power = BigInteger.Pow(p, root);
                if (power > inside)
                    break;
                while ((inside % power).IsZero)
                {
                    inside /= power;
                    outside *= p;
                }
            }
            if (outside.IsOne && !exponent.N.IsOne)
                return new Fn("^", x, exponent);
            return outside.IsOne ? new Fn("^", new Num(inside), exponent) : Mul(new Num(outside), Pow(new Num(inside), new Num(1, root)));
        }
    }

    /// <summary>Writes formulas like they are typed: 3*x^2 - x/2 + sqrt(2)</summary>
    static class Printer
    {
        // 1 sum, 2 product, 3 power, 4 everything that needs no brackets
        static int Level(Expr e)
        {
            switch (e)
            {
                case Num n: return n.Sign < 0 ? 1 : n.IsInteger ? 4 : 2;
                case Real r: return r.Value.Imaginary != 0 || r.Value.Real < 0 || r.ToString().Contains('e') ? 1 : 4;
                case Fn { Name: "+" }: return 1;
                case Fn { Name: "*" }: return 2;
                case Fn { Name: "^" } p: return p.Args[1].Same(Num.Half) ? 4 : p.Args[1] is Num { Sign: < 0 } ? 2 : 3;
                case Fn { Name: "==" or "->" or "<" or ">" or "<=" or ">=" or "!=" }: return 0;
                default: return 4;
            }
        }

        static string Wrap(Expr e, int level) => Level(e) < level ? "(" + e + ")" : e.ToString();

        public static string Print(Expr e)
        {
            switch (e)
            {
                case Num n: return n.IsInteger ? n.N.ToString() : n.N + "/" + n.D;
                case Real r: return Print(r.Value);
                case Sym s: return s.Name.Trim('[', ']');
                case Str t: return t.IsHex ? Convert.ToHexStringLower(t.Data) : "\"" + Encoding.UTF8.GetString(t.Data) + "\"";
                case Fn f:
                    switch (f.Name)
                    {
                        case "+": return Sum(f);
                        case "*": return Product(f);
                        case "^":
                            if (f.Args[1].Same(Num.Half))
                                return "sqrt(" + f.Args[0] + ")";
                            if (f.Args[1] is Num { Sign: < 0 })
                                return Product(f);
                            return Wrap(f.Args[0], 4) + "^" + Wrap(f.Args[1], 4);
                        case "list": return "{" + string.Join(", ", (object[])f.Args) + "}";
                        case "==": case "->": case "<": case ">": case "<=": case ">=": case "!=":
                            return Wrap(f.Args[0], 1) + " " + f.Name + " " + Wrap(f.Args[1], 1);
                        default: return f.Name + "(" + string.Join(", ", (object[])f.Args) + ")";
                    }
                default: return "?";
            }
        }

        static string Print(Complex c)
        {
            if (c.Imaginary == 0)
                return Print(c.Real);
            string imaginary = Math.Abs(c.Imaginary) == 1 ? "i" : Print(Math.Abs(c.Imaginary)) + "*i";
            return c.Real == 0 ? (c.Imaginary < 0 ? "-" : "") + imaginary : Print(c.Real) + (c.Imaginary < 0 ? " - " : " + ") + imaginary;
        }

        public static string Print(double d) => d.ToString("G15", CultureInfo.InvariantCulture).Replace("E+", "e").Replace("E", "e");

        static string Sum(Fn f)
        {
            var text = new StringBuilder();
            foreach (var term in f.Args)
            {
                string t = term.ToString();
                if (text.Length == 0)
                    text.Append(t);
                else if (t.StartsWith('-'))
                    text.Append(" - ").Append(t, 1, t.Length - 1);
                else
                    text.Append(" + ").Append(t);
            }
            return text.ToString();
        }

        static string Product(Fn f)
        {
            var above = new List<string>();
            var below = new List<string>();
            string sign = "";
            foreach (var factor in f.Name == "*" ? f.Args : new Expr[] { f })
            {
                if (factor is Num n)
                {
                    if (n.Sign < 0)
                        sign = "-";
                    if (!BigInteger.Abs(n.N).IsOne)
                        above.Add(BigInteger.Abs(n.N).ToString());
                    if (!n.D.IsOne)
                        below.Add(n.D.ToString());
                }
                else if (factor is Fn { Name: "^" } p && p.Args[1] is Num { Sign: < 0 } exponent)
                    below.Add(Wrap(Make.Pow(p.Args[0], exponent * Num.MinusOne), 3));
                else
                    above.Add(Wrap(factor, 3));
            }
            string text = sign + (above.Count == 0 ? "1" : string.Join("*", above));
            return below.Count == 0 ? text : text + "/" + (below.Count == 1 ? below[0] : "(" + string.Join("*", below) + ")");
        }
    }

    /// <summary>Calculates with doubles.</summary>
    public static class Numeric
    {
        public static bool TryEval(Expr e, out Complex value, string variable = null, double x = 0)
        {
            try
            {
                value = Eval(e, variable, x);
                return !Complex.IsNaN(value) && !Complex.IsInfinity(value);
            }
            catch (CalcException)
            {
                value = 0;
                return false;
            }
        }

        public static Complex Eval(Expr e, string variable = null, double x = 0)
        {
            switch (e)
            {
                case Num n: return n.ToDouble();
                case Real r: return r.Value;
                case Sym s:
                    return s.Name == variable ? x : s.Name == "pi" ? Math.PI : s.Name == "e" ? Math.E : s.Name == "i" ? Complex.ImaginaryOne
                        : throw new CalcException($"{s.Name} has no value");
                case Fn f:
                    switch (f.Name)
                    {
                        case "+":
                            Complex sum = 0;
                            foreach (var a in f.Args) sum += Eval(a, variable, x);
                            return sum;
                        case "*":
                            Complex product = 1;
                            foreach (var a in f.Args) product *= Eval(a, variable, x);
                            return product;
                        case "^": return f.Args[0] == Sym.E ? Exp(Eval(f.Args[1], variable, x)) : Power(Eval(f.Args[0], variable, x), f.Args[1], variable, x);
                        default:
                            var args = new Complex[f.Args.Length];
                            for (int i = 0; i < args.Length; i++) args[i] = Eval(f.Args[i], variable, x);
                            return Apply(f.Name, args);
                    }
                default: throw new CalcException("a text is no number");
            }
        }

        static Complex Exp(Complex c) => c.Imaginary == 0 ? Math.Exp(c.Real) : Complex.Exp(c);

        /// <summary>The root of a negative number with an odd degree is real, like in Make.Pow.</summary>
        public static Complex Power(Complex b, Expr exponent, string variable = null, double x = 0)
        {
            var e = Eval(exponent, variable, x);
            if (b.Imaginary == 0 && e.Imaginary == 0)
            {
                if (b.Real >= 0 || e.Real == Math.Floor(e.Real))
                    return Math.Pow(b.Real, e.Real);
                if (e.Real == 0.5)
                    return new Complex(0, Math.Sqrt(-b.Real));
                if (exponent is Num n && !n.D.IsEven)
                    return (n.N.IsEven ? 1 : -1) * Math.Pow(-b.Real, e.Real);
            }
            return Complex.Pow(b, e);
        }

        public static Complex Apply(string name, Complex[] a)
        {
            var z = a.Length > 0 ? a[0] : 0;
            bool real = z.Imaginary == 0;
            switch (name)
            {
                case "sin": return real ? Math.Sin(z.Real) : Complex.Sin(z);
                case "cos": return real ? Math.Cos(z.Real) : Complex.Cos(z);
                case "tan": return real ? Math.Tan(z.Real) : Complex.Tan(z);
                case "asin": return real && Math.Abs(z.Real) <= 1 ? Math.Asin(z.Real) : Complex.Asin(z);
                case "acos": return real && Math.Abs(z.Real) <= 1 ? Math.Acos(z.Real) : Complex.Acos(z);
                case "atan": return real ? Math.Atan(z.Real) : Complex.Atan(z);
                case "sinh": return real ? Math.Sinh(z.Real) : Complex.Sinh(z);
                case "cosh": return real ? Math.Cosh(z.Real) : Complex.Cosh(z);
                case "tanh": return real ? Math.Tanh(z.Real) : Complex.Tanh(z);
                case "ln": return real && z.Real > 0 ? Math.Log(z.Real) : z == 0 ? throw new CalcException("ln(0) is not defined") : Complex.Log(z);
                case "abs": return Complex.Abs(z);
            }
            if (a.All(v => v.Imaginary == 0))
                switch (name)
                {
                    case "sign": return Math.Sign(z.Real);
                    case "floor": return Math.Floor(z.Real);
                    case "ceil": return Math.Ceiling(z.Real);
                    case "round": return Math.Round(z.Real, MidpointRounding.AwayFromZero);
                    case "trunc": return Math.Truncate(z.Real);
                    case "min": return a.Min(v => v.Real);
                    case "max": return a.Max(v => v.Real);
                }
            throw new CalcException($"{name} can not be calculated with these values");
        }
    }

    public static class NumberTheory
    {
        /// <summary>The root, rounded down.</summary>
        public static BigInteger IntegerRoot(BigInteger n, int degree)
        {
            if (n < 2)
                return n;
            var x = BigInteger.One << (int)(n.GetBitLength() / degree + 1);
            while (true)
            {
                var next = (x * (degree - 1) + n / BigInteger.Pow(x, degree - 1)) / degree;
                if (next >= x)
                    return x;
                x = next;
            }
        }

        /// <summary>Miller-Rabin, with these bases exact up to 3*10^24 and nearly certain above.</summary>
        public static bool IsPrime(BigInteger n)
        {
            int[] bases = { 2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41 };
            if (n < 2)
                return false;
            foreach (int p in bases)
                if ((n % p).IsZero)
                    return n == p;
            var d = n - 1;
            int s = 0;
            while (d.IsEven) { d >>= 1; s++; }
            foreach (int a in bases)
            {
                var x = BigInteger.ModPow(a, d, n);
                if (x.IsOne || x == n - 1)
                    continue;
                bool composite = true;
                for (int i = 1; i < s && composite; i++)
                {
                    x = x * x % n;
                    composite = x != n - 1;
                }
                if (composite)
                    return false;
            }
            return true;
        }

        /// <summary>The prime factors in order, null if it takes too long.</summary>
        public static List<BigInteger> Factors(BigInteger n)
        {
            var result = new List<BigInteger>();
            for (int p = 2; p < 10000 && (BigInteger)p * p <= n; p++)
                while ((n % p).IsZero)
                {
                    result.Add(p);
                    n /= p;
                }
            if (!n.IsOne && !Split(n, result))
                return null;
            result.Sort();
            return result;
        }

        // Pollard's rho
        static bool Split(BigInteger n, List<BigInteger> result)
        {
            if (IsPrime(n))
            {
                result.Add(n);
                return true;
            }
            if (n.GetBitLength() > 400)
                return false;
            int steps = 0;
            for (int c = 1; c < 20; c++)
            {
                BigInteger x = 2, y = 2, d = 1;
                while (d.IsOne)
                {
                    if (++steps > 1_000_000)
                        return false;
                    x = (x * x + c) % n;
                    y = (y * y + c) % n;
                    y = (y * y + c) % n;
                    d = BigInteger.GreatestCommonDivisor(BigInteger.Abs(x - y), n);
                }
                if (d != n)
                    return Split(d, result) && Split(n / d, result);
            }
            return false;
        }
    }
}
