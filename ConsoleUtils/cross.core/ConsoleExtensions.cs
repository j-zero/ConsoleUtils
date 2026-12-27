/* https://github.com/silkfire/Pastel
 * MIT License

Copyright (c) 2018 Gabriel Bider

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/

#if NET7_0_OR_GREATER
[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]
#endif
namespace Pastel
{

    using System;
    using System.Collections;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Runtime.InteropServices;


    /// <summary>
    /// Controls colored console output by <see langword="Pastel"/>.
    /// </summary>
#if NET7_0_OR_GREATER
    public static partial class ConsoleExtensions
#else
    public static class ConsoleExtensions
#endif
    {
        private const string Kernel32DllName = "kernel32";

        private const int STD_OUTPUT_HANDLE = -11;
        private const uint ENABLE_PROCESSED_OUTPUT = 0x0001;
        private const uint ENABLE_VIRTUAL_TERMINAL_PROCESSING = 0x0004;

#if NET7_0_OR_GREATER
        [LibraryImport(Kernel32DllName, EntryPoint = "GetConsoleMode")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

        [LibraryImport(Kernel32DllName, EntryPoint = "SetConsoleMode")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetConsoleMode(nint hConsoleHandle, uint dwMode);

        [LibraryImport(Kernel32DllName, EntryPoint = "GetStdHandle", SetLastError = true)]
        private static partial nint GetStdHandle(int nStdHandle);
#else
        [DllImport(Kernel32DllName)]
        private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

        [DllImport(Kernel32DllName)]
        private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

        [DllImport(Kernel32DllName, SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);
#endif


        private static bool _enabled;

        /// <summary>True if Pastel writes colors.</summary>
        public static bool Enabled => _enabled;

        // The colors are the 16 colors of the terminal, so that the output follows the color theme of the user.
        // Real RGB values are only for things that are a color themselves (the pixels of an image, a color sample).
        private static readonly string[] _colorNames = { "black", "red", "green", "yellow", "blue", "magenta", "cyan", "white" };

        private static readonly ConcurrentDictionary<string, string> _foregroundCodes = new ConcurrentDictionary<string, string>();
        private static readonly ConcurrentDictionary<string, string> _backgroundCodes = new ConcurrentDictionary<string, string>();

        /// <summary>
        /// Translates a color into the parameters of the escape sequence, e.g. "bold blue" into "1;34".
        /// Known are the names of the terminal colors (black, red, green, yellow, blue, magenta, cyan, white, each also with
        /// "bright-"), "default" (the text color of the terminal), the styles bold, underline and reverse, and [#]RRGGBB.
        /// </summary>
        private static string GetCode(string color, bool background)
        {
            return background
                ? _backgroundCodes.GetOrAdd(color, static c => ParseColor(c, true))
                : _foregroundCodes.GetOrAdd(color, static c => ParseColor(c, false));
        }

        private static string ParseColor(string color, bool background)
        {
            var codes = new List<string>();
            foreach (string word in color.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                bool bright = word.StartsWith("bright-", StringComparison.Ordinal);
                int index = Array.IndexOf(_colorNames, bright ? word.Substring(7) : word);
                int offset = background ? 10 : 0;

                if (index >= 0)
                    codes.Add(((bright ? 90 : 30) + index + offset).ToString(CultureInfo.InvariantCulture));
                else if (word == "default")
                    codes.Add(background ? "49" : "39");
                else if (word == "bold")
                    codes.Add("1");
                else if (word == "underline")
                    codes.Add("4");
                else if (word == "reverse")
                    codes.Add("7");
                else if (int.TryParse(word.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                    codes.Add(GetCode(Color.FromArgb(rgb), background));
                else
                    throw new ArgumentException($"unknown color \"{word}\"");
            }
            return string.Join(";", codes);
        }

        private static string GetCode(Color color, bool background) => $"{(background ? 48 : 38)};2;{color.R};{color.G};{color.B}";

        private static string GetCode(ConsoleColor color, bool background)
        {
            // ConsoleColor counts blue as 1 and red as 4, the escape sequences the other way round
            int c = (int)color;
            int index = ((c & 1) << 2) | (c & 2) | ((c & 4) >> 2);
            return (((c & 8) != 0 ? 90 : 30) + index + (background ? 10 : 0)).ToString(CultureInfo.InvariantCulture);
        }

        private const string Reset = "\u001b[0m";

        private static string Wrap(string input, string code)
        {
            if (!_enabled || string.IsNullOrEmpty(input) || code.Length == 0)
                return input;

            string start = "\u001b[" + code + "m";
            // a colored part inside ends with a reset, after it the outer color has to go on
            int end = input.Length;
            while (input.AsSpan(0, end).EndsWith(Reset, StringComparison.Ordinal))
                end -= Reset.Length;
            string content = input.Substring(0, end);
            if (content.Contains(Reset, StringComparison.Ordinal))
                content = content.Replace(Reset, Reset + start, StringComparison.Ordinal);
            return start + content + Reset;
        }

        static ConsoleExtensions()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var iStdOut = GetStdHandle(STD_OUTPUT_HANDLE);
                var _ = GetConsoleMode(iStdOut, out var outConsoleMode)
                        && SetConsoleMode(iStdOut, outConsoleMode | ENABLE_PROCESSED_OUTPUT | ENABLE_VIRTUAL_TERMINAL_PROCESSING);
            }


            if (EnvironmentDetector.ColorsForced)
            {
                Enable();
            }
            else if (EnvironmentDetector.ColorsDisabled || Console.IsOutputRedirected) // no escape sequences in files and pipes
            {
                Disable();
            }
            else
            {
                Enable();
            }
        }




        /// <summary>
        /// Enables any future console color output produced by Pastel.
        /// </summary>
        public static void Enable()
        {
            _enabled = true;
        }

        /// <summary>
        /// Disables any future console color output produced by Pastel.
        /// </summary>
        public static void Disable()
        {
            _enabled = false;
        }

        /// <summary>
        /// Returns the string without any ANSI escape sequences (see also AnsiText.VisibleLength).
        /// </summary>
        /// <param name="input">The string to unwrap.</param>
        public static string Plain(this string input)
        {
            return input.Strip();
        }


        /// <summary>
        /// Returns a string wrapped in an ANSI foreground color code using the specified color.
        /// </summary>
        /// <param name="input">The string to color.</param>
        /// <param name="color">The color to use on the specified string.</param>
        public static string Pastel(this string input, Color color)
        {
            return Wrap(input, GetCode(color, false));
        }

        /// <summary>
        /// Returns a string wrapped in an ANSI foreground color code using the specified color.
        /// </summary>
        /// <param name="input">The string to color.</param>
        /// <param name="color">The color to use on the specified string.</param>
        public static string Pastel(this string input, ConsoleColor color)
        {
            return Wrap(input, GetCode(color, false));
        }

        /// <summary>
        /// Returns a string wrapped in an ANSI foreground color code using the specified color.
        /// </summary>
        /// <param name="input">The string to color.</param>
        /// <param name="color">The name of a terminal color, e.g. "red", "bright-blue" or "bold green", or [#]RRGGBB.</param>
        public static string Pastel(this string input, string color)
        {
            return Wrap(input, GetCode(color, false));
        }



        /// <summary>
        /// Returns a string wrapped in an ANSI background color code using the specified color.
        /// </summary>
        /// <param name="input">The string to color.</param>
        /// <param name="color">The color to use on the specified string.</param>
        public static string PastelBg(this string input, Color color)
        {
            return Wrap(input, GetCode(color, true));
        }

        /// <summary>
        /// Returns a string wrapped in an ANSI background color code using the specified color.
        /// </summary>
        /// <param name="input">The string to color.</param>
        /// <param name="color">The color to use on the specified string.</param>
        public static string PastelBg(this string input, ConsoleColor color)
        {
            return Wrap(input, GetCode(color, true));
        }

        /// <summary>
        /// Returns a string wrapped in an ANSI background color code using the specified color.
        /// </summary>
        /// <param name="input">The string to color.</param>
        /// <param name="color">The name of a terminal color, e.g. "red", "bright-blue" or "bold green", or [#]RRGGBB.</param>
        public static string PastelBg(this string input, string color)
        {
            return Wrap(input, GetCode(color, true));
        }



    }

    internal static class EnvironmentDetector
    {
        /// <summary>
        /// Returns true if the environment variables indicate that colors should be disabled.
        /// </summary>
        public static bool ColorsDisabled
        {
            get
            {
                // the environment of the process already contains the variables of the user and the machine
                foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
                    if (IsColorsDisabledBy((string)entry.Key, (string)entry.Value ?? ""))
                        return true;
                return false;
            }
        }

        // https://force-color.org/, NO_COLOR wins
        public static bool ColorsForced => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FORCE_COLOR"))
            && Environment.GetEnvironmentVariable("FORCE_COLOR") != "0"
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

        private static bool IsColorsDisabledBy(string key, string value)
        {
            const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
            return key.Equals("NO_COLOR", ignoreCase) && value.Length > 0 // https://no-color.org/
                || key.Equals("CI", ignoreCase) && (value.Equals("true", ignoreCase) || value == "1") // GitHub Actions, Travis CI
                || key.StartsWith("GITHUB_ACTION", ignoreCase)
                || key.StartsWith("BITBUCKET_", ignoreCase)
                || key.StartsWith("TEAMCITY_", ignoreCase)
                || key.StartsWith("JENKINS_URL", ignoreCase);
        }
    }
}
