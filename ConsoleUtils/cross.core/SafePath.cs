#nullable disable
using System;
using System.IO;
using System.Linq;

/// <summary>Names and paths that come from outside (a server, an archive) and must not leave the target directory.</summary>
public static class SafePath
{
    // the same list on all platforms: what Windows does not allow in a name, ":" would also open an alternate data stream
    private static readonly char[] Invalid = "<>:\"/\\|?*".ToCharArray();
    private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL" };

    /// <summary>The bare file name without any directory, or null if nothing usable is left.</summary>
    public static string FileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\' }) + 1);
        name = new string(name.Select(c => c < 32 || Invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (name.Length == 0)
            return null;
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool device = Reserved.Contains(stem) || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
        return device ? "_" + name : name;
    }

    /// <summary>The full path of a relative path below a directory. Throws if it would end up somewhere else.</summary>
    public static string Below(string directory, string relativePath)
    {
        string root = Path.GetFullPath(directory);
        string normalized = relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(root, normalized));
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool isRoot = string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), comparison);
        // a colon behind the drive would open an alternate data stream
        if ((!isRoot && !full.StartsWith(prefix, comparison)) || normalized.Contains(':'))
            throw new InvalidDataException($"Unsafe path \"{relativePath}\", it would leave the target directory.");
        return full;
    }
}
