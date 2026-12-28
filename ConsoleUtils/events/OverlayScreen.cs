using System;
using System.Threading;

namespace events
{
    /// <summary>Shows the overlay in the second screen of the terminal, so the events before stay as they are.</summary>
    internal static class OverlayScreen
    {
        const string Enter = "\u001b[?1049h\u001b[?25l\u001b[?7l", Leave = "\u001b[0m\u001b[?7h\u001b[?25h\u001b[?1049l";
        const int RefreshMs = 200; // for new events and another size of the window

        static int active;

        /// <summary>Runs until the overlay is closed.</summary>
        /// <param name="gate">Is held while the events are read.</param>
        public static void Run(Overlay overlay, object gate)
        {
            AppDomain.CurrentDomain.ProcessExit += OnExit; // also Ctrl+C
            active = 1;
            Console.Out.Write(Enter);
            try
            {
                var canvas = new Canvas();
                while (!overlay.Closed)
                {
                    canvas.Resize(ConsoleHelper.Width, ConsoleHelper.Height);
                    lock (gate)
                        overlay.Render(canvas);
                    string update = canvas.Update();
                    if (update.Length > 0)
                        Console.Out.Write("\u001b[?2026h" + update + "\u001b[?2026l"); // the terminal shows it at once
                    Console.Out.Flush();

                    for (int waited = 0; !Console.KeyAvailable && waited < RefreshMs; waited += 10)
                        Thread.Sleep(10);
                    while (Console.KeyAvailable && !overlay.Closed)
                        overlay.Handle(Console.ReadKey(true));
                }
            }
            finally
            {
                Restore();
                AppDomain.CurrentDomain.ProcessExit -= OnExit;
            }
        }

        static void OnExit(object sender, EventArgs e) => Restore();

        static void Restore()
        {
            if (Interlocked.Exchange(ref active, 0) == 1)
            {
                Console.Out.Write(Leave);
                Console.Out.Flush();
            }
        }
    }
}
