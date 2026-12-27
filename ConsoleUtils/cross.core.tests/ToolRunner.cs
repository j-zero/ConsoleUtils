using System.Diagnostics;

/// <summary>Starts the tools as programs, with an empty stdin like in many scripts.</summary>
public abstract class ToolRunner : IDisposable
{
    protected readonly string directory = Directory.CreateTempSubdirectory("consoleutils-tests-").FullName;

    public virtual void Dispose()
    {
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
            file.Attributes = FileAttributes.Normal; // git writes its objects read-only, Windows does not delete those
        Directory.Delete(directory, true);
    }

    protected string Write(string name, string text)
    {
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    protected static (int ExitCode, string Output, string Error) Run(string tool, params string[] args) => RunIn(null, tool, args);

    protected static (int ExitCode, string Output, string Error) RunIn(string workingDirectory, string tool) => RunIn(workingDirectory, tool, Array.Empty<string>());

    protected static (int ExitCode, string Output, string Error) RunIn(string workingDirectory, string tool, string first, params string[] args) =>
        RunIn(workingDirectory, tool, args.Prepend(first).ToArray());

    protected static (int ExitCode, string Output, string Error) RunIn(string workingDirectory, string tool, string[] args, params (string Name, string Value)[] environment)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory ?? "",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, tool + ".dll"));
        foreach (string arg in args)
            info.ArgumentList.Add(arg);
        info.Environment["NO_COLOR"] = "1";
        foreach (var (name, value) in environment)
            info.Environment[name] = value;
        info.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";

        using var process = Process.Start(info);
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd().Replace("\r\n", "\n");
        process.WaitForExit();
        return (process.ExitCode, output, error.Result);
    }
}
