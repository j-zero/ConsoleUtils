#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Git
{
    internal class IndexEntry
    {
        public string Name;       // without the directory
        public uint Seconds, Nanoseconds, Size;
        public int Mode;
        public string Id;
        public bool Conflict;     // not merged yet
        public bool Skip;         // assume-unchanged or not checked out (sparse checkout)
        public bool IntentToAdd;  // git add -N
        public bool Seen;
        public bool IsLink => Mode == 0xA000;      // octal 120000
        public bool IsSubmodule => Mode == 0xE000; // octal 160000
    }

    /// <summary>The files of the index, as directories.</summary>
    internal class IndexDirectory
    {
        public readonly Dictionary<string, IndexDirectory> Directories;
        public readonly Dictionary<string, IndexEntry> Files;
        public string TreeId;  // of the last commit or null if it has changed since
        public bool Sparse;    // the content is not checked out
        public bool Seen;

        public IndexDirectory(StringComparer comparer)
        {
            Directories = new Dictionary<string, IndexDirectory>(comparer);
            Files = new Dictionary<string, IndexEntry>(comparer);
        }
    }

    /// <summary>Reads .git/index, versions 2 to 4.</summary>
    internal class GitIndex
    {
        public readonly IndexDirectory Root;
        public readonly DateTime Written;
        public int Count { get; private set; }

        readonly StringComparer _comparer;
        readonly byte[] _data;
        readonly int _hashSize;
        int _pos;

        public GitIndex(string path, int hashSize, StringComparer comparer)
        {
            _comparer = comparer;
            _hashSize = hashSize;
            Root = new IndexDirectory(comparer);
            if (!File.Exists(path)) // nothing was added yet
                return;

            Written = File.GetLastWriteTimeUtc(path);
            using (var file = GitObjects.Open(path))
            {
                _data = new byte[file.Length];
                file.ReadExactly(_data);
            }
            try { Read(); }
            catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException) { throw new GitException("the index is damaged"); }
        }

        uint Number()
        {
            uint n = BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_pos));
            _pos += 4;
            return n;
        }

        int Short()
        {
            int n = BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(_pos));
            _pos += 2;
            return n;
        }

        void Read()
        {
            if (Number() != 0x44495243) // DIRC
                throw new GitException("the index is damaged");
            uint version = Number();
            if (version < 2 || version > 4)
                throw new GitException($"index version {version} is not supported");

            uint count = Number();
            Count = (int)count;
            byte[] path = new byte[256]; // version 4 only stores the difference to the path before
            int length = 0;
            string lastDirectory = "";
            IndexDirectory directory = Root;

            for (uint i = 0; i < count; i++)
            {
                int start = _pos;
                _pos += 8; // time of creation
                var entry = new IndexEntry { Seconds = Number(), Nanoseconds = Number() };
                _pos += 8;
                entry.Mode = (int)Number();
                _pos += 8;
                entry.Size = Number();
                entry.Id = GitObjects.Hex(_data, _pos, _hashSize);
                _pos += _hashSize;
                int flags = Short();
                entry.Conflict = (flags & 0x3000) != 0;
                entry.Skip = (flags & 0x8000) != 0;
                if ((flags & 0x4000) != 0)
                {
                    int more = Short();
                    entry.Skip |= (more & 0x4000) != 0;
                    entry.IntentToAdd = (more & 0x2000) != 0;
                }

                int keep = 0;
                if (version == 4)
                    keep = length - (int)Offset();
                int end = Array.IndexOf(_data, (byte)0, _pos);
                length = keep + end - _pos;
                if (length > path.Length)
                    Array.Resize(ref path, length * 2);
                Buffer.BlockCopy(_data, _pos, path, keep, end - _pos);
                _pos = version == 4 ? end + 1 : start + ((end - start + 8) & ~7);

                bool sparse = length > 0 && path[length - 1] == '/';
                int slash = Array.LastIndexOf(path, (byte)'/', length - 1);
                string name = Encoding.UTF8.GetString(path, 0, Math.Max(slash, 0));
                if (name != lastDirectory) // the entries are sorted, so this is rare
                {
                    directory = Find(name, true);
                    lastDirectory = name;
                }
                if (sparse)
                {
                    directory.Sparse = true;
                    directory.TreeId = entry.Id;
                    continue;
                }
                entry.Name = Encoding.UTF8.GetString(path, slash + 1, length - slash - 1);
                directory.Files[entry.Name] = entry; // a conflict has up to three entries
            }

            while (_pos + 8 <= _data.Length - _hashSize)
            {
                uint signature = Number();
                int end = checked((int)Number() + _pos);
                if (signature == 0x54524545) // TREE
                    ReadTrees(Root, end);
                else if (signature == 0x6c696e6b) // link
                    throw new GitException("a split index is not supported");
                _pos = end;
            }
        }

        long Offset()
        {
            int b = _data[_pos++];
            long value = b & 0x7f;
            while ((b & 0x80) != 0)
            {
                b = _data[_pos++];
                value = ((value + 1) << 7) | (long)(b & 0x7f);
            }
            return value;
        }

        /// <summary>The ids of the directories that have not changed since the last commit.</summary>
        void ReadTrees(IndexDirectory parent, int end)
        {
            int zero = Array.IndexOf(_data, (byte)0, _pos);
            string name = Encoding.UTF8.GetString(_data, _pos, zero - _pos);
            int newLine = Array.IndexOf(_data, (byte)'\n', zero);
            string[] numbers = Encoding.ASCII.GetString(_data, zero + 1, newLine - zero - 1).Split(' ');
            _pos = newLine + 1;

            var directory = parent;
            if (name.Length > 0 && !parent.Directories.TryGetValue(name, out directory))
                directory = new IndexDirectory(_comparer); // empty by now
            if (int.Parse(numbers[0]) >= 0)
            {
                directory.TreeId = GitObjects.Hex(_data, _pos, _hashSize);
                _pos += _hashSize;
            }
            for (int i = int.Parse(numbers[1]); i > 0 && _pos < end; i--)
                ReadTrees(directory, end);
        }

        /// <summary>A directory by its path with /, null if nothing in it is in the index.</summary>
        public IndexDirectory Find(string path, bool create = false)
        {
            var directory = Root;
            if (path.Length > 0)
                foreach (string part in path.Split('/'))
                {
                    if (!directory.Directories.TryGetValue(part, out var next))
                    {
                        if (!create)
                            return null;
                        directory.Directories[part] = next = new IndexDirectory(_comparer);
                    }
                    directory = next;
                }
            return directory;
        }
    }
}
