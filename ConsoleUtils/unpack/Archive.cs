using System.Diagnostics;
using DiscUtils;
using DiscUtils.Iso9660;
using DiscUtils.Udf;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.Xz;
using SharpCompress.Readers;

namespace unpack
{
    /// <summary>An archive of any format: SharpCompress reads most of them, DiscUtils disc images, the tar program of Windows the others (cab, ...).</summary>
    internal class Archive
    {
        /// <summary>Size and PackedSize are null if the format does not tell them.</summary>
        internal record Entry(string Name, bool IsDirectory, long? Size, long? PackedSize, DateTime? Modified, string LinkTarget);

        internal class ArchiveError : Exception
        {
            public ArchiveError(string message) : base(message) { }
        }

        readonly string _path;
        readonly ReaderOptions _options;
        readonly Action<Action<Entry, Action<Stream>>> _read;

        /// <summary>Only with entries that were read by the tar program, it also extracts them.</summary>
        readonly bool _external;

        public List<Entry> Entries { get; } = new();

        public Archive(string path, string password)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"Could not find the file \"{path}\".");
            _path = path;
            _options = ReaderOptions.ForFilePath with { Password = password };

            // these three have a directory, all others are read from the beginning to the end
            if (!IsDisc() && ArchiveFactory.IsArchive(path, out var type) && type is ArchiveType.Zip or ArchiveType.Rar or ArchiveType.SevenZip)
                _read = ReadArchive;
            else if (IsDisc())
                _read = ReadDisc;
            else if (SingleFile() != null)
                _read = ReadSingleFile;
            else
                _read = ReadStream;

            try
            {
                Translate(password, () => _read((entry, _) => Entries.Add(entry)));
                // a file that begins with zeros looks like an empty tar
                _external = _read == ReadStream && Entries.Count == 0 && ReadWithTar();
            }
            catch (ArchiveError) when (_read == ReadStream)
            {
                Entries.Clear();
                if (!ReadWithTar())
                    throw;
                _external = true;
            }
        }

        // ---- reading --------------------------------------------------------------------------

        void ReadArchive(Action<Entry, Action<Stream>> handle)
        {
            using var archive = ArchiveFactory.OpenArchive(_path, _options);
            // the files of a solid archive are packed together, they can only be read in their order
            if (Entries.Count > 0 && (archive.IsSolid || archive.Type == ArchiveType.SevenZip))
            {
                using var reader = archive.ExtractAllEntries();
                Read(reader, handle);
                return;
            }
            foreach (var entry in archive.Entries)
                handle(Convert(entry), target =>
                {
                    using var source = entry.OpenEntryStream();
                    source.CopyTo(target);
                });
        }

        void ReadStream(Action<Entry, Action<Stream>> handle)
        {
            using var reader = ReaderFactory.OpenReader(_path, _options);
            Read(reader, handle);
        }

        void Read(IReader reader, Action<Entry, Action<Stream>> handle)
        {
            while (reader.MoveToNextEntry())
                handle(Convert(reader.Entry), reader.WriteEntryTo);
        }

        Entry Convert(IEntry entry)
        {
            string name = string.IsNullOrEmpty(entry.Key) ? Path.GetFileNameWithoutExtension(_path) : entry.Key; // a .gz without a name
            return new Entry(name, entry.IsDirectory, entry.Size > 0 || entry.CompressedSize == 0 ? entry.Size : null, entry.CompressedSize > 0 ? entry.CompressedSize : null, entry.LastModifiedTime, entry.LinkTarget);
        }

        // ---- disc images ----------------------------------------------------------------------

        /// <summary>The descriptors begin behind 32 KB: CD001 is ISO 9660, BEA01 is UDF.</summary>
        bool IsDisc()
        {
            byte[] name = new byte[5];
            using var file = File.OpenRead(_path);
            if (file.Length < 0x8800)
                return false;
            file.Position = 0x8001;
            file.ReadExactly(name);
            return name.AsSpan().SequenceEqual("CD001"u8) || name.AsSpan().SequenceEqual("BEA01"u8);
        }

        void ReadDisc(Action<Entry, Action<Stream>> handle)
        {
            using var file = File.OpenRead(_path);
            // discs of Windows have both, but only a note in the ISO 9660 part
            using DiscFileSystem disc = UdfReader.Detect(file) ? new UdfReader(file) : new CDReader(file, true);
            ReadDirectory("");

            void ReadDirectory(string directory)
            {
                foreach (string path in disc.GetFileSystemEntries(directory).Order(StringComparer.Ordinal))
                {
                    string name = Utf8Name(path.Trim('\\', '/'));
                    if (disc.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    {
                        handle(new Entry(name, false, null, null, null, "another file"), _ => { });
                        continue;
                    }
                    bool isDirectory = disc.DirectoryExists(path);
                    handle(new Entry(name, isDirectory, isDirectory ? null : disc.GetFileLength(path), null, disc.GetLastWriteTime(path), null), target =>
                    {
                        using var source = disc.OpenFile(path, FileMode.Open, FileAccess.Read);
                        source.CopyTo(target);
                    });
                    if (isDirectory)
                        ReadDirectory(path);
                }
            }
        }

        /// <summary>Discs made on Linux have names in UTF-8, the library reads each byte as a character.</summary>
        static string Utf8Name(string name)
        {
            if (!name.Any(c => c > 127) || name.Any(c => c > 255))
                return name;
            try { return new System.Text.UTF8Encoding(false, true).GetString(System.Text.Encoding.Latin1.GetBytes(name)); }
            catch (System.Text.DecoderFallbackException) { return name; }
        }

        // ---- a single packed file without a name ----------------------------------------------

        Func<Stream, Stream> SingleFile()
        {
            byte[] start = new byte[6];
            using (var file = File.OpenRead(_path))
                file.ReadAtLeast(start, start.Length, false);
            Func<Stream, Stream> open = start switch
            {
                [(byte)'B', (byte)'Z', (byte)'h', ..] => s => BZip2Stream.Create(s, SharpCompress.Compressors.CompressionMode.Decompress, true, false),
                [0xfd, (byte)'7', (byte)'z', (byte)'X', (byte)'Z', 0] => s => new XZStream(s),
                [0x28, 0xb5, 0x2f, 0xfd, ..] => s => new SharpCompress.Compressors.ZStandard.DecompressionStream(s),
                _ => null
            };
            return open != null && !IsTar(open) ? open : null;
        }

        bool IsTar(Func<Stream, Stream> open)
        {
            byte[] block = new byte[512];
            try
            {
                using var file = File.OpenRead(_path);
                using var stream = open(file);
                return stream.ReadAtLeast(block, block.Length, false) == block.Length && block.AsSpan(257, 5).SequenceEqual("ustar"u8);
            }
            catch (SharpCompressException) { return false; }
        }

        void ReadSingleFile(Action<Entry, Action<Stream>> handle) =>
            handle(new Entry(Path.GetFileNameWithoutExtension(_path), false, null, new FileInfo(_path).Length, File.GetLastWriteTime(_path), null), target =>
            {
                using var file = File.OpenRead(_path);
                using var stream = SingleFile()(file);
                stream.CopyTo(target);
            });

        // ---- extracting -----------------------------------------------------------------------

        /// <summary>Calls extracted for each entry, with a remark if it was left out.</summary>
        public void Extract(string directory, bool overwrite, Action<Entry, string> extracted)
        {
            directory = Path.GetFullPath(directory);
            // check everything before the first file is written
            foreach (var entry in Entries)
                SafePath.Below(directory, entry.Name);

            if (_external)
            {
                Directory.CreateDirectory(directory);
                var present = overwrite ? new HashSet<Entry>() : Entries.Where(e => !e.IsDirectory && File.Exists(SafePath.Below(directory, e.Name))).ToHashSet();
                var (exitCode, _, error) = Tar(overwrite ? "-xf" : "-xkf", _path, "-C", directory);
                if (exitCode != 0)
                    throw new ArchiveError(error.Trim());
                foreach (var entry in Entries)
                    extracted(entry, present.Contains(entry) ? "exists" : null);
                return;
            }

            Translate(_options.Password, () => _read((entry, write) =>
            {
                string path = SafePath.Below(directory, entry.Name);
                if (entry.IsDirectory)
                    Directory.CreateDirectory(path);
                else if (!string.IsNullOrEmpty(entry.LinkTarget))
                {
                    extracted(entry, $"link to {entry.LinkTarget}, left out"); // it could lead out of the target directory
                    return;
                }
                else if (File.Exists(path) && !overwrite)
                {
                    extracted(entry, "exists");
                    return;
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string fresh = path + ".unpack-" + Environment.ProcessId; // a broken archive must not leave half a file
                    try
                    {
                        using (var target = File.Create(fresh))
                            write(target);
                        if (entry.Modified is { Year: > 1601 } modified)
                            File.SetLastWriteTime(fresh, modified);
                        File.Move(fresh, path, true);
                    }
                    catch
                    {
                        File.Delete(fresh);
                        throw;
                    }
                }
                extracted(entry, null);
            }));
        }

        /// <summary>Messages of the library that a user understands.</summary>
        static void Translate(string password, Action action)
        {
            try { action(); }
            catch (Exception e) when (e is CryptographicException || e is not (IOException or UnauthorizedAccessException) && e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArchiveError(password == null ? "The archive is encrypted, use --password." : "The password is wrong.");
            }
            catch (Exception e) when (e is SharpCompressException or InvalidOperationException or NotSupportedException or IndexOutOfRangeException or ArgumentException or OverflowException)
            {
                throw new ArchiveError(password != null ? "The password is wrong or the archive is damaged." : "The archive is damaged or its format is not supported: " + e.Message);
            }
        }

        // ---- the tar program: part of Windows since 2018, knows cab, cpio, xar, lzh, ... ------

        bool ReadWithTar()
        {
            var (exitCode, output, _) = Tar("-tf", _path);
            if (exitCode != 0)
                return false;
            foreach (string line in output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && l is not ("." or "./")))
                Entries.Add(new Entry(line.TrimEnd('/'), line.EndsWith('/'), null, null, null, null));
            return Entries.Count > 0;
        }

        static (int ExitCode, string Output, string Error) Tar(params string[] args)
        {
            string program = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "tar.exe") : "/usr/bin/bsdtar";
            if (!File.Exists(program))
                return (-1, "", "");
            using var process = Process.Start(new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true });
            process.StandardInput.Close();
            var error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output, error.Result);
        }
    }
}
