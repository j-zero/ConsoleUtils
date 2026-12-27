using System.Text;
using Xunit;

/// <summary>rip and kb remove may never delete a file for good without being asked to.</summary>
public class RecycleBinTests : ToolRunner
{
    /// <summary>The recycle bin keeps the old path of each entry in a file "$I...", the content is in "$R...".</summary>
    static string FindInRecycleBin(string name)
    {
        string bin = Path.Combine(Path.GetPathRoot(Path.GetTempPath()), "$Recycle.Bin");
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0, MaxRecursionDepth = 1 };
        return Directory.EnumerateFiles(bin, "$I*", options)
            .FirstOrDefault(f => Encoding.Unicode.GetString(File.ReadAllBytes(f)).Contains(name));
    }

    static void AssertRecycled(string name, string content)
    {
        string info = FindInRecycleBin(name);
        Assert.NotNull(info);
        string data = Path.Combine(Path.GetDirectoryName(info), "$R" + Path.GetFileName(info).Substring(2));
        Assert.Equal(content, File.ReadAllText(data));
        File.Delete(info); // only the two files of this test
        File.Delete(data);
    }

    [Theory]
    [InlineData("rip")]
    [InlineData("kb", "remove")]
    public void ARelativeNameGoesIntoTheRecycleBin(string tool, params string[] options)
    {
        string name = Guid.NewGuid().ToString("N") + ".txt";
        string path = Write(name, "content");
        Assert.Equal(0, RunIn(directory, tool, options.Append(name).ToArray()).ExitCode);
        Assert.False(File.Exists(path));
        AssertRecycled(name, "content");
    }

    [Theory]
    [InlineData("rip", "")]
    [InlineData("rip", ".")]
    [InlineData("rip", "..")]
    [InlineData("kb", "remove", "")]
    [InlineData("kb", "remove", ".")]
    [InlineData("kb", "remove", "..")]
    public void NothingIsRemovedByAnEmptyNameOrTheCurrentDirectory(string tool, params string[] args)
    {
        string inside = Directory.CreateDirectory(Path.Combine(directory, "inside")).FullName;
        string path = Path.Combine(inside, "a.txt");
        File.WriteAllText(path, "content");
        Assert.Equal(1, RunIn(inside, tool, args).ExitCode);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void KbForceDeletesForGood()
    {
        string name = Guid.NewGuid().ToString("N") + ".txt";
        string path = Write(name, "content");
        Assert.Equal(0, RunIn(directory, "kb", "remove", "--force", name).ExitCode);
        Assert.False(File.Exists(path));
        Assert.Null(FindInRecycleBin(name));
    }
}
