using System.Text.RegularExpressions;

namespace plug;

/// <summary>One device node of Windows.</summary>
public sealed class Device
{
    public string Id, Name, BusName, Class, HardwareId, Port;
    public Guid Container;
    public DateTime Arrived;
    public int Problem;
    public List<string> Drives = new();

    /// <summary>The bus the device was found on: USB, BTHENUM, PCI, SWD, ...</summary>
    public string Bus => Id.Split('\\')[0].ToUpperInvariant();
}

/// <summary>What a person plugs in: a stick or an adapter is several device nodes in Windows.</summary>
public sealed class Plugged
{
    // devices that are part of the computer share this container
    static readonly Guid Computer = new("00000000-0000-0000-ffff-ffffffffffff");
    static readonly Regex UsbIds = new(@"VID_([0-9A-F]{4}).{0,3}PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);

    // the classes that say most about a device come first
    static readonly string[] Classes = { "Ports", "Modem", "DiskDrive", "CDROM", "WPD", "Net", "Camera", "Image", "MEDIA", "AudioEndpoint", "Bluetooth", "Printer", "SmartCardReader", "Monitor", "Keyboard", "Mouse", "HIDClass" };

    public IReadOnlyList<Device> Parts { get; private init; }

    public string Name { get; private init; }
    public string Kind { get; private init; }
    public DateTime Arrived => Parts.Max(d => d.Arrived);
    public IEnumerable<string> Ports => Parts.Select(d => d.Port).Where(p => p != null).Distinct().OrderBy(p => p.Length).ThenBy(p => p);
    public IEnumerable<string> Drives => Parts.SelectMany(d => d.Drives).Distinct().Order();
    public int Problem => Parts.Select(d => d.Problem).FirstOrDefault(p => p != 0);

    /// <summary>"0403:6001" of a USB device.</summary>
    public string Ids => Parts.Select(d => UsbIds.Match(d.Id)).Where(m => m.Success)
        .Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}".ToLowerInvariant()).FirstOrDefault();

    /// <summary>The serial number of a USB device, if it has one. Windows makes up ids with a &amp; for those without.</summary>
    public string Serial => Parts.Select(d => d.Id.Split('\\'))
        .Where(p => p.Length == 3 && p[0].Equals("USB", StringComparison.OrdinalIgnoreCase) && !p[1].Contains("&MI_", StringComparison.OrdinalIgnoreCase) && !p[2].Contains('&'))
        .Select(p => p[2]).FirstOrDefault();

    /// <summary>Services and drivers create software devices at any time, nobody has plugged those in.</summary>
    public bool IsSoftware => !Ports.Any() && !Drives.Any() && Parts.All(d => d.Bus is "SWD" or "ROOT" or "SW" or "HTREE" or "STORAGE" or "UMB");

    /// <summary>Puts the device nodes of one thing together, the newest first.</summary>
    public static List<Plugged> Group(IEnumerable<Device> devices) => devices
        .GroupBy(d => d.Container == Guid.Empty || d.Container == Computer ? d.Id : d.Container.ToString())
        .Select(group => Create(group.OrderBy(d => d.Id.Length).ThenBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToList()))
        .OrderByDescending(p => p.Arrived).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    static Plugged Create(List<Device> parts)
    {
        var main = parts.OrderBy(d => Rank(d.Class)).First();
        // the name the device gives itself says more than "USB Serial Device (COM3)" or "USB Mass Storage Device"
        string own = parts.Where(d => d.Bus == "USB").Select(d => d.BusName).FirstOrDefault(n => n != null);
        string driver = main.Name == null ? null : Regex.Replace(main.Name, @"\s*\((COM|LPT)\d+\)$", "");
        string name = own == null || own == driver ? driver ?? main.BusName
            : driver == null ? own : $"{own} - {driver}";
        return new Plugged { Parts = parts, Name = name ?? main.Id, Kind = main.Class ?? "unknown" };
    }

    static int Rank(string deviceClass)
    {
        int index = Array.IndexOf(Classes, deviceClass);
        return index >= 0 ? index : Classes.Length + (deviceClass == null ? 1 : 0);
    }
}
