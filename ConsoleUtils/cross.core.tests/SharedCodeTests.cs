using Xunit;

public class SharedCodeTests
{
    [Theory]
    [InlineData(1010UL, "1.0k")]
    [InlineData(1536UL, "1.5k")]
    [InlineData(3UL << 30, "3.0G")]
    [InlineData(3UL << 40, "3.0T")]
    [InlineData(ulong.MaxValue, "16.0E")]
    public void SizesAreRightAboveOneTerabyte(ulong size, string expected)
    {
        Assert.Equal(expected, UnitHelper.CalculateHumanReadableSize(size));
    }

    [Theory]
    [InlineData("file.txt", "file.txt")]
    [InlineData("../../evil.txt", "evil.txt")]
    [InlineData("..\\..\\evil.txt", "evil.txt")]
    [InlineData("C:\\Windows\\evil.dll", "evil.dll")]
    [InlineData("a:stream", "a_stream")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("name. ", "name")]
    [InlineData("..", null)]
    [InlineData("dir/", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NamesOfAServerHaveNoDirectory(string name, string expected)
    {
        Assert.Equal(expected, SafePath.FileName(name));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a/../../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("/etc/evil.txt")]
    [InlineData("../target-other/evil.txt")]
    [InlineData("a.txt:stream")]
    public void PathsOutsideOfTheTargetAreRefused(string path)
    {
        string target = Path.Combine(Path.GetTempPath(), "target");
        Assert.Throws<InvalidDataException>(() => SafePath.Below(target, path));
    }

    [Theory]
    [InlineData("a.txt")]
    [InlineData("sub/a..b.txt")]
    [InlineData("sub/../a.txt")]
    public void PathsInsideOfTheTargetAreAllowed(string path)
    {
        string target = Path.Combine(Path.GetTempPath(), "target");
        Assert.StartsWith(target + Path.DirectorySeparatorChar, SafePath.Below(target, path));
    }

    [Fact]
    public void ValuesWithAnEqualSign()
    {
        Assert.Equal(7, Parse("--lines=7").Single(o => o.Name == "lines").Int);
        Assert.Equal("a=b", Parse("--file=a=b").Single(o => o.Name == "file").String);
        Assert.Equal(7, Parse("-hn=7").Single(o => o.Name == "lines").Int);
        Assert.True(Parse("--head=always").HasFlag("head"));
        Assert.False(Parse("--head=never").HasFlag("head"));
        Assert.Throws<ArgumentException>(() => Parse("--head=5"));
        Assert.Throws<ArgumentException>(() => Parse("--unknown=5"));
    }

    static CmdParser Parse(params string[] args)
    {
        var cmd = new CmdParser(args)
        {
            { "head", "h", CmdCommandTypes.FLAG, "" },
            { "lines", "n", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.INT, 10 } }, "" },
            { "cut", "c", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.INT, 0 }, { CmdParameterTypes.INT, 0 } }, "" },
            { "file", "f", CmdCommandTypes.PARAMETER, new CmdParameters() { { CmdParameterTypes.STRING, null } }, "" },
        };
        cmd.DefaultParameter = "file";
        cmd.Parse();
        return cmd;
    }

    [Fact]
    public void CombinedShortOptionsCanHaveAValue()
    {
        var cmd = Parse("-hn", "5", "a.txt");
        Assert.True(cmd.HasFlag("head"));
        Assert.Equal(5, cmd["lines"].Int);
        Assert.Equal("a.txt", cmd["file"].String);
    }

    [Fact]
    public void AnOptionCanHaveTwoValues()
    {
        var cmd = Parse("--cut", "2", "3", "a.txt");
        Assert.Equal(new long[] { 2, 3 }, cmd["cut"].Longs);
        Assert.Equal("a.txt", cmd["file"].String);
    }

    [Fact]
    public void ANegativeNumberIsAValue() => Assert.Equal("-5", Parse("-5")["file"].String);

    [Fact]
    public void AMissingValueHasAMessage() => Assert.Throws<ArgumentException>(() => Parse("-n"));

    [Fact]
    public void AnEmptyNameDoesNotMeanAllFiles()
    {
        var mode = (FileAndDirectoryFilter.FileAndDirectoryMode)3;
        Assert.Throws<ArgumentException>(() => FileAndDirectoryFilter.Get(new[] { "" }, mode));
    }

    [Fact]
    public void FoundFilesHaveAFullPath()
    {
        string file = Path.GetRelativePath(Environment.CurrentDirectory, typeof(SharedCodeTests).Assembly.Location);
        string found = Assert.Single(FileAndDirectoryFilter.Get(new[] { file }, (FileAndDirectoryFilter.FileAndDirectoryMode)3).Cast<string>());
        Assert.True(Path.IsPathFullyQualified(found));
    }
}
