using System;
using System.IO;

/// <summary>Replaces files so that there is always either the old or the new one, never a half of it.</summary>
public static class SafeFile
{
    /// <summary>Links and the rights of the file are kept.</summary>
    /// <param name="backup">Keeps the old file under this name.</param>
    /// <param name="mode">Rights of a new file on Unix, for example 600.</param>
    public static void Write(string path, byte[] data, string backup = null, UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead)
    {
        path = Path.GetFullPath(path);
        bool exists = File.Exists(path);
        if (exists)
        {
            if (File.ResolveLinkTarget(path, true) is { } target)
                path = target.FullName;
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                throw new UnauthorizedAccessException("The file is read-only.");
            if (!OperatingSystem.IsWindows())
                mode = File.GetUnixFileMode(path);
        }

        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = mode;
            using (var stream = new FileStream(temp, options))
                stream.Write(data);
            if (exists && !OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, mode); // without the umask
            if (exists)
                File.Replace(temp, path, backup, ignoreMetadataErrors: true);
            else
                File.Move(temp, path);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
