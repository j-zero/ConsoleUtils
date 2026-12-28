using System.Text;
using Xunit;

public class RecodeTests : ToolRunner
{
    const string Text = "Grüße aus Köln\r\nzwei\ndrei";

    string Write(byte[] data)
    {
        string path = Path.Combine(directory, "a.txt");
        File.WriteAllBytes(path, data);
        return path;
    }

    static byte[] Bytes(string encoding, string text) => encoding switch
    {
        "utf8bom" => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)],
        "utf16" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)],
        "utf16be" => [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(text)],
        "utf32" => [.. Encoding.UTF32.GetPreamble(), .. Encoding.UTF32.GetBytes(text)],
        "latin1" => Encoding.Latin1.GetBytes(text),
        "850" => CodePagesEncodingProvider.Instance.GetEncoding(850).GetBytes(text),
        _ => Encoding.UTF8.GetBytes(text)
    };

    [Theory]
    [InlineData("latin1", "utf8")]
    [InlineData("850", "utf8")]
    [InlineData("utf8", "utf16")]
    [InlineData("utf16", "utf8bom")]
    [InlineData("utf8bom", "utf8")]
    [InlineData("utf16be", "latin1")]
    [InlineData("utf32", "850")]
    public void ConvertsTheEncoding(string from, string to)
    {
        string path = Write(Bytes(from, Text));
        Assert.Equal(0, Run("recode", "--from", from == "850" ? from : "auto", "--to", to, path).ExitCode);
        Assert.Equal(Bytes(to, Text), File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("--lf", "Grüße aus Köln\nzwei\ndrei")]
    [InlineData("--crlf", "Grüße aus Köln\r\nzwei\r\ndrei")]
    public void ConvertsLineEndsAndKeepsTheRest(string option, string expected)
    {
        string path = Write(Bytes("utf16", Text));
        Run("recode", option, path);
        Assert.Equal(Bytes("utf16", expected), File.ReadAllBytes(path));
    }

    [Fact]
    public void OnlyShowsWithoutAChange()
    {
        string path = Write(Bytes("latin1", Text));
        Assert.Equal($"{path}: Latin-1 (guessed), LF 1, CRLF 1 (mixed)\n", Run("recode", path).Output);
        Assert.Contains("Grüße aus Köln", Run("recode", "--dry-run", "--to", "utf8", path).Output);
        Assert.Equal(Bytes("latin1", Text), File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("5 €", "--to", "latin1")]       // not in Latin-1
    [InlineData("a\0b", "--to", "utf16")]       // no text
    [InlineData("a", "--to", "latin1", "--bom")]
    [InlineData("a", "--to", "nonsense")]
    public void AFileIsKeptIfItCannotBeConverted(string text, params string[] options)
    {
        string path = Write(Encoding.UTF8.GetBytes(text));
        var result = Run("recode", [.. options, path]);
        Assert.Equal(1, result.ExitCode);
        Assert.NotEqual("", result.Error);
        Assert.DoesNotContain("   at ", result.Error);
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public void InvalidBytesAreNotLostSilently()
    {
        byte[] data = [0xc3, 0xbc, 0xc3, 0xbc, 0xff, 0x0d, 0x0a];
        string path = Write(data);
        Assert.Equal(1, Run("recode", "--lf", path).ExitCode);
        Assert.Equal(data, File.ReadAllBytes(path));
        Assert.Equal(0, Run("recode", "--lf", "--replace", path).ExitCode);
        Assert.Equal("üü\ufffd\n", File.ReadAllText(path));
    }

    [Fact]
    public void ReplacesWildcardsAndWritesElsewhere()
    {
        Write("b1.txt", "x\r\n");
        Write("b2.txt", "y\r\n");
        Assert.Equal(0, RunIn(directory, "recode", "--lf", "b?.txt").ExitCode);
        Assert.Equal("x\ny\n", File.ReadAllText(Path.Combine(directory, "b1.txt")) + File.ReadAllText(Path.Combine(directory, "b2.txt")));

        Assert.Equal(0, RunIn(directory, "recode", "--crlf", "b1.txt", "-o", "c.txt").ExitCode);
        Assert.Equal("x\r\n", File.ReadAllText(Path.Combine(directory, "c.txt")));
        Assert.Equal("x\n", File.ReadAllText(Path.Combine(directory, "b1.txt")));
    }
}
