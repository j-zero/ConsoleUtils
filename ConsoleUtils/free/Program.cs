using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace free
{
    internal class Program
    {
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetPhysicallyInstalledSystemMemory(out long TotalMemoryInKilobytes);

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        /// <summary>The load of all processors in percent, measured for half a second.</summary>
        static double GetCpuLoad()
        {
            if (!GetSystemTimes(out long idle, out long kernel, out long user))
                throw new Win32Exception();
            System.Threading.Thread.Sleep(500);
            if (!GetSystemTimes(out long idle2, out long kernel2, out long user2))
                throw new Win32Exception();
            long all = kernel2 - kernel + user2 - user; // the time of the kernel contains the idle time
            return all <= 0 ? 0 : Math.Clamp(100.0 * (all - (idle2 - idle)) / all, 0, 100);
        }


        static int Main(string[] args) => ConsoleHelper.Run(() => { MainCore(args); return 0; });

        static void MainCore(string[] args)
        {
            // not with performance counters: they are missing on some systems
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (!GlobalMemoryStatusEx(ref memory))
                throw new Win32Exception();
            // virtual machines often do not know what is installed
            long installedRam = GetPhysicallyInstalledSystemMemory(out long memKb) && memKb > 0 ? memKb / 1024 : (long)(memory.TotalPhysical >> 20);
            long availableRam = (long)(memory.AvailablePhysical >> 20);
            Console.WriteLine($"CPU Usage:\t{GetCpuLoad():0.#}%");
            Console.WriteLine($"RAM Usage:\t{installedRam - availableRam}/{installedRam}MB, {availableRam}MB free");
            Console.WriteLine("Drive Usage:");
            DriveInfo[] drives = DriveInfo.GetDrives();
            foreach (DriveInfo drive in drives)
            {
                if (drive.IsReady) {

                    //ObjectDumper.Dump(drive);



                    double percentFree = 100 * (double)drive.TotalFreeSpace / drive.TotalSize;

                    string driveReadableFree = CalculateHumanReadableSize(drive.TotalFreeSpace);
                    string driveReadableTotalSize = CalculateHumanReadableSize(drive.TotalSize);
                    

                    Console.WriteLine($"\t{drive.Name} ({drive.DriveType}):\t {driveReadableFree}/{driveReadableTotalSize}\t({String.Format("{0:0.00}", percentFree)}%) free");

                    //Console.Write(drive.AvailableFreeSpace);
                    //Console.WriteLine(drive.TotalSize);
                }
            }
        }

        // based on https://stackoverflow.com/a/14488941
        private void _CalculateHumanReadableSize(Int64 value, out string _humanReadbleSize,out string _humanReadbleSizeSuffix, int factor = 1024, int decimalPlaces = 1)
        {
            if (decimalPlaces < 0) { throw new ArgumentOutOfRangeException("decimalPlaces"); }
            //if (value < 0) { return "-" + CalculateHumanReadableSize(-value, decimalPlaces); }
            if (value == 0)
            {
                _humanReadbleSize = "0";
                _humanReadbleSizeSuffix = "";
                return;
            }

            // mag is 0 for bytes, 1 for KB, 2, for MB, etc.
            int mag = (int)Math.Log(value, factor);

            // 1L << (mag * 10) == 2 ^ (10 * mag) 
            // [i.e. the number of bytes in the unit corresponding to mag]
            decimal adjustedSize = (decimal)value / (1L << (mag * 10));

            // make adjustment when the value is large enough that
            // it would round up to 1000 or more
            if (Math.Round(adjustedSize, decimalPlaces) >= 1000)
            {
                mag += 1;
                adjustedSize /= factor;
            }

            _humanReadbleSize = string.Format("{0:n" + decimalPlaces + "}", adjustedSize);
            _humanReadbleSizeSuffix = SizeSuffixes[mag];
            /*
            return string.Format("{0:n" + decimalPlaces + "} {1}",
                adjustedSize,
                SizeSuffixes[mag]);
            */
        }

        private static string CalculateHumanReadableSize(Int64 value, int factor = 1024, int decimalPlaces = 1)
        {
            string _humanReadbleSize, _humanReadbleSizeSuffix = string.Empty;

            if (decimalPlaces < 0) { throw new ArgumentOutOfRangeException("decimalPlaces"); }
            //if (value < 0) { return "-" + CalculateHumanReadableSize(-value, decimalPlaces); }
            if (value == 0)
            {
                _humanReadbleSize = "0";
                _humanReadbleSizeSuffix = "";
                return "0";
            }

            // mag is 0 for bytes, 1 for KB, 2, for MB, etc.
            int mag = (int)Math.Log(value, factor);

            // 1L << (mag * 10) == 2 ^ (10 * mag) 
            // [i.e. the number of bytes in the unit corresponding to mag]
            decimal adjustedSize = (decimal)value / (1L << (mag * 10));

            // make adjustment when the value is large enough that
            // it would round up to 1000 or more
            if (Math.Round(adjustedSize, decimalPlaces) >= 1000)
            {
                mag += 1;
                adjustedSize /= factor;
            }

            _humanReadbleSize = string.Format("{0:n" + decimalPlaces + "}", adjustedSize);
            _humanReadbleSizeSuffix = SizeSuffixes[mag];
            
            return string.Format("{0:n" + decimalPlaces + "}{1}",adjustedSize,SizeSuffixes[mag]);
            
        }



        private static readonly string[] SizeSuffixes = { "", "k", "M", "G", "T", "P", "E", "Z", "Y" };


    }
}
