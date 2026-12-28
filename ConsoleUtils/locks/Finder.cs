using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace locks;

internal record Use(ProcessInfo Program, List<string> Reasons);

/// <summary>Asks Windows who uses a path: the Restart Manager for files, handles and current directories for directories.</summary>
internal static class Finder
{
    const int Block = 2000;

    public static List<Use> Find(string path, Dictionary<int, ProcessInfo> programs)
    {
        var uses = new Dictionary<int, Use>();
        void Add(int id, string reason)
        {
            if (id == Environment.ProcessId)
                return;
            if (!programs.TryGetValue(id, out var program))
                programs[id] = program = new ProcessInfo(id);
            if (!uses.TryGetValue(id, out var use))
                uses[id] = use = new Use(program, []);
            use.Reasons.Add(reason);
        }

        if (File.Exists(path))
        {
            FindFiles([path], programs, (id, file) => Add(id, "uses " + file));
            return uses.Values.ToList();
        }

        string directory = Path.TrimEndingDirectorySeparator(path);
        var everything = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string[] files in Directory.EnumerateFiles(directory, "*", everything).Chunk(Block))
            FindFiles(files, programs, (id, file) => Add(id, "uses " + file));

        foreach (string sub in Directory.EnumerateDirectories(directory, "*", everything).Prepend(directory))
            foreach (int id in UsersOfDirectory(sub))
                Add(id, "has opened " + sub);

        foreach (var program in programs.Values.ToList())
            if (program.CurrentDirectory != null && IsInside(program.CurrentDirectory, directory))
                Add(program.Id, "current directory " + Path.TrimEndingDirectorySeparator(program.CurrentDirectory));
        return uses.Values.ToList();
    }

    static bool IsInside(string path, string directory)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        return path.Equals(directory, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The Restart Manager names the programs, but not their files. So the list is halved until each file is known.</summary>
    static void FindFiles(ReadOnlySpan<string> files, Dictionary<int, ProcessInfo> programs, Action<int, string> found)
    {
        var users = RestartManager.GetUsers(files.ToArray());
        if (users.Count == 0)
            return;
        if (files.Length > 1)
        {
            FindFiles(files[..(files.Length / 2)], programs, found);
            FindFiles(files[(files.Length / 2)..], programs, found);
            return;
        }
        foreach (var user in users)
        {
            if (!programs.TryGetValue(user.Id, out var program))
                programs[user.Id] = program = new ProcessInfo(user.Id);
            program.Service = user.Service ?? program.Service;
            program.IsCritical |= user.IsCritical;
            if (string.IsNullOrEmpty(program.Name)) program.Name = user.Name;
            found(user.Id, files[0]);
        }
    }

    // ---- directories --------------------------------------------------------------------------

    const uint ReadAttributes = 0x80, ShareAll = 7, OpenExisting = 3, BackupSemantics = 0x02000000;
    const int FileProcessIdsUsingFile = 47;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationFile(SafeFileHandle file, IntPtr[] status, IntPtr[] buffer, int size, int kind);

    /// <summary>The programs with an open handle of the directory itself. Not all file systems can say it, then there are none.</summary>
    static List<int> UsersOfDirectory(string path)
    {
        var result = new List<int>();
        using var handle = CreateFileW(path, ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            return result;
        // FILE_PROCESS_IDS_USING_FILE_INFORMATION: the number, then the process ids, aligned to pointers
        var buffer = new IntPtr[1024];
        if (NtQueryInformationFile(handle, new IntPtr[2], buffer, buffer.Length * IntPtr.Size, FileProcessIdsUsingFile) != 0)
            return result;
        int count = Math.Min((int)(buffer[0].ToInt64() & 0xffffffff), buffer.Length - 1);
        for (int i = 1; i <= count; i++)
            result.Add((int)buffer[i].ToInt64());
        return result.Distinct().ToList();
    }
}

/// <summary>https://learn.microsoft.com/windows/win32/rstmgr/restart-manager-portal</summary>
internal static class RestartManager
{
    internal record User(int Id, string Name, string Service, bool IsCritical);

    const int MoreData = 234, ServiceType = 3, CriticalType = 1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessInfo
    {
        public int Id;
        public uint StartLow, StartHigh;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public int Type;
        public uint Status, Session;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmStartSession(out uint session, int flags, char[] key);

    [DllImport("rstrtmgr.dll")]
    static extern int RmEndSession(uint session);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint session, uint files, string[] names, uint programs, IntPtr ids, uint services, string[] serviceNames);

    [DllImport("rstrtmgr.dll")]
    static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[] programs, out uint reasons);

    public static List<User> GetUsers(string[] files)
    {
        Check(RmStartSession(out uint session, 0, new char[33]));
        try
        {
            Check(RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, null));
            uint count = 0;
            ProcessInfo[] programs = null;
            int result;
            while ((result = RmGetList(session, out uint needed, ref count, programs, out _)) == MoreData)
            {
                count = needed + 8; // others can start in the meantime
                programs = new ProcessInfo[count];
            }
            Check(result);
            return (programs ?? []).Take((int)count)
                .Select(p => new User(p.Id, p.AppName, p.Type == ServiceType ? p.ServiceName : null, p.Type == CriticalType)).ToList();
        }
        finally
        {
            RmEndSession(session);
        }
    }

    static void Check(int error)
    {
        if (error != 0)
            throw new Win32Exception(error);
    }
}
