using System.Drawing;
using System.Reflection;
using Pastel;
using Xunit;

public class ColorTests
{
    // Pastel switches colors off on build servers
    public ColorTests() { ConsoleExtensions.Enable(); }

    [Theory]
    [InlineData("red", "31")]
    [InlineData("bright-black", "90")]
    [InlineData("bold blue", "1;34")]
    [InlineData("underline", "4")]
    [InlineData("default", "39")]
    [InlineData("#0a0b0c", "38;2;10;11;12")]
    [InlineData("0a0b0c", "38;2;10;11;12")]
    public void NamesAreTerminalColors(string color, string code)
    {
        Assert.Equal($"\u001b[{code}mtext\u001b[0m", "text".Pastel(color));
    }

    [Fact]
    public void Backgrounds()
    {
        Assert.Equal("\u001b[41mx\u001b[0m", "x".PastelBg("red"));
        Assert.Equal("\u001b[103mx\u001b[0m", "x".PastelBg("bright-yellow"));
        Assert.Equal("\u001b[48;2;1;2;3mx\u001b[0m", "x".PastelBg(Color.FromArgb(1, 2, 3)));
    }

    [Theory]
    [InlineData(ConsoleColor.DarkBlue, "34")]
    [InlineData(ConsoleColor.DarkRed, "31")]
    [InlineData(ConsoleColor.DarkYellow, "33")]
    [InlineData(ConsoleColor.Gray, "37")]
    [InlineData(ConsoleColor.DarkGray, "90")]
    [InlineData(ConsoleColor.Cyan, "96")]
    public void ConsoleColors(ConsoleColor color, string code)
    {
        Assert.Equal($"\u001b[{code}mx\u001b[0m", "x".Pastel(color));
    }

    [Fact]
    public void TheOuterColorGoesOnAfterAnInnerOne()
    {
        Assert.Equal("\u001b[31ma\u001b[32mb\u001b[0m\u001b[31mc\u001b[0m", ("a" + "b".Pastel("green") + "c").Pastel("red"));
        Assert.Equal("\u001b[41ma\u001b[32mb\u001b[0m", ("a" + "b".Pastel("green")).PastelBg("red"));
    }

    [Fact]
    public void UnknownColorsAreAnError() => Assert.Throws<ArgumentException>(() => "x".Pastel("reddish"));

    [Fact]
    public void EmptyTextHasNoCodes() => Assert.Equal("", "".Pastel("red"));

    [Fact]
    public void TheThemeOnlyUsesTerminalColors()
    {
        var colors = typeof(ColorTheme).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (f.Name, Value: (string)f.GetValue(null)))
            .Concat(typeof(ColorTheme).GetProperties(BindingFlags.Public | BindingFlags.Static).Select(p => (p.Name, Value: (string)p.GetValue(null))))
            .Concat(Enum.GetValues<FileTypes>().Select(t => (Name: t.ToString(), Value: ColorTheme.GetColorByFileType(t) ?? "default")))
            .Concat(Enumerable.Range(0, 256).Select(b => (Name: "byte " + b, Value: ColorTheme.GetColor(b, b % 2 == 0))));
        foreach (var (name, value) in colors)
            Assert.DoesNotContain("38;2;", name + "x".Pastel(value));
    }
}
