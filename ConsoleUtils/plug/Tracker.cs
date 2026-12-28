namespace plug;

/// <summary>Remembers the devices that are present and tells what came and went.</summary>
public sealed class Tracker
{
    readonly Dictionary<string, Device> devices;
    HashSet<string> present;

    public Tracker(IEnumerable<string> ids, IEnumerable<Device> known)
    {
        present = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        devices = known.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
    }

    public bool Changed(IEnumerable<string> ids) => !present.SetEquals(ids);

    /// <summary>What is gone is reported as it was known, what is new is read now.</summary>
    public (List<Plugged> Gone, List<Plugged> Arrived) Update(IEnumerable<string> ids, Func<IEnumerable<string>, List<Device>> read)
    {
        var now = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        var gone = present.Where(id => !now.Contains(id) && devices.ContainsKey(id)).Select(id => devices[id]).ToList();
        foreach (var device in gone)
            devices.Remove(device.Id);
        var arrived = read(now.Where(id => !present.Contains(id)).ToList());
        foreach (var device in arrived)
            devices[device.Id] = device;
        present = now;
        return (Plugged.Group(gone), Plugged.Group(arrived));
    }
}
