using System.Security.Cryptography;
using System.Text;
using known;
using Xunit;

public class KnownTests : ToolRunner
{
    string FilePath => Path.Combine(directory, "known_hosts");

    static byte[] Blob(int number) => [0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 32, .. Enumerable.Repeat((byte)number, 32)];

    static string Key(int number) => "ssh-ed25519 " + Convert.ToBase64String(Blob(number));

    static string Hidden(string name)
    {
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20];
        return $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(HMACSHA1.HashData(salt, Encoding.UTF8.GetBytes(name)))}";
    }

    KnownHosts Make(params string[] lines)
    {
        File.WriteAllText(FilePath, string.Concat(lines.Select(l => l + "\n")));
        return new KnownHosts(FilePath);
    }

    string Text => File.ReadAllText(FilePath);

    static void Press(Editor editor, params ConsoleKey[] keys)
    {
        foreach (var key in keys) editor.Handle(new ConsoleKeyInfo('\0', key, false, false, false));
    }

    static void Type(Editor editor, string text)
    {
        foreach (char c in text) editor.Handle(new ConsoleKeyInfo(c, 0, false, false, false));
    }

    static string Draw(Editor editor, int width = 120, int height = 30)
    {
        var canvas = new Canvas();
        canvas.Resize(width, height);
        editor.Render(canvas);
        canvas.Update();
        return string.Join("\n", Enumerable.Range(0, height).Select(canvas.TextOf));
    }

    [Theory]
    [InlineData("Host.Example", "host.example")]
    [InlineData("me@host:22", "host")]
    [InlineData("host:2222", "[host]:2222")]
    [InlineData("ssh://me@host:2222/", "[host]:2222")]
    [InlineData("[host]:2222", "[host]:2222")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("[2001:db8::1]:2222", "[2001:db8::1]:2222")]
    public void NormalizesNames(string text, string expected) => Assert.Equal(expected, HostName.Normalize(text));

    [Theory]
    [InlineData("a,b", "b", true)]
    [InlineData("a,b", "c", false)]
    [InlineData("*.example", "x.example", true)]
    [InlineData("*.example,!bad.example", "bad.example", false)]
    [InlineData("host", "[host]:2222", false)]
    [InlineData("a.b", "axb", false)]
    public void MatchesLikeSsh(string names, string host, bool expected) => Assert.Equal(expected, new Line($"{names} {Key(1)}", "\n").Matches(host));

    [Fact]
    public void FindsHiddenNames()
    {
        var line = new Line($"{Hidden("secret.example")} {Key(1)}", "\n");
        Assert.True(line.IsHashed);
        Assert.True(line.Matches("Secret.example"));
        Assert.False(line.Matches("other.example"));
        Assert.Empty(line.PlainNames);
    }

    [Fact]
    public void KeepsEverythingElse()
    {
        byte[] before = [.. "# comment \r\n\r\n"u8, .. Encoding.UTF8.GetBytes($"a  {Key(1)}  B\u00fcro\r\n"), 0xff, .. "broken\r\nb "u8, .. Encoding.UTF8.GetBytes(Key(2))];
        File.WriteAllBytes(FilePath, before);
        var file = new KnownHosts(FilePath);
        Assert.Equal(2, file.Entries.Count());
        file.Remove([file.Entries.Last()]);
        Assert.Equal(1, file.Changes);
        file.Undo();
        Assert.Equal(0, file.Changes);
        file.Remove([file.Entries.Last()]);
        file.Save();
        Assert.Equal(before[..^(2 + Key(2).Length)], File.ReadAllBytes(FilePath));
        Assert.Equal(before, File.ReadAllBytes(FilePath + ".old"));
    }

    [Fact]
    public void KeepsWhatSshHasAddedInTheMeantime()
    {
        var file = Make($"a {Key(1)}", $"b {Key(2)}", $"c {Key(3)}");
        file.Remove([file.Lines[0]]);
        file.Replace(file.Lines[0], file.Lines[0].With(names: "b,b2"));
        file.Replace(file.Lines[1], file.Lines[1].With(names: "c2"));
        file.Add([$"new {Key(4)}"]);
        File.WriteAllText(FilePath, $"a {Key(1)}\nb {Key(2)}\nd {Key(5)}\n"); // c is gone, d is new
        Assert.Equal(1, file.Save());
        Assert.Equal($"b,b2 {Key(2)}\nd {Key(5)}\nnew {Key(4)}\n", Text);
    }

    [Fact]
    public void FindsProblems()
    {
        var file = Make($"a,b {Key(1)}", $"a {Key(1)}", $"a {Key(2)}", "bad ssh-rsa AAAA", $"@revoked a {Key(3)}", $"c {Key(1)}", $"[a]:2222 {Key(4)}");
        var problems = file.FindProblems();
        Assert.Equal(["several keys for a", "duplicate", "several keys for a", "ssh cannot read this line", null, null, null], file.Lines.Select(l => problems.GetValueOrDefault(l)));
        Assert.Same(file.Lines[1], Assert.Single(file.Duplicates()));
    }

    [Fact]
    public void AChangedKeyOnlyReplacesThisHost()
    {
        var file = Make($"a,b {Key(1)}", $"{Hidden("a")} {Key(2)}");
        var server = ServerKeys.Compare("a", [new Line($"a {Key(9)}", "\n")], file.Lines);
        Assert.True(server.IsChanged);
        file.Atomic(() => server.Accept(file));
        file.Save();
        Assert.Equal($"b {Key(1)}\na {Key(9)}\n", Text);
        Assert.Equal(KeyState.Same, ServerKeys.Compare("a", [new Line($"a {Key(9)}", "\n")], file.Lines).Keys.Single().State);
    }

    [Fact]
    public void ARevokedKeyIsNeverAccepted()
    {
        var file = Make($"@revoked * {Key(1)}");
        var server = ServerKeys.Compare("a", [new Line($"a {Key(1)}", "\n")], file.Lines);
        Assert.Equal(KeyState.Revoked, server.Keys.Single().State);
        Assert.Throws<InvalidOperationException>(() => server.Accept(file));
        Assert.Equal(0, file.Changes);
    }

    [Theory]
    [InlineData("-oProxyCommand=x")]
    [InlineData("a b")]
    [InlineData("*.example")]
    [InlineData("")]
    public async Task OnlyAsksServers(string host) => await Assert.ThrowsAsync<ArgumentException>(() => ServerKeys.Ask(host, []));

    [Fact]
    public void EditsOnTheScreen()
    {
        var file = Make($"alpha {Key(1)}", $"beta {Key(2)}", $"{Hidden("secret")} {Key(3)}");
        var editor = new Editor(file, new ScreenTheme("monokai"), directory);
        Press(editor, ConsoleKey.DownArrow);
        Type(editor, "e,beta2");
        Press(editor, ConsoleKey.Enter);
        Assert.Contains("beta,beta2", Draw(editor));
        Assert.Contains("1 not saved", Draw(editor));

        Type(editor, "/secret");
        Press(editor, ConsoleKey.Enter);
        Assert.Contains("secret (hidden)", Draw(editor));
        Type(editor, "ewrong");
        Press(editor, ConsoleKey.Enter);
        Assert.Contains("not the hidden name", Draw(editor));
        Press(editor, ConsoleKey.Escape, ConsoleKey.Escape);
        Type(editor, "r");
        Assert.StartsWith("@revoked", file.Lines[0].Raw);
        Press(editor, ConsoleKey.Escape);
        Assert.Contains("Save 2 change(s)?", Draw(editor));
        Type(editor, "y");
        Assert.True(editor.Closed);
        Assert.StartsWith($"@revoked alpha {Key(1)}\nbeta,beta2 {Key(2)}\n", Text);
    }

    [Theory]
    [InlineData("host", "host")]
    [InlineData("me@host:22", "me@host")]
    [InlineData(" me@host:2222 ", "-p 2222 me@host")]
    [InlineData("me@[host]:2222", "-p 2222 me@host")]
    [InlineData("domain@me@host", "domain@me@host")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("root@[2001:db8::1]:2222", "-p 2222 root@2001:db8::1")]
    public void ConnectsToAServer(string target, string expected) => Assert.Equal(expected, string.Join(" ", OpenSsh.ConnectArguments(target)));

    [Theory]
    [InlineData("")]
    [InlineData("me@")]
    [InlineData("@host")]
    [InlineData("-oProxyCommand=x")]
    [InlineData("-oProxyCommand=x@host")]
    [InlineData("me@-oProxyCommand=x")]
    [InlineData("host command")]
    [InlineData("*.example")]
    public void OnlyConnectsToServers(string target) => Assert.Throws<ArgumentException>(() => OpenSsh.ConnectArguments(target));

    [Fact]
    public void AsksForUnsavedChangesBeforeItConnects()
    {
        var file = Make($"[alpha]:2222 {Key(1)}", $"beta {Key(2)}");
        var editor = new Editor(file, new ScreenTheme("monokai"), directory);
        Press(editor, ConsoleKey.Enter);
        Type(editor, "me@");
        Assert.Contains("me@alpha:2222", Draw(editor));
        Assert.Null(editor.TakeOutside());
        Press(editor, ConsoleKey.Enter);
        Assert.NotNull(editor.TakeOutside());
        Assert.Null(editor.TakeOutside());

        Type(editor, "r");
        Press(editor, ConsoleKey.Enter, ConsoleKey.Enter);
        Assert.Contains("Save first?", Draw(editor));
        Press(editor, ConsoleKey.Escape);
        Assert.Null(editor.TakeOutside());
        Assert.DoesNotContain("@revoked", Text);
        Press(editor, ConsoleKey.Enter, ConsoleKey.Enter);
        Type(editor, "y");
        Assert.NotNull(editor.TakeOutside());
        Assert.StartsWith("@revoked", Text);
    }

    [Fact]
    public void ShowsOnlyProblems()
    {
        var file = Make($"alpha {Key(1)}", $"alpha {Key(1)}", $"beta {Key(2)}");
        var editor = new Editor(file, new ScreenTheme("monokai"), directory);
        Type(editor, "x");
        Assert.Contains("duplicate", Draw(editor));
        Assert.DoesNotContain("beta", Draw(editor));
        Type(editor, "c");
        Assert.Contains("There are no problems.", Draw(editor));
        Type(editor, "u");
        Assert.Contains("duplicate", Draw(editor));
        Type(editor, "x");
        Assert.Contains("beta", Draw(editor));
    }

    [Fact]
    public void AChangedKeyIsOnlyAcceptedAfterAQuestion()
    {
        var file = Make($"alpha {Key(1)}");
        var editor = new Editor(file, new ScreenTheme("terminal"), directory, (host, known) => Task.FromResult(ServerKeys.Compare(host, [new Line($"{host} {Key(7)}", "\n")], known)));
        Type(editor, "k");
        Assert.Contains("CHANGED", Draw(editor));
        Press(editor, ConsoleKey.Enter);
        Assert.Equal(0, file.Changes);
        Assert.Contains("DIFFERENT", Draw(editor));
        Type(editor, "n");
        Press(editor, ConsoleKey.Escape);
        Assert.Equal(0, file.Changes);
        Type(editor, "k");
        Draw(editor);
        Press(editor, ConsoleKey.Enter);
        Type(editor, "y");
        Assert.Contains(Key(7), file.Lines.Single().Raw);
        Type(editor, "u");
        Assert.Equal(0, file.Changes);
    }

    [Fact]
    public void TheAgentLosesNoKeyWithoutAQuestion()
    {
        Write("mine", "private");
        Write("mine.pub", Key(1) + " my key\n");
        var loaded = new List<(byte[] Blob, string Comment)> { (Blob(1), "my key"), (Blob(2), "only here") };
        var editor = new Editor(Make(), new ScreenTheme("monokai"), directory, null, () => loaded, blob => loaded.RemoveAll(k => k.Blob.SequenceEqual(blob)));
        Type(editor, "a");
        Assert.Contains("[x] (no file)", Draw(editor));
        Press(editor, ConsoleKey.DownArrow, ConsoleKey.Enter);
        Assert.Equal(2, loaded.Count);
        Type(editor, "y");
        Assert.Single(loaded);
        Press(editor, ConsoleKey.Enter);
        Assert.Empty(loaded);
        Assert.Contains("[ ] mine", Draw(editor));
        Assert.Null(editor.TakeOutside());
        Press(editor, ConsoleKey.Enter);
        Assert.NotNull(editor.TakeOutside());
    }

    [Fact]
    public void AWrongAnswerOfTheAgentIsAnError()
    {
        Assert.Equal("c", Agent.ReadIdentities([12, 0, 0, 0, 1, 0, 0, 0, 1, 5, 0, 0, 0, 1, (byte)'c']).Single().Comment);
        Assert.Throws<IOException>(() => Agent.ReadIdentities([12, 0, 0, 0, 9, 0, 0, 0, 1, 5]));
        Assert.Throws<IOException>(() => Agent.ReadIdentities([12, 255, 255, 255, 255, 255, 255, 255, 255]));
        Assert.Throws<IOException>(() => Agent.ReadIdentities([5]));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 5)]
    [InlineData(80, 24)]
    public void FitsIntoEachWindow(int width, int height)
    {
        var editor = new Editor(Make($"alpha {Key(1)}", "bad line here"), new ScreenTheme("monokai"), directory, (_, _) => new TaskCompletionSource<ServerKeys>().Task, () => [(Blob(1), "x")]);
        foreach (string keys in new[] { "", "a", "ak", "", "/long search text" })
        {
            Type(editor, keys);
            Draw(editor, width, height);
        }
    }

    [Fact]
    public void WorksInScripts()
    {
        Make($"b,192.0.2.7 {Key(1)}", $"[a]:2222 {Key(2)}", $"*.x {Key(3)}", $"@revoked r {Key(4)}", $"{Hidden("h")} {Key(5)}");
        Assert.Equal("192.0.2.7\n[a]:2222\nb\n", string.Join("\n", Run("known", "-f", FilePath, "list", "--names").Output.Split('\n').Order(StringComparer.Ordinal)).TrimStart('\n') + "\n");
        Assert.Equal(1, Run("known", "-f", FilePath, "list", "missing").ExitCode);
        Assert.Equal(1, Run("known", "-f", FilePath, "edit").ExitCode); // no console

        Assert.Equal(0, Run("known", "-f", FilePath, "remove", "b", "a:2222", "h").ExitCode);
        Assert.Equal($"192.0.2.7 {Key(1)}\n*.x {Key(3)}\n@revoked r {Key(4)}\n", Text);
        Assert.Equal(1, Run("known", "-f", FilePath, "remove", "b").ExitCode);
    }
}
