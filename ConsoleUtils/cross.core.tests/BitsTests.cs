using System.Diagnostics;
using Xunit;

/// <summary>The calculator in bits and how it understands inputs.</summary>
public class BitsTests : ToolRunner
{
    // only the results, several lines share their variables
    static string Calculate(params string[] lines)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "bits.dll"));
        info.ArgumentList.Add("--short");
        info.Environment["NO_COLOR"] = "1";
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        foreach (string line in lines)
            process.StandardInput.WriteLine(line);
        process.StandardInput.Close();
        string output = process.StandardOutput.ReadToEnd() + error.Result;
        process.WaitForExit();
        return output.Replace("\r\n", "\n").Trim().Replace("\n", "; ");
    }

    [Theory]
    [InlineData("0.1 + 0.2", "3/10")]
    [InlineData("1/3 + 1/6", "1/2")]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "-4")]
    [InlineData("1/2x", "x/2")]
    [InlineData("7 % 4 + -7 mod 4", "4")]
    [InlineData("0xff & 0x0f | 1 << 8", "271")]
    [InlineData("12 xor 10", "6")]
    [InlineData("~5", "-6")]
    [InlineData("10kB + 4KiB", "14096")]
    [InlineData("100!/98!", "9900")]
    [InlineData("sqrt(8)", "2*sqrt(2)")]
    [InlineData("sqrt(2)*sqrt(6)", "2*sqrt(3)")]
    [InlineData("sqrt(-4)", "2*i")]
    [InlineData("(1 + 2i)*(3 - i)", "5 + 5*i")]
    [InlineData("1/(1 + i)", "1/2 - i/2")]
    [InlineData("8^(2/3)", "4")]
    [InlineData("sin(pi/3)", "sqrt(3)/2")]
    [InlineData("Sin[Pi/6]", "1/2")]
    [InlineData("log(2, 8)", "3")]
    [InlineData("factors(360)", "2; 2; 2; 3; 3; 5")]
    [InlineData("isprime(2^61 - 1)", "true")]
    [InlineData("N(pi, 50)", "3.1415926535897932384626433832795028841971693993751")]
    [InlineData("N(1/3)", "0.333333333333333")]
    [InlineData("x + x + y*x - x*y", "2*x")]
    [InlineData("expand((x + 1)^3)", "x^3 + 3*x^2 + 3*x + 1")]
    [InlineData("factor(x^4 - 1)", "(x + 1)*(x - 1)*(x^2 + 1)")]
    [InlineData("simplify((x^2 - 1)/(x - 1))", "x + 1")]
    [InlineData("simplify(sin(x)^2 + cos(x)^2)", "1")]
    [InlineData("D[x^3 Sin[x], x]", "x^3*cos(x) + 3*x^2*sin(x)")]
    [InlineData("integrate(x^2, {x, 0, 1})", "1/3")]
    [InlineData("integrate(x*sin(x), x)", "-x*cos(x) + sin(x)")]
    [InlineData("solve(x^2 - x == 1, x)", "x -> -sqrt(5)/2 + 1/2; x -> sqrt(5)/2 + 1/2")]
    [InlineData("x^2 = 4", "x -> -2; x -> 2")]
    [InlineData("solve({x + y == 3, x - y == 1}, {x, y})", "x -> 2; y -> 1")]
    [InlineData("solve(cos(x) == x)", "x -> 0.739085133215161")]
    [InlineData("solve(2^x == 8)", "x -> 3")]
    [InlineData("sum(i^2, {i, 1, 10})", "385")]
    [InlineData("table(i^2, {i, 4})", "1; 4; 9; 16")]
    [InlineData("taylor(sin(x), x, 0, 5)", "x^5/120 - x^3/6 + x")]
    [InlineData("x^2 + 1 /. x -> 3", "10")]
    public void Calculates(string formula, string expected) => Assert.Equal(expected, Calculate(formula));

    [Fact]
    public void KnowsVariablesAndFunctions()
    {
        Assert.Equal("5; 11; 22; 5; 10", Calculate("a = 5", "2a + 1", "% * 2", "a", "f(x) = x^2 + 1", "f(3)"));
        Assert.Equal("2432902008176640000", Calculate("fak(n) = if(n <= 1, 1, n*fak(n - 1))", "fak(20)"));
        Assert.Equal("10", Calculate("f[x_] := x^2 + 1", "f[3]"));
    }

    [Theory]
    [InlineData("1/0", "division by zero")]
    [InlineData("2^10000000000", "too large")]
    [InlineData("integrate(1/x, {x, -1, 1})", "not defined")]
    [InlineData("2*(3+4", "not complete")]
    public void MistakesAreShortErrors(string formula, string expected)
    {
        var result = Run("bits", formula);
        Assert.Equal(255, result.ExitCode);
        Assert.Contains(expected, result.Error);
        Assert.DoesNotContain("   at ", result.Error);
    }

    [Fact]
    public void EndlessRecursionIsAnError() => Assert.Contains("too many functions", Calculate("f(x) = f(x + 1)", "f(1)"));

    [Theory]
    [InlineData("28", "0b1010", "<<", "2")]
    [InlineData("a\n10", "10", "0x10")]
    [InlineData("fb", "-5")]
    [InlineData("ffffffffffffffffffffffff", "2^96 - 1")]
    public void WritesOnlyHexForScripts(string expected, params string[] args) =>
        Assert.Equal(expected + "\n", Run("bits", args.Append("--hex").ToArray()).Output);

    [Theory]
    [InlineData("#ff8800", "color           : #ff8800 ██████ RGB 255, 136, 0\n")]
    [InlineData("0755", "permissions     : rwxr-xr-x\n")]
    [InlineData("192.168.0.1", "hex             : c0 a8 00 01")]
    [InlineData("0xff", "signed          : -1 (8 bits)")]
    [InlineData("0x40490fdb", "float           : 3.1415927 (single, 32 bits)")]
    [InlineData("1735300000", "unix time       : 2024-12-27 11:46:40 UTC")]
    [InlineData("2024-12-27T11:46:40Z", "unix time       : 1735300000")]
    [InlineData("de ad be ef", "big endian      : 3735928559")]
    [InlineData("hello-world", "rot13           : uryyb-jbeyq")]
    [InlineData("4GiB", "4 GiB")]
    public void ShowsWhatItCanMean(string input, string expected) => Assert.Contains(expected, Run("bits", input).Output);

    [Fact]
    public void AnUnknownOptionIsAnError() => Assert.Equal(1, Run("bits", "--foo").ExitCode);

    [Theory]
    [InlineData("sq", "sqrt(")]
    [InlineData("1 + 2sq", "2sqrt(")]
    [InlineData("Sol", "Solve(")]
    [InlineData("si", "sign( simplify( sin( sinh(")]
    [InlineData("he", "help hex")]
    [InlineData("1 + he", "")]
    [InlineData("1 + rad", "radius")]
    [InlineData("ar", "area(")]
    [InlineData("12", "")]
    [InlineData("5 km in m", "m mi")]
    public void CompletesNames(string text, string expected)
    {
        // bits is only started by the tests, not referenced
        var type = System.Reflection.Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "bits.dll")).GetType("bits.Completion")!;
        Func<IEnumerable<string>> defined = () => new[] { "radius", "area(", "ans" };
        var completion = (IAutoCompleteHandler)Activator.CreateInstance(type, new[] { "help", "hex" }, defined, (Func<IEnumerable<string>>)(() => new[] { "m", "mi", "km" }))!;
        int start = text.LastIndexOfAny(completion.Separators) + 1;
        Assert.Equal(expected, string.Join(" ", completion.GetSuggestions(text, start)));
    }
}
