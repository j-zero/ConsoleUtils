using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Compares names like a person would: "file2" comes before "file10".</summary>
public class NaturalComparer : IComparer<string>
{
    private readonly bool _ignoreCase;
    private readonly bool _ignoreDot;

    public NaturalComparer(bool ignoreCase = true, bool ignoreDot = false)
    {
        _ignoreCase = ignoreCase;
        _ignoreDot = ignoreDot;
    }

    public int Compare(string x, string y)
    {
        string a = x ?? "", b = y ?? "";
        if (_ignoreDot)
        {
            a = a.TrimStart('.');
            b = b.TrimStart('.');
        }

        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                string n = Digits(a, ref i), m = Digits(b, ref j);
                int c = n.Length != m.Length ? n.Length - m.Length : string.CompareOrdinal(n, m);
                if (c != 0)
                    return c;
            }
            else
            {
                char p = a[i++], q = b[j++];
                if (_ignoreCase)
                {
                    p = char.ToLowerInvariant(p);
                    q = char.ToLowerInvariant(q);
                }
                if (p != q)
                    return p - q;
            }
        }
        int rest = (a.Length - i) - (b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }

    // a number without leading zeros
    private static string Digits(string s, ref int pos)
    {
        int start = pos;
        while (pos < s.Length && char.IsAsciiDigit(s[pos]))
            pos++;
        return s.Substring(start, pos - start).TrimStart('0');
    }
}

/// <summary>Sizes, times, patterns and columns of a file listing, the way eza shows them.</summary>
public static class ListFormat
{
    /// <summary>"1.5k", "23M"; with binary prefixes "1.5Ki". Returns also the power (0 = bytes, 1 = k, 2 = M, ...).</summary>
    public static (string Text, int Power) Size(long bytes, bool binary = false)
    {
        string[] prefixes = { "", "k", "M", "G", "T", "P", "E" };
        decimal factor = binary ? 1024 : 1000;
        decimal value = bytes;
        int power = 0;
        while (value >= factor)
        {
            value /= factor;
            power++;
        }
        if (power == 0)
            return (bytes.ToString(CultureInfo.InvariantCulture), 0);

        string prefix = binary ? prefixes[power].ToUpperInvariant() + "i" : prefixes[power];
        return (value.ToString(value < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + prefix, power);
    }

    /// <summary>Formats a time in one of the styles default, iso, long-iso, full-iso, relative or "+" and a format like "%Y-%m-%d".</summary>
    public static string Time(DateTime time, string style, DateTime now)
    {
        var c = CultureInfo.InvariantCulture;
        switch (style)
        {
            case null:
            case "default":
                return time.Day.ToString(c).PadLeft(2) + " " + time.ToString("MMM", c) + " " + (time.Year == now.Year ? time.ToString("HH:mm", c) : time.Year.ToString(c).PadLeft(5));
            case "iso":
                return time.Year == now.Year ? time.ToString("MM-dd HH:mm", c) : time.ToString("yyyy-MM-dd", c);
            case "long-iso":
                return time.ToString("yyyy-MM-dd HH:mm", c);
            case "full-iso":
                return time.ToString("yyyy-MM-dd HH:mm:ss.fffffff zz", c) + time.ToString("zzz", c).Substring(4);
            case "relative":
                return Relative(now - time);
        }
        if (style.StartsWith('+'))
            return CustomTime(time, style.Substring(1));
        throw new ArgumentException($"unknown time style \"{style}\", use default, iso, long-iso, full-iso, relative or \"+%Y-%m-%d\"");
    }

    private static string Relative(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
            return "in " + Relative(-age);
        (double, string)[] units =
        {
            (365.25 * 86400, "year"), (30.44 * 86400, "month"), (7 * 86400, "week"),
            (86400, "day"), (3600, "hour"), (60, "minute"), (1, "second")
        };
        foreach ((double seconds, string unit) in units)
        {
            long n = (long)(age.TotalSeconds / seconds);
            if (n > 0)
                return $"{n} {unit}{(n == 1 ? "" : "s")}";
        }
        return "now";
    }

    private static string CustomTime(DateTime time, string format)
    {
        var formats = new Dictionary<char, string>
        {
            ['Y'] = "yyyy", ['y'] = "yy", ['m'] = "MM", ['d'] = "dd", ['H'] = "HH", ['I'] = "hh", ['M'] = "mm", ['S'] = "ss",
            ['p'] = "tt", ['b'] = "MMM", ['B'] = "MMMM", ['a'] = "ddd", ['A'] = "dddd", ['F'] = "yyyy-MM-dd", ['T'] = "HH:mm:ss",
            ['R'] = "HH:mm", ['z'] = "zzz"
        };
        var result = new StringBuilder();
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 == format.Length)
                result.Append(format[i]);
            else if (format[++i] == '%')
                result.Append('%');
            else if (format[i] == 'e')
                result.Append(time.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2));
            else if (format[i] == 'j')
                result.Append(time.DayOfYear.ToString("000", CultureInfo.InvariantCulture));
            else if (formats.TryGetValue(format[i], out string f))
                result.Append(time.ToString(f, CultureInfo.InvariantCulture));
            else
                throw new ArgumentException($"unknown time format \"%{format[i]}\"");
        }
        return result.ToString();
    }

    /// <summary>A pattern with * and ? for a complete name, upper and lower case are the same.</summary>
    public static Regex Wildcard(string pattern)
    {
        return new Regex("^" + Regex.Escape(pattern).Replace("\\?", ".").Replace("\\*", ".*") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    /// <summary>
    /// The widths of the columns of a grid with as few rows as possible. The cells run downwards, or across.
    /// If not even two columns fit, there is one column.
    /// </summary>
    public static (int Rows, int[] Widths) Grid(IReadOnlyList<int> cells, int width, bool across = false, int gap = 2)
    {
        int n = cells.Count;
        if (n == 0)
            return (0, Array.Empty<int>());

        for (int rows = 1; rows < n; rows++)
        {
            int columns = (n + rows - 1) / rows;
            if ((columns - 1) * (gap + 1) >= width) // too many columns even for the shortest names
                continue;
            var widths = new int[columns];
            for (int i = 0; i < n; i++)
            {
                int column = across ? i % columns : i / rows;
                widths[column] = Math.Max(widths[column], cells[i]);
            }
            if (widths.Sum() + (columns - 1) * gap <= width)
                return (rows, widths);
        }
        return (n, new[] { cells.Max() });
    }
}
