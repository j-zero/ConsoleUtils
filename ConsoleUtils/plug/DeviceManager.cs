using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace plug;

/// <summary>Reads the devices that are present from the configuration manager of Windows, without WMI or admin rights.</summary>
internal static class DeviceManager
{
    const int FilterPresent = 0x100;
    const uint TypeUInt32 = 0x07, TypeGuid = 0x0D, TypeFileTime = 0x10, TypeString = 0x12, TypeStringList = 0x2012;

    static readonly Guid DeviceKeys = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    static readonly DevPropKey Name = new("b725f130-47ef-101a-a5f1-02608c9eebac", 10);
    static readonly DevPropKey FriendlyName = new(DeviceKeys, 14);
    static readonly DevPropKey Class = new(DeviceKeys, 9);
    static readonly DevPropKey HardwareIds = new(DeviceKeys, 3);
    static readonly DevPropKey BusDescription = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);
    static readonly DevPropKey Container = new("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
    static readonly DevPropKey LastArrival = new("83da6326-97a6-4088-9453-a1923f573b29", 102);
    static readonly DevPropKey Problem = new("4340a6c5-93fa-4706-972c-7b648008a5a7", 3);
    static readonly Guid DiskInterface = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");

    /// <summary>The instance ids of all devices that are present, cheap enough to ask a few times a second.</summary>
    public static HashSet<string> PresentIds()
    {
        for (int attempt = 0; ; attempt++)
        {
            Check(CM_Get_Device_ID_List_Size(out int length, null, FilterPresent));
            var buffer = new char[length];
            int result = CM_Get_Device_ID_List(null, buffer, length, FilterPresent);
            // a device that arrives between the two calls makes the buffer too small
            if (result == 0x1A && attempt < 5)
                continue;
            Check(result);
            return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Everything about the given devices. Devices that are gone in the meantime are left out.</summary>
    public static List<Device> Read(IEnumerable<string> ids)
    {
        var devices = new List<Device>();
        Dictionary<int, List<string>> letters = null;
        foreach (string id in ids)
        {
            if (CM_Locate_DevNode(out uint node, id, 0) != 0)
                continue;
            var device = new Device
            {
                Id = id,
                Name = Text(node, FriendlyName) ?? Text(node, Name),
                BusName = Text(node, BusDescription),
                Class = Text(node, Class),
                HardwareId = Text(node, HardwareIds),
                Container = Bytes(node, Container, TypeGuid) is { Length: 16 } guid ? new Guid(guid) : Guid.Empty,
                Arrived = Bytes(node, LastArrival, TypeFileTime) is { Length: 8 } time ? DateTime.FromFileTime(BitConverter.ToInt64(time)) : default,
                Problem = Bytes(node, Problem, TypeUInt32) is { Length: 4 } code ? BitConverter.ToInt32(code) : 0,
                Port = PortName(id),
            };
            if (device.Class == "DiskDrive")
            {
                letters ??= DriveLetters();
                if (DiskNumber(InterfacePath(id)) is int disk && letters.TryGetValue(disk, out var found))
                    device.Drives.AddRange(found);
            }
            devices.Add(device);
        }
        return devices;
    }

    /// <summary>"COM5" or "LPT1", kept in the registry beside the device.</summary>
    static string PortName(string id)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{id}\Device Parameters");
            return key?.GetValue("PortName") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    static Dictionary<int, List<string>> DriveLetters()
    {
        var letters = new Dictionary<int, List<string>>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is DriveType.Network or DriveType.CDRom)
                continue;
            string letter = drive.Name.TrimEnd('\\');
            if (DiskNumber(@"\\.\" + letter) is int disk)
                (letters.TryGetValue(disk, out var list) ? list : letters[disk] = new()).Add(letter);
        }
        return letters;
    }

    static string InterfacePath(string id)
    {
        var guid = DiskInterface;
        if (CM_Get_Device_Interface_List_Size(out int length, ref guid, id, 0) != 0 || length <= 1)
            return null;
        var buffer = new char[length];
        if (CM_Get_Device_Interface_List(ref guid, id, buffer, length, 0) != 0)
            return null;
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
    }

    /// <summary>The number of the disk behind a drive or a disk, needs no access rights to the content.</summary>
    static int? DiskNumber(string path)
    {
        if (path == null)
            return null;
        using var handle = CreateFile(path, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        var number = new byte[12]; // STORAGE_DEVICE_NUMBER: type, number, partition
        return DeviceIoControl(handle, 0x2D1080, IntPtr.Zero, 0, number, number.Length, out _, IntPtr.Zero) ? BitConverter.ToInt32(number, 4) : null;
    }

    static string Text(uint node, DevPropKey key)
    {
        var bytes = Bytes(node, key, TypeString) ?? Bytes(node, key, TypeStringList);
        if (bytes == null)
            return null;
        // of a list the first entry is the most exact one
        string text = Encoding.Unicode.GetString(bytes).Split('\0')[0];
        return text.Length > 0 ? text : null;
    }

    static byte[] Bytes(uint node, DevPropKey key, uint expected)
    {
        int size = 0;
        CM_Get_DevNode_Property(node, ref key, out uint type, null, ref size, 0);
        if (size == 0 || type != expected)
            return null;
        var buffer = new byte[size];
        return CM_Get_DevNode_Property(node, ref key, out _, buffer, ref size, 0) == 0 ? buffer : null;
    }

    static void Check(int result)
    {
        if (result != 0)
            throw new InvalidOperationException($"Windows did not list the devices (configuration manager error {result}).");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DevPropKey
    {
        public Guid Format;
        public uint Id;
        public DevPropKey(Guid format, uint id) { Format = format; Id = id; }
        public DevPropKey(string format, uint id) : this(new Guid(format), id) { }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    static extern int CM_Get_Device_ID_List_Size(out int length, string filter, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
    static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buffer, int length, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    static extern int CM_Locate_DevNode(out uint node, string id, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    static extern int CM_Get_DevNode_Property(uint node, ref DevPropKey key, out uint type, [Out] byte[] buffer, ref int size, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid interfaceClass, string id, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
    static extern int CM_Get_Device_Interface_List(ref Guid interfaceClass, string id, [Out] char[] buffer, int length, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, int flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
