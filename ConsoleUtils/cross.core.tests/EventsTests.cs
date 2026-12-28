using events;
using Xunit;

/// <summary>The settings and the overlay of events, which do not need Windows.</summary>
public class EventsTests : ToolRunner, IOverlayHost
{
    readonly List<EventItem> _recent = [];
    readonly Settings _settings = new();
    int _attachCount;

    IReadOnlyList<EventItem> IOverlayHost.Recent => _recent;
    IReadOnlyList<string> IOverlayHost.Channels => ["HardwareEvents", "Security", "System"];
    int IOverlayHost.Attached => 3;
    string IOverlayHost.LogPath => "events.log";
    bool IOverlayHost.Paused { get; set; }
    void IOverlayHost.Attach() => _attachCount++;

    string ConfigPath => Path.Combine(directory, "rc");

    static EventItem Item(int? level = 4, string channel = "System", string text = "The service entered the running state.") =>
        new(new DateTime(2026, 12, 28, 9, 15, 2), "PC", level, channel, "Service Control Manager", 700, 7036, "me", text);

    static ConsoleKeyInfo Key(ConsoleKey key) => new('\0', key, false, false, false);

    static void Type(Overlay overlay, string text)
    {
        foreach (char c in text)
            overlay.Handle(new ConsoleKeyInfo(c, c == ' ' ? ConsoleKey.Spacebar : c is >= 'a' and <= 'z' ? ConsoleKey.A + (c - 'a') : 0, false, false, false));
    }

    static void Press(Overlay overlay, params ConsoleKey[] keys)
    {
        foreach (var key in keys)
            overlay.Handle(Key(key));
    }

    static string Draw(Overlay overlay, int width = 100, int height = 24)
    {
        var canvas = new Canvas();
        canvas.Resize(width, height);
        overlay.Render(canvas);
        canvas.Update();
        return string.Join("\n", Enumerable.Range(0, height).Select(canvas.TextOf));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("SERVICE running", true)]
    [InlineData("service stopped", false)]
    [InlineData("service -running", false)]
    [InlineData("-stopped", true)]
    [InlineData("7036", true)]
    public void FiltersWords(string filter, bool expected)
    {
        _settings.Set("filter", filter);
        Assert.Equal(expected, Item().Matches(_settings));
    }

    [Fact]
    public void FiltersLevelsAndChannels()
    {
        _settings.Set("level", "3");
        Assert.False(Item(4).Matches(_settings));
        Assert.True(Item(2).Matches(_settings));
        Assert.True(Item(null).Matches(_settings));
        _settings.Set("channel", "security; Setup");
        Assert.False(Item(2).Matches(_settings));
        Assert.True(Item(0, "Security").Matches(_settings));
    }

    [Fact]
    public void AnEventCannotControlTheTerminal()
    {
        foreach (string view in Settings.Views)
            Assert.DoesNotContain(Item(text: "a\u001b]0;x\u0007b\r\nc").Lines(view, _settings.Theme).SelectMany(l => l), p => p.Text.Any(char.IsControl));
    }

    [Fact]
    public void SettingsAreSavedWithTheOtherLines()
    {
        File.WriteAllText(ConfigPath, "# mine\nlevel = 2\nlevel = 9\nview = sideways\nunknown = 1\n");
        var warnings = new List<string>();
        _settings.Load(ConfigPath, warnings.Add);
        Assert.Equal(2, _settings.Level);
        Assert.Equal(3, warnings.Count);

        _settings.Set("channel", "System; Windows PowerShell");
        _settings.Set("query", "*[System[(EventID='15')]]");
        _settings.Save(ConfigPath);
        Assert.StartsWith("# mine\n", File.ReadAllText(ConfigPath).Replace("\r\n", "\n"));
        Assert.Contains("unknown = 1", File.ReadAllText(ConfigPath));

        var loaded = new Settings();
        loaded.Load(ConfigPath, _ => { });
        foreach (string name in Settings.Names)
            Assert.Equal(_settings.Get(name), loaded.Get(name));
    }

    [Fact]
    public void ChangesAreSeenAtOnce()
    {
        _recent.Add(Item());
        _recent.Add(Item(1, text: "Lost power."));
        var overlay = new Overlay(_settings, this, ConfigPath);
        Assert.Contains("running state", Draw(overlay));

        Type(overlay, "2");
        Assert.Equal(2, _settings.Level);
        Assert.DoesNotContain("running state", Draw(overlay));
        Assert.Contains("Lost power.", Draw(overlay));
        Assert.Contains("2 Error", Draw(overlay));

        Press(overlay, ConsoleKey.DownArrow, ConsoleKey.DownArrow, ConsoleKey.Enter);
        Type(overlay, "disk o5");
        Assert.Equal("", _settings.Filter); // not before Enter
        Press(overlay, ConsoleKey.Enter);
        Assert.Equal("disk o5", _settings.Filter);
        Assert.Contains("No event matches", Draw(overlay));

        Type(overlay, "s");
        Assert.Contains("filter = disk o5", File.ReadAllText(ConfigPath));
        Press(overlay, ConsoleKey.Escape);
        Assert.True(overlay.Closed);
    }

    [Fact]
    public void ChoosesChannels()
    {
        var overlay = new Overlay(_settings, this, ConfigPath);
        Press(overlay, ConsoleKey.DownArrow, ConsoleKey.Enter);
        Assert.Contains("[x] all channels\n   [ ] System\n   [ ] Security\n   [ ] HardwareEvents", Draw(overlay));
        Type(overlay, "secu ");
        Press(overlay, ConsoleKey.Escape);
        Assert.Empty(_settings.Channels);
        Assert.Equal(0, _attachCount);

        Press(overlay, ConsoleKey.Enter);
        Type(overlay, "secu ");
        Press(overlay, ConsoleKey.Enter);
        Assert.Equal(["Security"], _settings.Channels);
        Assert.Equal(1, _attachCount);
    }

    [Theory]
    [InlineData(10, 3)]
    [InlineData(1, 1)]
    [InlineData(200, 60)]
    public void FitsIntoEachWindow(int width, int height)
    {
        _recent.Add(Item(text: "wide 日本 text"));
        var overlay = new Overlay(_settings, this, ConfigPath);
        Draw(overlay, width, height);
        Press(overlay, ConsoleKey.DownArrow, ConsoleKey.Enter);
        Draw(overlay, width, height);
        Press(overlay, ConsoleKey.Escape, ConsoleKey.DownArrow, ConsoleKey.Enter);
        Type(overlay, "a long text that does not fit");
        Draw(overlay, width, height);
    }
}
