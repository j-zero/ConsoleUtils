using System.Buffers.Binary;
using System.Text;
using lognote;
using Xunit;

public class LogTests : ToolRunner
{
    DateTime now = new DateTime(2026, 12, 28, 10, 0, 0);
    ClipboardContent clipboard = new([], "");

    static readonly byte[] Png = Gradient(6, 4).ToPng();

    Store Make() => new(directory) { Now = () => now };

    static PixelImage Gradient(int width, int height)
    {
        var image = new PixelImage(width, height);
        for (int i = 0; i < image.Pixels.Length; i++) image.Pixels[i] = (byte)(i % 4 == 3 ? 255 : i * 37);
        return image;
    }

    string Text(string topic) => File.ReadAllText(Path.Combine(directory, topic, topic + ".log"));

    void WriteTopic(string topic, byte[] data)
    {
        Directory.CreateDirectory(Path.Combine(directory, topic));
        File.WriteAllBytes(Path.Combine(directory, topic, topic + ".log"), data);
    }

    static ConsoleKeyInfo Key(ConsoleKey key, bool control = false, bool alt = false, char c = '\0') => new(c, key, false, alt, control);

    static void Type(Action<ConsoleKeyInfo> handle, string text)
    {
        foreach (char c in text) handle(new ConsoleKeyInfo(c, 0, false, false, false));
    }

    static string Draw(IScreenView view, int width = 120, int height = 30)
    {
        var canvas = new Canvas();
        canvas.Resize(width, height);
        view.Render(canvas);
        canvas.Update();
        return string.Join("\n", Enumerable.Range(0, height).Select(canvas.TextOf));
    }

    // ---- notes ------------------------------------------------------------------------------------

    [Fact]
    public void WritesTheFormatOfOlderVersions()
    {
        var store = Make();
        store.Add("notes", "one\r\ntwo");
        now = now.AddMinutes(1);
        store.Add("notes", "2026-12-28 09:00:00"); // looks like a time, but has a space in front in the file
        Assert.Equal("2026-12-28 10:00:00\n one\n two\n2026-12-28 10:01:00\n 2026-12-28 09:00:00\n", Text("notes"));
        Assert.Equal(["one\ntwo", "2026-12-28 09:00:00"], store.Read("notes").Select(n => n.Text));
    }

    [Fact]
    public void KeepsWhatItDoesNotKnow()
    {
        byte[] file = [.. "my own title\r\n2024-01-01 00:00:00\r\n old\r\nwithout a space\r\n2024-01-02 00:00:00\n "u8, 0xff, .. " byte\n2024-01-03 00:00:00\n last"u8];
        WriteTopic("old", file);
        var store = Make();
        Assert.Equal(["old\nwithout a space", "\ufffd byte", "last"], store.Read("old").Select(n => n.Text));
        store.Delete(store.Get("old", 3));
        store.Undo();
        Assert.Equal(file, File.ReadAllBytes(Path.Combine(directory, "old", "old.log")));
        store.Add("old", "new");
        Assert.Equal([.. file, .. "\n2026-12-28 10:00:00\n new\n"u8], File.ReadAllBytes(Path.Combine(directory, "old", "old.log")));
    }

    [Fact]
    public void KeepsAByteOrderMark()
    {
        WriteTopic("a", [0xef, 0xbb, 0xbf, .. "2024-01-01 00:00:00\n x\n"u8]);
        var store = Make();
        store.Replace(store.Get("a", 1), "\u00e4");
        Assert.Equal([0xef, 0xbb, 0xbf, .. "2024-01-01 00:00:00\n \u00e4\n"u8], File.ReadAllBytes(Path.Combine(directory, "a", "a.log")));
    }

    [Fact]
    public void TakesEachChangeBack()
    {
        var store = Make();
        store.Add("a", "1");
        store.Add("a", "2");
        now = now.AddHours(-1);
        store.Add("b", "early");
        string a = Text("a"), b = Text("b");
        store.Replace(store.Get("a", 1), "changed");
        store.Delete(store.Get("a", 2));
        var moved = store.Move(store.Get("b", 1), "a");
        Assert.Equal(1, moved.Number); // sorted by the time
        Assert.Empty(store.Read("b"));
        for (int i = 0; i < 3; i++) Assert.NotNull(store.Undo());
        Assert.Equal((a, b), (Text("a"), Text("b")));
        for (int i = 0; i < 3; i++) Assert.NotNull(store.Undo());
        Assert.Null(store.Undo());
        Assert.Empty(store.All());
    }

    [Fact]
    public void DoesNotChangeANoteThatIsNotThereAnyMore()
    {
        var store = Make();
        var note = store.Add("a", "mine");
        WriteTopic("a", "2024-01-01 00:00:00\n other\n"u8.ToArray());
        Assert.Throws<IOException>(() => store.Replace(note, "x"));
        Assert.Contains("other", Text("a"));
    }

    [Fact]
    public async Task SeveralLogsCanWriteAtOnce()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(t => Task.Run(() =>
        {
            var store = Make();
            for (int i = 0; i < 25; i++) store.Add("a", $"{t} {i}");
        })));
        Assert.Equal(100, Make().Read("a").Count);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("a b")]
    [InlineData("con")]
    [InlineData("nul.txt")]
    [InlineData(".hidden")]
    [InlineData("end.")]
    public void RefusesTopicsThatAreNoFolder(string name) => Assert.Throws<ArgumentException>(() => Make().TopicName(name));

    [Fact]
    public void FindsTopicsInAnyCase()
    {
        Directory.CreateDirectory(Path.Combine(directory, "Work"));
        Assert.Equal("Work", Make().TopicName("#work"));
        Assert.Equal("new", Make().TopicName("NEW"));
    }

    [Fact]
    public void OnlyFindsImagesInTheNotes()
    {
        var store = Make();
        string name = store.SaveImage("a", Png, ".png");
        Assert.Equal("a-20261228100000.png", name);
        Assert.Equal("a-20261228100000-1.png", store.SaveImage("a", Png, ".png"));
        Assert.NotNull(store.FindImage("b", name)); // a moved note
        Write("secret.png", "x");
        Write("a/run.exe", "x");
        Assert.Null(store.FindImage("a", "../secret.png"));
        Assert.Null(store.FindImage("a", "run.exe"));
        Assert.Null(store.FindImage("a", ".."));
    }

    // ---- images -----------------------------------------------------------------------------------

    [Fact]
    public void ReadsWhatItWrites()
    {
        var image = Gradient(17, 9);
        var copy = PixelImage.FromPng(image.ToPng());
        Assert.Equal((17, 9), (copy.Width, copy.Height));
        Assert.Equal(image.Pixels, copy.Pixels);
        Assert.Throws<InvalidDataException>(() => PixelImage.FromPng(image.ToPng()[..60]));
        Assert.Throws<InvalidDataException>(() => PixelImage.FromPng([1, 2, 3]));
    }

    [Theory]
    [InlineData(24, 2, 0)]
    [InlineData(32, 2, 0)]
    [InlineData(32, -2, 0)]
    [InlineData(32, 2, 3)]
    public void ReadsBitmapsOfTheClipboard(int bits, int height, int compression)
    {
        // 3 x 2 pixels: the first line is red, green, blue, the second one white, black, grey
        int[] rgb = [0xff0000, 0x00ff00, 0x0000ff, 0xffffff, 0x000000, 0x808080];
        int stride = (3 * bits + 31) / 32 * 4, start = 40 + (compression == 3 ? 12 : 0);
        byte[] dib = new byte[start + stride * 2];
        void Int(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(at), value);
        Int(0, 40); Int(4, 3); Int(8, height); dib[12] = 1; dib[14] = (byte)bits; Int(16, compression);
        if (compression == 3) { Int(40, 0xff0000); Int(44, 0xff00); Int(48, 0xff); }
        for (int i = 0; i < 6; i++)
        {
            int at = start + (height > 0 ? 1 - i / 3 : i / 3) * stride + i % 3 * bits / 8;
            (dib[at], dib[at + 1], dib[at + 2]) = ((byte)rgb[i], (byte)(rgb[i] >> 8), (byte)(rgb[i] >> 16));
        }
        var image = PixelImage.FromDib(dib);
        Assert.Equal(rgb, Enumerable.Range(0, 6).Select(i => image.Pixels[i * 4] << 16 | image.Pixels[i * 4 + 1] << 8 | image.Pixels[i * 4 + 2]));
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(255, image.Pixels[i * 4 + 3]));
        Assert.Throws<InvalidDataException>(() => PixelImage.FromDib(dib[..^1]));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4000, 3)]
    [InlineData(3, 4000)]
    [InlineData(100, 100)]
    public void ThePreviewFits(int width, int height)
    {
        var blocks = new PixelImage(width, height).ToBlocks(20, 6);
        Assert.InRange(blocks.Count, 1, 6);
        Assert.InRange(blocks[0].Length, 1, 20);
    }

    [Fact]
    public void ReadsCopiedFiles()
    {
        byte[] data = [20, 0, 0, 0, .. new byte[12], 1, 0, 0, 0, .. Encoding.Unicode.GetBytes("C:\\a.png\0C:\\\u00e4.jpg\0\0rest")];
        Assert.Equal(["C:\\a.png", "C:\\\u00e4.jpg"], ClipboardContent.ReadFileList(data));
        Assert.Empty(ClipboardContent.ReadFileList(new byte[5]));
    }

    // ---- writing ----------------------------------------------------------------------------------

    [Fact]
    public void EditsSeveralLines()
    {
        var editor = new TextEditor();
        foreach (char c in "one two") editor.Handle(new ConsoleKeyInfo(c, 0, false, false, false));
        editor.Insert("\nth\u0301ree\U0001f600");
        editor.Handle(Key(ConsoleKey.Backspace)); // both halves
        Assert.Equal("one two\nth\u0301ree", editor.Text);
        editor.Handle(Key(ConsoleKey.Home));
        Assert.True(editor.MoveLine(-1));
        Assert.False(editor.MoveLine(-1));
        editor.Handle(Key(ConsoleKey.RightArrow, control: true));
        editor.Handle(Key(ConsoleKey.K, control: true));
        Assert.Equal("one \nth\u0301ree", editor.Text);
        editor.Handle(Key(ConsoleKey.W, control: true));
        Assert.Equal("\nth\u0301ree", editor.Text);
        Assert.True(editor.Handle(new ConsoleKeyInfo('@', ConsoleKey.Q, false, true, true))); // AltGr
        Assert.False(editor.Handle(Key(ConsoleKey.F5)));
        Assert.Equal("@\nth\u0301ree", editor.Text);
    }

    [Fact]
    public void WrapsLongLines()
    {
        var editor = new TextEditor();
        editor.Insert("abcdef\n\u65e5\u672c\u8a9e");
        Assert.Equal(["abcde", "f", "\u65e5\u672c", "\u8a9e"], editor.Layout(5).Rows);
        Assert.Equal((3, 2), (editor.Layout(5).Row, editor.Layout(5).Column));
        editor.Set("abcde");
        Assert.Equal((1, 0), (editor.Layout(5).Row, editor.Layout(5).Column)); // the cursor needs a place, too
    }

    [Fact]
    public void ReadsAPastedText()
    {
        ConsoleKeyInfo Of(char c) => new(c == '\u001b' ? '\0' : c, c == '\u001b' ? ConsoleKey.Escape : c == '\r' ? ConsoleKey.Enter : 0, false, false, false);
        bool Read(string input, out string pasted)
        {
            var keys = new Queue<char>(input);
            return Keys.AfterEscape(() => keys.Count > 0, () => Of(keys.Dequeue()), out pasted);
        }
        Assert.True(Read("[200~a~\rb\u001b[201~", out string text));
        Assert.Equal("a~\nb", text);
        Assert.False(Read("", out _));
        Assert.True(Read("[1;5X", out text));
        Assert.Null(text);
        Assert.Equal("one line", Keys.AsBlock("one line\n", "x"));
        Assert.Equal("\n```\na\n b\n```\n", Keys.AsBlock("a\r\n b\r\n", "x"));
    }

    [Fact]
    public void OnlySavesImagesThatAreStillThere()
    {
        clipboard = new([new(Png, ".png")], "text");
        var store = Make();
        var draft = new Draft(() => clipboard);
        draft.Paste(textFirst: true);
        Assert.Equal("text", draft.Editor.Text);
        draft.Paste(textFirst: false);
        draft.Paste(textFirst: false);
        Assert.Equal("text [image 1] [image 2] ", draft.Editor.Text);
        string saved = draft.Finish("see [image 2]", store, "a");
        Assert.Equal("see [image: a-20261228100000.png]", saved);
        Assert.Single(Directory.GetFiles(store.FolderOf("a")));
    }

    // ---- full screen ------------------------------------------------------------------------------

    [Fact]
    public void WritesOnTheFullScreen()
    {
        var store = Make();
        store.Add("a", "first");
        store.Add("b", "[ ] task");
        clipboard = new([new(Png, ".png")], "");
        string opened = null;
        var view = new View(store, new ScreenTheme("monokai"), "a", () => clipboard) { OpenPath = p => opened = p };
        Type(view.Handle, "n");
        Type(view.Handle, "new ");
        view.Handle(Key(ConsoleKey.V, alt: true));
        view.Handle(Key(ConsoleKey.Enter));
        Assert.Equal("new [image: a-20261228100000.png]", store.Get("a", 2).Text);
        Assert.Contains("\u2580", Draw(view));
        Type(view.Handle, "o");
        Assert.EndsWith("a-20261228100000.png", opened);

        Type(view.Handle, "d");
        Assert.Single(store.Read("a"));
        Type(view.Handle, "u");
        Assert.Equal(2, store.Read("a").Count);

        view.Handle(Key(ConsoleKey.LeftArrow));
        view.Handle(Key(ConsoleKey.DownArrow));
        view.Handle(Key(ConsoleKey.Enter));
        view.Handle(Key(ConsoleKey.Spacebar));
        Assert.True(store.Get("b", 1).IsDone);
        Type(view.Handle, "m");
        Type(view.Handle, "a");
        view.Handle(Key(ConsoleKey.Enter));
        Assert.Equal(3, store.Read("a").Count);
        Type(view.Handle, "m");
        Assert.Contains("no notes yet", Draw(view));

        view.Handle(Key(ConsoleKey.Home));
        Type(view.Handle, "/firs");
        view.Handle(Key(ConsoleKey.Escape));
        view.Handle(Key(ConsoleKey.Escape));
        Assert.True(view.Closed);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 5)]
    [InlineData(50, 12)]
    [InlineData(200, 60)]
    public void FitsIntoEachWindow(int width, int height)
    {
        var store = Make();
        store.Add("a", string.Join("\n", Enumerable.Range(0, 80)) + Note.ImageReference(store.SaveImage("a", Png, ".png")));
        var view = new View(store, new ScreenTheme("terminal"), "a", () => clipboard);
        Draw(view, width, height);
        foreach (var key in new[] { ConsoleKey.Tab, ConsoleKey.UpArrow, ConsoleKey.Tab, ConsoleKey.Enter })
        {
            view.Handle(Key(key));
            Draw(view, width, height);
        }
    }

    // ---- document ---------------------------------------------------------------------------------

    [Fact]
    public void FindsIndicators()
    {
        string sha = new string('a', 64), md5 = new string('B', 32);
        var note = new Note("a", 1, now, $"hxxps://Evil[.]example:8443/a.exe, from 203.0.113.7:443 and 10[.]0[.]0[.]5. {sha} {md5}\nmail bad@phish.example cve-2024-12345 fe80::1 at 10:00:01, " +
            "C:\\x\\payload.exe run.ps1 System.Drawing 999.1.1.1 1.2.3.4.5 v1.2 00:11:22:33:44:55 [image: a.example.png] c2.bad-host.net.", "");
        var found = Indicators.Find([note]).Select(i => $"{i.Kind} {i.Value}");
        Assert.Equal(["IPv4 203.0.113.7", "IPv4 10.0.0.5", "IPv6 fe80::1", "URL https://Evil.example:8443/a.exe", "Domain evil.example", "Domain c2.bad-host.net", "E-Mail bad@phish.example",
            "MD5 " + md5.ToLower(), "SHA-256 " + sha, "CVE CVE-2024-12345"], found);
        Assert.Equal("hxxps://evil[.]example/a.b?c=1.2", Indicators.Defang("URL", "https://evil.example/a.b?c=1.2"));
    }

    [Fact]
    public void MakesADocument()
    {
        var store = Make();
        store.Add("case", "## Start <1>");
        store.Add("case", "<script>alert(1)</script> `a<b`\n```\n  x < y\n```\nafter\n- point\n[x] done");
        now = now.AddDays(1);
        store.Add("case", "seen " + Note.ImageReference(store.SaveImage("case", Png, ".png")) + "\n[image: gone.png]");
        store.Add("case", "## Result");
        var report = new Report(store, store.Read("case"), "de") { Title = "A & B", Author = "me" };
        Assert.Equal(1, report.MissingImages);
        string html = report.ToHtml();
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("href=\"http", html);
        foreach (string part in new[] { "<title>A &amp; B</title>", "<h2 id=\"s1\">Start &lt;1&gt;</h2>", "<a href=\"#s2\">Result</a>", "<code>a&lt;b</code>", "<pre>  x &lt; y</pre>", "<li>point</li>", "\u2611 done", "Montag, 28.12.2026", "Dienstag, 29.12.2026",
            "data:image/png;base64," + Convert.ToBase64String(Png), "Abbildung 2: gone.png", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Png)) })
            Assert.Contains(part, html);

        string md = new Report(store, store.Read("case"), "en") { Title = "T" }.ToMarkdown(p => "img/" + Path.GetFileName(p));
        foreach (string part in new[] { "# T\n", "## Start \\<1\\>", "\\<script\\>", "`a<b`", "```\n  x < y\n```", "- point", "- [x] done", "![Figure 1: case-20261229100000.png](<img/case-20261229100000.png>)" })
            Assert.Contains(part, md);
    }

    [Fact]
    public void ReadsItsSettings()
    {
        var settings = new Settings();
        settings.Load(Write("rc", "# comment\nfolder = ~/notes\nauthor = A # B\nlanguage = de   # or en\ntheme=terminal\nwrong\n"));
        Assert.EndsWith("notes", settings.Folder);
        Assert.Equal(("A", "de", "terminal"), (settings.Author, settings.Language, settings.Theme));
        Assert.Throws<ArgumentException>(() => settings.Set("language", "fr"));
    }

    // ---- as a program -----------------------------------------------------------------------------

    (int ExitCode, string Output, string Error) Log(params string[] args) => Run("log", ["--no-rc", "--language", "en", "-f", directory, .. args]);

    [Fact]
    public void WorksInScripts()
    {
        Assert.Equal(0, Log("-t", "case", "found", "203.0.113.7").ExitCode);
        Assert.Equal(0, Log("#case second").ExitCode);
        Assert.Equal(0, Log("-t", "case", "--", "delete", "me").ExitCode);
        Assert.Contains("There is no topic other", Log("cat", "other").Error);
        Assert.Equal(1, Log("cat", "other").ExitCode);
        Assert.Equal(["found 203.0.113.7", "second", "delete me"], Make().Read("case").Select(n => n.Text));
        Assert.Equal(1, Log("-t", "case", "delete", "the", "old", "server").ExitCode);
        Assert.Equal(1, Log("-t", "case", "delete", "3", "files").ExitCode);
        Assert.Equal(3, Make().Read("case").Count);
        Assert.Equal(0, Log("-t", "case", "delete", "3").ExitCode);
        Assert.Contains("#case", Log("search", "SECOND").Output);
        Assert.Contains("203[.]0[.]113[.]7", Log("iocs", "case").Output);
        Assert.Equal(1, Log("search", "nothing").ExitCode);
        Assert.Equal(1, Log().ExitCode); // nothing on stdin

        string image = Path.Combine(directory, "my shot.png");
        File.WriteAllBytes(image, Png);
        Assert.Equal(0, Log("-t", "case", "image", image, "the", "screen").ExitCode);
        Assert.Matches(@"^the screen\n\[image: case-\d+\.png\]$", Make().Read("case")[^1].Text);

        string document = Path.Combine(directory, "out.md");
        Assert.Equal(0, Log("export", "case", document, "--title", "My case").ExitCode);
        Assert.Contains("# My case", File.ReadAllText(document));
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "out-images")));
        Assert.Equal(1, Log("export", "case", document).ExitCode); // is there already
        Assert.EndsWith(".html", Log("export", "case").Output.Trim());
    }
}
