#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Git
{
    /// <summary>
    /// The state of the files in a git repository, without git: it only reads, and it never starts a program that a repository
    /// asks for (hooks, filters, monitors). Compared are the last commit, the index and the files on the disk.
    /// </summary>
    public class GitRepository
    {
        // one bit per state, a directory has those of its content; in the order that counts for a directory
        const string States = "NMDRTIU";
        const int New = 1, Modified = 2, Deleted = 4, TypeChanged = 16, Ignored = 32, Conflict = 64;
        const int Staged = 8; // shift for the index

        static readonly Dictionary<string, GitRepository> _known = new();

        readonly string _gitDirectory;    // of this working tree
        readonly string _commonDirectory; // the same for all working trees
        readonly GitConfig _config;
        readonly bool _ignoreCase, _fileMode, _links;
        readonly int _hashSize;
        readonly GitObjects _objects;
        readonly Dictionary<string, int> _states;
        readonly List<string> _done = new(); // directories that were compared with everything below them
        readonly Dictionary<string, KnownRules> _rules = new();
        GitIndex _index;

        class KnownRules
        {
            public IgnoreRules Rules;
            public bool Ignored;
        }

        /// <summary>The directory with the files.</summary>
        public string WorkTree { get; }

        /// <summary>Name of the current branch, the beginning of the id if there is none.</summary>
        public string Branch { get; }

        /// <summary>The repository a file or directory belongs to, null if there is none.</summary>
        public static GitRepository Find(string path)
        {
            var visited = new List<string>();
            GitRepository repository = null;
            for (string directory = path; !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
            {
                if (_known.TryGetValue(directory, out repository))
                    break;
                visited.Add(directory);
                repository = Open(directory);
                if (repository != null)
                    break;
            }
            foreach (string directory in visited)
                _known[directory] = repository;
            return repository;
        }

        /// <summary>The repository with exactly this directory, null if it is none.</summary>
        public static GitRepository Open(string directory)
        {
            string git = Path.Combine(directory, ".git");
            if (File.Exists(git)) // submodule or second working tree
            {
                string text = File.ReadAllText(git).Trim();
                if (!text.StartsWith("gitdir: ", StringComparison.Ordinal))
                    return null;
                git = Path.GetFullPath(Path.Combine(directory, text.Substring(8)));
            }
            return File.Exists(Path.Combine(git, "HEAD")) ? new GitRepository(directory, git) : null;
        }

        GitRepository(string workTree, string gitDirectory)
        {
            WorkTree = workTree.Length > 1 ? workTree.TrimEnd(Path.DirectorySeparatorChar) : workTree;
            _gitDirectory = _commonDirectory = gitDirectory;
            string common = Path.Combine(gitDirectory, "commondir");
            if (File.Exists(common))
                _commonDirectory = Path.GetFullPath(Path.Combine(gitDirectory, File.ReadAllText(common).Trim()));

            _config = new GitConfig(Path.Combine(_commonDirectory, "config"));
            _ignoreCase = _config.GetBool("core.ignorecase") ?? false;
            _fileMode = !OperatingSystem.IsWindows() && (_config.GetBool("core.filemode") ?? true);
            _links = _config.GetBool("core.symlinks") ?? true;
            _hashSize = _config.Get("extensions.objectformat") == "sha256" ? 32 : 20;
            _objects = new GitObjects(Path.Combine(_commonDirectory, "objects"), _hashSize);
            _states = new Dictionary<string, int>(Comparer);

            string head = File.ReadAllText(Path.Combine(gitDirectory, "HEAD")).Trim();
            string branch = head.StartsWith("ref: refs/heads/", StringComparison.Ordinal) ? head.Substring(16) : head.Length > 7 ? head.Substring(0, 7) : head;
            Branch = string.Concat(branch.Where(c => !char.IsControl(c))); // it is shown on the console
        }

        StringComparer Comparer => _ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        void CheckFormat()
        {
            if (_config.Get("extensions.refstorage") is { } format && format != "files")
                throw new GitException($"the format {format} is not supported");
        }

        /// <summary>The id a reference points to, null if it does not exist (yet).</summary>
        static string Resolve(string gitDirectory, string commonDirectory, string name)
        {
            for (int depth = 0; depth < 6; depth++)
            {
                string value = null;
                foreach (string directory in new[] { gitDirectory, commonDirectory })
                    if (value == null && File.Exists(Path.Combine(directory, name)))
                        value = File.ReadAllText(Path.Combine(directory, name)).Trim();

                string packed = Path.Combine(commonDirectory, "packed-refs");
                if (value == null && File.Exists(packed))
                    foreach (string line in File.ReadLines(packed))
                        if (line.EndsWith(name, StringComparison.Ordinal) && line.IndexOf(' ') == line.Length - name.Length - 1)
                            value = line.Substring(0, line.IndexOf(' '));

                if (value == null)
                    return null;
                if (!value.StartsWith("ref: ", StringComparison.Ordinal))
                    return value;
                name = value.Substring(5).Trim();
                if (name.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(name))
                    return null;
            }
            return null;
        }

        GitIndex Index
        {
            get
            {
                if (_index == null)
                {
                    CheckFormat();
                    _index = new GitIndex(Path.Combine(_gitDirectory, "index"), _hashSize, Comparer);
                }
                return _index;
            }
        }

        // ---- questions --------------------------------------------------------------------------

        /// <summary>
        /// Two characters like eza: the difference between commit and index, and the one between index and disk.
        /// N new, M modified, D deleted, T type changed, I ignored, U conflict, - nothing.
        /// </summary>
        public string Status(string path, bool isDirectory)
        {
            string relative = Relative(path);
            if (relative == null)
                return "--";
            if (relative == ".git" || relative.StartsWith(".git/", StringComparison.Ordinal))
                return "-I";
            if (!IsDone(relative))
            {
                if (isDirectory && FindFile(relative)?.IsSubmodule != true)
                    Compare(relative);
                else
                    CompareFile(relative);
            }

            _states.TryGetValue(relative, out int state);
            if (state == 0 && IsInIgnored(relative))
                state = Ignored;
            return new string(new[] { Letter(state >> Staged), Letter(state) });
        }

        static char Letter(int state)
        {
            for (int i = 0; i < States.Length; i++)
                if ((state & (1 << i)) != 0)
                    return States[i];
            return '-';
        }

        /// <summary>Compares a directory with everything below it at once, which is faster than file by file.</summary>
        public void Prepare(string directory)
        {
            string relative = Relative(directory);
            if (relative != null && !IsDone(relative))
                Compare(relative);
        }

        /// <summary>True if anything is changed or new.</summary>
        public bool IsDirty()
        {
            Prepare(WorkTree);
            return _states.TryGetValue("", out int state) && (state & ~Ignored) != 0;
        }

        /// <summary>True if .gitignore and the like exclude it, and it is not in the index.</summary>
        public bool IsIgnored(string path, bool isDirectory)
        {
            string relative = Relative(path);
            if (string.IsNullOrEmpty(relative))
                return false;
            if (relative == ".git" || relative.StartsWith(".git/", StringComparison.Ordinal))
                return true;
            if (isDirectory ? Index.Find(relative) != null : FindFile(relative) != null)
                return false;
            var rules = RulesFor(Parent(relative), out bool ignored);
            return ignored || rules.IsIgnored(relative, isDirectory);
        }

        // path in the repository with /, "" for the repository itself, null if it is somewhere else
        string Relative(string path)
        {
            string full = Path.TrimEndingDirectorySeparator(path);
            if (full.Length == WorkTree.Length)
                return "";
            int start = WorkTree.EndsWith(Path.DirectorySeparatorChar) ? WorkTree.Length : WorkTree.Length + 1;
            return full.Length > start && full.StartsWith(WorkTree, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(start).Replace(Path.DirectorySeparatorChar, '/') : null;
        }

        static string Parent(string path) => path.LastIndexOf('/') is var slash && slash > 0 ? path.Substring(0, slash) : "";
        static string Name(string path) => path.Substring(path.LastIndexOf('/') + 1);
        static string Join(string directory, string name) => directory.Length == 0 ? name : directory + "/" + name;
        string FullPath(string path) => path.Length == 0 ? WorkTree : Path.Combine(WorkTree, path.Replace('/', Path.DirectorySeparatorChar));

        bool IsDone(string path)
        {
            foreach (string done in _done)
                if (done.Length == 0 || path.StartsWith(done, StringComparison.Ordinal) && (path.Length == done.Length || path[done.Length] == '/'))
                    return true;
            return false;
        }

        // the content of an ignored directory was not looked at
        bool IsInIgnored(string path)
        {
            if (Index.Find(path) != null || FindFile(path) != null)
                return false;
            while (path.Length > 0)
            {
                path = Parent(path);
                if (_states.TryGetValue(path, out int state))
                    return state == Ignored;
            }
            return false;
        }

        IndexEntry FindFile(string path) => Index.Find(Parent(path)) is { } directory && directory.Files.TryGetValue(Name(path), out var entry) ? entry : null;

        // ---- commit and index -------------------------------------------------------------------

        int Add(string path, int state)
        {
            if (state != 0)
                lock (_states)
                    _states[path] = _states.TryGetValue(path, out int before) ? before | state : state;
            return state;
        }

        // the tree of a directory in the last commit
        string FindTree(string path)
        {
            string commit = Resolve(_gitDirectory, _commonDirectory, "HEAD");
            if (commit == null)
                return null; // no commit yet
            string id = _objects.TreeOfCommit(commit);
            if (path.Length > 0)
                foreach (string name in path.Split('/'))
                {
                    id = _objects.ReadTree(id).Find(e => e.IsTree && Comparer.Equals(e.Name, name))?.Id;
                    if (id == null)
                        return null;
                }
            return id;
        }

        int CompareTree(string path, string tree, IndexDirectory directory)
        {
            if (tree != null && directory?.TreeId == tree)
                return 0; // the usual case, nothing below has to be read

            int state = 0;
            var files = new HashSet<string>(Comparer);
            var directories = new HashSet<string>(Comparer);
            if (tree != null)
                foreach (var entry in _objects.ReadTree(tree))
                {
                    string full = Join(path, entry.Name);
                    if (entry.IsTree)
                    {
                        directories.Add(entry.Name);
                        IndexDirectory below = null;
                        directory?.Directories.TryGetValue(entry.Name, out below);
                        state |= CompareTree(full, entry.Id, below);
                        continue;
                    }
                    files.Add(entry.Name);
                    IndexEntry file = null;
                    directory?.Files.TryGetValue(entry.Name, out file);
                    state |= Add(full, CompareEntry(entry, file) << Staged);
                }

            if (directory != null)
            {
                foreach (var file in directory.Files.Values)
                    if (!files.Contains(file.Name) && !file.IntentToAdd && !file.Conflict)
                        state |= Add(Join(path, file.Name), New << Staged);
                foreach (var below in directory.Directories)
                    if (!directories.Contains(below.Key))
                        state |= CompareTree(Join(path, below.Key), null, below.Value);
            }
            return Add(path, state);
        }

        static int CompareEntry(TreeEntry tree, IndexEntry file) =>
            file == null ? Deleted
            : file.Conflict ? 0 // shown for the file on the disk
            : (file.Mode & 0xF000) != (tree.Mode & 0xF000) ? TypeChanged
            : file.Id != tree.Id || file.Mode != tree.Mode ? Modified : 0;

        // ---- index and disk ---------------------------------------------------------------------

        IgnoreRules RulesFor(string directory, out bool ignored)
        {
            ignored = false;
            if (_rules.TryGetValue(directory, out var known))
            {
                ignored = known.Ignored;
                return known.Rules;
            }

            var rules = new IgnoreRules(null, _config.ExcludesFile, "", _ignoreCase);
            rules = new IgnoreRules(rules, Path.Combine(_commonDirectory, "info", "exclude"), "", _ignoreCase);
            rules = new IgnoreRules(rules, Path.Combine(WorkTree, ".gitignore"), "", _ignoreCase);
            string path = "";
            if (directory.Length > 0)
                foreach (string name in directory.Split('/'))
                {
                    path = Join(path, name);
                    ignored |= rules.IsIgnored(path, true);
                    rules = new IgnoreRules(rules, Path.Combine(FullPath(path), ".gitignore"), path, _ignoreCase);
                }
            _rules[directory] = new KnownRules { Rules = rules, Ignored = ignored };
            return rules;
        }

        void Compare(string path)
        {
            var directory = Index.Find(path);
            CompareTree(path, FindTree(path), directory);
            var rules = RulesFor(path, out bool ignored);
            if (directory == null && ignored)
                Add(path, Ignored);
            else if (directory == null && path.Length > 0 && IsRepository(FullPath(path)))
                Add(path, New);
            else
                CompareDirectory(path, new DirectoryInfo(FullPath(path)), directory, rules, ignored);
            _done.Add(path);
        }

        void CompareFile(string path)
        {
            var file = FindFile(path);
            string tree = FindTree(Parent(path));
            var committed = tree == null ? null : _objects.ReadTree(tree).Find(e => !e.IsTree && Comparer.Equals(e.Name, Name(path)));
            _states[path] = committed != null ? CompareEntry(committed, file) << Staged
                : file != null && !file.IntentToAdd && !file.Conflict ? New << Staged : 0;

            if (file != null)
                Add(path, file.IsSubmodule ? CompareSubmodule(FullPath(path), file) : CompareFile(path, new FileInfo(FullPath(path)), file));
            else if (File.Exists(FullPath(path)))
                Add(path, RulesFor(Parent(path), out bool ignored).IsIgnored(path, false) || ignored ? Ignored : New);
        }

        int CompareDirectory(string path, DirectoryInfo info, IndexDirectory directory, IgnoreRules rules, bool ignored, bool readRules = false)
        {
            int state = 0;
            List<FileSystemInfo> content;
            try { content = info.EnumerateFileSystemInfos().ToList(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { content = new List<FileSystemInfo>(); }

            if (readRules && content.Any(c => c.Name == ".gitignore"))
                rules = new IgnoreRules(rules, Path.Combine(info.FullName, ".gitignore"), path, _ignoreCase);

            int CompareItem(FileSystemInfo item)
            {
                if (item.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                    return 0;
                string full = Join(path, item.Name);
                bool isDirectory = item is DirectoryInfo && !IsLink(item);
                IndexEntry file = null;
                directory?.Files.TryGetValue(item.Name, out file);

                if (isDirectory)
                {
                    if (file != null && file.IsSubmodule)
                    {
                        file.Seen = true;
                        return Add(full, CompareSubmodule(item.FullName, file));
                    }

                    IndexDirectory below = null;
                    directory?.Directories.TryGetValue(item.Name, out below);
                    if (below != null)
                        below.Seen = true;
                    bool ignore = ignored || rules.IsIgnored(full, true);
                    if (below == null && ignore)
                        return Add(full, Ignored);
                    if (below == null && IsRepository(item.FullName))
                        return Add(full, New); // another repository
                    return CompareDirectory(full, (DirectoryInfo)item, below, rules, ignore, readRules: true);
                }
                if (file != null)
                {
                    file.Seen = true;
                    return Add(full, CompareFile(full, item, file));
                }
                return Add(full, ignored || rules.IsIgnored(full, false) ? Ignored : New);
            }

            if (Index.Count > 1000 && content.Count > 1) // for a small repository the start of the threads takes longer
                Parallel.ForEach(content, item => Interlocked.Or(ref state, CompareItem(item)));
            else
                foreach (var item in content)
                    state |= CompareItem(item);

            if (directory != null)
            {
                if (!directory.Sparse)
                    state |= Missing(path, directory);
                state &= ~Ignored; // a directory with files of git is not ignored because of a single file
            }
            return Add(path, state);
        }

        // files of the index that are not on the disk
        int Missing(string path, IndexDirectory directory)
        {
            int state = 0;
            foreach (var file in directory.Files.Values)
                if (!file.Seen && !file.Skip && !file.IsSubmodule)
                    state |= Add(Join(path, file.Name), file.Conflict ? Conflict : Deleted);
            foreach (var below in directory.Directories)
                if (!below.Value.Seen && !below.Value.Sparse)
                    state |= Add(Join(path, below.Key), Missing(Join(path, below.Key), below.Value));
            return state;
        }

        static bool IsRepository(string directory) => Path.Exists(Path.Combine(directory, ".git"));

        static bool IsLink(FileSystemInfo info)
        {
            if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
                return false;
            try { return info.LinkTarget != null; }
            catch (IOException) { return false; }
        }

        int CompareSubmodule(string directory, IndexEntry entry)
        {
            var repository = Open(directory);
            if (repository == null)
                return 0; // not checked out
            string head = Resolve(repository._gitDirectory, repository._commonDirectory, "HEAD");
            return head != entry.Id || repository.IsDirty() ? Modified : 0;
        }

        int CompareFile(string path, FileSystemInfo info, IndexEntry entry)
        {
            if (entry.Conflict)
                return Conflict;
            if (entry.IntentToAdd)
                return New;
            if (entry.Skip)
                return 0;
            if ((int)info.Attributes == -1)
                return Deleted;

            bool isLink = IsLink(info);
            if (entry.IsLink && !isLink && !_links)
                return HashFile(info.FullName) == entry.Id ? 0 : Modified; // git wrote the target into a normal file
            if (entry.IsLink != isLink)
                return TypeChanged;
            if (isLink)
                return Hash(Encoding.UTF8.GetBytes(info.LinkTarget.Replace(Path.DirectorySeparatorChar, '/'))) == entry.Id ? 0 : Modified;

            if (_fileMode && !OperatingSystem.IsWindows())
            {
                bool executable = (info.UnixFileMode & UnixFileMode.UserExecute) != 0;
                if (executable != ((entry.Mode & 0x40) != 0))
                    return Modified;
            }

            // same size and time as when it was added: git takes it as unchanged, too, unless it was written right before the index
            long length = ((FileInfo)info).Length;
            var time = info.LastWriteTimeUtc;
            long ticks = time.Ticks - DateTime.UnixEpoch.Ticks;
            bool sameTime = (uint)Math.Floor(ticks / 1e7) == entry.Seconds
                && (entry.Nanoseconds == 0 || entry.Nanoseconds / 100 == ticks % 10_000_000);
            if (sameTime && (uint)length == entry.Size && time < Index.Written)
                return 0;

            try { return IsSameContent(path, info.FullName, entry.Id) ? 0 : Modified; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Modified; }
        }

        bool IsSameContent(string path, string file, string id)
        {
            if (HashFile(file) == id)
                return true;

            // the file can look different on the disk: other line ends, or a small file in place of a large one (LFS)
            var attributes = new GitAttributes(_ignoreCase);
            string directory = "";
            attributes.Add(Path.Combine(WorkTree, ".gitattributes"), "");
            if (Parent(path).Length > 0)
                foreach (string name in Parent(path).Split('/'))
                {
                    directory = Join(directory, name);
                    attributes.Add(Path.Combine(FullPath(directory), ".gitattributes"), directory);
                }
            attributes.Add(Path.Combine(_commonDirectory, "info", "attributes"), "");
            attributes.Get(path, out string text, out string filter);

            if (filter == "lfs")
            {
                using var stream = GitObjects.Open(file);
                string sha = Convert.ToHexStringLower(SHA256.HashData(stream));
                return Hash(Encoding.ASCII.GetBytes($"version https://git-lfs.github.com/spec/v1\noid sha256:{sha}\nsize {stream.Length}\n")) == id;
            }

            string auto = _config.Get("core.autocrlf")?.ToLowerInvariant();
            if (text == "unset" || text == null && auto != "input" && _config.GetBool("core.autocrlf") != true)
                return false;
            if (new FileInfo(file).Length > 256 * 1024 * 1024)
                return false;
            byte[] data = File.ReadAllBytes(file);
            if (text != "set" && data.AsSpan(0, Math.Min(data.Length, 8000)).Contains((byte)0)) // binary
                return false;
            int length = 0;
            for (int i = 0; i < data.Length; i++)
                if (data[i] != '\r' || i + 1 >= data.Length || data[i + 1] != '\n')
                    data[length++] = data[i];
            return length != data.Length && Hash(data.AsSpan(0, length)) == id;
        }

        // ---- ids --------------------------------------------------------------------------------

        IncrementalHash StartHash(long length)
        {
            var hash = IncrementalHash.CreateHash(_hashSize == 32 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1);
            hash.AppendData(Encoding.ASCII.GetBytes($"blob {length}\0"));
            return hash;
        }

        string Hash(ReadOnlySpan<byte> data)
        {
            using var hash = StartHash(data.Length);
            hash.AppendData(data);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        string HashFile(string path)
        {
            using var file = GitObjects.Open(path);
            using var hash = StartHash(file.Length);
            byte[] buffer = new byte[128 * 1024];
            for (int count; (count = file.Read(buffer, 0, buffer.Length)) > 0;)
                hash.AppendData(buffer, 0, count);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
    }
}
