using System;
using System.Runtime.InteropServices;

public class FileOperationAPIWrapper
{
    /// <summary>
    /// Possible flags for the SHFileOperation method.
    /// </summary>
    [Flags]
    public enum FileOperationFlags : ushort
    {
        /// <summary>
        /// Do not show a dialog during the process
        /// </summary>
        FOF_SILENT = 0x0004,
        /// <summary>
        /// Do not ask the user to confirm selection
        /// </summary>
        FOF_NOCONFIRMATION = 0x0010,
        /// <summary>
        /// Delete the file to the recycle bin.  (Required flag to send a file to the bin
        /// </summary>
        FOF_ALLOWUNDO = 0x0040,
        /// <summary>
        /// Do not show the names of the files or folders that are being recycled.
        /// </summary>
        FOF_SIMPLEPROGRESS = 0x0100,
        /// <summary>
        /// Surpress errors, if any occur during the process.
        /// </summary>
        FOF_NOERRORUI = 0x0400,
        /// <summary>
        /// Warn if files are too big to fit in the recycle bin and will need
        /// to be deleted completely.
        /// </summary>
        FOF_WANTNUKEWARNING = 0x4000,
    }

    /// <summary>
    /// File Operation Function Type for SHFileOperation
    /// </summary>
    public enum FileOperationType : uint
    {
        /// <summary>
        /// Move the objects
        /// </summary>
        FO_MOVE = 0x0001,
        /// <summary>
        /// Copy the objects
        /// </summary>
        FO_COPY = 0x0002,
        /// <summary>
        /// Delete (or recycle) the objects
        /// </summary>
        FO_DELETE = 0x0003,
        /// <summary>
        /// Rename the object(s)
        /// </summary>
        FO_RENAME = 0x0004,
    }



    /// <summary>
    /// SHFILEOPSTRUCT for SHFileOperation from COM
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEOPSTRUCT
    {

        public IntPtr hwnd;
        [MarshalAs(UnmanagedType.U4)]
        public FileOperationType wFunc;
        public string pFrom;
        public string pTo;
        public FileOperationFlags fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    /// <summary>
    /// Send file to recycle bin
    /// </summary>
    /// <param name="path">Location of directory or file to recycle</param>
    /// <param name="flags">FileOperationFlags to add in addition to FOF_ALLOWUNDO</param>
    public static bool Recylce(string path, FileOperationFlags flags)
    {
        try
        {
            var fs = new SHFILEOPSTRUCT
            {
                wFunc = FileOperationType.FO_DELETE,
                pFrom = System.IO.Path.GetFullPath(path).TrimEnd('\\') + '\0' + '\0', // without a full path Windows ignores FOF_ALLOWUNDO
                fFlags = FileOperationFlags.FOF_ALLOWUNDO | flags
            };
            return SHFileOperation(ref fs) == 0 && !fs.fAnyOperationsAborted;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Send file to recycle bin.  Display dialog, display warning if files are too big to fit (FOF_WANTNUKEWARNING)
    /// </summary>
    /// <param name="path">Location of directory or file to recycle</param>
    public static bool Recylce(string path)
    {
        return Recylce(path, FileOperationFlags.FOF_NOCONFIRMATION | FileOperationFlags.FOF_WANTNUKEWARNING);
    }

    /// <summary>
    /// Send file silently to recycle bin.  Surpress dialog, surpress errors, delete if too large.
    /// </summary>
    /// <param name="path">Location of directory or file to recycle</param>
    public static bool SilentRecylce(string path)
    {
        return Recylce(path, FileOperationFlags.FOF_NOCONFIRMATION | FileOperationFlags.FOF_NOERRORUI | FileOperationFlags.FOF_SILENT);

    }

    private static bool deleteFile(string path, FileOperationFlags flags)
    {
        try
        {
            var fs = new SHFILEOPSTRUCT
            {
                wFunc = FileOperationType.FO_DELETE,
                pFrom = System.IO.Path.GetFullPath(path).TrimEnd('\\') + '\0' + '\0',
                fFlags = flags
            };
            return SHFileOperation(ref fs) == 0 && !fs.fAnyOperationsAborted;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool DeleteCompletelySilent(string path)
    {
        return deleteFile(path,
                          FileOperationFlags.FOF_NOCONFIRMATION | FileOperationFlags.FOF_NOERRORUI |
                          FileOperationFlags.FOF_SILENT);
    }

    /// <summary>
    /// Moves to the recycle bin, or deletes for good. Windows asks if something is too big for the recycle bin.
    /// </summary>
    /// <returns>True if the file or directory is really gone</returns>
    public static bool Remove(string path, bool permanently = false)
    {
        bool success = permanently
            ? DeleteCompletelySilent(path)
            : Recylce(path, FileOperationFlags.FOF_SILENT | FileOperationFlags.FOF_NOCONFIRMATION | FileOperationFlags.FOF_WANTNUKEWARNING);
        return success && !System.IO.File.Exists(path) && !System.IO.Directory.Exists(path);
    }

    /// <summary>
    /// True for the root of a drive, the current directory and every directory above it. They must not be removed.
    /// </summary>
    public static bool IsProtected(string path)
    {
        string full = System.IO.Path.GetFullPath(path).TrimEnd('\\') + "\\";
        string root = (System.IO.Path.GetPathRoot(full) ?? "").TrimEnd('\\') + "\\";
        return full.Equals(root, StringComparison.OrdinalIgnoreCase)
            || (Environment.CurrentDirectory.TrimEnd('\\') + "\\").StartsWith(full, StringComparison.OrdinalIgnoreCase);
    }
}
