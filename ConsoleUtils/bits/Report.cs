using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Text;
using Pastel;

namespace bits
{
    /// <summary>How a number was written, that decides what else it can be.</summary>
    public enum Kind { Decimal, Hex, Octal, Binary, Calculated, Address }

    /// <summary>Shows what a value can mean.</summary>
    static class Report
    {
        const int Padding = 16;
        const string Color = "bright-green";
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>Everything, also what is not likely.</summary>
        public static bool All;

        /// <summary>The bits with their numbers.</summary>
        public static bool Grid;

        static void Bits(BigInteger unsigned, int width)
        {
            for (int high = width - 1; high >= 0; high -= 16)
            {
                var numbers = new StringBuilder();
                var digits = new StringBuilder();
                for (int i = high; i > high - 16 && i >= 0; i--)
                {
                    string space = i % 4 == 0 && i % 16 != 0 && i > 0 ? "  " : " ";
                    numbers.Append(i.ToString().PadLeft(3)).Append(space);
                    bool set = !(unsigned >> i & 1).IsZero;
                    digits.Append("  ").Append(set ? "1".Pastel(Color) : "0".Pastel(ColorTheme.DarkText)).Append(space);
                }
                Console.WriteLine(new string(' ', Padding) + numbers.ToString().TrimEnd().Pastel(ColorTheme.DarkText));
                Console.WriteLine(new string(' ', Padding) + digits.ToString().TrimEnd());
            }
        }

        public static void Line(string title, string text, string remark = null) =>
            Console.WriteLine($"{title.PadRight(Padding).Pastel(Color)}: {text}{(string.IsNullOrEmpty(remark) ? "" : " " + remark.Pastel(ColorTheme.DarkText))}");

        /// <param name="digits">How many digits were typed, for the alpha value of colors and the size of hex numbers.</param>
        public static void Number(Num value, Kind kind, bool? inBits = null, int digits = 0)
        {
            Decimal(value);
            if (value.IsInteger)
                Integer(value.N, kind, digits);
            if (inBits != null || All || value.IsInteger && kind != Kind.Calculated && kind != Kind.Address && value.N >= 1000)
                if (value.Sign > 0)
                    Size(value, inBits ?? false);
        }

        static string Grouped(string number)
        {
            int start = number.StartsWith('-') ? 1 : 0, point = number.IndexOf('.');
            int end = point < 0 ? number.Length : point;
            var text = new StringBuilder(number.Replace('.', ',')); // like the grouping: 1.234,5
            for (int i = end - 3; i > start; i -= 3)
                text.Insert(i, '.');
            return text.ToString();
        }

        static void Decimal(Num value)
        {
            int decimals = value.Decimals();
            bool exact = decimals >= 0 && decimals <= 50;
            string text = value.ToDecimal(exact ? decimals : 20);
            string grouped = Grouped(text);
            Line("decimal", (exact ? "" : "≈ ") + text, grouped != text.Replace('.', ',') ? $"({grouped})" : null);
        }

        static string Blocks(string digits, int size) => StringHelper.PadLeftToBlocks(digits, size, '0', " ");

        /// <summary>Negative numbers in two's complement, with 8, 16, 32, 64, ... bits.</summary>
        static BigInteger Unsigned(BigInteger value, out int width)
        {
            int needed = (int)value.GetBitLength() + (value.Sign < 0 ? 1 : 0);
            for (width = 8; width < needed;)
                width *= 2;
            return value.Sign < 0 ? value + (BigInteger.One << width) : value;
        }

        public static string Digits(BigInteger value, int radix)
        {
            value = Unsigned(value, out _);
            switch (radix)
            {
                case 16: return value.ToString("x").TrimStart('0') is { Length: > 0 } hex ? hex : "0";
                case 10: return value.ToString();
            }
            int bits = radix == 8 ? 3 : 1;
            if (value.IsZero)
                return "0";
            var text = new StringBuilder();
            string binary = value.ToString("b").TrimStart('0');
            if (radix == 2)
                return binary;
            binary = binary.PadLeft((binary.Length + bits - 1) / bits * bits, '0');
            for (int i = 0; i < binary.Length; i += bits)
                text.Append((char)('0' + Convert.ToInt32(binary.Substring(i, bits), 2)));
            return text.ToString();
        }

        static void Integer(BigInteger value, Kind kind, int digits)
        {
            var unsigned = Unsigned(value, out int width);
            string complement = value.Sign < 0 ? $"(two's complement, {width} bits)" : null;
            string hex = Digits(value, 16);
            Line("hex", Blocks(hex, 2), complement ?? (hex.Length > 2 ? $"({hex})" : null));
            if (width > 8 && width <= 1024)
            {
                byte[] bytes = unsigned.ToByteArray(isUnsigned: true); // the lowest first
                Array.Resize(ref bytes, width / 8);
                Line("hex rev. endian", BitConverter.ToString(bytes).Replace('-', ' ').ToLowerInvariant(), $"({width} bits)");
            }
            Line("octal", Digits(value, 8));
            Line("binary", Blocks(Digits(value, 2), 4));

            if (Grid && width <= 256)
                Bits(unsigned, width);

            bool typed = kind == Kind.Hex || kind == Kind.Binary || All;
            if (value.Sign > 0)
            {
                long bits = value.GetBitLength();
                bool isPower = value.IsPowerOfTwo;
                Line("bits", bits.ToString(), bits > 200 ? null : isPower ? $"(2^{bits - 1})" : $"(2^{bits} = {BigInteger.One << (int)bits}, -{(BigInteger.One << (int)bits) - value})");
                if (typed && width <= 128 && value.GetBitLength() == width)
                    Line("signed", (value - (BigInteger.One << width)).ToString(), $"({width} bits)");
            }
            if ((typed && digits is 8 or 16 || All) && value.Sign > 0 && width is 8 or 16 or 32 or 64)
                Float(unsigned, digits == 16 || width == 64);

            if (value > 3 && value.GetBitLength() <= 64 && NumberTheory.Factors(value) is { } factors)
                Line("prime factors", factors.Count == 1 ? "prime number" : string.Join(" * ", factors.GroupBy(f => f).Select(g => g.Count() == 1 ? g.Key.ToString() : $"{g.Key}^{g.Count()}")));
            if (value < 127 || kind == Kind.Hex || All)
                Character(value);
            if (value.Sign > 0 && value <= uint.MaxValue)
            {
                if (kind == Kind.Hex && digits is 3 or 6 or 8 || value > 0xffff && kind != Kind.Address || All)
                    ColorOf((uint)value, digits);
                if (kind is Kind.Hex or Kind.Address && value > 0xffffff || All)
                    Line("IPv4", $"{(uint)value >> 24}.{(uint)value >> 16 & 255}.{(uint)value >> 8 & 255}.{(uint)value & 255}");
                if (kind == Kind.Octal && value <= 0xfff || All && value <= 0xfff)
                    Line("permissions", Permissions((int)value));
            }
            if (kind != Kind.Address)
                Dates(value);
        }

        static void Float(BigInteger value, bool isDouble)
        {
            double d = isDouble ? BitConverter.UInt64BitsToDouble((ulong)value) : BitConverter.UInt32BitsToSingle((uint)value);
            string text = isDouble ? d.ToString("R", Invariant) : ((float)d).ToString("R", Invariant);
            double size = Math.Abs(d);
            if (All || size > 1e-10 && size < 1e15) // everything else was probably no such number
                Line("float", text.Replace("E+", "e").Replace("E", "e"), isDouble ? "(double, 64 bits)" : "(single, 32 bits)");
        }

        static void Character(BigInteger value)
        {
            if (value < 32 || value > 0x10ffff || !Rune.TryCreate((int)value, out var rune) || !All && value > 0xffff && !Rune.IsSymbol(rune))
                return;
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse or UnicodeCategory.Format)
                return;
            string utf8 = BitConverter.ToString(Encoding.UTF8.GetBytes(rune.ToString())).Replace('-', ' ').ToLowerInvariant();
            Line("character", (category == UnicodeCategory.NonSpacingMark ? " " : "") + rune, $"(U+{(int)value:X4}{(value > 127 ? ", UTF-8 " + utf8 : "")})");
        }

        static void ColorOf(uint value, int digits)
        {
            if (digits == 3) // #f80 is #ff8800
                value = (value >> 8 & 15) * 0x110000 + (value >> 4 & 15) * 0x1100 + (value & 15) * 0x11;
            bool alpha = value > 0xffffff || digits == 8;
            byte a = alpha ? (byte)(value >> 24) : (byte)255, r = (byte)(value >> 16), g = (byte)(value >> 8), b = (byte)value;
            Line("color", $"#{value.ToString(alpha ? "x8" : "x6")} {"██████".Pastel(System.Drawing.Color.FromArgb(r, g, b))} RGB {r}, {g}, {b}", alpha ? $"(alpha {a})" : null);
        }

        static string Permissions(int mode)
        {
            var text = new StringBuilder();
            for (int i = 8; i >= 0; i--)
                text.Append((mode & 1 << i) != 0 ? "rwx"[(8 - i) % 3] : '-');
            if ((mode & 0x800) != 0) text[2] = text[2] == 'x' ? 's' : 'S';
            if ((mode & 0x400) != 0) text[5] = text[5] == 'x' ? 's' : 'S';
            if ((mode & 0x200) != 0) text[8] = text[8] == 'x' ? 't' : 'T';
            return text.ToString();
        }

        // ---- dates --------------------------------------------------------------------------------

        static readonly DateTime First = new(1973, 1, 1), Last = new(2101, 1, 1); // numbers for other years are no dates

        static void Dates(BigInteger value)
        {
            if (value.Sign <= 0 || value > long.MaxValue)
                return;
            long v = (long)value;
            Date("unix time", v, DateTime.UnixEpoch, TimeSpan.TicksPerSecond);
            Date("unix time ms", v, DateTime.UnixEpoch, TimeSpan.TicksPerMillisecond);
            Date("FILETIME", v, new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1);
            Date(".NET ticks", v, new DateTime(0, DateTimeKind.Utc), 1);
        }

        static void Date(string title, long value, DateTime start, long unit)
        {
            var ticks = (BigInteger)value * unit + start.Ticks;
            if (ticks > DateTime.MaxValue.Ticks)
                return;
            var date = new DateTime((long)ticks, DateTimeKind.Utc);
            if (All || date > First && date < Last)
                Line(title, $"{date.ToString("yyyy-MM-dd HH:mm:ss", Invariant)} UTC", $"({date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", Invariant)} local)");
        }

        public static void Date(DateTime date)
        {
            var utc = date.ToUniversalTime();
            Line("date", $"{date.ToString("dddd, yyyy-MM-dd HH:mm:ss", Invariant)}", $"({utc.ToString("yyyy-MM-dd HH:mm:ss", Invariant)} UTC)");
            var unix = new BigInteger(Math.Floor((utc - DateTime.UnixEpoch).TotalSeconds));
            Line("unix time", unix.ToString(), $"(0x{Digits(unix, 16)})");
            Line("unix time ms", (unix * 1000 + utc.Millisecond).ToString());
            if (utc.Year >= 1601)
                Line("FILETIME", utc.ToFileTimeUtc().ToString());
            Line(".NET ticks", utc.Ticks.ToString());
        }

        // ---- sizes --------------------------------------------------------------------------------

        static void Size(Num value, bool inBits)
        {
            var eight = new Num(8);
            var bytes = inBits ? value / eight : value;
            var bits = inBits ? value : value * eight;
            string Text(Num n) => Grouped(n.ToDecimal(2));
            Line("size", $"{Text(bytes)} bytes, {Text(bits)} bits");

            var rows = new List<string[]>();
            for (int i = 0; i < Units.Letters.Length; i++)
            {
                var si = new Num(BigInteger.Pow(1000, i + 1));
                var binary = new Num(BigInteger.Pow(1024, i + 1));
                if (bits.CompareTo(si) < 0)
                    break;
                char p = Units.Letters[i];
                char big = char.ToUpperInvariant(p);
                rows.Add(new[] { $"{Text(bytes / si)} {p}B", $"{Text(bytes / binary)} {big}iB", $"{Text(bits / si)} {p}bit", $"{Text(bits / binary)} {big}ibit" });
            }
            // the units that nobody would use are left out: 0,01 MB, 10.000.000 kB
            if (!All && rows.Count > 2)
                rows = rows.Skip(rows.Count - 3).ToList();
            var widths = Enumerable.Range(0, 4).Select(c => rows.Count == 0 ? 0 : rows.Max(r => r[c].Length)).ToArray();
            foreach (var row in rows)
                Console.WriteLine(new string(' ', Padding + 2) + string.Join("   ", row.Select((cell, c) => cell.PadLeft(widths[c]))));
        }

        // ---- text and bytes -------------------------------------------------------------------------

        public static void Bytes(byte[] bytes)
        {
            Line("interpretation", $"{bytes.Length} hex bytes");
            ConsoleHelper.HexDump(bytes);
            string text = null;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (ArgumentException) { }
            if (text != null && text.Length > 0 && !text.Any(char.IsControl))
                Line("text", text);
            if (bytes.Length is > 1 and <= 16)
            {
                Line("big endian", new BigInteger(bytes, true, true).ToString());
                Line("little endian", new BigInteger(bytes, true, false).ToString());
            }
        }

        public static void Text(string text)
        {
            Line("interpretation", "text");
            int words = StringHelper.CountWords(text);
            Line("length", $"{text.EnumerateRunes().Count()} characters, {words} word{(words == 1 ? "" : "s")}, {Encoding.UTF8.GetByteCount(text)} bytes in UTF-8");
            Line("rot13", Rot13(text));
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            Line("to base64", Convert.ToBase64String(utf8));
            Line("hex", BitConverter.ToString(utf8).Replace('-', ' ').ToLowerInvariant());
            string decoded = Uri.UnescapeDataString(text);
            if (decoded != text)
                Line("URL decoded", decoded);

            byte[] content = FromBase64(text);
            if (content != null && content.Length > 0)
            {
                Line("from base64", $"content length: {content.Length}");
                ConsoleHelper.HexDump(content);
            }
        }

        static string Rot13(string text) => string.Concat(text.Select(c =>
            char.IsAsciiLetter(c) ? (char)((c & 0x20) + 'A' + ((c & ~0x20) - 'A' + 13) % 26) : c));

        // also without = at the end and with the letters for URLs
        static byte[] FromBase64(string text)
        {
            string base64 = text.TrimEnd('=').Replace('-', '+').Replace('_', '/');
            if (base64.Length < 2 || base64.Length % 4 == 1)
                return null;
            try { return Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '=')); }
            catch (FormatException) { return null; }
        }
    }
}
