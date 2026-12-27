#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Git
{
    /// <summary>Something in the repository that can not be read, e.g. a format that is not supported.</summary>
    public class GitException : Exception
    {
        public GitException(string message) : base(message) { }
    }

    internal class GitObject
    {
        public int Type; // 1 commit, 2 tree, 3 blob, 4 tag
        public byte[] Data;
    }

    internal class TreeEntry
    {
        public string Name;
        public int Mode;
        public string Id;
        public bool IsTree => Mode == 0x4000; // octal 040000
    }

    /// <summary>Reads commits and trees, from single files and from packs.</summary>
    internal class GitObjects
    {
        const int MaxSize = 256 * 1024 * 1024; // of a tree or commit, more is a broken or malicious repository
        const int MaxDepth = 1000;             // of a chain of deltas, git itself makes at most 250

        readonly int _hashSize;
        readonly List<string> _directories = new();
        List<Pack> _packs;

        public GitObjects(string objectDirectory, int hashSize)
        {
            _hashSize = hashSize;
            AddDirectory(objectDirectory, 0);
        }

        // objects can be borrowed from other repositories (git clone --shared)
        void AddDirectory(string directory, int depth)
        {
            if (depth > 5 || _directories.Contains(directory) || !Directory.Exists(directory))
                return;
            _directories.Add(directory);
            string alternates = Path.Combine(directory, "info", "alternates");
            if (File.Exists(alternates))
                foreach (string line in File.ReadAllLines(alternates))
                    if (line.Length > 0 && line[0] != '#')
                        AddDirectory(Path.GetFullPath(Path.Combine(directory, line)), depth + 1);
        }

        /// <summary>The tree of a commit.</summary>
        public string TreeOfCommit(string id)
        {
            var commit = Read(id);
            string text = Encoding.ASCII.GetString(commit.Data, 0, Math.Min(commit.Data.Length, 5 + _hashSize * 2));
            if (commit.Type != 1 || !text.StartsWith("tree ", StringComparison.Ordinal))
                throw new GitException($"{id} is not a commit");
            return text.Substring(5);
        }

        public List<TreeEntry> ReadTree(string id)
        {
            var tree = Read(id);
            if (tree.Type != 2)
                throw new GitException($"{id} is not a tree");

            var entries = new List<TreeEntry>();
            byte[] d = tree.Data;
            int pos = 0;
            while (pos < d.Length)
            {
                int mode = 0;
                while (d[pos] != ' ')
                    mode = mode * 8 + d[pos++] - '0';
                int end = Array.IndexOf(d, (byte)0, ++pos);
                entries.Add(new TreeEntry { Mode = mode, Name = Encoding.UTF8.GetString(d, pos, end - pos), Id = Hex(d, end + 1, _hashSize) });
                pos = end + 1 + _hashSize;
            }
            return entries;
        }

        internal static string Hex(byte[] data, int start, int length) => Convert.ToHexStringLower(data, start, length);

        GitObject Read(string id, int depth = 0)
        {
            foreach (string directory in _directories)
            {
                string path = Path.Combine(directory, id.Substring(0, 2), id.Substring(2));
                if (File.Exists(path))
                    return ReadLoose(path);
            }

            byte[] hash = Convert.FromHexString(id);
            foreach (var pack in Packs())
            {
                long offset = pack.Find(hash);
                if (offset >= 0)
                    return ReadPacked(pack, offset, depth);
            }
            throw new GitException($"object {id} is missing");
        }

        static GitObject ReadLoose(string path)
        {
            using var file = Open(path);
            using var zlib = new ZLibStream(file, CompressionMode.Decompress);
            var header = new StringBuilder();
            for (int c; (c = zlib.ReadByte()) > 0 && header.Length < 40;)
                header.Append((char)c);
            string[] parts = header.ToString().Split(' ');
            if (parts.Length != 2 || !long.TryParse(parts[1], out long size))
                throw new GitException($"{path} is damaged");
            int type = Array.IndexOf(new[] { "", "commit", "tree", "blob", "tag" }, parts[0]);
            return new GitObject { Type = type, Data = ReadExactly(zlib, size) };
        }

        static byte[] ReadExactly(Stream stream, long size)
        {
            if (size < 0 || size > MaxSize)
                throw new GitException("an object is too large");
            var data = new byte[size];
            stream.ReadExactly(data);
            return data;
        }

        GitObject ReadPacked(Pack pack, long offset, int depth)
        {
            if (depth > MaxDepth)
                throw new GitException("too many deltas");

            var stream = pack.Data;
            stream.Position = offset;
            int b = ReadByte(stream);
            int type = (b >> 4) & 7;
            long size = b & 15;
            for (int shift = 4; (b & 0x80) != 0; shift += 7)
            {
                b = ReadByte(stream);
                size |= (long)(b & 0x7f) << shift;
            }

            if (type >= 1 && type <= 4)
                return new GitObject { Type = type, Data = Inflate(stream, size) };

            GitObject source;
            byte[] delta;
            if (type == 6) // the base is in the same pack
            {
                b = ReadByte(stream);
                long distance = b & 0x7f;
                while ((b & 0x80) != 0)
                {
                    b = ReadByte(stream);
                    distance = ((distance + 1) << 7) | (long)(b & 0x7f);
                }
                delta = Inflate(stream, size);
                if (distance <= 0 || distance > offset)
                    throw new GitException("a pack is damaged");
                source = ReadPacked(pack, offset - distance, depth + 1);
            }
            else if (type == 7) // the base is given by its id
            {
                var id = new byte[_hashSize];
                stream.ReadExactly(id);
                delta = Inflate(stream, size);
                source = Read(Hex(id, 0, id.Length), depth + 1);
            }
            else
                throw new GitException("a pack is damaged");

            return new GitObject { Type = source.Type, Data = ApplyDelta(source.Data, delta) };
        }

        static byte[] Inflate(Stream stream, long size)
        {
            using var zlib = new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true);
            return ReadExactly(zlib, size);
        }

        static int ReadByte(Stream stream)
        {
            int b = stream.ReadByte();
            return b >= 0 ? b : throw new GitException("a pack is damaged");
        }

        static byte[] ApplyDelta(byte[] source, byte[] delta)
        {
            int pos = 0;
            long Number()
            {
                long value = 0;
                for (int shift = 0; ; shift += 7)
                {
                    byte b = delta[pos++];
                    value |= (long)(b & 0x7f) << shift;
                    if ((b & 0x80) == 0)
                        return value;
                }
            }

            long sourceSize = Number(), size = Number();
            if (sourceSize != source.Length || size < 0 || size > MaxSize)
                throw new GitException("a pack is damaged");

            var result = new byte[size];
            int written = 0;
            while (pos < delta.Length)
            {
                int op = delta[pos++];
                if ((op & 0x80) != 0) // copy from the base
                {
                    int from = 0, count = 0;
                    for (int i = 0; i < 4; i++)
                        if ((op & (1 << i)) != 0)
                            from |= delta[pos++] << (8 * i);
                    for (int i = 0; i < 3; i++)
                        if ((op & (0x10 << i)) != 0)
                            count |= delta[pos++] << (8 * i);
                    if (count == 0)
                        count = 0x10000;
                    Buffer.BlockCopy(source, from, result, written, count);
                    written += count;
                }
                else // new bytes
                {
                    Buffer.BlockCopy(delta, pos, result, written, op);
                    pos += op;
                    written += op;
                }
            }
            return result;
        }

        internal static FileStream Open(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        /// <summary>The lines of a file, none if it is missing or can not be read. In the working tree git does not follow links.</summary>
        internal static string[] ReadLines(string path, bool followLinks = true)
        {
            try { return File.Exists(path) && (followLinks || new FileInfo(path).LinkTarget == null) ? File.ReadAllLines(path) : Array.Empty<string>(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Array.Empty<string>(); } // e.g. a link to nowhere
        }

        List<Pack> Packs()
        {
            if (_packs == null)
            {
                _packs = new List<Pack>();
                foreach (string directory in _directories)
                    if (Directory.Exists(Path.Combine(directory, "pack")))
                        foreach (string index in Directory.GetFiles(Path.Combine(directory, "pack"), "*.idx"))
                            _packs.Add(new Pack(index, _hashSize));
            }
            return _packs;
        }

        /// <summary>A pack and its index. The index can have hundreds of megabytes, so it is searched in the file.</summary>
        class Pack
        {
            readonly string _path;
            readonly int _hashSize;
            readonly byte[] _buffer = new byte[32];
            uint[] _fanout;
            FileStream _index, _data;

            public Pack(string path, int hashSize)
            {
                _path = path;
                _hashSize = hashSize;
            }

            public FileStream Data => _data ??= Open(Path.ChangeExtension(_path, ".pack"));

            uint Number(long position)
            {
                ReadAt(position, 4);
                return BinaryPrimitives.ReadUInt32BigEndian(_buffer);
            }

            void ReadAt(long position, int count)
            {
                if (RandomAccess.Read(_index.SafeFileHandle, _buffer.AsSpan(0, count), position) != count)
                    throw new GitException($"{_path} is damaged");
            }

            /// <summary>Offset of an object in the pack, -1 if it is not there.</summary>
            public long Find(byte[] id)
            {
                if (_fanout == null)
                {
                    _index = Open(_path);
                    if (Number(0) != 0xff744f63 || Number(4) != 2)
                        throw new GitException($"{_path} has an unknown format");
                    var bytes = new byte[256 * 4];
                    RandomAccess.Read(_index.SafeFileHandle, bytes, 8);
                    var fanout = new uint[256];
                    for (int i = 0; i < 256; i++)
                        fanout[i] = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(i * 4));
                    _fanout = fanout;
                }

                long names = 8 + 256 * 4, count = _fanout[255];
                long low = id[0] == 0 ? 0 : _fanout[id[0] - 1], high = _fanout[id[0]];
                while (low < high)
                {
                    long middle = (low + high) / 2;
                    ReadAt(names + middle * _hashSize, _hashSize);
                    int c = id.AsSpan().SequenceCompareTo(_buffer.AsSpan(0, _hashSize));
                    if (c < 0)
                        high = middle;
                    else if (c > 0)
                        low = middle + 1;
                    else
                    {
                        long offsets = names + count * (_hashSize + 4); // behind the names and the checksums
                        uint offset = Number(offsets + middle * 4);
                        if ((offset & 0x80000000) == 0)
                            return offset;
                        ReadAt(offsets + count * 4 + (offset & 0x7fffffff) * 8L, 8);
                        return BinaryPrimitives.ReadInt64BigEndian(_buffer);
                    }
                }
                return -1;
            }
        }
    }
}
