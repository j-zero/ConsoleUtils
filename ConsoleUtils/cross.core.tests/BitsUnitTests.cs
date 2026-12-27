using Xunit;

/// <summary>bits: units, dates and settings. An own class, so that it runs beside the others.</summary>
public class BitsUnitTests : ToolRunner
{
    static string Short(string formula) => Run("bits", "--no-rc", "--short", formula) is var r && r.Error == "" ? r.Output.TrimEnd().Replace("\n", "; ") : r.Error.Trim();

    [Theory]
    [InlineData("5 km + 300 m", "5.3 km")]
    [InlineData("5 km in m", "5000 m")]
    [InlineData("2 mi to km", "3.218688 km")]
    [InlineData("5 in in cm", "12.7 cm")]
    [InlineData("5 ft 3 in in cm", "160.02 cm")]
    [InlineData("1,5 km in m", "1500 m")]
    [InlineData("72 °F in K", "295.372222222222 K")]
    [InlineData("-40 °F in °C", "-40 °C")]
    [InlineData("1 J/°C in J/K", "1 J/K")]
    [InlineData("100 km / 5 h", "20 km/h")]
    [InlineData("100 GB / (50 Mbit/s)", "16000 s")]
    [InlineData("4 GiB in MB", "4294.967296 MB")]
    [InlineData("60 W * 24 h in kWh", "1.44 kWh")]
    [InlineData("80 kg * 9.81 m/s^2", "784.8 N")]
    [InlineData("sin(30°)", "1/2")]
    [InlineData("5 km > 3 mi", "true")]
    [InlineData("mean({1 km, 500 m})", "0.75 km")]
    [InlineData("speedoflight * 1 year in ly", "1 ly")]
    [InlineData("solve(2m + 3 == 7)", "m -> 2")]
    [InlineData("expand((2m + 1)^2)", "4*m^2 + 4*m + 1")]
    public void CalculatesWithUnits(string formula, string expected) => Assert.Equal(expected, Short(formula));

    [Theory]
    [InlineData("path to file")]
    [InlineData("made in 2024")]
    [InlineData("a in b")]
    [InlineData("5 apples")]
    public void TextStaysText(string text) => Assert.StartsWith("interpretation  : text\n", Run("bits", "--no-rc", text).Output);

    [Theory]
    [InlineData("5 km + 3 s", "can not be added")]
    [InlineData("5 km in kg", "can not be converted")]
    [InlineData("5 km in foo", "unknown unit foo")]
    [InlineData("5 foo in km", "unknown unit or variable foo")]
    public void DoesNotMixUnits(string formula, string expected)
    {
        var (exitCode, _, error) = Run("bits", "--no-rc", formula);
        Assert.Contains(expected, error);
        Assert.NotEqual(0, exitCode);
    }

    [Fact]
    public void EveryUnitCanBeConverted()
    {
        // all in one list, a program start for each would be slow
        var names = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "scripts", "bits", "units.bits"))
            .Where(l => l.StartsWith("unit ") || l.StartsWith("prefix ") || l.StartsWith("data "))
            .SelectMany(l => l[l.IndexOf(' ')..l.IndexOf('=')].Split(',')).Select(n => n.Trim()).ToList();
        Assert.True(names.Count > 150);
        var script = Write("all.bits", string.Join("\n", names.Select(n => $"7 {n} in {n}")));
        Assert.Equal("", RunWithSettings(script, "--short", "1 m + 1 m").Error);
    }

    static (int ExitCode, string Output, string Error) RunWithSettings(string file, params string[] args) =>
        RunIn(null, "bits", args, ("BITSRC", file));

    [Fact]
    public void ReadsTheSettings()
    {
        Write("more.bits", "unit fortnight = 2 weeks");
        string file = Write("bitsrc", "# mine\nunit league = 3 mi\nsquare(x) = x^2 # comment\nhex\nhistory off\ninclude more.bits\n");
        Assert.Equal("ff\n", RunWithSettings(file, "255").Output);
        Assert.Equal("9.656064 km\n", RunWithSettings(file, "--short", "2 league in km").Output);
        Assert.Equal("336 h\n", RunWithSettings(file, "--short", "1 fortnight in h").Output);
        Assert.Equal("16\n", RunWithSettings(file, "--short", "square(4)").Output);
        Assert.Contains("line 1", RunWithSettings(Write("wrong", "unit = 3"), "--short", "1 + 1").Error);
    }

    [Theory]
    [InlineData("2026-12-27 + 90 days", "2027-03-27")]
    [InlineData("2026-12-27 - 2000-01-01", "9857 days")]
    [InlineData("2026-01-31 + 1 month", "2026-02-28")]
    [InlineData("2024-02-29 + 1 year", "2025-02-28")]
    [InlineData("2026-12-27 18:30 + 45 min", "2026-12-27 19:15:00")]
    [InlineData("weekday(2026-12-27)", "7")]
    [InlineData("date(1735300000)", "2024-12-27 11:46:40")]
    public void CalculatesWithDates(string formula, string expected) => Assert.Equal(expected, Short(formula));
}
