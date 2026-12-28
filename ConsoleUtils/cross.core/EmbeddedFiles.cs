using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

/// <summary>
/// Files that a tool carries inside of its exe (EmbeddedFile in the project), e.g. a native DLL, which Windows can only load from disk.
/// They are unpacked when they are needed for the first time.
/// </summary>
public static class EmbeddedFiles
{
    /// <summary>The path of the file: beside the exe, otherwise unpacked. Null if the tool does not have it.</summary>
    public static string? GetPath(string name)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(beside))
            return beside;
        byte[]? data = Read(name);
        if (data == null)
            return null;

        // the content decides about the directory, so versions do not disturb each other
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            "ConsoleUtils", "files", Convert.ToHexString(SHA256.HashData(data), 0, 8).ToLowerInvariant());
        string path = Path.Combine(directory, Path.GetFileName(name));
        if (IsSame(path, data))
            return path;
        Directory.CreateDirectory(directory);
        string fresh = path + "." + Environment.ProcessId + ".new";
        File.WriteAllBytes(fresh, data);
        try { File.Move(fresh, path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(fresh);
            if (!IsSame(path, data)) // another tool was faster and uses it already
                throw;
        }
        return path;
    }

    public static byte[]? Read(string name)
    {
        using var stream = Assembly.GetEntryAssembly()?.GetManifestResourceStream("files/" + name.Replace('\\', '/') + ".gz");
        if (stream == null)
            return null;
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var data = new MemoryStream();
        gzip.CopyTo(data);
        return data.ToArray();
    }

    static bool IsSame(string path, byte[] data) => new FileInfo(path) is { Exists: true } file && file.Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data);
}
