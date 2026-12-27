using System.Diagnostics;

namespace windows.core
{
    /// <summary>The console window of a program that was started by double click or by dropping a file on it.</summary>
    public static class ConsoleWindow
    {
        /// <summary>True if the program was started from Explorer (the window closes at the end) or runs under a debugger.</summary>
        public static bool IsStartedFromExplorer()
        {
            if (Debugger.IsAttached)
                return true;
            // a program started from Explorer is alone in its new console, in a shell there is at least the shell, too;
            // this is much faster than looking up the parent process
            if (GetConsoleProcessList(new uint[1], 1) != 1)
                return false;
            try
            {
                using var parent = ParentProcessUtilities.GetParentProcess();
                return parent != null && parent.ProcessName.Contains("explorer", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false; // parent is gone or not accessible
            }
        }

        /// <summary>
        /// The console shows UTF-8. Faster than Console.OutputEncoding, and for programs that write to the output stream themselves.
        /// </summary>
        public static void UseUtf8()
        {
            const uint utf8 = 65001;
            if (GetConsoleOutputCP() != utf8)
                SetConsoleOutputCP(utf8);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetConsoleOutputCP();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern int SetConsoleOutputCP(uint codePage);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetConsoleProcessList(uint[] processIds, uint count);

        /// <summary>
        /// Waits for a key, but only if the window would disappear otherwise (started from Explorer) and a person can press a key.
        /// </summary>
        public static void PauseIfStartedFromExplorer(string message = "\nPress any key to exit.")
        {
            if (Console.IsInputRedirected || !IsStartedFromExplorer())
                return;
            Console.WriteLine(message);
            Console.ReadKey();
        }
    }
}
