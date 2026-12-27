using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace bits
{
    /// <summary>
    /// Reads a formula. Nothing is calculated here, the result only has the structure of the text.
    /// From weak to strong: = :=, /., ->, ==, |, xor, &amp;, shifts, + -, * / mod, sign, ^, !
    /// </summary>
    public class Parser
    {
        readonly string _text;
        int _pos, _depth;

        readonly Func<string, bool> _isUnit;
        bool _noUnits;
        int _lists; // inside of how many lists of arguments

        Parser(string text, Func<string, bool> isUnit) { _text = text; _isUnit = isUnit; }

        /// <param name="isUnit">Decides if a name behind a number is a unit.</param>
        public static Expr Parse(string text, Func<string, bool> isUnit)
        {
            var parser = new Parser(text, isUnit);
            var result = parser.Statement();
            parser.Skip();
            if (parser._pos < text.Length)
                throw parser.Error();
            return result;
        }

        CalcException Error() => new CalcException(_pos >= _text.Length ? "the formula is not complete" : $"unexpected \"{_text[_pos]}\" at position {_pos + 1}");

        void Skip()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                _pos++;
        }

        bool Take(string token)
        {
            Skip();
            if (string.CompareOrdinal(_text, _pos, token, 0, token.Length) != 0)
                return false;
            if (char.IsLetter(token[0]) && _pos + token.Length < _text.Length && IsNamePart(_text[_pos + token.Length]))
                return false; // "order" does not begin with "or"
            _pos += token.Length;
            return true;
        }

        void Expect(string token)
        {
            if (!Take(token))
                throw Error();
        }

        char Peek(int ahead = 0) => _pos + ahead < _text.Length ? _text[_pos + ahead] : '\0';
        static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || UnitTable.IsNameChar(c) || c == '_';

        Expr Statement()
        {
            var left = Replace();
            if (Take(":="))
                return new Fn(":=", left, Replace());
            if (Peek() == '=' && Peek(1) != '=' && Take("="))
                return new Fn("=", left, Replace());
            if (Take("in") || Take("to"))
                return new Fn("in", left, Unit(true, left));
            return left;
        }

        // ---- units: km/h, m/s^2, N m -------------------------------------------------------------------

        /// <summary>A unit behind a number, null if there is none.</summary>
        Expr Unit(bool alone = false, Expr value = null)
        {
            var result = UnitName(true);
            if (result == null)
            {
                if (!alone)
                    return null;
                Skip();
                int from = _pos;
                while (_pos < _text.Length && UnitTable.IsNameChar(_text[_pos])) _pos++;
                throw from == _pos ? new CalcException("a unit is missing")
                    : IsNumeric(value) || value is Fn { Name: "quantity" } ? new UnitException($"unknown unit {_text.Substring(from, _pos - from)}")
                    : new CalcException($"unknown unit {_text.Substring(from, _pos - from)}"); // path to file
            }
            while (true)
            {
                int before = _pos;
                Skip();
                string op = Peek() == '/' ? "/" : "*";
                if (Peek() is '/' or '*' or '·')
                    _pos++;
                else if (_pos == before)
                    return result;
                var next = UnitName(op == "/" && _text[_pos - 1] == '/' && !_text.Substring(_pos).StartsWith("in ")); // 5 km in mi
                if (next == null)
                {
                    _pos = before;
                    return result;
                }
                result = new Fn(op, result, next);
            }
        }

        Expr UnitName(bool inch)
        {
            int before = _pos;
            bool attached = _pos > 0 && char.IsDigit(_text[_pos - 1]);
            Skip();
            attached &= _pos == before;
            int start = _pos;
            while (_pos < _text.Length && UnitTable.IsNameChar(_text[_pos]))
                _pos++;
            string name = _text.Substring(start, _pos - start);
            if (name.Length == 0 || name is "or" or "and" or "xor" or "mod" or "to" || name == "in" && !inch || Peek() is '(' or '[' or '_' || char.IsAsciiDigit(Peek()) || !_isUnit(name))
            {
                _pos = before;
                return null;
            }
            // 2m can also be 2 times the variable m
            Expr unit = new Fn(attached && name.Length == 1 ? "unit?" : "unit", new Sym(name));
            int power = Peek() switch { '²' => 2, '³' => 3, _ => 0 };
            if (power > 0)
                _pos++;
            else if (Peek() == '^')
            {
                int digits = _pos + 1;
                bool negative = digits < _text.Length && _text[digits] == '-';
                if (negative) digits++;
                int end = digits;
                while (end < _text.Length && char.IsAsciiDigit(_text[end])) end++;
                if (end == digits || end - digits > 3)
                    return unit;
                power = int.Parse(_text.AsSpan(digits, end - digits)) * (negative ? -1 : 1);
                _pos = end;
            }
            return power == 0 ? unit : new Fn("^", unit, new Num(power));
        }

        Expr Replace()
        {
            var left = Rule();
            while (Take("/."))
                left = new Fn("/.", left, Rule());
            return left;
        }

        Expr Rule()
        {
            var left = Compare();
            return Take("->") ? new Fn("->", left, Compare()) : left;
        }

        Expr Compare()
        {
            var left = Or();
            foreach (string op in new[] { "==", "!=", "<=", ">=", "<", ">" })
                if (Take(op))
                    return new Fn(op, left, Or());
            return left;
        }

        Expr Or()
        {
            var left = Xor();
            while (Take("|") || Take("or"))
                left = new Fn("or", left, Xor());
            return left;
        }

        Expr Xor()
        {
            var left = And();
            while (Take("xor"))
                left = new Fn("xor", left, And());
            return left;
        }

        Expr And()
        {
            var left = Shift();
            while (Take("&") || Take("and"))
                left = new Fn("and", left, Shift());
            return left;
        }

        Expr Shift()
        {
            var left = Sum();
            while (true)
                if (Take("<<")) left = new Fn("shl", left, Sum());
                else if (Take(">>")) left = new Fn("shr", left, Sum());
                else return left;
        }

        Expr Sum()
        {
            var left = Product();
            while (true)
            {
                Skip();
                if (Peek() == '-' && Peek(1) == '>')
                    return left;
                if (Take("+")) left = new Fn("+", left, Product());
                else if (Take("-") || Take("−")) left = new Fn("-", left, Product());
                else return left;
            }
        }

        Expr Product()
        {
            var left = Sign();
            while (true)
            {
                Skip();
                if (Peek() == '/' && Peek(1) == '.' && !char.IsDigit(Peek(2)))
                    return left;
                if (Take("*") || Take("·") || Take("×")) left = new Fn("*", left, Sign());
                else if (Take("/") || Take("÷")) left = new Fn("/", left, Sign());
                else if (Take("%") || Take("mod")) left = new Fn("mod", left, Sign());
                else if (StartsImplicit()) left = new Fn("*", left, Power());
                else return left;
            }
        }

        Expr Sign()
        {
            if (++_depth > 400)
                throw new CalcException("the formula is nested too deep");
            Expr result;
            if (Take("-") || Take("−"))
            {
                result = Sign();
                result = result is Fn { Name: "quantity" } q ? new Fn("quantity", new Fn("neg", q.Args[0]), q.Args[1]) : new Fn("neg", result); // -40 °F
            }
            else if (Take("+")) result = Sign();
            else if (Take("~") || Take("not")) result = new Fn("not", Sign());
            else
            {
                result = Power();
                if (!_noUnits && result is Fn && IsNumeric(result) && Unit() is { } unit) // 10^-34 J, (2 + 3) h
                    result = new Fn("quantity", result, unit);
            }
            _depth--;
            return result;
        }

        /// <summary>2x, 2(x + 1), x^3 Sin[x]: as strong as *, so 1/2x is x/2 like in Mathematica.</summary>
        bool StartsImplicit()
        {
            char c = Peek();
            if (c == '(' || c == 'π' || c == '√')
                return true;
            if (!char.IsLetter(c))
                return false;
            foreach (string word in new[] { "xor", "or", "and", "mod", "in", "to" })
                if (string.CompareOrdinal(_text, _pos, word, 0, word.Length) == 0 && !IsNamePart(Peek(word.Length)))
                    return false;
            return true;
        }

        static bool IsNumeric(Expr e) => e is Num || e is Fn { Name: "+" or "-" or "*" or "/" or "^" or "neg" } f && f.Args.All(IsNumeric);

        Expr Power()
        {
            var left = Postfix();
            Skip();
            if (Take("**") || Take("^"))
            {
                bool before = _noUnits;
                _noUnits = true; // 3^2m is 9m
                var exponent = Sign(); // from the right: 2^3^2 = 2^9
                _noUnits = before;
                return new Fn("^", left, exponent);
            }
            return left;
        }

        Expr Postfix()
        {
            var left = Operand();
            while (true)
            {
                Skip();
                if (Peek() == '!' && Peek(1) != '=' && Take("!"))
                    left = new Fn("factorial", left);
                else if (Peek() is '²' or '³')
                    left = new Fn("^", left, new Num(_text[_pos++] == '²' ? 2 : 3));
                else
                    return left;
            }
        }

        Expr Operand()
        {
            Skip();
            char c = Peek();
            if (char.IsAsciiDigit(c) || c == '.' && char.IsAsciiDigit(Peek(1)) || c == '#')
                return Number();
            if (Take("("))
            {
                bool before = _noUnits;
                _noUnits = false;
                var inner = Replace();
                _noUnits = before;
                Expect(")");
                return inner;
            }
            if (Take("{"))
                return new Fn("list", Arguments("}"));
            if (c is '"' or '\'')
                return Text(c);
            if (Take("%"))
                return new Sym("ans");
            if (Take("π"))
                return Sym.Pi;
            if (Take("√"))
                return new Fn("sqrt", Postfix());
            if (!UnitTable.IsNameChar(c) && c != '_')
                throw Error();

            int start = _pos;
            while (IsNamePart(Peek()))
                _pos++;
            string name = _text.Substring(start, _pos - start);
            if (Peek() == '(' && Take("("))
                return new Fn(name, Arguments(")"));
            if (Peek() == '[' && Take("["))
                return new Fn(name, Arguments("]"));
            return new Sym(name.EndsWith('_') && name.Length > 1 ? name.Substring(0, name.Length - 1) : name); // f[x_] := ...
        }

        Expr[] Arguments(string end)
        {
            var args = new List<Expr>();
            if (Take(end))
                return args.ToArray();
            _lists++;
            bool before = _noUnits;
            _noUnits = false;
            do
            {
                var arg = Replace();
                args.Add(Take("..") ? new Fn("..", arg, Replace()) : arg); // bits 15..12
            }
            while (Take(","));
            Expect(end);
            _noUnits = before;
            _lists--;
            return args.ToArray();
        }

        Expr Text(char quote)
        {
            int end = _text.IndexOf(quote, _pos + 1);
            if (end < 0)
                throw new CalcException("the quote at the end is missing");
            string text = _text.Substring(_pos + 1, end - _pos - 1);
            _pos = end + 1;
            return new Str(System.Text.Encoding.UTF8.GetBytes(text));
        }

        // 2026-12-27, 2026-12-27 18:30, 2026-12-27T18:30:15
        Expr Date()
        {
            bool Digits(int at, int count)
            {
                for (int i = 0; i < count; i++)
                    if (!char.IsAsciiDigit(Peek(at + i))) return false;
                return true;
            }
            if (!Digits(0, 4) || Peek(4) != '-' || !Digits(5, 2) || Peek(7) != '-' || !Digits(8, 2) || char.IsAsciiDigit(Peek(10)))
                return null;
            int length = 10;
            if (Peek(10) is 'T' or ' ' && Digits(11, 2) && Peek(13) == ':' && Digits(14, 2))
                length = Peek(16) == ':' && Digits(17, 2) ? 19 : 16;
            if (!DateTime.TryParse(_text.AsSpan(_pos, length), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return null;
            _pos += length;
            return new Fn("date", new Num((date.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond));
        }

        Expr Number()
        {
            if (Date() is { } date)
                return date;
            int start = _pos;
            var number = PlainNumber();
            if (_noUnits)
                return number;
            // 1/2 m is half a meter, but 10 m / 2 s is a speed
            int behind = _pos;
            if (Peek() == '/' && char.IsAsciiDigit(Peek(1)) && !(start > 0 && _text[start - 1] == '/'))
            {
                _pos++;
                var below = PlainNumber();
                if (below is Num { IsZero: false } && Unit() is { } unit)
                    return new Fn("quantity", new Fn("/", number, below), unit);
                _pos = behind;
            }
            if (Unit() is not { } u)
                return number;
            Expr all = new Fn("quantity", number, u);
            while (true) // 2 h 30 min, 5 ft 3 in
            {
                int before = _pos;
                Skip();
                if (!char.IsAsciiDigit(Peek()) || PlainNumber() is not { } next || Unit() is not { } nextUnit)
                {
                    _pos = before;
                    return all;
                }
                all = new Fn("+", all, new Fn("quantity", next, nextUnit));
            }
        }

        Expr PlainNumber()
        {
            if (Peek() == '#')
            {
                _pos++;
                return Digits(16);
            }
            if (Peek() == '0')
            {
                int radix = char.ToLowerInvariant(Peek(1)) switch { 'x' => 16, 'b' => 2, 'o' => 8, _ => 0 };
                if (radix != 0)
                {
                    _pos += 2;
                    return Digits(radix);
                }
            }

            int start = _pos;
            while (char.IsAsciiDigit(Peek()) || Peek() == '_' && char.IsAsciiDigit(Peek(1)))
                _pos++;
            if ((Peek() == '.' || Peek() == ',' && _lists == 0) && char.IsAsciiDigit(Peek(1))) // 1,5 km, but not in f(1,5)
                for (_pos++; char.IsAsciiDigit(Peek());)
                    _pos++;
            int exponent = 0;
            string digits = _text.Substring(start, _pos - start).Replace(',', '.');
            if ((Peek() == 'e' || Peek() == 'E') && (char.IsAsciiDigit(Peek(1)) || (Peek(1) == '-' || Peek(1) == '+') && char.IsAsciiDigit(Peek(2))))
            {
                int from = ++_pos;
                for (_pos++; char.IsAsciiDigit(Peek());)
                    _pos++;
                if (!int.TryParse(_text.AsSpan(from, _pos - from), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent) || Math.Abs(exponent) > 100000)
                    throw new CalcException("the number is too large");
            }
            return Decimal(digits, exponent);
        }

        Num Digits(int radix)
        {
            var value = BigInteger.Zero;
            int start = _pos;
            for (; ; _pos++)
            {
                char c = char.ToLowerInvariant(Peek());
                if (c == '_' && _pos > start)
                    continue;
                int digit = char.IsAsciiDigit(c) ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : 99;
                if (digit >= radix)
                    break;
                value = value * radix + digit;
            }
            if (_pos == start || IsNamePart(Peek()))
                throw Error();
            return new Num(value);
        }

        public static Num Decimal(string digits, int exponent = 0)
        {
            digits = digits.Replace("_", "");
            int point = digits.IndexOf('.');
            if (point >= 0)
            {
                exponent -= digits.Length - point - 1;
                digits = digits.Remove(point, 1);
            }
            var value = BigInteger.Parse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var power = BigInteger.Pow(10, Math.Abs(exponent));
            return exponent < 0 ? new Num(value, power) : new Num(value * power);
        }
    }

    /// <summary>Prefixes for sizes.</summary>
    public static class Units
    {
        public const string Letters = "kMGTPEZYRQ";
        public static readonly string[] Decimal = { "kilo", "mega", "giga", "tera", "peta", "exa", "zetta", "yotta", "ronna", "quetta" };
        public static readonly string[] Binary = { "kibi", "mebi", "gibi", "tebi", "pebi", "exbi", "zebi", "yobi", "robi", "quebi" };

        /// <summary>kB, KiB, Mbit, Gb, ... b are bits, B are bytes.</summary>
        public static bool TryParse(string unit, out BigInteger factor, out bool inBits)
        {
            factor = BigInteger.One;
            inBits = false;
            string lower = unit.ToLowerInvariant();
            string rest = unit;
            int power = 0, radix = 1000;
            if (unit.Length > 1 && lower != "bit" && lower != "bits" && lower != "byte" && lower != "bytes")
            {
                power = Letters.IndexOf(unit[0], StringComparison.OrdinalIgnoreCase) + 1;
                if (power == 0)
                    return false;
                rest = unit.Substring(1);
                if (rest[0] == 'i')
                {
                    radix = 1024;
                    rest = rest.Substring(1);
                }
            }
            switch (rest)
            {
                case "B": break;
                case "b": inBits = true; break;
                default:
                    string word = rest.ToLowerInvariant();
                    if (word == "bit" || word == "bits") inBits = true;
                    else if (word != "byte" && word != "bytes") return false;
                    break;
            }
            if (power == 0 && rest.Length == 1)
                return false; // "3b" is no size
            factor = BigInteger.Pow(radix, power);
            return true;
        }
    }
}
