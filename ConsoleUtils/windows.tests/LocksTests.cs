using System.Diagnostics;
using Xunit;

public class LocksTests : ToolRunner
{
    [Fact]
    public void NamesTheProgramThatUsesAFile()
    {
        string path = Write("a.txt", "x");
        Assert.Equal(0, Run("locks", path).ExitCode);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            foreach (string target in new[] { path, directory })
            {
                var result = Run("locks", target);
                Assert.Equal(10, result.ExitCode);
                Assert.Contains($" {Environment.ProcessId}  ", " " + result.Output);
                Assert.Contains("uses " + path, result.Output);
            }
        Assert.Equal(0, Run("locks", path).ExitCode);
    }

    [Fact]
    public void FindsTheFileAmongMany()
    {
        for (int i = 0; i < 300; i++)
            Write($"{i}.txt", "x");
        using var file = File.OpenRead(Path.Combine(directory, "217.txt"));
        string output = Run("locks", directory).Output;
        Assert.Contains("uses " + file.Name, output);
        Assert.DoesNotContain("218.txt", output);
    }

    [Fact]
    public void NamesTheProgramThatHasOpenedADirectory()
    {
        using var watcher = new FileSystemWatcher(directory) { EnableRaisingEvents = true };
        var result = Run("locks", directory);
        Assert.Equal(10, result.ExitCode);
        Assert.Contains("has opened " + directory, result.Output);
    }

    [Fact]
    public void EndsTheProgramInADirectory()
    {
        using var ping = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { WorkingDirectory = directory, RedirectStandardOutput = true });
        try
        {
            Thread.Sleep(500);
            var result = Run("locks", directory);
            Assert.Equal(10, result.ExitCode);
            Assert.Contains("current directory " + directory, result.Output);
            Assert.Contains("127.0.0.1", result.Output);

            Assert.Equal(1, Run("locks", "--kill", directory).ExitCode); // nobody can answer
            Assert.False(ping.HasExited);

            Assert.Equal(0, Run("locks", "--kill", "--yes", directory).ExitCode);
            Assert.True(ping.WaitForExit(5000));
        }
        finally
        {
            if (!ping.HasExited) ping.Kill();
        }
    }

    [Fact]
    public void AMissingFileIsAnError() => Assert.Equal(1, Run("locks", Path.Combine(directory, "missing.txt")).ExitCode);
}
