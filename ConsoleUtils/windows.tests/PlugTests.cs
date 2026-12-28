using plug;
using Xunit;

public class PlugTests : ToolRunner
{
    static readonly Guid Stick = Guid.NewGuid();

    static Device Node(string id, string deviceClass, string name, Guid container = default, string busName = null, string port = null) =>
        new() { Id = id, Class = deviceClass, Name = name, Container = container, BusName = busName, Port = port };

    static Device[] Adapter(Guid container) => new[]
    {
        Node(@"USB\VID_0403&PID_6001\A50285BI", "USB", "USB Serial Converter", container, "FT232R USB UART"),
        Node(@"FTDIBUS\VID_0403+PID_6001+A50285BIA\0000", "Ports", "USB Serial Port (COM7)", container, port: "COM7"),
    };

    [Fact]
    public void PutsTheDevicesOfOneThingTogether()
    {
        var adapter = Assert.Single(Plugged.Group(Adapter(Stick)));
        Assert.Equal("Ports", adapter.Kind);
        Assert.Equal("FT232R USB UART - USB Serial Port", adapter.Name);
        Assert.Equal(new[] { "COM7" }, adapter.Ports);
        Assert.Equal("0403:6001", adapter.Ids);
        Assert.Equal("A50285BI", adapter.Serial);
        Assert.False(adapter.IsSoftware);
    }

    [Fact]
    public void KeepsThePartsOfTheComputerApart()
    {
        var computer = new Guid("00000000-0000-0000-ffff-ffffffffffff");
        var devices = new[] { Node(@"PCI\A\1", "System", "A", computer), Node(@"PCI\B\1", "System", "B", computer), Node(@"SWD\C\1", "SoftwareDevice", "C") };
        var groups = Plugged.Group(devices);
        Assert.Equal(3, groups.Count);
        Assert.True(groups.Single(g => g.Name == "C").IsSoftware);
        Assert.Null(groups.Single(g => g.Name == "A").Serial);
    }

    [Fact]
    public void TellsWhatCameAndWent()
    {
        var mouse = Node(@"USB\VID_046D&PID_C52B\5&1a2b", "Mouse", "Mouse");
        var tracker = new Tracker(new[] { mouse.Id }, new[] { mouse });
        var adapter = Adapter(Stick);
        var ids = adapter.Select(d => d.Id).Append(mouse.Id).ToArray();
        Assert.True(tracker.Changed(ids));

        var (gone, arrived) = tracker.Update(ids, added => adapter.Where(d => added.Contains(d.Id)).ToList());
        Assert.Empty(gone);
        Assert.Equal(new[] { "COM7" }, Assert.Single(arrived).Ports);
        Assert.False(tracker.Changed(ids));

        // unplugged: the port is still known although the device cannot be asked any more
        (gone, arrived) = tracker.Update(new[] { mouse.Id }, _ => new List<Device>());
        Assert.Equal(new[] { "COM7" }, Assert.Single(gone).Ports);
        Assert.Empty(arrived);
    }

    [Fact]
    public void ListsTheDevicesOfThisComputer()
    {
        var all = Run("plug", "--all", "--extended");
        Assert.Equal(0, all.ExitCode);
        Assert.NotEmpty(all.Output.Trim());
        Assert.Equal(0, Run("plug").ExitCode);
        Assert.Equal(0, Run("plug", "--com").ExitCode);
    }

    [Fact]
    public void RejectsUnknownOptions()
    {
        var result = Run("plug", "--nothing");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Unknown option --nothing", result.Error);
    }
}
