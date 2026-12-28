using System.Text;
using Xunit;

/// <summary>The marks are the same as those of the text mode of hexe.</summary>
public class GremlinsTests : ToolRunner
{
    string Write(byte[] data)
    {
        string path = Path.Combine(directory, "a.txt");
        File.WriteAllBytes(path, data);
        return path;
    }

    string Show(string text, params string[] options) => Show(Encoding.UTF8.GetBytes(text), options);

    string Show(byte[] data, params string[] options) =>
        Run("gremlins", ["--lf", "--no-line-numbers", .. options, Write(data)]).Output;

    [Theory]
    [InlineData("a\tb  \r\n", "a→      b··␍␊\n")]
    [InlineData("a\u200bb\n", "a<200b>b␊\n")]
    [InlineData("a\u00a0b\n", "a⍽b␊\n")]
    [InlineData("\u001b[0m\0\0\0\0\0\n", "<1b>[0m<00>×5␊\n")]
    [InlineData("\u0301e\u0301\n", "◌\u0301e\u0301␊\n")]
    [InlineData("\ufeffa\u200b\n", "<bom>a<200b>␊\n")]
    [InlineData("\ufeffa\n", "")]
    [InlineData("one\rtwo\n", "one␍\n")]
    [InlineData("a\tb c\n", "")]
    public void ShowsWhatIsInvisible(string text, string expected) => Assert.Equal(expected, Show(text));

    [Fact]
    public void ShowsInvalidBytes() => Assert.Equal("a<ff>ü␊\n", Show([0x61, 0xff, 0xc3, 0xbc, 0x0a]));

    [Fact]
    public void ShowsNumbers()
    {
        Assert.Equal("<00e4><00a0>␊\n", Show("ä\u00a0\n", "--hex"));
        Assert.Equal("<228>␊\n", Show("ä\n", "--dec"));
    }

    [Fact]
    public void IgnoresOnlyVisibleLatin() => Assert.Equal("a<00ad>b␊\n", Show("ä\na\u00adb\n", "--ignore-ascii"));

    [Fact]
    public void RecognizesTheEncoding()
    {
        string text = "Grüße\u200b aus Köln\nzwei\n";
        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)];
        string output = Show(utf16, "--summary");
        Assert.Contains("Grüße<200b> aus Köln␊", output);
        Assert.Contains("1 of 2 line(s) with gremlins, line ends: LF 2, UTF-16 LE with BOM", output);
        Assert.Contains("Latin-1", Show(Encoding.Latin1.GetBytes("Grüße aus Köln\n"), "--summary"));
    }

    [Fact]
    public void PlainKeepsTheBytes()
    {
        string clean = Path.Combine(directory, "out.txt");
        byte[] data = [0x61, 0xff, 0x20, 0x0d, 0x0a, 0x00, 0x62];
        Run("gremlins", "--all", "--plain", "-o", clean, Write(data));
        Assert.Equal(data, File.ReadAllBytes(clean));

        byte[] utf16 = [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes("ä \r\nb\r\n")];
        Run("gremlins", "--all", "--plain", "--remove-cr", "--trim-end", "-o", clean, Write(utf16));
        Assert.Equal("ä\nb\n", File.ReadAllText(clean, Encoding.BigEndianUnicode));
    }
}
