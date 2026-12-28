#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>Decodes text character by character and says which bytes are no valid text. From hexe (https://github.com/j-zero/hexe).</summary>
public sealed class TextDecoder
{
    enum Kind { Utf8, Utf16, Utf16Be, Utf32, Single }

    /// <summary>No character is longer.</summary>
    public const int MaxLength = 4;
    const int SampleSize = 64 * 1024;

    readonly Kind kind;
    readonly Encoding singleByte;
    readonly int[] table;       // code points of a single-byte encoding, -1 = invalid

    public string Name { get; }

    public Encoding Encoding
    {
        get
        {
            return kind switch
            {
                Kind.Utf8 => Encoding.UTF8,
                Kind.Utf16 => Encoding.Unicode,
                Kind.Utf16Be => Encoding.BigEndianUnicode,
                Kind.Utf32 => Encoding.UTF32,
                _ => singleByte
            };
        }
    }

    /// <summary>Printable ASCII characters are single bytes with the same value.</summary>
    public bool HasAscii { get; }

    TextDecoder(Kind kind, string name, int[] table = null, Encoding singleByte = null)
    {
        HasAscii = kind == Kind.Utf8;
        if (kind == Kind.Single)
        {
            HasAscii = true;
            for (int i = 32; i < 127; i++) HasAscii &= table[i] == i;
        }
        this.kind = kind;
        Name = name;
        this.table = table;
        this.singleByte = singleByte;
    }

    /// <summary>The encoding is recognized if it is null. Returns null if it cannot be decoded character by character (utf7).</summary>
    public static TextDecoder Create(byte[] data, Encoding encoding = null)
    {
        if (encoding == null)
            return Detect(data);
        switch (encoding.CodePage)
        {
            case 65001: return Utf8();
            case 1200: return new TextDecoder(Kind.Utf16, "UTF-16 LE");
            case 1201: return new TextDecoder(Kind.Utf16Be, "UTF-16 BE");
            case 12000: return new TextDecoder(Kind.Utf32, "UTF-32 LE");
        }
        return encoding.IsSingleByte ? SingleByte(encoding) : null;
    }

    static TextDecoder SingleByte(Encoding e)
    {
        var table = new int[256];
        for (int i = 0; i < 256; i++)
        {
            string s = e.GetString(new[] { (byte)i });
            table[i] = s.Length != 1 || s[0] == '\ufffd' || i > 0x7f && (e is ASCIIEncoding || e.CodePage != 28591 && char.IsControl(s[0])) ? -1 : s[0];
        }
        return new TextDecoder(Kind.Single, e is ASCIIEncoding ? "ASCII" : e.CodePage == 28591 ? "Latin-1" : e.WebName, table, e);
    }

    static TextDecoder Utf8() { return new TextDecoder(Kind.Utf8, "UTF-8"); }

    static TextDecoder Detect(byte[] source)
    {
        byte[] d = source.AsSpan(0, Math.Min(SampleSize, source.Length)).ToArray();
        bool Starts(params byte[] bom) { return d.AsSpan().StartsWith(bom); }

        if (Starts(0xef, 0xbb, 0xbf)) return Utf8();
        if (Starts(0xff, 0xfe, 0, 0)) return new TextDecoder(Kind.Utf32, "UTF-32 LE");
        if (Starts(0xff, 0xfe)) return new TextDecoder(Kind.Utf16, "UTF-16 LE");
        if (Starts(0xfe, 0xff)) return new TextDecoder(Kind.Utf16Be, "UTF-16 BE");

        var utf32 = new TextDecoder(Kind.Utf32, "UTF-32 LE");
        if (d.Length >= 8 && utf32.LooksLikeText(d))
            return utf32;

        // western text in UTF-16 has a zero in every other byte
        int[] zeros = new int[2];
        for (int i = 0; i < d.Length; i++)
            if (d[i] == 0) zeros[i & 1]++;
        int pairs = d.Length / 2;
        for (int high = 0; high < 2 && pairs > 1; high++)
        {
            if (zeros[high] * 2 < pairs || zeros[1 - high] * 20 > pairs)
                continue;
            var wide = high == 1 ? new TextDecoder(Kind.Utf16, "UTF-16 LE") : new TextDecoder(Kind.Utf16Be, "UTF-16 BE");
            if (wide.LooksLikeText(d))
                return wide;
        }

        for (int high = 0; high < 2; high++)
            if (HasCommonHighByte(d, high))
            {
                var wide = high == 1 ? new TextDecoder(Kind.Utf16, "UTF-16 LE") : new TextDecoder(Kind.Utf16Be, "UTF-16 BE");
                if (wide.LooksLikeText(d))
                    return wide;
            }

        int valid = 0, invalid = 0;
        bool c1 = false;
        var utf8 = Utf8();
        for (int i = 0, n; i < d.Length; i += n)
        {
            n = utf8.Decode(d.AsSpan(i), out int c);
            if (c < 0 && (d.Length - i >= MaxLength || source.Length <= SampleSize)) invalid++;
            else if (n > 1) valid++;
            c1 |= d[i] >= 0x80 && d[i] < 0xa0;
        }
        if (invalid <= valid || zeros[0] + zeros[1] > 0)
            return utf8;

        TextDecoder best = null;
        int bestScore = int.MinValue;
        foreach (int codepage in new[] { 1252, 850, 437, 1251, 866, 20866 })
        {
            TextDecoder decoder = SingleByte(CodePagesEncodingProvider.Instance.GetEncoding(codepage));
            int score = Plausibility(d, decoder.table);
            if (score > bestScore)
                (best, bestScore) = (decoder, score);
        }
        // both are the same without the bytes 80 to 9f
        return best.Name == "windows-1252" && !c1 ? SingleByte(Encoding.Latin1) : best;
    }

    /// <summary>UTF-16 of other alphabets: every other byte is e.g. 04 (Cyrillic) or 00.</summary>
    static bool HasCommonHighByte(byte[] d, int high)
    {
        var count = new int[256];
        var low = new HashSet<byte>();
        int pairs = d.Length / 2;
        for (int i = 0; i < pairs; i++)
        {
            count[d[i * 2 + high]]++;
            low.Add(d[i * 2 + 1 - high]);
        }
        int most = 1;
        for (int b = 1; b < 0x20; b++)
            if (count[b] > count[most]) most = b;
        return most != 9 && most != 10 && most != 13 && low.Count >= 6 && count[most] * 2 > pairs && (count[most] + count[0]) * 10 >= pairs * 9;
    }

    const string FrequentLetters = "äöüÄÖÜßéèêàáâçñóíúôîåæøÅÆØоеаинтсрвлкмдпу";
    const string FrequentSigns = "„“”‚‘’–—…€•©®°§£«»·´№";

    /// <summary>How much the bytes above 127 look like text with this table: letters inside of words, frames, quotes.</summary>
    static int Plausibility(byte[] d, int[] table)
    {
        int score = 0;
        for (int i = 0; i < d.Length; i++)
        {
            if (d[i] < 0x80)
                continue;
            int c = table[d[i]];
            int before = i > 0 ? table[d[i - 1]] : ' ', after = i + 1 < d.Length ? table[d[i + 1]] : ' ';
            if (c < 0)
                score -= 5;
            else if (IsLetter(c) && before == c && after == c)
                score--;    // rather a line of a frame
            else if (IsLetter(c))
            {
                foreach (int other in new[] { before, after })
                    if (IsLetter(other))
                        score += c >= 0x400 == other >= 0x400 ? 1 : -2;
                if (IsLetter(before) && char.IsLower((char)before) && char.IsUpper((char)c))
                    score -= 3;
                if (FrequentLetters.Contains((char)c))
                    score++;
            }
            else if (c >= 0x2500 && c <= 0x259f)
                score += before >= 0x2500 && before <= 0x259f || after >= 0x2500 && after <= 0x259f ? 2 : -1;
            else
                score += FrequentSigns.Contains((char)c) && !(IsLetter(before) && IsLetter(after) && c != '\u2019') ? 1 : -1;
        }
        return score;
    }

    static bool IsLetter(int c) { return c > 0 && char.IsLetter((char)c); }

    bool LooksLikeText(byte[] d)
    {
        int bad = 0, total = 0;
        for (int i = 0, n; i + MaxLength <= d.Length; i += n, total++)
        {
            n = Decode(d.AsSpan(i), out int c);
            if (c < 0 || c != '\t' && c != '\n' && c != '\r' && c != 0xa0 && IsInvisible(c))
                bad++;
        }
        return bad * 50 <= total;
    }

    /// <summary>Returns the number of bytes used; <paramref name="c"/> is the code point or -1.</summary>
    /// <param name="d">At least <see cref="MaxLength"/> bytes, except at the end of the data.</param>
    public int Decode(ReadOnlySpan<byte> d, out int c)
    {
        c = -1;
        switch (kind)
        {
            case Kind.Single:
                c = table[d[0]];
                return 1;
            case Kind.Utf8:
                if (d[0] < 0x80)
                {
                    c = d[0];
                    return 1;
                }
                if (Rune.DecodeFromUtf8(d, out Rune r, out int used) != System.Buffers.OperationStatus.Done)
                    return 1;
                c = r.Value;
                return used;
            case Kind.Utf32:
                if (d.Length < 4)
                    return d.Length;
                int v = d[0] | d[1] << 8 | d[2] << 16 | d[3] << 24;
                if (Rune.IsValid(v)) c = v;
                return 4;
            default:
                if (d.Length < 2)
                    return 1;
                int little = kind == Kind.Utf16 ? 0 : 1;
                char a = (char)(d[little] | d[1 - little] << 8);
                if (!char.IsSurrogate(a))
                {
                    c = a;
                    return 2;
                }
                if (d.Length < 4 || !char.IsSurrogatePair(a, (char)(d[2 + little] | d[3 - little] << 8)))
                    return 2;
                c = char.ConvertToUtf32(a, (char)(d[2 + little] | d[3 - little] << 8));
                return 4;
        }
    }

    /// <summary>Bytes of the smallest unit.</summary>
    public int UnitSize { get { return kind == Kind.Utf32 ? 4 : kind == Kind.Utf16 || kind == Kind.Utf16Be ? 2 : 1; } }

    public byte[] EncodeLineFeed()
    {
        var unit = new byte[UnitSize];
        unit[kind == Kind.Utf16Be ? 1 : 0] = (byte)'\n';
        return unit;
    }

    // ================================================================ characters

    /// <summary>True for everything that shows nothing or changes how other text is shown.</summary>
    public static bool IsInvisible(int c)
    {
        if (c < 0x7f)
            return c < 32;
        switch (CharUnicodeInfo.GetUnicodeCategory(c))
        {
            case UnicodeCategory.Control:
            case UnicodeCategory.Format:
            case UnicodeCategory.Surrogate:
            case UnicodeCategory.PrivateUse:
            case UnicodeCategory.OtherNotAssigned:
            case UnicodeCategory.LineSeparator:
            case UnicodeCategory.ParagraphSeparator:
            case UnicodeCategory.SpaceSeparator:
                return true;
        }
        return c == 0x34f || c == 0x115f || c == 0x1160 || c == 0x2800 || c == 0x3164 || c == 0xffa0
            || c >= 0xfe00 && c <= 0xfe0f || c >= 0xe0100 && c <= 0xe01ef;
    }

    public static bool IsCombining(int c)
    {
        return c >= 0x300 && CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;
    }

    /// <summary>Terminal cells of a visible character.</summary>
    public static int Width(int c)
    {
        if (c < 0x300)
            return 1;
        if (IsCombining(c))
            return 0;
        return c >= 0x1100 && c <= 0x115f || c >= 0x2e80 && c <= 0x303e || c >= 0x3041 && c <= 0xa4cf || c >= 0xac00 && c <= 0xd7a3
            || c >= 0xf900 && c <= 0xfaff || c >= 0xfe30 && c <= 0xfe6f || c >= 0xff00 && c <= 0xff60 || c >= 0xffe0 && c <= 0xffe6
            || c >= 0x1f300 && c <= 0x1f64f || c >= 0x1f680 && c <= 0x1f6ff || c >= 0x1f900 && c <= 0x1faff || c >= 0x20000 && c <= 0x3fffd ? 2 : 1;
    }
}
