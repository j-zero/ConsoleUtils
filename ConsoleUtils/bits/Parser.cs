using System;
using System.Collections.Generic;
using System.Globalization;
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

        /// <summary>A size like 10kB was used, true for bits.</summary>
        public bool? InBits { get; private set; }

        Parser(string text) { _text = text; }

        public static Expr Parse(string text) => Parse(text, out _);

        public static Expr Parse(string text, out bool? inBits)
        {
            var parser = new Parser(text);
            var result = parser.Statement();
            parser.Skip();
            if (parser._pos < text.Length)
                throw parser.Error();
            inBits = parser.InBits;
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
        static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

        Expr Statement()
        {
            var left = Replace();
            if (Take(":="))
                return new Fn(":=", left, Replace());
            if (Peek() == '=' && Peek(1) != '=' && Take("="))
                return new Fn("=", left, Replace());
            return left;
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
            if (Take("-") || Take("−")) result = new Fn("neg", Sign());
            else if (Take("+")) result = Sign();
            else if (Take("~") || Take("not")) result = new Fn("not", Sign());
            else result = Power();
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
            foreach (string word in new[] { "xor", "or", "and", "mod" })
                if (string.CompareOrdinal(_text, _pos, word, 0, word.Length) == 0 && !IsNamePart(Peek(word.Length)))
                    return false;
            return true;
        }

        Expr Power()
        {
            var left = Postfix();
            Skip();
            if (Take("**") || Take("^"))
                return new Fn("^", left, Sign()); // from the right: 2^3^2 = 2^9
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
                var inner = Replace();
                Expect(")");
                return inner;
            }
            if (Take("{"))
                return new Fn("list", Arguments("}"));
            if (Take("%"))
                return new Sym("ans");
            if (Take("π"))
                return Sym.Pi;
            if (Take("√"))
                return new Fn("sqrt", Postfix());
            if (!char.IsLetter(c) && c != '_')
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
            do
                args.Add(Replace());
            while (Take(","));
            Expect(end);
            return args.ToArray();
        }

        Expr Number()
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
            if (Peek() == '.' && char.IsAsciiDigit(Peek(1)))
                for (_pos++; char.IsAsciiDigit(Peek());)
                    _pos++;
            int exponent = 0;
            string digits = _text.Substring(start, _pos - start);
            if ((Peek() == 'e' || Peek() == 'E') && (char.IsAsciiDigit(Peek(1)) || (Peek(1) == '-' || Peek(1) == '+') && char.IsAsciiDigit(Peek(2))))
            {
                int from = ++_pos;
                for (_pos++; char.IsAsciiDigit(Peek());)
                    _pos++;
                if (!int.TryParse(_text.AsSpan(from, _pos - from), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent) || Math.Abs(exponent) > 100000)
                    throw new CalcException("the number is too large");
            }
            var number = Decimal(digits, exponent);

            // 10kB, 4 GiB
            int before = _pos;
            Skip();
            int unit = _pos;
            while (char.IsLetter(Peek()))
                _pos++;
            if (_pos > unit && Units.TryParse(_text.Substring(unit, _pos - unit), out var factor, out bool inBits))
            {
                if (InBits != null && InBits != inBits)
                    throw new CalcException("bits and bytes can not be mixed");
                InBits = inBits;
                return number * new Num(factor);
            }
            _pos = before;
            return number;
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
