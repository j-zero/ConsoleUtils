using System.Diagnostics;
using Xunit;

public class EventsTests : ToolRunner
{
    [Fact]
    public void AnUnknownChannelIsAnError()
    {
        var result = Run("events", "--no-rc", "-L", "-c", "missing-channel");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("missing-channel", result.Error);
    }

    [Fact]
    public void WritesAnEventIntoTheLog()
    {
        if (Environment.GetEnvironmentVariable("CI") == null)
            return; // eventcreate needs administrator rights and leaves its source in the registry

        string log = Path.Combine(directory, "events.log");
        var info = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { Path.Combine(AppContext.BaseDirectory, "events.dll"), "--no-rc", "-c", "application", "-F", "consoleutils -unwanted", "-f", log })
            info.ArgumentList.Add(arg);
        using var events = Process.Start(info);
        try
        {
            string started = events.StandardError.ReadLine() + events.StandardError.ReadLine();
            Assert.Contains("1 of ", started);
            Create("unwanted consoleutils event");
            Create("wanted consoleutils event");

            for (int i = 0; i < 100 && !Read(log).Contains("---"); i++)
                Thread.Sleep(100);
            Assert.Contains(", Warning, Application:consoleutils-test (Pid: ", Read(log));
            Assert.Contains("\nwanted consoleutils event", Read(log).Replace("\r", ""));
            Assert.DoesNotContain("unwanted", Read(log));
        }
        finally
        {
            events.Kill();
            events.WaitForExit();
        }
    }

    static void Create(string text)
    {
        using var process = Process.Start(new ProcessStartInfo("eventcreate", $"/T WARNING /ID 100 /L APPLICATION /SO consoleutils-test /D \"{text}\"") { RedirectStandardOutput = true });
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    static string Read(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd();
    }
}
