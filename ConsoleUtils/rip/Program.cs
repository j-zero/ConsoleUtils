using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;

namespace trash
{
    internal class Program
    {
        static int Main(string[] args)
        {
            if (args.Length == 0 || args.Any(a => a is "-h" or "--help" or "/?"))
            {
                Console.WriteLine("Usage: rip <file|directory|wildcard> [...]");
                Console.WriteLine();
                Console.WriteLine("Moves files and directories to the recycle bin instead of deleting them.");
                Console.WriteLine("Wildcards (*, ?) are expanded by rip. Exit code 1 if something was not found or could not be moved.");
                return args.Length == 0 ? 1 : 0;
            }

            bool quiet = args.Contains("-q") || args.Contains("--quiet");
            var patterns = args.Where(a => a != "-q" && a != "--quiet").ToArray();

            int recycled = 0, failed = 0;
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string pattern in patterns)
            {
                // the same file given twice is moved once
                if (!pattern.Contains('*') && !pattern.Contains('?') && done.Contains(SafeFullPath(pattern)))
                    continue;

                StringCollection files;
                try
                {
                    files = FileAndDirectoryFilter.Get(new[] { pattern },
                        FileAndDirectoryFilter.FileAndDirectoryMode.Directories | FileAndDirectoryFilter.FileAndDirectoryMode.Files);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Console.Error.WriteLine($"{pattern}: {ex.Message}");
                    failed++;
                    continue;
                }

                if (files.Count == 0)
                {
                    Console.Error.WriteLine($"\"{pattern}\" not found.");
                    failed++;
                    continue;
                }

                foreach (string file in files)
                {
                    if (!done.Add(System.IO.Path.GetFullPath(file)))
                        continue; // given twice or matched by two patterns

                    if (ContainsCurrentDirectory(file))
                    {
                        failed++;
                        Console.Error.WriteLine($"refused, the current directory is in it: {file}");
                        continue;
                    }

                    if (Recycle(file))
                    {
                        recycled++;
                        if (!quiet)
                            Console.WriteLine($"recycled: {file}");
                    }
                    else
                    {
                        failed++;
                        Console.Error.WriteLine($"could not recycle: {file}");
                    }
                }
            }

            if (!quiet && recycled > 1)
                Console.WriteLine($"{recycled} entries recycled.");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>Moves to the recycle bin. Windows asks if something is too big for it and would be deleted for good.</summary>
        static bool Recycle(string path)
        {
            return FileOperationAPIWrapper.Recylce(path, FileOperationAPIWrapper.FileOperationFlags.FOF_SILENT
                    | FileOperationAPIWrapper.FileOperationFlags.FOF_NOCONFIRMATION
                    | FileOperationAPIWrapper.FileOperationFlags.FOF_WANTNUKEWARNING)
                && !System.IO.File.Exists(path) && !System.IO.Directory.Exists(path);
        }

        /// <summary>True for ".", ".." and every other directory above.</summary>
        static bool ContainsCurrentDirectory(string path)
        {
            string full = System.IO.Path.GetFullPath(path).TrimEnd('\\') + "\\";
            return (Environment.CurrentDirectory.TrimEnd('\\') + "\\").StartsWith(full, StringComparison.OrdinalIgnoreCase);
        }

        static string SafeFullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            try { return System.IO.Path.GetFullPath(path); }
            catch (ArgumentException) { return path; }
        }
    }
}
