using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace bits
{
    /// <summary>A single number in one of the many ways to write it.</summary>
    class Input
    {
        public Num Value;
        public Kind Kind;
        public bool? InBits;
        public int Digits;
        public string Meaning;

        static bool All(string text, Func<char, bool> check) => text.Length > 0 && text.All(check);

        /// <summary>Null if it is no number.</summary>
        public static Input Read(string text)
        {
            bool negative = text.StartsWith('-');
            string t = negative ? text.Substring(1) : text;
            string lower = t.ToLowerInvariant();

            Input Based(string digits, int radix, Kind kind, string meaning)
            {
                var value = BigInteger.Zero;
                foreach (char c in digits.Replace("_", ""))
                    value = value * radix + Convert.ToInt32(c.ToString(), 16);
                return new Input { Value = new Num(negative ? -value : value), Kind = kind, Digits = digits.Length, Meaning = meaning };
            }

            string rest = lower.Length > 2 ? lower.Substring(2) : "";
            if (lower.StartsWith("0b") && All(rest, c => c is '0' or '1' or '_')) return Based(rest, 2, Kind.Binary, "binary number");
            if (lower.StartsWith("0x") && All(rest, c => char.IsAsciiHexDigit(c) || c == '_')) return Based(rest, 16, Kind.Hex, "hex number");
            if (lower.StartsWith("0o") && All(rest, c => c is >= '0' and <= '7' or '_')) return Based(rest, 8, Kind.Octal, "octal number");
            if (lower.StartsWith("0i") && All(rest, char.IsAsciiDigit)) return Based(rest, 10, Kind.Decimal, "decimal number");
            if (lower.StartsWith('#') && All(lower.Substring(1), char.IsAsciiHexDigit)) return Based(lower.Substring(1), 16, Kind.Hex, "hex number");
            if (lower.Length > 1 && lower[0] == '0' && All(lower, c => c is >= '0' and <= '7')) return Based(lower, 8, Kind.Octal, "octal number");
            if (All(lower, char.IsAsciiHexDigit) && !All(lower, char.IsAsciiDigit) && !IsExponent(lower)) return Based(lower, 16, Kind.Hex, "hex number");

            // 1500, 1,5, 1.5e3, 10k, 4GiB
            int end = 0;
            while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] is '.' or ',' or '_'))
                end++;
            string number = t.Substring(0, end).Replace(',', '.');
            if (end == 0 || !char.IsAsciiDigit(t[0]) || !char.IsAsciiDigit(t[end - 1]) || number.Count(c => c == '.') > 1)
                return null;
            string unit = t.Substring(end).Trim();
            var value = Parser.Decimal(number);
            if (negative)
                value *= Num.MinusOne;
            var result = new Input { Value = value, Digits = number.Length, Meaning = "decimal number" };
            if (unit.Length == 0)
                return result;

            if (IsExponent(lower) && int.TryParse(unit.AsSpan(1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int exponent) && Math.Abs(exponent) <= 10000)
            {
                result.Value = value * Parser.Decimal("1", exponent);
                return result;
            }
            int power = unit.Length == 1 ? Units.Letters.IndexOf(unit[0], StringComparison.OrdinalIgnoreCase) : -1;
            if (power >= 0)
            {
                result.Value = value * new Num(BigInteger.Pow(1000, power + 1));
                result.Meaning = $"{value.ToDecimal(30)} {Units.Decimal[power]}, number with SI prefix";
                return result;
            }
            if (!Units.TryParse(unit, out var factor, out bool inBits))
                return null;
            result.InBits = inBits;
            result.Value = value * new Num(factor);
            power = factor.IsOne ? -1 : Units.Letters.IndexOf(unit[0], StringComparison.OrdinalIgnoreCase);
            bool binary = !factor.IsOne && factor.IsPowerOfTwo;
            result.Meaning = $"{value.ToDecimal(30)} {(power < 0 ? "" : binary ? Units.Binary[power] : Units.Decimal[power])}{(inBits ? "bits" : "bytes")}"
                + (power < 0 ? "" : binary ? " (binary prefix, 1024)" : " (SI prefix, 1000)");
            return result;
        }

        // 1e3 is also a hex number, but nobody writes it like that
        static bool IsExponent(string t)
        {
            int e = t.IndexOf('e');
            return e > 0 && All(t.Substring(0, e), c => char.IsAsciiDigit(c) || c is '.' or ',') && All(t.Substring(e + 1).TrimStart('+', '-'), char.IsAsciiDigit);
        }

        /// <summary>"de ad be ef", "00:1a:2b", "%41%42": bytes in hex.</summary>
        public static byte[] ReadBytes(string text)
        {
            string[] parts = text.Split(new[] { ' ', ':', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && text.StartsWith('%'))
                parts = text.Substring(1).Split('%');
            else if (parts.Length == 1 && text.StartsWith("\\x"))
                parts = text.Substring(2).Split("\\x");
            else if (parts.Length < 2 && text.Count(c => c == '-') < 5)
                return null;
            else if (parts.Length < 2)
                parts = text.Split('-');
            var result = new List<byte>();
            foreach (string part in parts)
            {
                string hex = part.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? part.Substring(2) : part;
                if (hex.Length == 0 || hex.Length % 2 != 0 || !hex.All(char.IsAsciiHexDigit))
                    return null;
                result.AddRange(Convert.FromHexString(hex));
            }
            return result.ToArray();
        }

        public static uint? ReadAddress(string text)
        {
            if (text.Count(c => c == '.') != 3 || !text.All(c => char.IsAsciiDigit(c) || c == '.') || !IPAddress.TryParse(text, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
                return null;
            byte[] b = address.GetAddressBytes();
            return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
        }

        /// <summary>2026-12-27, 2026-12-27 18:30, 2026-12-27T18:30:00Z</summary>
        public static DateTime? ReadDate(string text)
        {
            if (text.Length < 10 || text[4] != '-' || text[7] != '-' || !text.Take(4).All(char.IsAsciiDigit) || text.Length > 10 && text[10] != 'T' && text[10] != ' ')
                return null;
            return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date) ? date : null;
        }
    }
}
