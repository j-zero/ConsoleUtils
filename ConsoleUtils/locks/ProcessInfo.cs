using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace locks;

/// <summary>A running program with its command line and current directory, which are read from its memory.</summary>
internal class ProcessInfo
{
    public int Id { get; }
    public string Name { get; set; } = "";
    public DateTime Start { get; }
    public int Session { get; } = -1;
    public string CommandLine { get; }
    public string CurrentDirectory { get; }
    /// <summary>False if the rights are not sufficient.</summary>
    public bool Readable { get; }
    public string Service { get; set; }
    public bool IsCritical { get; set; }
    public List<string> Uses { get; } = [];

    public static Dictionary<int, ProcessInfo> All()
    {
        var result = new Dictionary<int, ProcessInfo>();
        foreach (var process in Process.GetProcesses())
            using (process)
                if (process.Id is not (0 or 4)) // idle and system
                    result[process.Id] = new ProcessInfo(process.Id);
        return result;
    }

    public ProcessInfo(int id)
    {
        Id = id;
        try
        {
            using var process = Process.GetProcessById(id);
            Name = process.ProcessName;
            Session = process.SessionId;
            Start = process.StartTime;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { }

        IntPtr handle = OpenProcess(QueryInformation | ReadMemory, false, id);
        if (handle == IntPtr.Zero)
            return;
        try
        {
            (CommandLine, CurrentDirectory) = ReadParameters(handle);
            Readable = CurrentDirectory != null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Returns false if it has already ended, for example together with the one before.</summary>
    public bool Kill()
    {
        Process process;
        try
        {
            process = Process.GetProcessById(Id);
        }
        catch (ArgumentException)
        {
            return false;
        }
        using var _ = process;
        if (process.HasExited || process.StartTime != Start) // or the number belongs to another program now
            return false;
        process.Kill();
        if (!process.WaitForExit(5000))
            throw new InvalidOperationException("It does not end.");
        return true;
    }

    /// <summary>The programs from which this one was started.</summary>
    public static HashSet<int> Parents()
    {
        var result = new HashSet<int>();
        for (int id = Environment.ProcessId; id != 0;)
        {
            IntPtr handle = OpenProcess(QueryLimitedInformation, false, id);
            if (handle == IntPtr.Zero)
                break;
            var basic = new IntPtr[6];
            int status = NtQueryInformationProcess(handle, 0, basic, basic.Length * IntPtr.Size, IntPtr.Zero);
            CloseHandle(handle);
            id = status == 0 ? (int)basic[5] : 0;
            if (!result.Add(id))
                break;
        }
        return result;
    }

    // ---- memory of the process ----------------------------------------------------------------

    const int QueryInformation = 0x400, QueryLimitedInformation = 0x1000, ReadMemory = 0x10;
    const int BasicInformation = 0, Wow64Information = 26;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(int access, bool inherit, int id);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr process, int kind, [Out] IntPtr[] buffer, int size, IntPtr length);

    static (string CommandLine, string CurrentDirectory) ReadParameters(IntPtr process)
    {
        if (IntPtr.Size != 8)
            return default;
        // a 32-bit program has a PEB of its own, only this one is kept up to date
        var peb32 = new IntPtr[1];
        if (NtQueryInformationProcess(process, Wow64Information, peb32, 8, IntPtr.Zero) == 0 && peb32[0] != IntPtr.Zero)
        {
            long parameters32 = ReadPointer(process, (long)peb32[0] + 0x10, 4);
            return parameters32 == 0 ? default : (ReadString(process, parameters32 + 0x40, 4), ReadString(process, parameters32 + 0x24, 4));
        }
        var basic = new IntPtr[6];
        if (NtQueryInformationProcess(process, BasicInformation, basic, basic.Length * 8, IntPtr.Zero) != 0 || basic[1] == IntPtr.Zero)
            return default;
        long parameters = ReadPointer(process, (long)basic[1] + 0x20, 8);
        return parameters == 0 ? default : (ReadString(process, parameters + 0x70, 8), ReadString(process, parameters + 0x38, 8));
    }

    static byte[] Read(IntPtr process, long address, int size)
    {
        var buffer = new byte[size];
        return ReadProcessMemory(process, (IntPtr)address, buffer, size, out IntPtr read) && read == size ? buffer : null;
    }

    static long ReadPointer(IntPtr process, long address, int size)
    {
        byte[] data = Read(process, address, size);
        return data == null ? 0 : size == 4 ? BitConverter.ToUInt32(data) : BitConverter.ToInt64(data);
    }

    /// <summary>UNICODE_STRING: length in bytes, reserved length, address of the text.</summary>
    static string ReadString(IntPtr process, long address, int pointerSize)
    {
        byte[] length = Read(process, address, 2);
        long text = ReadPointer(process, address + pointerSize, pointerSize);
        if (length == null || text == 0)
            return null;
        byte[] data = Read(process, text, BitConverter.ToUInt16(length));
        return data == null ? null : Encoding.Unicode.GetString(data);
    }
}
