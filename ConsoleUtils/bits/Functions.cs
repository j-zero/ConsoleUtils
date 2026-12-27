using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace bits
{
    /// <summary>The functions that work on finished values.</summary>
    public static class Functions
    {
        // other names for the same
        static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            { "arcsin", "asin" }, { "standarddeviation", "stdev" }, { "avg", "mean" }, { "rotl", "rol" }, { "rotr", "ror" }, { "arccos", "acos" }, { "arctan", "atan" }, { "ceiling", "ceil" }, { "fact", "factorial" }, { "sgn", "sign" },
            { "primeq", "isprime" }, { "factorinteger", "factors" }, { "bitcount", "popcount" }, { "bitlength", "bitlen" }, { "powermod", "modpow" }, { "fib", "fibonacci" },
            { "bitand", "and" }, { "bitor", "or" }, { "bitxor", "xor" }, { "bitnot", "not" }, { "shiftleft", "shl" }, { "shiftright", "shr" },
        };

        /// <summary>Name, arguments and explanation, also for the help.</summary>
        public static readonly string[][] Known = new[]
        {
            new[] { "sin cos tan asin acos atan sinh cosh tanh", "1" },
            new[] { "sqrt cbrt exp ln log2 log10 abs sign floor ceil round trunc", "1" },
            new[] { "log", "1 2" },
            new[] { "root mod modpow", "2 3" },
            new[] { "gcd lcm min max", "*" },
            new[] { "factorial fibonacci isprime nextprime factors", "1" },
            new[] { "binomial", "2" },
            new[] { "and or xor shl shr", "2" },
            new[] { "not popcount bitlen", "1" },
        }.Concat(Extras.Known).ToArray();

        public static string Resolve(string name)
        {
            if (Aliases.TryGetValue(name, out string alias))
                return alias;
            string lower = name.ToLowerInvariant();
            return Known.Any(k => k[0].Split(' ').Contains(lower)) ? lower : null;
        }

        /// <summary>Puts a formula together again after its parts were changed.</summary>
        public static Expr Rebuild(string name, Expr[] a)
        {
            switch (name)
            {
                case "+": return Make.Add(a);
                case "*": return Make.Mul(a);
                case "^": return Make.Pow(a[0], a[1]);
                default: return Resolve(name) == name ? Apply(name, a) : new Fn(name, a);
            }
        }

        public static Expr Apply(string name, params Expr[] a)
        {
            string counts = Known.First(k => k[0].Split(' ').Contains(name))[1];
            if (counts == "*" ? a.Length == 0 : !counts.Split(' ').Contains(a.Length.ToString()))
                throw new CalcException($"{name} expects {(counts == "*" ? "numbers" : counts.Replace(" ", " or ") + (counts == "1" ? " argument" : " arguments"))}");

            if (Extras.Contains(name))
                return Extras.Apply(name, a);
            var x = a[0];
            if (a.Length == 1 && (name is "min" or "max" or "gcd" or "lcm") && x is Fn { Name: "list", Args.Length: > 0 } values)
                return Apply(name, values.Args);
            if (a.Length == 1 && x is Fn { Name: "list" } list) // sqrt({1, 4, 9})
                return new Fn("list", list.Args.Select(i => Apply(name, i)).ToArray());

            switch (name)
            {
                case "sqrt": return Make.Sqrt(x);
                case "cbrt": return Make.Pow(x, new Num(1, 3));
                case "root": return Make.Pow(x, Make.Pow(a[1], Num.MinusOne));
                case "exp": return Make.Pow(Sym.E, x);
                case "log": return a.Length == 1 ? Apply("ln", x) : Log(x, a[1]); // Log[b, x] like in Mathematica
                case "log2": return Log(new Num(2), x);
                case "log10": return Log(new Num(10), x);
                case "ln": return Ln(x);
                case "sin": case "cos": case "tan": case "asin": case "acos": case "atan": case "sinh": case "cosh": case "tanh": return Trigonometry(name, x);
            }

            var numbers = a.All(n => n is Num) ? a.Cast<Num>().ToArray() : null;
            switch (name)
            {
                case "abs":
                    if (x is Num n) return n.Sign < 0 ? n * Num.MinusOne : n;
                    if (x is Fn { Name: "*" } p && p.Args[0] is Num { Sign: < 0 }) return Apply("abs", Make.Neg(x));
                    break;
                case "sign" when numbers != null: return new Num(numbers[0].Sign);
                case "floor" when numbers != null: return new Num(numbers[0].Floor());
                case "ceil" when numbers != null: return new Num(-(numbers[0] * Num.MinusOne).Floor());
                case "round" when numbers != null: return new Num(numbers[0].Sign * (Abs(numbers[0]) + Num.Half).Floor());
                case "trunc" when numbers != null: return new Num(numbers[0].Sign * Abs(numbers[0]).Floor());
                case "min" when numbers != null: return numbers.Aggregate((b, c) => c.CompareTo(b) < 0 ? c : b);
                case "max" when numbers != null: return numbers.Aggregate((b, c) => c.CompareTo(b) > 0 ? c : b);
            }
            if (name is "abs" or "sign" or "floor" or "ceil" or "round" or "trunc" or "min" or "max")
            {
                if (a.All(v => Numeric.TryEval(v, out _)))
                {
                    var value = Numeric.Apply(name, a.Select(v => Numeric.Eval(v)).ToArray());
                    if (name is "abs" && !a.Any(v => v is Real))
                        return value.Imaginary == 0 && Numeric.Eval(x) is var c && c.Imaginary == 0 ? (c.Real < 0 ? Make.Neg(x) : x) : new Real(value);
                    if (name is "min" or "max")
                        return a.First(v => Numeric.Eval(v) == value);
                    return Math.Abs(value.Real) < 1e15 ? new Num(new BigInteger(value.Real)) : new Real(value); // floor(pi) is exact
                }
                return new Fn(name, a);
            }
            if (numbers == null)
                return a.Any(v => v is Real) ? throw new CalcException($"{name} needs exact numbers") : new Fn(name, a);
            if (name == "mod" && a.Length == 2)
            {
                if (numbers[1].IsZero) throw new CalcException("division by zero");
                return numbers[0] - numbers[1] * new Num((numbers[0] / numbers[1]).Floor());
            }
            if (numbers.Any(v => !v.IsInteger))
                throw new CalcException($"{name} needs whole numbers");
            return Whole(name, numbers.Select(v => v.N).ToArray());
        }

        static Num Abs(Num n) => n.Sign < 0 ? n * Num.MinusOne : n;

        static Expr Whole(string name, BigInteger[] a)
        {
            var n = a[0];
            switch (name)
            {
                case "gcd": return new Num(a.Aggregate(BigInteger.GreatestCommonDivisor));
                case "lcm": return new Num(a.Aggregate((x, y) => x.IsZero || y.IsZero ? 0 : BigInteger.Abs(x / BigInteger.GreatestCommonDivisor(x, y) * y)));
                case "and": return new Num(n & a[1]);
                case "or": return new Num(n | a[1]);
                case "xor": return new Num(n ^ a[1]);
                case "not": return new Num(-n - 1);
                case "shl": return Shift(n, a[1]);
                case "shr": return Shift(n, -a[1]);
                case "modpow":
                    if (a.Length != 3 || a[2].IsZero || a[1].Sign < 0) throw new CalcException("modpow expects base, exponent and modulus");
                    return new Num(BigInteger.ModPow(n, a[1], a[2]));
                case "popcount":
                    if (n.Sign < 0) throw new CalcException("popcount needs a positive number");
                    int count = 0;
                    foreach (byte b in n.ToByteArray()) count += BitOperations.PopCount(b);
                    return new Num(count);
                case "bitlen": return new Num(n.GetBitLength());
                case "isprime": return NumberTheory.IsPrime(n) ? Sym.True : Sym.False;
                case "nextprime":
                    if (n.GetBitLength() > 1000) throw new CalcException("the number is too large");
                    for (n = n < 2 ? 2 : n + 1; !NumberTheory.IsPrime(n);) n++;
                    return new Num(n);
                case "factors":
                    if (n < 2) throw new CalcException("factors needs a number from 2 on");
                    var factors = NumberTheory.Factors(n) ?? throw new CalcException("the number is too large");
                    return new Fn("list", factors.Select(f => (Expr)new Num(f)).ToArray());
                case "factorial":
                    if (n.Sign < 0 || n > 20000) throw new CalcException("factorials only from 0 to 20000");
                    var product = BigInteger.One;
                    for (int i = 2; i <= (int)n; i++) product *= i;
                    return new Num(product);
                case "fibonacci":
                    if (n.Sign < 0 || n > 100000) throw new CalcException("Fibonacci numbers only from 0 to 100000");
                    BigInteger f0 = 0, f1 = 1;
                    for (int i = 0; i < (int)n; i++) (f0, f1) = (f1, f0 + f1);
                    return new Num(f0);
                case "binomial":
                    var k = a[1];
                    if (n.Sign < 0 || k.Sign < 0 || k > n) return Num.Zero;
                    k = BigInteger.Min(k, n - k);
                    if (k > 20000) throw new CalcException("the result is too large");
                    var result = BigInteger.One;
                    for (int i = 1; i <= (int)k; i++) result = result * (n - k + i) / i;
                    return new Num(result);
                default: throw new CalcException($"{name} needs two arguments"); // mod with 3
            }
        }

        static Num Shift(BigInteger n, BigInteger by)
        {
            if (by > 1_000_000) throw new CalcException("the result is too large");
            return new Num(by.Sign >= 0 ? n << (int)by : by < -10_000_000 ? (n.Sign < 0 ? -1 : 0) : n >> (int)-by);
        }

        // ---- logarithms -----------------------------------------------------------------------

        static Expr Ln(Expr x)
        {
            if (x.IsOne) return Num.Zero;
            if (x.IsZero) throw new CalcException("ln(0) is not defined");
            if (x == Sym.E) return Num.One;
            if (x is Real r) return new Real(Numeric.Apply("ln", new[] { r.Value }));
            if (x is Num { Sign: < 0 } n) return Make.Add(Ln(n * Num.MinusOne), Make.Mul(Sym.I, Sym.Pi));
            if (x is Num { N.IsOne: true } fraction) return Make.Neg(Ln(new Num(fraction.D)));
            if (x is Fn { Name: "^" } p && p.Args[0] == Sym.E) return p.Args[1];
            if (x is Fn { Name: "^" } q && q.Args[0] is Num { Sign: > 0 }) return Make.Mul(q.Args[1], Ln(q.Args[0]));
            return new Fn("ln", x);
        }

        static Expr Log(Expr b, Expr x) => Logarithm(Make.Div(Ln(x), Ln(b)));

        /// <summary>ln(8)/ln(2) = 3: both are powers of the same number.</summary>
        public static Expr Logarithm(Expr e)
        {
            if (e is not Fn { Name: "*" } product)
                return e;
            var above = product.Args.OfType<Fn>().FirstOrDefault(f => f.Name == "ln" && f.Args[0] is Num);
            var below = product.Args.OfType<Fn>().FirstOrDefault(f => f.Name == "^" && f.Args[1].Same(Num.MinusOne) && f.Args[0] is Fn { Name: "ln" } l && l.Args[0] is Num);
            if (above == null || below == null)
                return e;
            var x = (Num)above.Args[0];
            var b = (Num)((Fn)below.Args[0]).Args[0];
            var guess = Math.Log(x.ToDouble()) / Math.Log(b.ToDouble());
            for (int d = 1; d <= 12; d++)
            {
                double n = Math.Round(guess * d);
                if (Math.Abs(guess * d - n) > 1e-9 || Math.Abs(n) > 5000)
                    continue;
                if (Make.Pow(b, new Num((int)n)).Same(Make.Pow(x, new Num(d))))
                    return Make.Mul(product.Args.Where(f => f != above && f != below).Append(new Num((int)n, d)));
            }
            return e;
        }

        // ---- sine and co ------------------------------------------------------------------------

        static Expr Trigonometry(string name, Expr x)
        {
            if (x is Real r)
                return new Real(Numeric.Apply(name, new[] { r.Value }));
            if (x.IsZero)
                return name == "cos" || name == "cosh" ? Num.One : name == "acos" ? Make.Mul(Num.Half, Sym.Pi) : Num.Zero;

            if (name is "sin" or "cos" or "tan")
            {
                var turns = Make.Div(x, Sym.Pi) as Num; // multiples of pi
                if (turns != null)
                {
                    if (name == "tan")
                    {
                        Expr s = Sine(turns), c = Sine(turns + Num.Half);
                        if (c is Num { Sign: 0 }) throw new CalcException("tan is not defined here");
                        if (s != null && c != null) return Make.Div(s, c);
                    }
                    else if (Sine(name == "sin" ? turns : turns + Num.Half) is { } exact)
                        return exact;
                }
            }
            if (name is "asin" or "acos" or "atan")
            {
                foreach (int d in new[] { 6, 4, 3, 2 })
                    for (int n = -d; n <= d; n++)
                    {
                        var angle = new Num(n, d);
                        if (angle.D != d || name != "acos" && Math.Abs(angle.ToDouble()) > 0.5 || name == "acos" && n < 0 || name == "atan" && d == 2)
                            continue;
                        var value = Trigonometry(name.Substring(1), Make.Mul(angle, Sym.Pi));
                        if (value.Same(x))
                            return Make.Mul(angle, Sym.Pi);
                    }
                if (name == "acos" && x.Same(Num.MinusOne)) return Sym.Pi;
                if (name == "acos" && x.IsOne) return Num.Zero;
            }

            // sin(-x) = -sin(x)
            if (x is Num { Sign: < 0 } || x is Fn { Name: "*" } p && p.Args[0] is Num { Sign: < 0 })
            {
                var positive = Trigonometry(name, Make.Neg(x));
                if (name is "cos" or "cosh") return positive;
                if (name != "acos") return Make.Neg(positive);
            }
            return new Fn(name, x);
        }

        // sin(turns*pi), null if there is no simple form
        static Expr Sine(Num turns)
        {
            turns -= new Num(2) * new Num((turns * Num.Half).Floor()); // 0 to 2
            if (turns.CompareTo(Num.One) >= 0)
                return Sine(turns - Num.One) is { } negative ? Make.Neg(negative) : null;
            if (turns.CompareTo(Num.Half) > 0)
                turns = Num.One - turns;
            switch (turns.ToString())
            {
                case "0": return Num.Zero;
                case "1/6": return Num.Half;
                case "1/4": return Make.Mul(Num.Half, Make.Sqrt(new Num(2)));
                case "1/3": return Make.Mul(Num.Half, Make.Sqrt(new Num(3)));
                case "1/2": return Num.One;
                default: return null;
            }
        }
    }
}
