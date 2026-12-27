using Xunit;

/// <summary>bits: functions for programmers, lists, limits and plots. An own class, so that it runs beside the others.</summary>
public class BitsFunctionTests : ToolRunner
{
    static string Short(string formula) => Run("bits", "--no-rc", "--short", formula) is var r && r.Error == "" ? r.Output.TrimEnd().Replace("\n", "; ") : r.Error.Trim();

    [Theory]
    [InlineData("int8(200)", "-56")]
    [InlineData("uint32(-1)", "4294967295")]
    [InlineData("rol(0x80000001, 1)", "3")]
    [InlineData("ror(1, 1, 8)", "128")]
    [InlineData("swapbytes(0x1234)", "13330")]
    [InlineData("reversebits(1, 4)", "8")]
    [InlineData("bits(0xC0A8, 15..12)", "12")]
    [InlineData("fields(0xC0A8, {4, 4, 8})", "12; 0; 168")]
    [InlineData("setbit(0, 7) + testbit(4, 2)", "129")]
    [InlineData("crc32(\"123456789\")", "3421780262")]
    [InlineData("md5(\"\")", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("sha1(bytes(\"61 62 63\"))", "a9993e364706816aba3e25717850c26c9cd0d89d")]
    [InlineData("det({{a, b}, {c, d}})", "a*d - b*c")]
    [InlineData("inverse({{1, 2}, {3, 4}})", "{-2, 1}; {3/2, -1/2}")]
    [InlineData("dot({{1, 2}, {3, 4}}, {5, 6})", "17; 39")]
    [InlineData("median(3, 1, 2, 10)", "5/2")]
    [InlineData("stdev({2, 4, 4, 4, 5, 5, 7, 9})", "4*sqrt(14)/7")]
    [InlineData("limit(sin(x)/x, x -> 0)", "1")]
    [InlineData("limit((3x^2 + 1)/(x^2 - 5), x -> inf)", "3")]
    [InlineData("limit(1/x^2, x -> 0)", "inf")]
    [InlineData("limit(1/x, x -> 0)", "no limit found")]
    public void CalculatesForProgrammersAndLists(string formula, string expected) => Assert.Contains(expected, Short(formula));

    [Fact]
    public void DrawsAFunction()
    {
        var lines = Run("bits", "--no-rc", "plot(x^2, {x, -2, 2})").Output.TrimEnd().Split('\n');
        Assert.Equal(17, lines.Length);
        Assert.StartsWith("         4 ", lines[0]);
        Assert.Contains(lines, l => l.Any(c => c > 0x2800 && c <= 0x28ff));
    }

    [Fact]
    public void ShowsTheBitsWithNumbers() => Assert.Contains("7   6   5   4    3   2   1   0", Run("bits", "--no-rc", "--grid", "0xa5").Output);
}
