using System;
using System.Collections.Generic;
using System.IO;
using Pastel;

namespace ed
{
    internal class Program
    {
        static int from = 0;
        static int current_last_line = 0;

        static string[] lines = new string[0];

        static void lineChanger(string newText, string fileName, int line_to_edit)
        {
            string[] arrLine = File.ReadAllLines(fileName);
            arrLine[line_to_edit - 1] = newText;
            File.WriteAllLines(fileName, arrLine);
        }

        static void Main(string[] args)
        {
            if (args.Length == 0)
            {
                ConsoleHelper.WriteError("Usage: ed <file>");
                Environment.Exit(1);
            }
            if (!File.Exists(args[0]))
            {
                ConsoleHelper.WriteError($"File \"{args[0]}\" not found.");
                Environment.Exit(1);
            }
            if (!ConsoleHelper.IsInteractive)
            {
                ConsoleHelper.WriteError("ed needs a console, it cannot read keys or draw when the input or output is redirected.");
                Environment.Exit(1);
            }

            ConsoleHelper.TrySetCursorVisible(false);

            var file_name = args[0];
            lines = File.ReadAllLines(file_name); // ugly

            PrintLines();
            while (ParseKey())
            {

            }
            Console.ResetColor();
            Console.WriteLine();
            ConsoleHelper.TrySetCursorVisible(true);
        }

        static bool ParseKey()
        {

            ConsoleKeyInfo cki;
            cki = Console.ReadKey(true);
            int page = ConsoleHelper.Height - 1;
            switch (cki.Key)
            {
                case ConsoleKey.DownArrow: from++; break;
                case ConsoleKey.UpArrow: from--; break;
                case ConsoleKey.PageDown:
                case ConsoleKey.Spacebar: from = Math.Max(from + 1, current_last_line - 1); break;
                case ConsoleKey.PageUp: from -= Math.Max(1, page / 2); break;
                case ConsoleKey.Home: from = 0; break;
                case ConsoleKey.End: from = lines.Length; break;
                case ConsoleKey.Q: return false;
                default: return true;
            }
            PrintLines();
            return true;
        }

        /// <summary>The first line of the last page, long lines need several rows.</summary>
        static int LastPage(int padding)
        {
            int rows = 0;
            int line = lines.Length;
            while (line > 0)
            {
                rows += GetSplittedText(lines[line - 1], padding, 1).Length;
                if (rows > ConsoleHelper.Height - 1)
                    break;
                line--;
            }
            return Math.Min(line, Math.Max(0, lines.Length - 1));
        }

        static void PrintLines()
        {
            Console.SetCursorPosition(0, 0);

            int rows = ConsoleHelper.Height - 1; // the last row is the status line
            int numberLength = lines.Length.ToString().Length + 1;
            from = Math.Max(0, Math.Min(from, LastPage(numberLength + 2)));
            current_last_line = from;

            int row = 0;
            for (int i = from; i < lines.Length && row < rows; i++)
            {
                var parts = GetSplittedText(lines[i], numberLength + 2, 1);
                for (int j = 0; j < parts.Length && row < rows; j++, row++)
                {
                    string number = (j == 0 ? (i + 1).ToString() : "").PadLeft(numberLength).Pastel(ColorTheme.Default1);
                    Console.Write(number + "│ ".Pastel(ColorTheme.DarkText));
                    Console.Write(parts[j].PadRight(ConsoleHelper.Width - numberLength - 2).Pastel(ColorTheme.Text));
                }
                current_last_line = i + 1;
            }

            for (; row < rows; row++)
                Console.Write("".PadRight(ConsoleHelper.Width));

            Console.SetCursorPosition(0, rows);
            Console.Write(":".PadRight(ConsoleHelper.Width - 1, ' ').PastelBg(ColorTheme.Default1));
            ConsoleHelper.TrySetCursorVisible(false);
        }

        static string[] GetSplittedText(string input, int padding_left = 4, int padding_right = 1)
        {
            int max_length = Math.Max(1, ConsoleHelper.Width - padding_left - padding_right);
            input = input.Replace("\t", "    ");
            List<string> r = new List<string>();
            for (int i = 0; i == 0 || i < input.Length; i += max_length)
                r.Add(input.Substring(i, Math.Min(max_length, input.Length - i)));
            return r.ToArray();
        }

        void ramedit()
        {
            int line_to_edit = 2; // Warning: 1-based indexing!
            string sourceFile = "source.txt";
            string destinationFile = "target.txt";

            // Read the appropriate line from the file.
            string lineToWrite = null;
            using (StreamReader reader = new StreamReader(sourceFile))
            {
                for (int i = 1; i <= line_to_edit; ++i)
                    lineToWrite = reader.ReadLine();
            }

            if (lineToWrite == null)
                throw new InvalidDataException("Line does not exist in " + sourceFile);

            // Read the old file.
            string[] lines = File.ReadAllLines(destinationFile);

            // Write the new file over the old file.
            using (StreamWriter writer = new StreamWriter(destinationFile))
            {
                for (int currentLine = 1; currentLine <= lines.Length; ++currentLine)
                {
                    if (currentLine == line_to_edit)
                    {
                        writer.WriteLine(lineToWrite);
                    }
                    else
                    {
                        writer.WriteLine(lines[currentLine - 1]);
                    }
                }
            }
        }
        void streamEdit()
        {
            int line_to_edit = 2;
            string sourceFile = "source.txt";
            string destinationFile = "target.txt";
            string tempFile = "target2.txt";

            // Read the appropriate line from the file.
            string lineToWrite = null;
            using (StreamReader reader = new StreamReader(sourceFile))
            {
                for (int i = 1; i <= line_to_edit; ++i)
                    lineToWrite = reader.ReadLine();
            }

            if (lineToWrite == null)
                throw new InvalidDataException("Line does not exist in " + sourceFile);

            // Read from the target file and write to a new file.
            int line_number = 1;
            string line = null;
            using (StreamReader reader = new StreamReader(destinationFile))
            using (StreamWriter writer = new StreamWriter(tempFile))
            {
                while ((line = reader.ReadLine()) != null)
                {
                    if (line_number == line_to_edit)
                    {
                        writer.WriteLine(lineToWrite);
                    }
                    else
                    {
                        writer.WriteLine(line);
                    }
                    line_number++;
                }
            }

            // TODO: Delete the old file and replace it with the new file here.
        }
    }
}
