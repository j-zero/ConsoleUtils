using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Pastel;

namespace lognote
{
    /// <summary>A log book: notes and screenshots with their time, sorted by topics, and a document of them at the end.</summary>
    internal static class Program
    {
        const string Color1 = "bright-yellow", Color2 = "default";

        static int Main(string[] args) => ConsoleHelper.Run(() => MainCore(args));

        static int MainCore(string[] args)
        {
            var given = new List<(string Name, string Value)>();
            string topic = null;
            bool onlyText = false, useSettings = true;
            int at = 0;
            for (; at < args.Length && args[at].StartsWith('-') && args[at] != "-" && !onlyText; at++)
            {
                string option = args[at];
                string Value() => at + 1 < args.Length ? args[++at] : throw new ArgumentException($"{option} needs a value.");
                switch (option)
                {
                    case "-h" or "--help": ShowHelp(); return 0;
                    case "-t" or "--topic": topic = Value(); break;
                    case "-f" or "--folder": given.Add(("folder", Value())); break;
                    case "--theme" or "--author" or "--language": given.Add((option.Substring(2), Value())); break;
                    case "--no-rc": useSettings = false; break;
                    case "--": onlyText = true; break;
                    default: throw new ArgumentException($"Unknown option {option}, see log --help. To save it as a note: log -- {option} ...");
                }
            }
            var settings = new Settings();
            if (useSettings)
                settings.Load(Settings.DefaultPath);
            given.ForEach(s => settings.Set(s.Name, s.Value));

            Console.OutputEncoding = new UTF8Encoding(false);
            var store = new Store(settings.Folder);
            var words = args.Skip(at).ToList();
            if (!onlyText && words.Count > 0 && words[0].StartsWith('#') && !words[0].StartsWith("##")) // log "#topic text"
            {
                string[] parts = words[0].Split((char[])null, 2);
                topic = parts[0];
                words.RemoveAt(0);
                if (parts.Length > 1) (onlyText, words) = (true, words.Prepend(parts[1]).ToList());
            }
            topic = topic == null ? store.LastTopic : store.TopicName(topic);
            var commands = new Commands(store, settings, topic, ClipboardContent.Read);

            if (words.Count == 0)
            {
                if (ConsoleHelper.IsInteractive)
                {
                    ShowLogo();
                    return new Shell(store, settings, topic, ClipboardContent.Read).Run();
                }
                words.Add("-");
            }
            if (!onlyText && words[0] == "view")
            {
                if (!ConsoleHelper.IsInteractive)
                    throw new InvalidOperationException("view needs a console, use cat here.");
                FullScreen.Run(new View(store, new ScreenTheme(settings.Theme), topic, ClipboardContent.Read) { More = Keys.More }, new object());
                return 0;
            }
            if (!onlyText && Commands.IsArgument(words[0]))
                return commands.Run(words[0], new Words(words.Skip(1)));

            string text = string.Join(" ", words.Where((w, i) => w != "-" || i < words.Count - 1));
            if (words[^1] == "-") // the output of another program
            {
                using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
                string piped = AnsiText.Strip(reader.ReadToEnd());
                if (piped.Trim() == "")
                    throw new ArgumentException("There is nothing to save.");
                text += Keys.AsBlock(piped, text);
            }
            commands.SaveNote(topic, null, text);
            return 0;
        }

        static void ShowLogo()
        {
            Console.WriteLine(@"█    ████▄   ▄▀     ▄   ████▄    ▄▄▄▄▀ ▄███▄   ".Pastel("yellow"));
            Console.WriteLine(@"█    █   █ ▄▀        █  █   █ ▀▀▀ █    █▀   ▀  ".Pastel("bright-yellow"));
            Console.WriteLine(@"█    █   █ █ ▀▄  ██   █ █   █     █    ██▄▄    ".Pastel("bright-yellow"));
            Console.WriteLine(@"███▄ ▀████ █   █ █ █  █ ▀████    █     █▄   ▄▀ ".Pastel("bright-yellow"));
            Console.WriteLine(@"    ▀       ███  █  █ █         ▀      ▀███▀   ".Pastel("default"));
            Console.WriteLine(@"                 █   ██  ".Pastel("default") + ConsoleHelper.GetVersionString(Color2, Color2));
        }

        static void ShowHelp()
        {
            Console.WriteLine($"{"log".Pastel(Color1)} is part of {ConsoleHelper.GetVersionString(Color2, Color2)}");
            Console.WriteLine();
            Console.WriteLine("A log book for your work: write or paste texts and screenshots, they are saved with their time.");
            Console.WriteLine("At the end it makes a document of them.");
            Console.WriteLine();
            foreach (var (usage, text) in new[]
            {
                ("log", "the shell, :help shows its commands"),
                ("log <text>", "save a note in the last topic"),
                ("log -t <topic> <text>", "save it in this topic"),
                ("<command> | log [text] -", "save the output of a program"),
                ("log <command> ...", "one command of the shell:")
            })
                Console.WriteLine($"  {usage.PadRight(32).Pastel(Color1)} {text}");
            Console.WriteLine();
            foreach (var (name, arguments, text) in Commands.All.Where(c => c.Text != "" && Commands.IsArgument(c.Name)))
                Console.WriteLine($"  {name.Pastel(Color1)}{(" " + (name is "done" or "edit" or "delete" or "move" ? arguments.Replace("[number]", "<number>") : arguments)).PadRight(32 - name.Length).Pastel(ColorTheme.DarkText)} {text}");
            Console.WriteLine();
            foreach (var (option, text) in new[]
            {
                ("-t, --topic <name>", "the topic, instead of the last one of the shell"),
                ("-f, --folder <path>", "the folder of the notes, instead of LogNote in your documents"),
                ("--author, --language <en|de>", "for the document"),
                ("--theme <monokai|terminal>", "colors of the full screen"),
                ("--no-rc", "do not read ~/.logrc, which has lines like: author = me"),
                ("--", "everything behind it is text, also if it looks like a command"),
                ("-h, --help", "show this help")
            })
                Console.WriteLine($"  {option.PadRight(32).Pastel(Color1)} {text}");
        }
    }
}
