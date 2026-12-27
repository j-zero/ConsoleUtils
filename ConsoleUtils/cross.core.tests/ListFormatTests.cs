using Xunit;

// the expected values are the output of eza 0.23
public class ListFormatTests
{
    [Fact]
    public void NamesAreSortedLikeAPersonWould()
    {
        string[] names = { "datei10.txt", "B.txt", "datei2.txt", "a.txt", "Makefile", "mit leer", "link", "datei02.txt" };
        Assert.Equal(new[] { "a.txt", "B.txt", "datei02.txt", "datei2.txt", "datei10.txt", "link", "Makefile", "mit leer" },
            names.OrderBy(n => n, new NaturalComparer()));
        Assert.Equal("B.txt", names.OrderBy(n => n, new NaturalComparer(ignoreCase: false)).First());
        Assert.Equal(new[] { "a", ".b", "c" }, new[] { "c", ".b", "a" }.OrderBy(n => n, new NaturalComparer(ignoreDot: true)));
    }

    [Theory]
    [InlineData(0, "0", "0")]
    [InlineData(999, "999", "999")]
    [InlineData(1500, "1.5k", "1.5Ki")]
    [InlineData(23456, "23k", "23Ki")]
    [InlineData(1500000, "1.5M", "1.4Mi")]
    [InlineData(5000000000000, "5.0T", "4.5Ti")]
    public void Sizes(long bytes, string text, string binary)
    {
        Assert.Equal(text, ListFormat.Size(bytes).Text);
        Assert.Equal(binary, ListFormat.Size(bytes, true).Text);
    }

    [Theory]
    [InlineData("default", " 2 Jan 15:04", " 2 Jan  2024")]
    [InlineData("iso", "01-02 15:04", "2024-01-02")]
    [InlineData("long-iso", "2026-01-02 15:04", "2024-01-02 15:04")]
    [InlineData("relative", "2 days", "2 years")]
    [InlineData("+%d.%m.%Y %H:%M %%", "02.01.2026 15:04 %", "02.01.2024 15:04 %")]
    public void Times(string style, string thisYear, string before)
    {
        var now = new DateTime(2026, 1, 5, 0, 0, 0);
        Assert.Equal(thisYear, ListFormat.Time(new DateTime(2026, 1, 2, 15, 4, 5), style, now));
        Assert.Equal(before, ListFormat.Time(new DateTime(2024, 1, 2, 15, 4, 5), style, now));
    }

    [Theory]
    [InlineData("*.txt", "A.TXT", true)]
    [InlineData("*.txt", "a.txt.bak", false)]
    [InlineData("datei?", "datei1", true)]
    [InlineData("a.c", "abc", false)]
    public void Patterns(string pattern, string name, bool matches) => Assert.Equal(matches, ListFormat.Wildcard(pattern).IsMatch(name));

    [Fact]
    public void GridUsesAsFewRowsAsPossible()
    {
        int[] cells = { 5, 3, 8, 2, 4 };
        AssertGrid(1, new[] { 5, 3, 8, 2, 4 }, ListFormat.Grid(cells, 30));   // 22 + 4 * 2
        AssertGrid(2, new[] { 5, 8, 4 }, ListFormat.Grid(cells, 29));
        AssertGrid(2, new[] { 5, 4, 8 }, ListFormat.Grid(cells, 29, across: true));
        AssertGrid(5, new[] { 8 }, ListFormat.Grid(cells, 3));                // wider than the console
    }

    private static void AssertGrid(int rows, int[] widths, (int Rows, int[] Widths) grid)
    {
        Assert.Equal(rows, grid.Rows);
        Assert.Equal(widths, grid.Widths);
    }
}
