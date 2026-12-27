using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace path
{
    internal class Program
    {
        [STAThreadAttribute]
        static void Main(string[] args)
        {
            var path = "";
            if (args.Length > 0)
            {
                var f = string.Join(" ", args); // a path with spaces works with and without quotes
                if (File.Exists(f) || Directory.Exists(f))
                    path = Path.GetFullPath(f);
                else
                {
                    Console.Error.WriteLine($"Not found: {f}");
                    Environment.Exit(1);
                }
            }
            else
                path = Environment.CurrentDirectory;
            
            Console.WriteLine(path);
            Clipboard.SetText(path);
        }


    }
}
