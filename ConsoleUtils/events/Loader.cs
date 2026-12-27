using System;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace events
{
    internal class Loader
    {
        static int Main(string[] args) => ConsoleHelper.Run(() => { events.MainCore(args); return 0; });
    }
}
