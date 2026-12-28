using System;
using System.Threading;

/// <summary>Something that is drawn on the full screen and gets the keys.</summary>
public interface IScreenView
{
    bool Closed { get; }
    void Render(Canvas canvas);
    void Handle(ConsoleKeyInfo key);
    /// <summary>Something that needs the normal screen, for example a program that asks for a password. It is run once.</summary>
    Action TakeOutside() => null;
}

/// <summary>Shows a view in the second screen of the terminal, so everything before stays as it is.</summary>
public static class FullScreen
{
    const string Enter = "\u001b[?1049h\u001b[?25l\u001b[?7l", Leave = "\u001b[0m\u001b[?7h\u001b[?25h\u001b[?1049l";
    const int RefreshMs = 200; // for changes without a key and another size of the window

    static int active;

    /// <summary>Runs until the view is closed.</summary>
    /// <param name="gate">Is held while the view is drawn.</param>
    public static void Run(IScreenView view, object gate)
    {
        AppDomain.CurrentDomain.ProcessExit += OnExit; // also Ctrl+C
        try
        {
            var canvas = Start();
            while (!view.Closed)
            {
                canvas.Resize(ConsoleHelper.Width, ConsoleHelper.Height);
                lock (gate)
                    view.Render(canvas);
                string update = canvas.Update();
                if (update.Length > 0)
                    Console.Out.Write("\u001b[?2026h" + update + "\u001b[?2026l"); // the terminal shows it at once
                Console.Out.Flush();

                for (int waited = 0; !Console.KeyAvailable && waited < RefreshMs; waited += 10)
                    Thread.Sleep(10);
                while (Console.KeyAvailable && !view.Closed)
                {
                    view.Handle(Console.ReadKey(true));
                    if (view.TakeOutside() is { } action)
                    {
                        Restore();
                        action();
                        canvas = Start();
                    }
                }
            }
        }
        finally
        {
            Restore();
            AppDomain.CurrentDomain.ProcessExit -= OnExit;
        }
    }

    static Canvas Start()
    {
        active = 1;
        Console.Out.Write(Enter);
        return new Canvas();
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
