using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Pastel;

namespace tulpn
{
    internal class Program
    {
        static int Main(string[] args) => ConsoleHelper.Run(() => { MainCore(args); return 0; });

        static void MainCore(string[] args)
        {
            var commandLines = new Dictionary<int, string>(); // a program often listens on several ports
            foreach (var (address, port, pid) in TCPTable.GetListeners())
            {
                if (!commandLines.TryGetValue(pid, out string cmdline))
                    commandLines[pid] = cmdline = GetCommandLine(pid);

                Console.WriteLine($"{address.Pastel(ColorTheme.Default1)}{":".Pastel(ColorTheme.Default2)}{port.ToString().Pastel(ColorTheme.Default1)}");
                if (cmdline != null)
                    Console.WriteLine(cmdline.Pastel(ColorTheme.Comment));
            }

            windows.core.ConsoleWindow.PauseIfStartedFromExplorer();
        }

        public static string GetCommandLine(int pid)
        {
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId = " + pid.ToString()))
            using (ManagementObjectCollection objects = searcher.Get())
            {
                return objects.Cast<ManagementBaseObject>().SingleOrDefault()?["CommandLine"]?.ToString();
            }
        }


    }
}
