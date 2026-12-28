using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Xunit;

/// <summary>consoleutils.update in an own directory, with a small server that answers like GitHub.</summary>
public class UpdateTests : ToolRunner
{
    // from v0.14.0, the updater knows its checksum
    const string OldConfig = """
        <?xml version="1.0" encoding="utf-8"?>
        <configuration>
            <startup>~
                <supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8" />
            </startup>
          <runtime>
            <assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">
              <dependentAssembly>
                <assemblyIdentity name="System.Memory" publicKeyToken="cc7b13ffcd2ddd51" culture="neutral" />
                <bindingRedirect oldVersion="0.0.0.0-4.0.1.2" newVersion="4.0.1.2" />
              </dependentAssembly>
              <dependentAssembly>
                <assemblyIdentity name="System.Runtime.CompilerServices.Unsafe" publicKeyToken="b03f5f7f11d50a3a" culture="neutral" />
                <bindingRedirect oldVersion="0.0.0.0-6.0.0.0" newVersion="6.0.0.0" />
              </dependentAssembly>
            </assemblyBinding>
          </runtime>
        </configuration>
        """;

    readonly string app;

    public UpdateTests()
    {
        app = Directory.CreateDirectory(Path.Combine(directory, "app")).FullName;
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "consoleutils.update.*").Concat(new[] { "cross.core.dll", "Mime.dll", "MimeTypesMap.dll" }.Select(f => Path.Combine(AppContext.BaseDirectory, f))))
            File.Copy(file, Path.Combine(app, Path.GetFileName(file)));
        File.WriteAllBytes(Path.Combine(app, "ed.exe.config"), new byte[] { 0xef, 0xbb, 0xbf }.Concat(Encoding.UTF8.GetBytes(OldConfig.Replace("\r", "").Replace("~", " ").Replace("\n", "\r\n"))).ToArray());
    }

    static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    void Install(string version, params (string Name, string Text)[] files)
    {
        foreach (var (name, text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(app, name))!);
            File.WriteAllText(Path.Combine(app, name), text);
        }
        File.WriteAllText(Path.Combine(app, "FILES.sha256"), string.Concat(files.Select(f => $"{Hash(f.Text)}  {f.Name}\n")));
        File.WriteAllText(Path.Combine(app, "VERSION"), version);
    }

    /// <summary>Runs the updater against a release with these files.</summary>
    (int ExitCode, string Output, string Error) Update(string command, string version, params (string Name, string Text)[] files)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
            foreach (var (name, text) in files.Append(("FILES.sha256", string.Concat(files.Select(f => $"{Hash(f.Text)}  {f.Name}\n")))))
                using (var writer = new StreamWriter(archive.CreateEntry(name).Open()))
                    writer.Write(text);

        int port;
        using (var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }
        string url = $"http://localhost:{port}";
        using var listener = new HttpListener();
        listener.Prefixes.Add(url + "/");
        listener.Start();
        var server = Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    var context = listener.GetContext();
                    byte[] answer = context.Request.Url!.AbsolutePath switch
                    {
                        "/zip" => zip.ToArray(),
                        "/sum" => Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(zip.ToArray()))),
                        _ => Encoding.UTF8.GetBytes($$"""
                            {"tag_name":"{{version}}","assets":[{"name":"ConsoleUtils.zip","browser_download_url":"{{url}}/zip"},{"name":"ConsoleUtils.zip.sha256","browser_download_url":"{{url}}/sum"}]}
                            """)
                    };
                    context.Response.OutputStream.Write(answer);
                    context.Response.Close();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
        });
        return Run(Path.Combine(app, "consoleutils.update"), command, "--yes", "--api", url);
    }

    bool Exists(string name) => File.Exists(Path.Combine(app, name));

    [Fact]
    public void RemovesProgramsThatTheNewReleaseNoLongerHas()
    {
        Install("v1.0.0", ("list.exe", "old list"), ("wiki.exe", "wiki"), ("hexe.exe", "old hexe"), ("x64/7z.dll", "7z"));
        File.WriteAllText(Path.Combine(app, "hexe.exe"), "a newer one from its own repository");
        File.WriteAllText(Path.Combine(app, "mine.exe"), "not from ConsoleUtils");

        var (exitCode, output, error) = Update("upgrade", "v1.1.0", ("list.exe", "new list"), ("bits.exe", "bits"));

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        Assert.Equal("new list", File.ReadAllText(Path.Combine(app, "list.exe")));
        Assert.True(Exists("bits.exe"));
        Assert.False(Exists("wiki.exe"));
        Assert.False(Directory.Exists(Path.Combine(app, "x64")));
        Assert.True(Exists("hexe.exe"));
        Assert.True(Exists("mine.exe"));
        Assert.Contains("wiki.exe", output);
        Assert.Equal("v1.1.0", File.ReadAllText(Path.Combine(app, "VERSION")).Trim());
    }

    [Fact]
    public void RemovesFilesOfReleasesWithoutAList()
    {
        Install("v1.0.0", ("list.exe", "list"));
        File.WriteAllText(Path.Combine(app, "ed.exe"), "somebody else's ed");

        Assert.Equal(0, Update("check", "v1.0.0").ExitCode);
        Assert.True(Exists("ed.exe.config")); // check changes nothing

        Assert.Contains("1 files of earlier releases removed", Update("upgrade", "v1.0.0").Output);
        Assert.False(Exists("ed.exe.config"));
        Assert.True(Exists("ed.exe"));
        Assert.True(Exists("cross.core.dll"));
    }

    [Fact]
    public void KeepsEverythingWithoutAListOfTheInstalledFiles()
    {
        File.WriteAllText(Path.Combine(app, "VERSION"), "v1.0.0");
        Assert.Equal(0, Update("upgrade", "v1.0.0").ExitCode);
        Assert.True(Exists("ed.exe.config"));
    }
}
