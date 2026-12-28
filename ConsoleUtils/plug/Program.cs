using System.Text;
using Pastel;

namespace plug;

/// <summary>Shows what was plugged in, and with --watch what is plugged in and out right now.</summary>
internal static class Program
{
    const string Color1 = "bright-green", Color2 = "green";

    // devices that were there this shortly after the start of Windows were not plugged in by anyone
    static readonly TimeSpan BootTime = TimeSpan.FromMinutes(2);

    static bool extended;

    static int Main(string[] args) => ConsoleHelper.Run(() => MainCore(args));

    static int MainCore(string[] args)
    {
        bool watch = false, all = false, ports = false;
        foreach (string arg in args)
        {
            if (arg is "-w" or "--watch") watch = true;
            else if (arg is "-a" or "--all") all = true;
            else if (arg is "-c" or "--com") ports = true;
            else if (arg is "-e" or "--extended") extended = true;
            else if (arg is "-h" or "--help")
            {
                ShowHelp();
                return 0;
            }
            else throw new ArgumentException($"Unknown option {arg}, see plug --help.");
        }

        Console.OutputEncoding = new UTF8Encoding(false);
        var present = DeviceManager.PresentIds();
        var devices = DeviceManager.Read(present);
        List(Plugged.Group(devices), all, ports);
        if (watch)
            Watch(new Tracker(present, devices));
        return 0;
    }

    static void List(List<Plugged> devices, bool all, bool ports)
    {
        DateTime start = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        var shown = devices.Where(d => ports ? d.Ports.Any() : all || (!d.IsSoftware && d.Arrived > start + BootTime)).ToList();
        shown.Reverse(); // the newest at the bottom, where the eyes are
        foreach (var device in shown)
            Show(device, ' ', device.Arrived);
        if (shown.Count == 0)
            Console.WriteLine((ports ? "There is no COM or LPT port." : "Nothing was plugged in since Windows started, --all shows every device.").Pastel(ColorTheme.DarkText));
    }

    /// <summary>Compares the list of devices twice a second, until Ctrl+C.</summary>
    static void Watch(Tracker tracker)
    {
        Console.Error.WriteLine("Waiting for devices, Ctrl+C ends.".Pastel(ColorTheme.DarkText));
        while (true)
        {
            Thread.Sleep(500);
            var now = DeviceManager.PresentIds();
            if (!tracker.Changed(now))
                continue;

            // one thing arrives as several devices and gets its drivers and ports one after the other
            for (int quiet = 0; quiet < 3;)
            {
                Thread.Sleep(500);
                var next = DeviceManager.PresentIds();
                quiet = next.SetEquals(now) ? quiet + 1 : 0;
                now = next;
            }

            var (gone, arrived) = tracker.Update(now, DeviceManager.Read);
            foreach (var device in gone)
                Show(device, '-', DateTime.Now);
            foreach (var device in arrived)
                Show(device, '+', DateTime.Now);
        }
    }

    static void Show(Plugged device, char change, DateTime time)
    {
        string mark = change == '+' ? "+".Pastel("bright-green") : change == '-' ? "-".Pastel("bright-red") : " ";
        string when = time == default ? "" : time.Date == DateTime.Today ? time.ToString("HH:mm:ss") : time.ToString("yyyy-MM-dd HH:mm");
        string where = string.Join(" ", device.Ports.Concat(device.Drives));
        Console.WriteLine($"{mark} {when.PadRight(8).Pastel(ColorTheme.DarkText)}  {where.PadRight(6).Pastel(ColorTheme.HighLight1)}  "
            + $"{device.Name.Pastel(change == '-' ? ColorTheme.DarkText : ColorTheme.Text)}  {device.Kind.Pastel(ColorTheme.Default2)}"
            + (device.Ids != null ? $"  {device.Ids.Pastel(ColorTheme.Comment)}" : "")
            + (device.Serial != null ? $"  {device.Serial.Pastel(ColorTheme.Comment)}" : "")
            + (change != '-' && device.Problem != 0 ? $"  {ProblemText(device.Problem).Pastel("bright-red")}" : ""));
        if (!extended)
            return;
        foreach (var part in device.Parts)
            Console.WriteLine($"            {part.Id.Pastel(ColorTheme.Comment)}  {(part.Name ?? part.BusName ?? "").Pastel(ColorTheme.DarkText)}");
    }

    static string ProblemText(int code) => code switch
    {
        10 => "cannot start (error 10)",
        22 => "disabled",
        28 => "no driver",
        43 => "reported a failure (error 43)",
        _ => $"error {code}",
    };

    static void ShowHelp()
    {
        Console.WriteLine($"{"plug".Pastel(Color1)} is part of {ConsoleHelper.GetVersionString(Color2, Color2)}");
        Console.WriteLine($"Usage: {"plug".Pastel(Color1)} [{"options".Pastel(Color2)}]");
        Console.WriteLine();
        Console.WriteLine("Shows the devices that were plugged in since Windows started, with their COM port or drive letter.");
        Console.WriteLine();
        Console.WriteLine($"  {"-w, --watch".Pastel(Color1)}     then show what is plugged in (+) and out (-), until Ctrl+C");
        Console.WriteLine($"  {"-c, --com".Pastel(Color1)}       all devices with a COM or LPT port");
        Console.WriteLine($"  {"-a, --all".Pastel(Color1)}       all devices that are present");
        Console.WriteLine($"  {"-e, --extended".Pastel(Color1)}  also show the device ids of Windows");
        Console.WriteLine($"  {"-h, --help".Pastel(Color1)}      show this help");
    }
}
