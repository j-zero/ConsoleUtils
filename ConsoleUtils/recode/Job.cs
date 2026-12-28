using System.Text;

namespace recode;

/// <summary>An encoding to write, with its usual byte order mark.</summary>
internal record Target(Encoding Encoding, string Name, bool Bom)
{
    public static Target Parse(string name)
    {
        switch (name.Trim().ToLowerInvariant())
        {
            case "utf8" or "utf-8": return new(new UTF8Encoding(false), "UTF-8", false);
            case "utf8bom" or "utf-8-bom": return new(new UTF8Encoding(false), "UTF-8", true);
            case "utf16" or "utf-16" or "utf16le" or "utf-16le": return new(Encoding.Unicode, "UTF-16 LE", true);
            case "utf16be" or "utf-16be": return new(Encoding.BigEndianUnicode, "UTF-16 BE", true);
            case "utf32" or "utf-32" or "utf32le" or "utf-32le": return new(Encoding.UTF32, "UTF-32 LE", true);
            case "latin1" or "latin-1" or "iso-8859-1": return new(Encoding.Latin1, "Latin-1", false);
            case "ascii": return new(Encoding.ASCII, "ASCII", false);
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding encoding;
        try
        {
            encoding = int.TryParse(name, out int codepage) ? Encoding.GetEncoding(codepage) : Encoding.GetEncoding(name);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new ArgumentException($"Unknown encoding {name}.");
        }
        return encoding.CodePage switch
        {
            0 or 65000 => throw new ArgumentException($"The encoding {name} is not supported."),
            65001 => Parse("utf8"),
            1200 => Parse("utf16"),
            1201 => Parse("utf16be"),
            12000 => Parse("utf32"),
            28591 => Parse("latin1"),
            20127 => Parse("ascii"),
            _ => new(encoding, encoding.WebName, false)
        };
    }

    public static bool IsUnicode(Encoding e) => e.CodePage is 65001 or 1200 or 1201 or 12000 or 12001 or 54936;
}

/// <summary>What to change, null keeps it.</summary>
internal class Job
{
    public Encoding From;
    public Target To;
    public string LineEnd;
    public bool? Bom;
    public bool DryRun, Replace;

    public bool Changes => To != null || LineEnd != null || Bom != null;

    public byte[] Convert(SourceText source, out string description)
    {
        if (source.IsBinary && From == null)
            throw new InvalidDataException("This is not a text file. If it is one, give its encoding with --from.");
        if (source.InvalidLine > 0 && !Replace)
            throw new InvalidDataException($"Line {source.InvalidLine} has bytes that are not valid in {source.Name}. Give the encoding with --from, or use --replace.");

        var target = To ?? new Target(source.Encoding, source.Name, source.HasBom);
        bool bom = Bom ?? target.Bom;
        if (bom && !Target.IsUnicode(target.Encoding))
            throw new InvalidDataException($"{target.Name} has no byte order mark.");

        if (bom && target.Name == "ASCII") // now it can be seen
            target = target with { Name = "UTF-8" };

        string text = LineEnd == null ? source.Text : source.Text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", LineEnd);
        var strict = (Encoding)target.Encoding.Clone();
        strict.EncoderFallback = Replace ? new EncoderReplacementFallback("?") : EncoderFallback.ExceptionFallback;
        byte[] result;
        try
        {
            result = strict.GetBytes(text);
        }
        catch (EncoderFallbackException ex)
        {
            string character = ex.CharUnknownHigh != 0 ? new string([ex.CharUnknownHigh, ex.CharUnknownLow]) : ex.CharUnknown.ToString();
            int line = SourceText.LineAt(text, ex.Index);
            throw new InvalidDataException($"{target.Name} has no character for {character} (U+{char.ConvertToUtf32(character, 0):X4}) in line {line}. Use --replace to write ? instead.");
        }

        description = target.Name + (bom ? " with BOM" : "") + (LineEnd == null ? "" : LineEnd == "\n" ? ", LF" : ", CRLF");
        return bom ? [.. target.Encoding.CodePage == 65001 ? Encoding.UTF8.GetPreamble() : target.Encoding.GetPreamble(), .. result] : result;
    }
}

/// <summary>A decoded file.</summary>
internal class SourceText
{
    public string Text { get; private init; }
    public string Name { get; private init; }
    public Encoding Encoding { get; private init; }
    public bool HasBom { get; private init; }
    /// <summary>An old 8-bit encoding that was recognized only by its letters.</summary>
    public bool Guessed { get; private init; }
    /// <summary>The first line with invalid bytes, or 0.</summary>
    public int InvalidLine { get; private init; }
    public bool IsBinary => Text.Contains('\0');

    public static SourceText Read(byte[] data, Encoding encoding)
    {
        var decoder = TextDecoder.Create(data, encoding);
        if (decoder == null) // Asian code pages
        {
            var strict = (Encoding)encoding.Clone();
            var invalid = 0;
            string decoded;
            try
            {
                strict.DecoderFallback = DecoderFallback.ExceptionFallback;
                decoded = strict.GetString(data);
            }
            catch (DecoderFallbackException ex)
            {
                invalid = 1 + data.AsSpan(0, Math.Clamp(ex.Index, 0, data.Length)).Count((byte)'\n');
                strict.DecoderFallback = new DecoderReplacementFallback("\ufffd");
                decoded = strict.GetString(data);
            }
            bool marked = decoded.StartsWith('\ufeff');
            return new SourceText { Text = marked ? decoded[1..] : decoded, Name = encoding.WebName, Encoding = encoding, HasBom = marked, InvalidLine = invalid };
        }

        var text = new StringBuilder(data.Length);
        int invalidLine = 0, line = 1;
        bool bom = false, ascii = true;
        for (int at = 0; at < data.Length;)
        {
            int length = decoder.Decode(data.AsSpan(at), out int c);
            if (c < 0)
            {
                if (invalidLine == 0) invalidLine = line;
                text.Append('\ufffd');
            }
            else if (c == 0xfeff && at == 0)
                bom = true;
            else if (c < 0x10000)
                text.Append((char)c);
            else
                text.Append(char.ConvertFromUtf32(c));
            if (c == '\n') line++;
            ascii &= c is >= 0 and < 0x80;
            at += length;
        }
        var used = encoding ?? decoder.Encoding;
        return new SourceText
        {
            Text = text.ToString(),
            Name = ascii && used.CodePage == 65001 ? "ASCII" : decoder.Name,
            Encoding = used.CodePage == 65001 ? new UTF8Encoding(false) : used,
            HasBom = bom,
            Guessed = encoding == null && !ascii && !Target.IsUnicode(used),
            InvalidLine = invalidLine
        };
    }

    public static int LineAt(string text, int index)
    {
        var before = text.AsSpan(0, index);
        int lf = before.Count('\n');
        return 1 + (lf > 0 ? lf : before.Count('\r'));
    }

    public string Describe()
    {
        if (IsBinary)
            return "no text";
        int crlf = Text.AsSpan().Count("\r\n"), lf = Text.AsSpan().Count('\n') - crlf, cr = Text.AsSpan().Count('\r') - crlf;
        var kinds = new List<string>();
        if (lf > 0) kinds.Add("LF " + lf);
        if (crlf > 0) kinds.Add("CRLF " + crlf);
        if (cr > 0) kinds.Add("CR " + cr);
        return Name + (HasBom ? " with BOM" : "") + (Guessed ? " (guessed)" : "") + (kinds.Count == 0 ? "" : ", " + string.Join(", ", kinds))
            + (kinds.Count > 1 ? " (mixed)" : "") + (InvalidLine > 0 ? $", invalid bytes in line {InvalidLine}" : "");
    }

    /// <summary>The surroundings of the first letter that shows if the guess is right.</summary>
    public string Sample()
    {
        int at = 0;
        while (at < Text.Length - 1 && Text[at] < 0x80) at++;
        int start = Text.LastIndexOfAny(['\r', '\n'], at) + 1, end = Text.IndexOfAny(['\r', '\n'], at);
        if (end < 0) end = Text.Length;
        start = Math.Max(start, at - 25);
        end = Math.Min(end, at + 35);
        return string.Concat(Text[start..end].Select(c => char.IsControl(c) ? ' ' : c)).Trim();
    }
}
