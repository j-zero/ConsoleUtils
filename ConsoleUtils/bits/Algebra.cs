using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace bits
{
    /// <summary>Changes formulas: multiply out, factor, simplify, derive, integrate, solve.</summary>
    public static class Algebra
    {
        const int MaxDegree = 300;

        public static bool Contains(Expr e, string variable) =>
            e is Sym s ? s.Name == variable : e is Fn f && f.Args.Any(a => Contains(a, variable));

        public static void Variables(Expr e, SortedSet<string> names)
        {
            if (e is Sym s && !UnitTable.IsBase(s) && s != Sym.Pi && s != Sym.E && s != Sym.I && s != Sym.True && s != Sym.False)
                names.Add(s.Name);
            else if (e is Fn f)
                foreach (var a in f.Args)
                    Variables(a, names);
        }

        public static Expr Substitute(Expr e, string variable, Expr value) =>
            Map(e, x => x is Sym s && s.Name == variable ? value : x);

        /// <summary>Changes the parts first and then the whole, and puts it together again.</summary>
        static Expr Map(Expr e, Func<Expr, Expr> change) =>
            change(e is Fn f ? Functions.Rebuild(f.Name, f.Args.Select(a => Map(a, change)).ToArray()) : e);

        // ---- multiply out ----------------------------------------------------------------------

        public static Expr Expand(Expr e) => Map(e, x =>
        {
            if (x is Fn { Name: "*" } product && product.Args.Any(IsSum))
            {
                var terms = new List<Expr> { Num.One };
                foreach (var factor in product.Args)
                {
                    var parts = IsSum(factor) ? ((Fn)factor).Args : new[] { factor };
                    if ((long)terms.Count * parts.Length > 20000)
                        throw new CalcException("the result has too many terms");
                    terms = terms.SelectMany(t => parts.Select(p => Make.Mul(t, p))).ToList();
                }
                var sum = Make.Add(terms);
                return terms.Any(t => t is Fn { Name: "*" } m && m.Args.Any(IsSum)) ? Expand(sum) : sum;
            }
            if (x is Fn { Name: "^" } power && IsSum(power.Args[0]) && power.Args[1] is Num { IsInteger: true } n && n.N > 1 && n.N <= MaxDegree)
            {
                var result = power.Args[0];
                for (int i = 1; i < (int)n.N; i++)
                {
                    var parts = ((Fn)power.Args[0]).Args;
                    var left = result is Fn { Name: "+" } s ? s.Args : new[] { result };
                    if ((long)left.Length * parts.Length > 20000)
                        throw new CalcException("the result has too many terms");
                    result = Make.Add(left.SelectMany(l => parts.Select(p => Make.Mul(l, p))));
                }
                return result;
            }
            return x;
        });

        static bool IsSum(Expr e) => e is Fn { Name: "+" };

        // ---- polynomials: the factors of x^0, x^1, x^2, ... ------------------------------------

        /// <summary>Null if it is no polynomial in this variable.</summary>
        public static List<Expr> Polynomial(Expr e, string variable)
        {
            var result = new List<Expr>();
            var expanded = Expand(e);
            foreach (var term in expanded is Fn { Name: "+" } sum ? sum.Args : new[] { expanded })
            {
                int degree = 0;
                var rest = new List<Expr>();
                foreach (var factor in term is Fn { Name: "*" } product ? product.Args : new[] { term })
                {
                    if (!Contains(factor, variable))
                        rest.Add(factor);
                    else if (factor is Sym)
                        degree++;
                    else if (factor is Fn { Name: "^" } p && p.Args[0] is Sym && p.Args[1] is Num { IsInteger: true } n && n.N > 0 && n.N <= MaxDegree)
                        degree += (int)n.N;
                    else
                        return null;
                }
                while (result.Count <= degree)
                    result.Add(Num.Zero);
                result[degree] = Make.Add(result[degree], Make.Mul(rest));
            }
            return Trim(result);
        }

        static List<Expr> Trim(List<Expr> p)
        {
            while (p.Count > 0 && p[^1].IsZero)
                p.RemoveAt(p.Count - 1);
            return p;
        }

        static List<Num> Exact(List<Expr> p) => p != null && p.All(c => c is Num) ? p.Cast<Num>().ToList() : null;

        static Expr FromPolynomial(IEnumerable<Expr> p, string variable) =>
            Make.Add(p.Select((c, i) => Make.Mul(c, Make.Pow(new Sym(variable), new Num(i)))));

        static (List<Num>, List<Num>) Divide(List<Num> a, List<Num> b)
        {
            var rest = a.ToList();
            var result = Enumerable.Repeat(Num.Zero, Math.Max(0, a.Count - b.Count + 1)).ToList();
            while (rest.Count >= b.Count && rest.Count > 0)
            {
                int shift = rest.Count - b.Count;
                var factor = rest[^1] / b[^1];
                result[shift] = factor;
                for (int i = 0; i < b.Count; i++)
                    rest[i + shift] -= factor * b[i];
                do rest.RemoveAt(rest.Count - 1);
                while (rest.Count > 0 && rest[^1].IsZero);
            }
            return (result, rest);
        }

        static List<Num> Gcd(List<Num> a, List<Num> b)
        {
            while (b.Count > 0)
                (a, b) = (b, Divide(a, b).Item2);
            return a.Select(c => c / a[^1]).ToList();
        }

        /// <summary>All fractions that are a root, each as often as it counts. What is left of the polynomial stays in p.</summary>
        static List<Num> RationalRoots(ref List<Num> p)
        {
            var roots = new List<Num>();
            while (p.Count > 1 && p[0].IsZero)
            {
                roots.Add(Num.Zero);
                p = p.Skip(1).ToList();
            }

            bool found = true;
            while (found && p.Count > 1)
            {
                found = false;
                if (p.Count == 2)
                {
                    roots.Add(Num.Zero - p[0] / p[1]);
                    p = new List<Num> { p[1] };
                    break;
                }
                var common = p.Aggregate(BigInteger.One, (d, c) => d / BigInteger.GreatestCommonDivisor(d, c.D) * c.D);
                var above = Divisors(p[0].N * common / p[0].D);
                var below = Divisors(p[^1].N * common / p[^1].D);
                if (above == null || below == null || (long)above.Count * below.Count > 20000)
                    break;
                foreach (var candidate in above.SelectMany(a => below.Select(b => new Num(a, b))).Distinct(new SameNumber()))
                    foreach (var root in new[] { candidate, Num.Zero - candidate })
                        while (p.Count > 1)
                        {
                            var value = Num.Zero;
                            for (int i = p.Count - 1; i >= 0; i--)
                                value = value * root + p[i];
                            if (!value.IsZero)
                                break;
                            roots.Add(root);
                            p = Divide(p, new List<Num> { Num.Zero - root, Num.One }).Item1;
                        }
            }
            return roots;
        }

        class SameNumber : IEqualityComparer<Num>
        {
            public bool Equals(Num a, Num b) => a.N == b.N && a.D == b.D;
            public int GetHashCode(Num a) => a.N.GetHashCode() ^ a.D.GetHashCode();
        }

        static List<BigInteger> Divisors(BigInteger n)
        {
            n = BigInteger.Abs(n);
            var factors = n.GetBitLength() > 120 ? null : NumberTheory.Factors(n);
            if (factors == null)
                return null;
            var result = new List<BigInteger> { 1 };
            foreach (var group in factors.GroupBy(f => f))
                result = result.SelectMany(d => Enumerable.Range(0, group.Count() + 1).Select(i => d * BigInteger.Pow(group.Key, i))).ToList();
            return result;
        }

        // ---- factor and simplify -----------------------------------------------------------------

        static string OnlyVariable(Expr e)
        {
            var names = new SortedSet<string>();
            Variables(e, names);
            return names.Count == 1 ? names.Min : null;
        }

        /// <summary>x^2 - 1 = (x - 1)*(x + 1)</summary>
        public static Expr Factor(Expr e)
        {
            string x = OnlyVariable(e);
            var p = x == null ? null : Exact(Polynomial(e, x));
            if (p == null || p.Count < 2)
                return CommonFactor(Expand(e));

            var rest = p;
            var factors = new List<Expr>();
            foreach (var root in RationalRoots(ref rest))
            {
                factors.Add(Make.Add(Make.Mul(new Num(root.D), new Sym(x)), new Num(-root.N)));
                rest = rest.Select(c => c / new Num(root.D)).ToList();
            }
            // what is left without a common factor
            var common = rest.Aggregate(BigInteger.One, (d, c) => d / BigInteger.GreatestCommonDivisor(d, c.D) * c.D);
            var content = rest.Aggregate(BigInteger.Zero, (g, c) => BigInteger.GreatestCommonDivisor(g, c.N * common / c.D));
            if (rest[^1].Sign < 0)
                content = -content;
            var number = new Num(content, common);
            factors.Add(number);
            if (rest.Count > 1)
                factors.Add(FromPolynomial(rest.Select(c => c / number), x));
            return Make.Mul(factors);
        }

        // 2*a*b + 4*a = 2*a*(b + 2)
        static Expr CommonFactor(Expr e)
        {
            if (e is not Fn { Name: "+" } sum)
                return e;
            var names = new SortedSet<string>();
            Variables(e, names);
            var factor = new List<Expr>();
            foreach (string name in names)
            {
                BigInteger? lowest = null;
                foreach (var term in sum.Args)
                {
                    var power = BigInteger.Zero;
                    foreach (var f in term is Fn { Name: "*" } product ? product.Args : new[] { term })
                        if (f is Sym s && s.Name == name) power = 1;
                        else if (f is Fn { Name: "^" } p && p.Args[0] is Sym b && b.Name == name && p.Args[1] is Num { IsInteger: true } n) power = n.N;
                    lowest = lowest == null ? power : BigInteger.Min(lowest.Value, power);
                }
                if (lowest > 0)
                    factor.Add(Make.Pow(new Sym(name), new Num(lowest.Value)));
            }
            BigInteger above = 0, below = 1;
            foreach (var term in sum.Args)
            {
                var n = term as Num ?? (term is Fn { Name: "*" } product && product.Args[0] is Num c ? c : Num.One);
                above = BigInteger.GreatestCommonDivisor(above, n.N);
                below = below / BigInteger.GreatestCommonDivisor(below, n.D) * n.D;
            }
            factor.Add(new Num(above, below));
            var all = Make.Mul(factor);
            return Make.Mul(all, Make.Add(sum.Args.Select(t => Make.Div(t, all))));
        }

        /// <summary>One fraction: 1/x + 1/y = (x + y)/(x*y)</summary>
        static (Expr, Expr) Fraction(Expr e)
        {
            switch (e)
            {
                case Num n: return (new Num(n.N), new Num(n.D));
                case Fn { Name: "^" } p when p.Args[1] is Num { IsInteger: true, Sign: < 0 } n:
                    var (above, below) = Fraction(p.Args[0]);
                    return (Make.Pow(below, n * Num.MinusOne), Make.Pow(above, n * Num.MinusOne));
                case Fn { Name: "*" } product:
                    var parts = product.Args.Select(Fraction).ToList();
                    return (Make.Mul(parts.Select(f => f.Item1)), Make.Mul(parts.Select(f => f.Item2)));
                case Fn { Name: "+" } sum:
                    Expr a = Num.Zero, b = Num.One;
                    foreach (var (c, d) in sum.Args.Select(Fraction))
                        (a, b) = d.Same(b) ? (Make.Add(a, c), b) : (Make.Add(Make.Mul(a, d), Make.Mul(c, b)), Make.Mul(b, d));
                    return (a, b);
                default: return (e, Num.One);
            }
        }

        /// <summary>Numerator and denominator, reduced if possible.</summary>
        public static (Expr, Expr) Quotient(Expr e) => Fraction(Cancel(e));

        static Expr Cancel(Expr e)
        {
            var (above, below) = Fraction(e);
            if (below.IsOne)
                return e;
            string x = OnlyVariable(e);
            var a = x == null ? null : Exact(Polynomial(above, x));
            var b = x == null ? null : Exact(Polynomial(below, x));
            if (a == null || b == null)
                return Make.Div(Expand(above), Expand(below));
            if (a.Count == 0)
                return Num.Zero;
            var gcd = Gcd(a, b);
            var top = FromPolynomial(Divide(a, gcd).Item1, x);
            var bottom = FromPolynomial(Divide(b, gcd).Item1, x);
            return bottom is Num ? Expand(Make.Div(top, bottom)) : Make.Div(Factor(top), Factor(bottom));
        }

        /// <summary>1/x + 1/y = (x + y)/(x*y)</summary>
        public static Expr Together(Expr e)
        {
            var (above, below) = Fraction(e);
            return below.IsOne ? e : OnlyVariable(e) != null ? Cancel(e) : Make.Div(Expand(above), below);
        }

        /// <summary>The shortest of all forms that are found.</summary>
        public static Expr Simplify(Expr e)
        {
            var best = e;
            void Try(Func<Expr, Expr> change, Expr from)
            {
                try
                {
                    var result = change(from);
                    if (result.ToString().Length < best.ToString().Length)
                        best = result;
                }
                catch (CalcException) { } // too many terms
            }

            for (int i = 0; i < 3; i++)
            {
                var before = best;
                if (best is Fn f && f.Name != "+" && f.Name != "*" && f.Name != "^")
                    return Functions.Rebuild(f.Name, f.Args.Select(Simplify).ToArray());
                Try(Expand, before);
                Try(Cancel, before);
                Try(x => Cancel(Pythagoras(x, "cos", "sin")), before);
                Try(x => Cancel(Pythagoras(x, "sin", "cos")), before);
                Try(Logarithms, before);
                Try(Factor, best);
                if (best.Same(before))
                    break;
            }
            return best;
        }

        // sin(x)^2 = 1 - cos(x)^2
        static Expr Pythagoras(Expr e, string from, string to) => Expand(Map(e, x =>
            x is Fn { Name: "^" } p && p.Args[0] is Fn f && f.Name == from && p.Args[1] is Num { IsInteger: true, Sign: > 0 } n && n.N >= 2
                ? Make.Mul(Make.Pow(Make.Sub(Num.One, Make.Pow(new Fn(to, f.Args), new Num(2))), new Num(n.N / 2)), Make.Pow(f, new Num(n.N % 2)))
                : x));

        // ln(a) + ln(b) = ln(a*b), only for numbers
        static Expr Logarithms(Expr e) => Map(e, x =>
        {
            if (x is not Fn { Name: "+" } sum)
                return x;
            var number = Num.One;
            var rest = new List<Expr>();
            foreach (var term in sum.Args)
            {
                var f = term as Fn;
                var factor = Num.One;
                if (f?.Name == "*" && f.Args.Length == 2 && f.Args[0] is Num { IsInteger: true } n && n.N.GetBitLength() < 10)
                    (factor, f) = (n, f.Args[1] as Fn);
                if (f?.Name == "ln" && f.Args[0] is Num inner)
                    number *= (Num)Make.Pow(inner, factor);
                else
                    rest.Add(term);
            }
            return Make.Add(rest.Append(Functions.Apply("ln", number)));
        });

        // ---- derive ---------------------------------------------------------------------------

        public static Expr Derive(Expr e, string x)
        {
            if (!Contains(e, x))
                return Num.Zero;
            if (e is Sym)
                return Num.One;
            var f = (Fn)e;
            switch (f.Name)
            {
                case "+": return Make.Add(f.Args.Select(a => Derive(a, x)));
                case "*": return Make.Add(f.Args.Select((a, i) => Make.Mul(f.Args.Select((b, j) => i == j ? Derive(b, x) : b))));
                case "^":
                    Expr b = f.Args[0], n = f.Args[1];
                    if (!Contains(n, x))
                        return Make.Mul(n, Make.Pow(b, Make.Sub(n, Num.One)), Derive(b, x));
                    return Make.Mul(e, Derive(Make.Mul(n, Functions.Apply("ln", b)), x));
                case "list": case "==": return new Fn(f.Name, f.Args.Select(a => Derive(a, x)).ToArray());
            }

            var u = f.Args[0];
            Expr F(string name) => Functions.Apply(name, u);
            var two = new Num(2);
            Expr outer = f.Args.Length != 1 ? null : f.Name switch
            {
                "sin" => F("cos"),
                "cos" => Make.Neg(F("sin")),
                "tan" => Make.Pow(F("cos"), new Num(-2)),
                "asin" => Make.Pow(Make.Sub(Num.One, Make.Pow(u, two)), new Num(-1, 2)),
                "acos" => Make.Neg(Make.Pow(Make.Sub(Num.One, Make.Pow(u, two)), new Num(-1, 2))),
                "atan" => Make.Pow(Make.Add(Num.One, Make.Pow(u, two)), Num.MinusOne),
                "sinh" => F("cosh"),
                "cosh" => F("sinh"),
                "tanh" => Make.Pow(F("cosh"), new Num(-2)),
                "ln" => Make.Pow(u, Num.MinusOne),
                "abs" => F("sign"),
                _ => null,
            };
            return outer != null ? Make.Mul(outer, Derive(u, x)) : throw new CalcException($"{f.Name} can not be derived");
        }

        // ---- integrate --------------------------------------------------------------------------

        public static Expr Integrate(Expr e, string x) =>
            Antiderivative(e, x, 0) ?? Antiderivative(Expand(e), x, 0) ?? throw new CalcException("no integral found, with limits it can be calculated: integrate(f, {x, 0, 1})");

        static Expr Antiderivative(Expr e, string x, int depth)
        {
            var symbol = new Sym(x);
            if (!Contains(e, x))
                return Make.Mul(e, symbol);
            if (e is Sym)
                return Make.Mul(Num.Half, Make.Pow(symbol, new Num(2)));
            var f = (Fn)e;
            if (f.Name == "+")
            {
                var parts = f.Args.Select(a => Antiderivative(a, x, depth)).ToList();
                return parts.Contains(null) ? null : Make.Add(parts);
            }

            if (f.Name == "*")
            {
                var constant = f.Args.Where(a => !Contains(a, x)).ToList();
                if (constant.Count > 0)
                {
                    var inner = Antiderivative(Make.Mul(f.Args.Where(a => Contains(a, x))), x, depth);
                    return inner == null ? null : Make.Mul(constant.Append(inner));
                }
                if (depth > 20)
                    return null;
                // by parts: the powers of x get smaller
                foreach (var g in f.Args.OfType<Fn>().Where(g => g.Name is "sin" or "cos" or "sinh" or "cosh" || g.Name == "^" && !Contains(g.Args[0], x)))
                {
                    var p = Make.Mul(f.Args.Where(a => a != g));
                    var integral = Polynomial(p, x) == null ? null : Antiderivative(g, x, depth);
                    if (integral == null)
                        continue;
                    var rest = Antiderivative(Expand(Make.Mul(Derive(p, x), integral)), x, depth + 1);
                    return rest == null ? null : Make.Sub(Make.Mul(p, integral), rest);
                }
                var ln = f.Args.OfType<Fn>().FirstOrDefault(g => g.Name == "ln");
                if (ln != null)
                {
                    var p = Make.Mul(f.Args.Where(a => a != ln));
                    var integral = Antiderivative(p, x, depth + 1);
                    if (p.Same(Make.Pow(symbol, Num.MinusOne)) && ln.Args[0] is Sym)
                        return Make.Mul(Num.Half, Make.Pow(ln, new Num(2)));
                    var rest = integral == null || Polynomial(p, x) == null ? null : Antiderivative(Expand(Make.Mul(integral, Derive(ln, x))), x, depth + 1);
                    return rest == null ? null : Make.Sub(Make.Mul(integral, ln), rest);
                }
                return null;
            }

            // f(a*x + b): the known integral divided by a
            var argument = f.Name == "^" && !Contains(f.Args[0], x) ? f.Args[1] : f.Args[0];
            var linear = Polynomial(argument, x);
            if (f.Name == "^" && argument == f.Args[0] && f.Args[1].Same(Num.MinusOne) && Exact(linear) is { Count: 3 } q && q[1].IsZero && q[0].Sign * q[2].Sign > 0)
            {
                var root = Make.Sqrt(Make.Div(q[2], q[0])); // 1/(a*x^2 + c)
                return Make.Mul(Make.Pow(Make.Sqrt(Make.Mul(q[0], q[2])), Num.MinusOne), new Num(q[2].Sign), Functions.Apply("atan", Make.Mul(root, symbol)));
            }
            if (linear == null || linear.Count != 2)
                return null;
            var u = argument;
            Expr F(string name) => Functions.Apply(name, u);
            Expr outer;
            switch (f.Name)
            {
                case "^" when u == f.Args[0]:
                    if (Contains(f.Args[1], x))
                        return null;
                    outer = f.Args[1].Same(Num.MinusOne) ? Functions.Apply("ln", Functions.Apply("abs", u))
                        : Make.Div(Make.Pow(u, Make.Add(f.Args[1], Num.One)), Make.Add(f.Args[1], Num.One));
                    break;
                case "^": outer = Make.Div(f, Functions.Apply("ln", f.Args[0])); break;
                case "sin": outer = Make.Neg(F("cos")); break;
                case "cos": outer = F("sin"); break;
                case "tan": outer = Make.Neg(Functions.Apply("ln", Functions.Apply("abs", F("cos")))); break;
                case "sinh": outer = F("cosh"); break;
                case "cosh": outer = F("sinh"); break;
                case "ln": outer = Make.Sub(Make.Mul(u, f), u); break;
                case "atan": outer = Make.Sub(Make.Mul(u, f), Make.Mul(Num.Half, Functions.Apply("ln", Make.Add(Num.One, Make.Pow(u, new Num(2)))))); break;
                default: return null;
            }
            return Make.Div(outer, linear[1]);
        }

        /// <summary>The area between two limits, exact if possible.</summary>
        public static Expr Integrate(Expr e, string x, Expr from, Expr to)
        {
            bool numbers = Numeric.TryEval(from, out var a) & Numeric.TryEval(to, out var b) && a.Imaginary == 0 && b.Imaginary == 0;
            double? area = null;
            if (numbers)
            {
                area = Area(e, x, a.Real, b.Real);
                if (area == null)
                    throw new CalcException("the function is not defined everywhere between the limits, or the area is endless");
            }
            var integral = Antiderivative(e, x, 0) ?? Antiderivative(Expand(e), x, 0);
            if (integral != null)
            {
                var exact = Make.Sub(Substitute(integral, x, to), Substitute(integral, x, from));
                if (!numbers || Numeric.TryEval(exact, out var value) && Complex.Abs(value - area.Value) <= 1e-6 * Math.Max(1, Math.Abs(area.Value)))
                    return exact;
            }
            return area != null ? new Real(area.Value) : throw new CalcException("no integral found");
        }

        // Simpson with smaller steps where it is needed, null if there is a gap
        static double? Area(Expr e, string x, double a, double b)
        {
            int calls = 0;
            bool failed = false;
            double F(double at)
            {
                calls++;
                if (Numeric.TryEval(e, out var v, x, at) && Math.Abs(v.Imaginary) < 1e-9 && Math.Abs(v.Real) < 1e12)
                    return v.Real;
                failed = true;
                return 0;
            }
            double Part(double a, double fa, double m, double fm, double b, double fb, double whole, double error, int depth)
            {
                double l = (a + m) / 2, r = (m + b) / 2, fl = F(l), fr = F(r);
                double left = (m - a) / 6 * (fa + 4 * fl + fm), right = (b - m) / 6 * (fm + 4 * fr + fb);
                double difference = left + right - whole;
                if (depth <= 0 && Math.Abs(difference) > 1e-6 * Math.Max(1, Math.Abs(whole)) || calls > 2_000_000)
                    failed = true;
                if (failed || depth <= 0 || Math.Abs(difference) <= 15 * error)
                    return left + right + difference / 15;
                return Part(a, fa, l, fl, m, fm, left, error / 2, depth - 1) + Part(m, fm, r, fr, b, fb, right, error / 2, depth - 1);
            }

            double sum = 0;
            const int Pieces = 32; // so that no narrow peak is missed right at the beginning
            for (int i = 0; i < Pieces && !failed; i++)
            {
                double l = a + (b - a) * i / Pieces, r = a + (b - a) * (i + 1) / Pieces, m = (l + r) / 2;
                double fl = F(l), fm = F(m), fr = F(r);
                sum += Part(l, fl, m, fm, r, fr, (r - l) / 6 * (fl + 4 * fm + fr), 1e-13, 40);
            }
            return failed ? null : sum;
        }

        // ---- solve ------------------------------------------------------------------------------

        /// <summary>All solutions. approximate says that they were searched and that there can be more.</summary>
        public static List<Expr> Solve(Expr equation, string x, out bool approximate)
        {
            approximate = false;
            var e = equation is Fn { Name: "==" } q ? Make.Sub(q.Args[0], q.Args[1]) : equation;
            var (above, below) = Fraction(e);
            var p = Polynomial(above, x) ?? Polynomial(Cancel(e), x);
            if (p == null)
            {
                var inverse = Isolate(above, x);
                if (inverse != null)
                    return inverse;
                approximate = true;
                return Search(e, x);
            }
            if (p.Count == 0)
                throw new CalcException($"true for every {x}");

            var result = new List<Expr>();
            var exact = Exact(p);
            if (exact != null)
            {
                result.AddRange(RationalRoots(ref exact));
                p = exact.Cast<Expr>().ToList();
            }
            if (p.Count == 2)
                result.Add(Make.Neg(Make.Div(p[0], p[1])));
            else if (p.Count == 3)
            {
                var root = Make.Sqrt(Simplify(Make.Sub(Make.Pow(p[1], new Num(2)), Make.Mul(new Num(4), p[0], p[2]))));
                foreach (var sign in new[] { Num.MinusOne, Num.One })
                    result.Add(Expand(Make.Div(Make.Add(Make.Neg(p[1]), Make.Mul(sign, root)), Make.Mul(new Num(2), p[2]))));
            }
            else if (p.Count > 3)
            {
                if (p.Any(c => !Numeric.TryEval(c, out _)))
                    throw new CalcException($"with other variables only up to {x}^2");
                approximate = true;
                result.AddRange(Roots(p.Select(c => Numeric.Eval(c)).ToArray()).Select(r => (Expr)new Real(r)));
            }

            var different = new List<Expr>();
            foreach (var r in result)
                if (!different.Any(d => d.Same(r)) && !(Contains(below, x) && Numeric.TryEval(Substitute(below, x, r), out var zero) && Complex.Abs(zero) < 1e-12))
                    different.Add(r);
            different.Sort((a, b) => Numeric.TryEval(a, out var u) && Numeric.TryEval(b, out var v)
                ? (u.Real != v.Real ? u.Real.CompareTo(v.Real) : u.Imaginary.CompareTo(v.Imaginary)) : 0);
            return different;
        }

        // 2^x - 8, ln(x) - 1: undo what was done to x, step by step
        static List<Expr> Isolate(Expr e, string x)
        {
            Expr left = e, right = Num.Zero;
            for (int i = 0; i < 50; i++)
            {
                if (left is Sym)
                    return new List<Expr> { right };
                var f = (Fn)left;
                if (f.Args.Count(a => Contains(a, x)) != 1)
                    return null;
                var inner = f.Args.First(a => Contains(a, x));
                switch (f.Name)
                {
                    case "+": right = Make.Sub(right, Make.Add(f.Args.Where(a => a != inner))); break;
                    case "*": right = Make.Div(right, Make.Mul(f.Args.Where(a => a != inner))); break;
                    case "^" when inner == f.Args[1]:
                        if (!Numeric.TryEval(right, out var v) || v.Imaginary != 0 || v.Real <= 0)
                            return v.Imaginary == 0 && v.Real <= 0 && Numeric.TryEval(right, out _) ? new List<Expr>() : null;
                        right = Make.Div(Functions.Apply("ln", right), Functions.Apply("ln", f.Args[0]));
                        right = Functions.Logarithm(right);
                        break;
                    case "^" when f.Args[1].Same(Num.Half):
                        if (Numeric.TryEval(right, out var r) && r.Imaginary == 0 && r.Real < 0)
                            return new List<Expr>(); // a root is never negative
                        right = Make.Pow(right, new Num(2));
                        break;
                    case "ln": right = Make.Pow(Sym.E, right); break;
                    default: return null;
                }
                left = inner;
                if (Polynomial(left, x) is { Count: > 2 })
                    return null;
            }
            return null;
        }

        // all roots at once (Durand-Kerner), good for the degrees that are used here
        static List<Complex> Roots(Complex[] p)
        {
            int n = p.Length - 1;
            var c = p.Select(v => v / p[n]).ToArray();
            double radius = 1 + c.Take(n).Max(v => Complex.Abs(v));
            var roots = Enumerable.Range(0, n).Select(i => Complex.FromPolarCoordinates(Math.Min(radius, 2), 2 * Math.PI * i / n + 0.4)).ToArray();
            Complex Value(Complex x)
            {
                Complex v = 0;
                for (int i = n; i >= 0; i--) v = v * x + c[i];
                return v;
            }
            for (int step = 0; step < 2000; step++)
            {
                double change = 0;
                for (int i = 0; i < n; i++)
                {
                    Complex d = 1;
                    for (int j = 0; j < n; j++)
                        if (j != i) d *= roots[i] - roots[j];
                    var delta = Value(roots[i]) / d;
                    if (Complex.IsNaN(delta) || Complex.IsInfinity(delta))
                        throw new CalcException("the equation can not be solved");
                    roots[i] -= delta;
                    change = Math.Max(change, Complex.Abs(delta));
                }
                if (change < 1e-15)
                    break;
            }
            return roots.Select(r => new Complex(r.Real, Math.Abs(r.Imaginary) < 1e-10 ? 0 : r.Imaginary)).ToList();
        }

        // a change of the sign between two points, then half the distance until it is exact
        static List<Expr> Search(Expr e, string x)
        {
            var names = new SortedSet<string>();
            Variables(e, names);
            if (names.Count > 1)
                throw new CalcException("this equation can only be solved with a single variable");
            double? F(double at) => Numeric.TryEval(e, out var v, x, at) && Math.Abs(v.Imaginary) < 1e-12 ? v.Real : null;

            var result = new List<Expr>();
            void Add(double root)
            {
                if (Math.Abs(root - Math.Round(root)) < 1e-12 && F(Math.Round(root)) is { } v && Math.Abs(v) < 1e-12)
                    root = Math.Round(root);
                if (!result.Any(r => Math.Abs(((Real)r).Value.Real - root) < 1e-9))
                    result.Add(new Real(root));
            }

            const double Step = 0.0317; // no fraction of pi or 1
            double? last = null;
            for (double at = -100; at <= 100 && result.Count < 100; at += Step)
            {
                double? value = F(at);
                if (value == 0)
                    Add(at);
                else if (value != null && last != null && Math.Sign(value.Value) != Math.Sign(last.Value) && last != 0)
                {
                    double a = at - Step, b = at, fa = last.Value;
                    for (int i = 0; i < 100; i++)
                    {
                        double m = (a + b) / 2;
                        if (F(m) is not { } fm)
                            break;
                        if (Math.Sign(fm) == Math.Sign(fa)) { a = m; fa = fm; }
                        else b = m;
                    }
                    if (F(b) is { } end && Math.Abs(end) < 1e-6) // otherwise it jumps from -infinity to infinity
                        Add(b);
                }
                last = value;
            }
            return result;
        }

        /// <summary>Several linear equations.</summary>
        public static Expr SolveSystem(Expr[] equations, string[] names)
        {
            var rows = new List<Expr[]>();
            foreach (var equation in equations)
            {
                var rest = equation is Fn { Name: "==" } q ? Make.Sub(q.Args[0], q.Args[1]) : equation;
                var row = new Expr[names.Length + 1];
                for (int i = 0; i < names.Length; i++)
                {
                    var p = Polynomial(rest, names[i]);
                    if (p == null || p.Count > 2 || p.Count == 2 && names.Any(n => Contains(p[1], n)))
                        throw new CalcException("several equations must be linear");
                    row[i] = p.Count == 2 ? p[1] : Num.Zero;
                    rest = p.Count > 0 ? p[0] : Num.Zero;
                }
                row[^1] = Make.Neg(rest);
                rows.Add(row);
            }

            int used = 0;
            var pivots = new List<int>();
            for (int column = 0; column < names.Length && used < rows.Count; column++)
            {
                int found = rows.FindIndex(used, r => !r[column].IsZero);
                if (found < 0)
                    continue;
                (rows[used], rows[found]) = (rows[found], rows[used]);
                var divisor = rows[used][column];
                rows[used] = rows[used].Select(c => Simplify(Make.Div(c, divisor))).ToArray();
                for (int i = 0; i < rows.Count; i++)
                    if (i != used && !rows[i][column].IsZero)
                    {
                        var factor = rows[i][column];
                        rows[i] = rows[i].Select((c, j) => Simplify(Make.Sub(c, Make.Mul(factor, rows[used][j])))).ToArray();
                    }
                pivots.Add(column);
                used++;
            }
            if (rows.Skip(used).Any(r => !r[^1].IsZero))
                throw new CalcException("no solution");
            return new Fn("list", pivots.Select((column, i) => (Expr)new Fn("->", new Sym(names[column]),
                Make.Sub(rows[i][^1], Make.Add(Enumerable.Range(0, names.Length).Where(j => j != column).Select(j => Make.Mul(rows[i][j], new Sym(names[j])))))))
                .ToArray());
        }
    }
}
