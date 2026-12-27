using System;
using System.Collections.Generic;
using System.IO;
using Git;
using Pastel;

namespace list
{
    /// <summary>The columns for git, in the letters and colors of eza.</summary>
    internal static class GitView
    {
        static readonly HashSet<string> failed = new();

        // a damaged repository or an unknown format is one message, and the list goes on
        static T Try<T>(string path, T otherwise, Func<T> read)
        {
            try { return read(); }
            catch (Exception ex)
            {
                if (failed.Add(ex.Message))
                {
                    Console.Out.Flush();
                    ConsoleHelper.WriteError($"git: {path}: {ex.Message}");
                }
                return otherwise;
            }
        }

        static GitRepository Find(FilesystemEntryInfo e)
        {
            if (e.IsShare || e.FullPath == null)
                return null;
            return Try(e.FullPath, null, () => GitRepository.Find(Path.GetDirectoryName(e.FullPath)) ?? (e.IsDirectory ? GitRepository.Open(e.FullPath) : null));
        }

        /// <summary>True if any of the entries belongs to a repository. Whole directories are compared at once.</summary>
        public static bool HasRepository(List<ListItem> items)
        {
            bool found = false;
            string last = null;
            foreach (var item in items)
            {
                var repository = Find(item.Entry);
                if (repository == null)
                    continue;
                found = true;
                string directory = Path.GetDirectoryName(item.Entry.FullPath);
                if (item.Path == null && directory != last) // the content of a directory, not single files
                {
                    Try(directory, false, () => { repository.Prepare(directory); return true; });
                    last = directory;
                }
            }
            return found;
        }

        public static string Status(FilesystemEntryInfo e)
        {
            var repository = Find(e);
            string status = repository == null ? "--" : Try(e.FullPath, "??", () => repository.Status(e.FullPath, e.IsDirectory && e.SymbolicTarget == null));
            return Letter(status[0]) + Letter(status[1]);
        }

        static string Letter(char state)
        {
            string color = state switch
            {
                'N' => "green",
                'M' => "blue",
                'D' or 'U' or '?' => "red",
                'R' => "yellow",
                'T' => "magenta",
                _ => ColorTheme.DarkText,
            };
            return state.ToString().Pastel(color);
        }

        public static string Repository(FilesystemEntryInfo e, bool withStatus)
        {
            string none = "-".Pastel(ColorTheme.DarkText);
            var repository = e.IsDirectory && !e.IsShare ? Try(e.FullPath, null, () => GitRepository.Open(e.FullPath)) : null;
            if (repository == null)
                return withStatus ? none + " " + none : none;

            string branch = repository.Branch;
            branch = branch.Pastel(branch == "main" || branch == "master" ? "green" : "yellow");
            if (!withStatus)
                return branch;
            char state = Try(e.FullPath, '~', () => repository.IsDirty() ? '+' : '|');
            return state.ToString().Pastel(state == '|' ? "green" : state == '+' ? "bold yellow" : "red") + " " + branch;
        }

        public static bool IsIgnored(FileSystemInfo info)
        {
            return Try(info.FullName, false, () => GitRepository.Find(Path.GetDirectoryName(info.FullName))
                ?.IsIgnored(info.FullName, info is DirectoryInfo && (info.Attributes & FileAttributes.ReparsePoint) == 0) ?? false);
        }
    }
}
