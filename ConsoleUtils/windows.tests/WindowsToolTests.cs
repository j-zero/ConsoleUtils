using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

public class WindowsToolTests : ToolRunner
{
    [Fact]
    public void HashReadsTheFileAndNotTheEmptyStdin()
    {
        var result = Run("hash", "--md5", Write("a.txt", "hello"));
        Assert.Equal("5d41402abc4b2a76b9719d911017c592", result.Output.Trim());
    }

    [Theory]
    [InlineData("hash", "--md5")]
    [InlineData("file")]
    [InlineData("img")]
    [InlineData("list")]
    [InlineData("unpack", "list")]
    [InlineData("rip")]
    [InlineData("kb", "remove")]
    public void AMissingFileIsAnError(string tool, params string[] options)
    {
        var result = Run(tool, options.Append(Path.Combine(directory, "missing.txt")).ToArray());
        Assert.Equal(1, result.ExitCode);
        Assert.DoesNotContain("   at ", result.Error);
    }

    [Theory]
    [InlineData("img")]
    [InlineData("hekate", "write", "consoleutils-test", "-u", "user")]
    [InlineData("hekate", "read", "consoleutils-test-missing")]
    [InlineData("kb", "save", "abc", "file")]
    [InlineData("list", "-s")]
    [InlineData("list", "--sort=color")]
    [InlineData("list", "--time-style", "x")]
    public void WrongUseIsAnError(string tool, params string[] args)
    {
        var result = Run(tool, args);
        Assert.Equal(1, result.ExitCode);
        Assert.DoesNotContain("   at ", result.Error);
    }

    [Fact]
    public void ListLikeEza()
    {
        foreach (string name in new[] { "datei10.txt", "datei2.txt", ".versteckt", "B.cs" })
            Write(name, "x");
        Directory.CreateDirectory(Path.Combine(directory, "ordner", "tief"));
        Write(Path.Combine("ordner", "i.txt"), "x");

        Assert.Equal("B.cs\ndatei2.txt\ndatei10.txt\nordner\n", RunIn(directory, "list").Output);
        Assert.Equal("ordner\nB.cs\ndatei2.txt\ndatei10.txt\n", RunIn(directory, "list", "--group-directories-first").Output);
        Assert.Equal("datei10.txt\ndatei2.txt\n\nordner:\ntief\ni.txt\n", RunIn(directory, "list", "-r", "datei*", "ordner").Output);
        Assert.Equal(".\n├── B.cs\n├── datei2.txt\n├── datei10.txt\n└── ordner\n    ├── i.txt\n    └── tief\n", RunIn(directory, "list", "-T").Output);
        Assert.Contains("\n.\\ordner\\tief:\n", RunIn(directory, "list", "-R").Output + "\n");
        Assert.Equal("ordner\n", RunIn(directory, "list", "-D").Output);
        Assert.Contains(".versteckt", RunIn(directory, "list", "-a").Output);
        Assert.StartsWith("Mode    Size User", RunIn(directory, "list", "-l", "-h").Output);
    }

    [Fact]
    public void ListShowsTheStateInGit()
    {
        void Git(params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = directory };
            foreach (string arg in new[] { "-c", "user.name=test", "-c", "user.email=test@example.org" }.Concat(args))
                start.ArgumentList.Add(arg);
            using var process = System.Diagnostics.Process.Start(start);
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        Git("init", "-q", "-b", "main");
        foreach (string name in new[] { "a.txt", "b.txt" })
            Write(name, "x\r\n"); // also with core.autocrlf, the default of git for Windows
        Write(".gitignore", "*.log\r\n");
        Git("add", ".");
        Git("commit", "-q", "-m", "one");
        Write("b.txt", "y\r\n");
        Write("c.log", "x");
        Write("d.txt", "x");

        string[] options = { "-l", "--no-permissions", "--no-filesize", "--no-user", "--no-time" };
        Assert.Equal("-- a.txt\n-M b.txt\n-I c.log\n-N d.txt\n", RunIn(directory, "list", options.Append("--git").ToArray()).Output);
        Assert.Equal("a.txt\nb.txt\nd.txt\n", RunIn(directory, "list", "--git-ignore").Output);
        Assert.StartsWith("+ main ", RunIn(directory, "list", options.Append("--git-repos").Append("-d").Append(directory).ToArray()).Output);
    }

    [Fact]
    public void CoffeePassesOptionsAndExitCode()
    {
        Assert.Equal(3, Run("coffee", "--start", "cmd", "/c", "exit", "3").ExitCode);
        Assert.Contains("-t", Run("coffee", "--start", "cmd", "/c", "echo", "-t").Output);
    }

    [Fact]
    public void MkCreatesAFileWithSpaces()
    {
        string path = Path.Combine(directory, "with a space.txt");
        Assert.Equal(0, Run("mk", path).ExitCode);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void FreeShowsTheMemory()
    {
        var result = Run("free");
        Assert.Equal(0, result.ExitCode);
        Assert.Matches(@"RAM Usage:\t\d+/[1-9]\d*MB, [1-9]\d*MB free", result.Output);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void TulpnShowsListeners(string address)
    {
        var listener = new TcpListener(IPAddress.Parse(address), 0);
        listener.Start();
        try
        {
            var result = Run("tulpn");
            Assert.Equal(0, result.ExitCode);
            Assert.Contains($":{((IPEndPoint)listener.LocalEndpoint).Port}\n", result.Output);
        }
        finally
        {
            listener.Stop();
        }
    }

    // ---- unpack

    string Zip(params string[] names)
    {
        string path = Path.Combine(directory, "test.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (string name in names)
            using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
                writer.Write(name);
        return path;
    }

    [Fact]
    public void UnpackExtracts()
    {
        string target = Path.Combine(directory, "target");
        Assert.Equal(0, Run("unpack", "extract", Zip("a.txt", "sub/b.txt"), "-o", target).ExitCode);
        Assert.Equal("a.txt", File.ReadAllText(Path.Combine(target, "a.txt")));
        Assert.Equal("sub/b.txt", File.ReadAllText(Path.Combine(target, "sub", "b.txt")));
    }

    [Fact]
    public void UnpackStaysInTheTargetDirectory()
    {
        string target = Path.Combine(directory, "target");
        Assert.Equal(1, Run("unpack", "extract", Zip("a.txt", "../evil.txt"), "-o", target).ExitCode);
        Assert.False(File.Exists(Path.Combine(directory, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(target, "a.txt"))); // nothing is written at all
    }

    [Theory]
    [InlineData("a.tar", "-cf")]
    [InlineData("a.tar.gz", "-czf")]
    public void UnpackReadsTar(string name, string option)
    {
        Write("a.txt", "content");
        string archive = Path.Combine(directory, name), target = Path.Combine(directory, "target");
        using (var tar = System.Diagnostics.Process.Start(Path.Combine(Environment.SystemDirectory, "tar.exe"), new[] { option, archive, "-C", directory, "a.txt" }))
            tar.WaitForExit();
        Assert.Equal("a.txt\n", Run("unpack", "list", archive).Output);
        Assert.Equal(0, Run("unpack", "extract", archive, "-o", target).ExitCode);
        Assert.Equal("content", File.ReadAllText(Path.Combine(target, "a.txt")));
    }

    [Fact]
    public void UnpackReadsCabWithTheTarOfWindows()
    {
        string file = Write("a.txt", "content"), archive = Path.Combine(directory, "a.cab"), target = Path.Combine(directory, "target");
        using (var makecab = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("makecab.exe", new[] { file, archive }) { RedirectStandardOutput = true }))
        {
            makecab.StandardOutput.ReadToEnd();
            makecab.WaitForExit();
        }
        Assert.Equal("a.txt\n", Run("unpack", "list", archive).Output);
        Assert.Equal(0, Run("unpack", "extract", archive, "-o", target).ExitCode);
        Assert.Equal("content", File.ReadAllText(Path.Combine(target, "a.txt")));
        // an existing file stays
        File.WriteAllText(Path.Combine(target, "a.txt"), "mine");
        Assert.Contains("(exists)", Run("unpack", "extract", archive, "-o", target).Output);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "a.txt")));
    }

    // ---- download

    /// <summary>A server that gives the same answer to every request.</summary>
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public string Url => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/data.txt";

        public Server(string status, string header = "")
        {
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var reader = new StreamReader(stream, Encoding.ASCII);
                    string request = await reader.ReadLineAsync();
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                    string body = request.StartsWith("HEAD") ? "" : "hello";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 5\r\n{header}Connection: close\r\n\r\n{body}"));
                }
            });
        }

        public void Dispose() => listener.Stop();
    }

    [Fact]
    public void DownloadUsesTheGivenName()
    {
        using var server = new Server("200 OK");
        string path = Path.Combine(directory, "other.txt");
        Assert.Equal(0, Run("download", server.Url, "-P", "-O", path).ExitCode);
        Assert.Equal("hello", File.ReadAllText(path));
    }

    [Fact]
    public void AFailedDownloadKeepsTheOldFile()
    {
        using var server = new Server("404 Not Found");
        string path = Write("old.txt", "important");
        Assert.Equal(1, Run("download", server.Url, "-P", "-O", path).ExitCode);
        Assert.Equal("important", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void TheServerCannotChooseTheDirectory()
    {
        using var server = new Server("200 OK", "Content-Disposition: attachment; filename=\"..\\\\..\\\\evil.txt\"\r\n");
        string inside = Directory.CreateDirectory(Path.Combine(directory, "a", "b")).FullName;
        Assert.Equal(0, RunIn(inside, "download", server.Url, "-P").ExitCode);
        Assert.Equal(Path.Combine(inside, "evil.txt"), Assert.Single(Directory.GetFiles(directory, "*", SearchOption.AllDirectories)));
    }

    [Fact]
    public void LogSavesTheImageOnTheClipboard()
    {
        string image = Path.Combine(directory, "shot.png"), notes = Path.Combine(directory, "notes");
        File.WriteAllBytes(image, new PixelImage(4, 3).ToPng());
        foreach (string command in new[] { "image", "copy" }) // the picture, then the file
        {
            Assert.Equal(0, Run("kb", command, image).ExitCode);
            var (exitCode, _, error) = Run("log", "--no-rc", "-f", notes, "-t", "case", "image", "seen");
            Assert.True(exitCode == 0, error);
        }
        Assert.Equal(2, Directory.GetFiles(Path.Combine(notes, "case"), "*.png").Length);
    }
}
