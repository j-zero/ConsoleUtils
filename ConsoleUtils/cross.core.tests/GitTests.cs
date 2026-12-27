using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Git;
using Xunit;

/// <summary>The state of files as the real git sees it, git itself makes the repositories.</summary>
public class GitTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "consoleutils-git-" + Guid.NewGuid().ToString("N"));

    public GitTests()
    {
        Directory.CreateDirectory(root);
        root = new DirectoryInfo(root).FullName;
    }

    public void Dispose()
    {
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories))
            file.Attributes = FileAttributes.Normal; // git writes its objects read-only
        Directory.Delete(root, true);
    }

    string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root };
        foreach (string arg in new[] { "-c", "user.name=test", "-c", "user.email=test@example.org", "-c", "core.autocrlf=false", "-c", "protocol.file.allow=always" }.Concat(args))
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error.Result);
        return output;
    }

    void Init(params string[] options)
    {
        Git(new[] { "init", "-q" }.Concat(options).ToArray());
        Git("config", "core.autocrlf", "false");
        Git("config", "core.excludesfile", Path.Combine(root, ".git", "none"));
    }

    string Full(string name) => Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));

    void Write(string name, string text = "x\n")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(name))!);
        File.WriteAllText(Full(name), text);
    }

    // a new object each time, nothing is remembered; one time the whole directory is compared, one time only the file
    void AssertStatus(string expected, string name)
    {
        bool isDirectory = Directory.Exists(Full(name));
        var all = GitRepository.Open(root)!;
        all.Prepare(root);
        Assert.Equal(expected + " " + name, all.Status(Full(name), isDirectory) + " " + name);
        Assert.Equal(expected + " " + name, GitRepository.Open(root)!.Status(Full(name), isDirectory) + " " + name);
    }

    [Theory]
    [InlineData("sha1", "2", false)]
    [InlineData("sha1", "4", true)]
    [InlineData("sha256", "2", true)]
    public void KnowsEveryState(string format, string version, bool packed)
    {
        Init("--object-format=" + format);
        foreach (string name in new[] { "same", "changed", "staged", "both", "gone", "removed", "dir/deep/file", "dir/same", "other/same" })
            Write(name, string.Concat(Enumerable.Repeat(name + "\n", 50)));
        Write(".gitignore", "*.log\n/build/\n!keep.log\n");
        Git("add", ".");
        Git("commit", "-q", "-m", "one");
        Write("dir/same", string.Concat(Enumerable.Repeat("dir/same\n", 60))); // gives deltas in the pack
        Git("commit", "-q", "-a", "-m", "two");
        if (packed)
            Git("gc", "-q");
        Git("update-index", "--index-version", version);

        Write("changed", "y\n");
        Write("staged", "y\n");
        Write("both", "y\n");
        Git("add", "staged", "both");
        Write("both", "z\n");
        File.Delete(Full("gone"));
        Git("rm", "-q", "removed");
        Write("dir/deep/file", "y\n");
        Write("new");
        Write("added");
        Git("add", "added");
        Write("a.log");
        Write("keep.log");
        Write("build/output/file");
        Write("fresh/file");

        AssertStatus("--", "same");
        AssertStatus("-M", "changed");
        AssertStatus("M-", "staged");
        AssertStatus("MM", "both");
        AssertStatus("-D", "gone");
        AssertStatus("D-", "removed");
        AssertStatus("-M", "dir/deep/file");
        AssertStatus("-M", "dir");
        AssertStatus("--", "dir/same");
        AssertStatus("--", "other");
        AssertStatus("-N", "new");
        AssertStatus("N-", "added");
        AssertStatus("-I", "a.log");
        AssertStatus("-N", "keep.log");
        AssertStatus("-I", "build");
        AssertStatus("-I", "build/output/file");
        AssertStatus("-N", "fresh");
        AssertStatus("-I", ".git");
        Assert.True(GitRepository.Open(root)!.IsDirty());
        Assert.True(GitRepository.Open(root)!.IsIgnored(Full("a.log"), false));
        Assert.False(GitRepository.Open(root)!.IsIgnored(Full("same"), false));
    }

    [Fact]
    public void KnowsConflictsAndBranches()
    {
        Init("-b", "main");
        Assert.False(GitRepository.Open(root)!.IsDirty()); // without a commit
        Write("file", "one\n");
        Git("add", ".");
        Git("commit", "-q", "-m", "one");
        Git("checkout", "-q", "-b", "feature/x");
        Write("file", "two\n");
        Git("commit", "-q", "-a", "-m", "two");
        Git("checkout", "-q", "main");
        Write("file", "three\n");
        Git("commit", "-q", "-a", "-m", "three");
        Assert.Equal("main", GitRepository.Open(root)!.Branch);
        Assert.False(GitRepository.Open(root)!.IsDirty());
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Git("merge", "feature/x"));
        AssertStatus("-U", "file");
        Git("merge", "--abort");
        Git("checkout", "-q", "feature/x");
        Assert.Equal("feature/x", GitRepository.Open(root)!.Branch);
    }

    [Fact]
    public void ComparesLineEndsLikeGit()
    {
        Init();
        Write(".gitattributes", "*.txt text\n*.bin -text\n");
        Write("a.txt", "a\nb\n");
        Write("b.bin", "a\nb\n");
        Write("c", "a\nb\n");
        Git("add", ".");
        Git("commit", "-q", "-m", "one");
        foreach (string name in new[] { "a.txt", "b.bin", "c" })
            Write(name, "a\r\nb\r\n");
        AssertStatus("--", "a.txt");
        AssertStatus("-M", "b.bin");
        AssertStatus("-M", "c");
        Git("config", "core.autocrlf", "true");
        AssertStatus("--", "c");
        AssertStatus("-M", "b.bin");
    }

    [Fact]
    public void FindsSubmodulesAndWorkingTrees()
    {
        Init("-b", "main");
        Write("file");
        Git("add", ".");
        Git("commit", "-q", "-m", "one");
        Git("worktree", "add", "-q", "tree");
        var tree = GitRepository.Open(Full("tree"))!;
        Assert.Equal("tree", tree.Branch);
        Assert.False(tree.IsDirty());
        Git("submodule", "--quiet", "add", root, "sub");
        Git("commit", "-q", "-m", "sub");
        AssertStatus("--", "sub");
        Write("sub/file", "changed\n");
        AssertStatus("-M", "sub");
        Assert.Equal(Full("sub"), GitRepository.Find(Full("sub"))!.WorkTree);
        Assert.Null(GitRepository.Open(Path.GetTempPath()));
    }

    [Theory]
    [InlineData("*.log", "a/b.log")]
    [InlineData("a/*", "a/b/c")]
    [InlineData("/b", "a/b")]
    [InlineData("a/**/c", "a/c")]
    [InlineData("a/**/c", "a/x/y/c")]
    [InlineData("**/c", "a/b/c")]
    [InlineData("a/**", "a/b/c")]
    [InlineData("b/", "a/b/c")]
    [InlineData("[a-c]?[!x]", "bzy")]
    [InlineData("[[:digit:]]\\*", "1*")]
    [InlineData("\\#x", "#x")]
    [InlineData("x*\n!xy", "xy")]
    [InlineData("a\n!a/b", "a/b")]
    [InlineData("a/*\n!a/b", "a/b")]
    [InlineData("name  ", "name")]
    [InlineData("a*b*c*d", "axxbxxcxx")]
    public void IgnoresLikeGit(string rules, string name)
    {
        Init();
        Write(".gitignore", rules + "\n");
        name = name.Replace("*", "_"); // * is no name on Windows
        Write(name);
        bool expected = Git("status", "--porcelain", "--ignored=matching", "-uall", "--", name).StartsWith("!!");
        Assert.Equal(expected, GitRepository.Open(root)!.IsIgnored(Full(name), false));
        AssertStatus(expected ? "-I" : "-N", name);
    }

    [Fact]
    public void ADamagedRepositoryIsAnError()
    {
        Init();
        Write("file");
        Git("add", ".");
        File.WriteAllBytes(Full(".git/index"), File.ReadAllBytes(Full(".git/index")).Take(50).ToArray());
        Assert.Throws<GitException>(() => GitRepository.Open(root)!.Status(Full("file"), false));
    }
}
