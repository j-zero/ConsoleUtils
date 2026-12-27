using System.Diagnostics;
using Xunit;

/// <summary>Starts the tools as programs, with an empty stdin like in many scripts.</summary>
public class ToolTests : IDisposable
{
    readonly string directory = Directory.CreateTempSubdirectory("consoleutils-tests-").FullName;

    public void Dispose() => Directory.Delete(directory, true);

    string Write(string name, string text)
    {
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    static (int ExitCode, string Output, string Error) Run(string tool, params string[] args)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, tool + ".dll"));
        foreach (string arg in args)
            info.ArgumentList.Add(arg);
        info.Environment["NO_COLOR"] = "1";
        info.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";

        using var process = Process.Start(info);
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd().Replace("\r\n", "\n");
        process.WaitForExit();
        return (process.ExitCode, output, error.Result);
    }

    [Theory]
    [InlineData("a\nb\n", "2")]
    [InlineData("a\nb", "2")]
    [InlineData("a\n\n", "2")]
    [InlineData("", "0")]
    public void ChaosCountsLines(string text, string expected)
    {
        Assert.Equal(expected, Run("chaos", "-c", Write("a.txt", text)).Output.Trim());
    }

    [Fact]
    public void ChaosSortsWithoutAnEmptyLine()
    {
        Assert.Equal("a\nb\n", Run("chaos", "-s", Write("a.txt", "b\na\n")).Output);
        Assert.Equal("b\nA\n", Run("chaos", "-S", "-d", Write("a.txt", "b\nA\n")).Output);
    }

    [Theory]
    [InlineData("chaos")]
    [InlineData("gremlins")]
    public void AMissingFileIsAnError(string tool)
    {
        var result = Run(tool, Path.Combine(directory, "missing.txt"));
        Assert.Equal(1, result.ExitCode);
        Assert.DoesNotContain("   at ", result.Error);
    }

    [Fact]
    public void GremlinsFindsNothingInACleanFile()
    {
        Assert.Equal("", Run("gremlins", "--lf", Write("a.txt", "one\ntwo\n")).Output);
        Assert.Equal("", Run("gremlins", "--crlf", Write("a.txt", "one\r\ntwo\r\n")).Output);
    }

    [Fact]
    public void GremlinsWritesACleanFile()
    {
        string clean = Path.Combine(directory, "clean.txt");
        Run("gremlins", "--all", "--plain", "--remove-cr", "--trim-end", "-o", clean, Write("a.txt", "one  \r\ntwo\r\n"));
        Assert.Equal("one\ntwo\n", File.ReadAllText(clean).Replace("\r\n", "\n"));
    }

    [Fact]
    public void GremlinsCutsLines()
    {
        Assert.Equal("b\nc\n", Run("gremlins", "--all", "--plain", "--cut", "1", "2", Write("a.txt", "a\nb\nc\nd\n")).Output);
    }

    [Theory]
    [InlineData("#ff5d8f", "16735631")]
    [InlineData("0xffffffffffffffff", "18446744073709551615")]
    [InlineData("9007199254740993", "9007199254740993")]
    [InlineData("1,5k", "1500")]
    [InlineData("0", "0")]
    [InlineData("-5", "-5")]
    [InlineData("0b1010", "10")]
    [InlineData("10MiB", "10485760")]
    public void BitsIsExact(string input, string expected)
    {
        var result = Run("bits", input);
        Assert.Equal(0, result.ExitCode);
        Assert.Matches($@"(?m)^decimal\s*: {expected} \(", result.Output);
    }

    [Fact]
    public void BitsDecodesBase64WithoutPadding() => Assert.Contains("content length: 5", Run("bits", "aGVsbG8").Output);

    [Theory]
    [InlineData("169.254.1.1/16", "zeroconf")]
    [InlineData("10.255.255.255/8", "private")]
    [InlineData("172.32.0.1/16", "public")]
    [InlineData("233.252.0.1/24", "documentation")]
    [InlineData("8.8.8.8/24", "public")]
    public void SubnetKnowsSpecialNetworks(string network, string expected)
    {
        Assert.Contains(expected, Run("subnet", network).Output);
    }

    [Theory]
    [InlineData("300.1.1.1/24")]
    [InlineData("10.0.0.1/255.0.255.0")]
    public void SubnetRefusesInvalidInput(string network)
    {
        Assert.NotEqual(0, Run("subnet", network).ExitCode);
    }

    [Fact]
    public void RmlineKeepsThePermissions()
    {
        string path = Write("known_hosts", "a\nb\nc\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(0, Run("rmline", path + ":2").ExitCode);
        Assert.Equal("a\nc\n", File.ReadAllText(path));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }
}
