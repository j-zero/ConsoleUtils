using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace bits
{
    /// <summary>Functions for programmers (fixed sizes, single bits, checksums), for lists and matrices.</summary>
    static class Extras
    {
        public static readonly string[][] Known =
        {
            new[] { "int8 int16 int32 int64 uint8 uint16 uint32 uint64", "1" },
            new[] { "int uint swapbytes reversebits", "1 2" },
            new[] { "rol ror", "2 3" },
            new[] { "bits", "2 3" },
            new[] { "fields testbit setbit clearbit togglebit", "2" },
            new[] { "crc32 md5 sha1 sha256 sha512 bytes", "1" },
            new[] { "date unixtime weekday", "1" },
            new[] { "total mean median variance stdev sort length", "*" },
            new[] { "det inverse transpose", "1" },
            new[] { "dot", "2" },
        };

        public static bool Contains(string name) => Known.Any(k => k[0].Split(' ').Contains(name));

        public static Expr Apply(string name, Expr[] a)
        {
            switch (name)
            {
                case "total": case "mean": case "median": case "variance": case "stdev": case "sort": case "length": return Statistics(name, a);
                case "det": case "inverse": case "transpose": case "dot": return Matrix(name, a);
                case "crc32": case "md5": case "sha1": case "sha256": case "sha512": case "bytes": return Checksum(name, a[0]);
            }
            if (a[0] is Fn { Name: "list" } list && name != "date")
                return new Fn("list", list.Args.Select(x => Apply(name, a.Skip(1).Prepend(x).ToArray())).ToArray());
            if (name is "int" && a.Length == 1)
                return Functions.Apply("trunc", a);
            var range = a.Length == 2 && name == "bits" && a[1] is Fn { Name: ".." } r ? r.Args : a.Skip(1).ToArray();
            if (name == "fields")
                range = a[1] is Fn { Name: "list" } widths ? widths.Args : throw new CalcException("fields expects a number and the widths: fields(0xC0A8, {4, 4, 8})");
            var numbers = range.Prepend(a[0]).ToArray();
            if (numbers.Any(n => n is not Num))
                return numbers.Any(n => n is Real or Str) ? throw new CalcException($"{name} needs whole numbers") : new Fn(name, a);
            if (numbers.Any(n => !((Num)n).IsInteger))
                throw new CalcException($"{name} needs whole numbers");
            var x = ((Num)a[0]).N;
            int[] p = range.Select(n => ((Num)n).N is var v && v >= 0 && v <= 65536 ? (int)v : throw new CalcException($"{name}: {n} is out of range")).ToArray();

            if (name.StartsWith("int") || name.StartsWith("uint"))
            {
                bool signed = name[0] == 'i';
                string size = name.Substring(signed ? 3 : 4);
                return new Num(Wrap(x, size.Length > 0 ? int.Parse(size) : p.Length > 0 ? p[0] : 32, signed));
            }
            switch (name)
            {
                case "rol": case "ror":
                {
                    int width = Width(x, p.Length > 1 ? p[1] : 32), by = p[0] % width;
                    if (name == "ror") by = (width - by) % width;
                    var u = Wrap(x, width, false);
                    return new Num(Wrap(u << by | u >> width - by, width, false));
                }
                case "swapbytes":
                {
                    int width = Width(x, p.Length > 0 ? p[0] : Natural(x));
                    if (width % 8 != 0) throw new CalcException("the size must be a multiple of 8 bits");
                    byte[] bytes = Wrap(x, width, false).ToByteArray(isUnsigned: true);
                    Array.Resize(ref bytes, width / 8);
                    return new Num(new BigInteger(bytes, isUnsigned: true, isBigEndian: true));
                }
                case "reversebits":
                {
                    int width = Width(x, p.Length > 0 ? p[0] : Natural(x));
                    var u = Wrap(x, width, false);
                    var result = BigInteger.Zero;
                    for (int i = 0; i < width; i++) result = result << 1 | (u >> i & 1);
                    return new Num(result);
                }
                case "bits":
                {
                    int high = Math.Max(p[0], p[^1]), low = Math.Min(p[0], p[^1]);
                    return new Num(x >> low & (BigInteger.One << high - low + 1) - 1);
                }
                case "fields":
                {
                    if (p.Any(w => w == 0)) throw new CalcException("a field needs at least one bit");
                    int rest = p.Sum();
                    return new Fn("list", p.Select(w => (Expr)new Num(x >> (rest -= w) & (BigInteger.One << w) - 1)).ToArray());
                }
                case "testbit": return (x >> p[0] & 1).IsZero ? Num.Zero : Num.One;
                case "setbit": return new Num(x | BigInteger.One << p[0]);
                case "clearbit": return new Num(x & ~(BigInteger.One << p[0]));
                case "togglebit": return new Num(x ^ BigInteger.One << p[0]);
                default: throw new CalcException($"{name} can not be used here"); // dates are handled by the calculator
            }
        }

        static int Natural(BigInteger x)
        {
            int width = 8;
            while (width < x.GetBitLength() + (x.Sign < 0 ? 1 : 0)) width *= 2;
            return width;
        }

        static int Width(BigInteger x, int width) =>
            width == 0 ? throw new CalcException("the size must be at least 1 bit")
            : x.Sign >= 0 && x.GetBitLength() > width ? throw new CalcException($"the number has more than {width} bits, give the size as the last argument") : width;

        static BigInteger Wrap(BigInteger x, int width, bool signed)
        {
            if (width == 0) throw new CalcException("the size must be at least 1 bit");
            x &= (BigInteger.One << width) - 1;
            return signed && x >> width - 1 == 1 ? x - (BigInteger.One << width) : x;
        }

        // ---- checksums --------------------------------------------------------------------------

        static Expr Checksum(string name, Expr e)
        {
            byte[] data;
            if (name == "bytes")
                return new Str(e is Str text ? Input.ReadBytes(Encoding.UTF8.GetString(text.Data) + " ") ?? throw new CalcException("bytes expects hex bytes: bytes(\"de ad be ef\")") : Bytes(e), true);
            data = e is Str s ? s.Data : Bytes(e);
            switch (name)
            {
                case "md5": return new Str(MD5.HashData(data), true);
                case "sha1": return new Str(SHA1.HashData(data), true);
                case "sha256": return new Str(SHA256.HashData(data), true);
                case "sha512": return new Str(SHA512.HashData(data), true);
            }
            uint crc = uint.MaxValue;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 1) != 0 ? crc >> 1 ^ 0xedb88320 : crc >> 1;
            }
            return new Num(~crc);
        }

        static byte[] Bytes(Expr e) => e is Num { IsInteger: true, Sign: >= 0 } n ? n.N.ToByteArray(true, true) : throw new CalcException("checksums need a text in quotes or a number");

        // ---- lists --------------------------------------------------------------------------------

        static Expr Statistics(string name, Expr[] a)
        {
            var values = a.Length == 1 && a[0] is Fn { Name: "list" } list ? list.Args : a;
            var count = new Num(values.Length);
            if (name == "length") return count;
            if (values.Length == 0) throw new CalcException("the list is empty");
            var sum = Make.Add(values);
            switch (name)
            {
                case "total": return sum;
                case "mean": return Make.Div(sum, count);
                case "sort": case "median":
                    var sorted = values.ToArray();
                    Array.Sort(sorted, Calculator.Order);
                    if (name == "sort") return new Fn("list", sorted);
                    int half = sorted.Length / 2;
                    return sorted.Length % 2 == 1 ? sorted[half] : Make.Mul(Num.Half, Make.Add(sorted[half - 1], sorted[half]));
                default:
                    if (values.Length < 2) throw new CalcException($"{name} needs at least two values");
                    var mean = Make.Div(sum, count);
                    var variance = Make.Div(Algebra.Expand(Make.Add(values.Select(v => Make.Pow(Make.Sub(v, mean), new Num(2))))), count - Num.One);
                    return name == "variance" ? variance : Make.Sqrt(variance);
            }
        }

        // ---- matrices: {{1, 2}, {3, 4}} -------------------------------------------------------------

        static Expr[][] Rows(Expr e)
        {
            if (e is not Fn { Name: "list" } l || l.Args.Length == 0 || l.Args.Any(r => r is not Fn { Name: "list" }))
                throw new CalcException("a matrix is written as {{1, 2}, {3, 4}}");
            var rows = l.Args.Select(r => ((Fn)r).Args).ToArray();
            if (rows[0].Length == 0 || rows.Any(r => r.Length != rows[0].Length))
                throw new CalcException("the rows of the matrix do not have the same length");
            return rows;
        }

        static Expr FromRows(IEnumerable<IEnumerable<Expr>> rows) => new Fn("list", rows.Select(r => (Expr)new Fn("list", r.ToArray())).ToArray());

        static Expr Matrix(string name, Expr[] a)
        {
            if (name == "dot")
            {
                bool IsVector(Expr e) => e is Fn { Name: "list" } l && l.Args.All(x => x is not Fn { Name: "list" });
                bool rowVector = IsVector(a[0]), columnVector = IsVector(a[1]);
                var left = rowVector ? new[] { ((Fn)a[0]).Args } : Rows(a[0]);
                var right = columnVector ? ((Fn)a[1]).Args.Select(x => new[] { x }).ToArray() : Rows(a[1]);
                if (left[0].Length != right.Length)
                    throw new CalcException($"the sizes do not fit: {left[0].Length} columns and {right.Length} rows");
                var product = left.Select(row => Enumerable.Range(0, right[0].Length).Select(c => Make.Add(row.Select((v, i) => Make.Mul(v, right[i][c])))).ToArray()).ToArray();
                return rowVector && columnVector ? product[0][0] : rowVector ? new Fn("list", product[0]) : columnVector ? new Fn("list", product.Select(r => r[0]).ToArray()) : FromRows(product);
            }

            var m = Rows(a[0]);
            int n = m.Length;
            if (name == "transpose")
                return FromRows(Enumerable.Range(0, m[0].Length).Select(c => m.Select(r => r[c])));
            if (m[0].Length != n)
                throw new CalcException($"{name} needs as many rows as columns");
            if (n > 50)
                throw new CalcException("the matrix is too large");

            // Gauss with the unit matrix at the side
            var rows = m.Select((r, i) => r.Concat(Enumerable.Range(0, n).Select(j => (Expr)(i == j ? Num.One : Num.Zero))).ToArray()).ToArray();
            Expr det = Num.One;
            for (int c = 0; c < n; c++)
            {
                int pivot = Enumerable.Range(c, n - c).Where(i => !rows[i][c].IsZero).DefaultIfEmpty(-1).First();
                if (pivot < 0)
                    return name == "det" ? Num.Zero : throw new CalcException("this matrix has no inverse");
                if (pivot != c)
                {
                    (rows[c], rows[pivot]) = (rows[pivot], rows[c]);
                    det = Make.Neg(det);
                }
                var divisor = rows[c][c];
                det = Make.Mul(det, divisor);
                rows[c] = rows[c].Select(v => Simple(Make.Div(v, divisor))).ToArray();
                for (int i = 0; i < n; i++)
                    if (i != c && !rows[i][c].IsZero)
                    {
                        var factor = rows[i][c];
                        rows[i] = rows[i].Select((v, j) => Simple(Make.Sub(v, Make.Mul(factor, rows[c][j])))).ToArray();
                    }
            }
            return name == "det" ? Simple(det) : FromRows(rows.Select(r => r.Skip(n)));
        }

        static Expr Simple(Expr e) => e is Num ? e : Algebra.Simplify(e);

        // ---- limits -------------------------------------------------------------------------------

        public static Expr Limit(Expr f, string x, Expr to, out bool approximate)
        {
            approximate = false;
            var t = new Sym("t'"); // goes to 0
            bool infinite = to is Sym { Name: "inf" } || to is Fn { Name: "*" } m && m.Args.Any(a => a is Sym { Name: "inf" });
            bool negative = infinite && to is not Sym;
            var g = Algebra.Substitute(f, x, infinite ? Make.Div(negative ? Num.MinusOne : Num.One, t) : Make.Add(to, t));

            // a quotient: when both parts go to 0, their derivatives have the same limit
            try
            {
                var (above, below) = Algebra.Quotient(g);
                for (int i = 0; i < 12; i++)
                {
                    Expr u = Algebra.Simplify(Algebra.Substitute(above, t.Name, Num.Zero)), v = Algebra.Simplify(Algebra.Substitute(below, t.Name, Num.Zero));
                    if (!v.IsZero)
                        return Algebra.Simplify(Make.Div(u, v));
                    if (!u.IsZero)
                        break;
                    above = Algebra.Derive(above, t.Name);
                    below = Algebra.Derive(below, t.Name);
                    (above, below) = Algebra.Quotient(Make.Div(above, below));
                }
            }
            catch (CalcException) { }

            double? right = Approach(g, t.Name, 1), left = infinite ? right : Approach(g, t.Name, -1);
            if (right == null || left == null || right != left && !(Math.Abs(right.Value - left.Value) < 1e-6 * Math.Max(1, Math.Abs(right.Value))))
                throw new CalcException("no limit found");
            if (double.IsInfinity(right.Value))
                return right > 0 ? new Sym("inf") : new Fn("*", Num.MinusOne, new Sym("inf"));
            approximate = true;
            return new Real(double.Parse(right.Value.ToString("G8", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture));
        }

        static double? Approach(Expr g, string t, int sign)
        {
            var v = new double[4];
            for (int i = 0; i < v.Length; i++)
            {
                double at = sign * Math.Pow(10, -3 - i);
                Complex value;
                try { value = Numeric.Eval(g, t, at); }
                catch (CalcException) { return null; }
                if (Complex.IsNaN(value) || Math.Abs(value.Imaginary) > 1e-9 * (1 + Math.Abs(value.Real))) return null;
                v[i] = value.Real;
            }
            if (Math.Abs(v[3]) > 1.5 * Math.Abs(v[2]) && Math.Abs(v[2]) > 1.5 * Math.Abs(v[1]) && Math.Abs(v[3]) > 100)
                return v[3] > 0 ? double.PositiveInfinity : double.NegativeInfinity;
            double d1 = Math.Abs(v[2] - v[1]), d2 = Math.Abs(v[3] - v[2]), size = Math.Max(1, Math.Abs(v[3]));
            if (d2 > 1e-4 * size || d2 > d1 && d2 > 1e-7 * size)
                return null;
            double better = v[3] + (v[3] - v[2]) / 9; // the error usually gets 10 times smaller with each step
            return Math.Abs(better) < 1e-6 && Math.Abs(v[3]) < Math.Abs(v[2]) ? 0 : better;
        }
    }
}
