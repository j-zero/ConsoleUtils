using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pastel;
using System.Drawing;
using System.Globalization;
using System.Collections;
using System.Reflection;

public class ConsoleHelper
{
    public enum OutputMode
    {
        Hex,
        Dec,
        Oct,
        Bin,
        Char,
        Auto,
        Hybrid
    }

    static char[] HexChars = "0123456789abcdef".ToCharArray();
    static char nonPrintableChar = '·';
    static string spaceChar = " ";

    static int firstHexColumn = 12; // 8 characters for the address +  3 spaces
    static int firstCharColumn = 0;
    static int lineLength = 0;
    static int dynamicSteps = 8;
    static int bytesPerLine = 16;

    static int windowWidth = 120;
    static int windowHeight = 80;

    public enum ConfirmDefault
    {
        None, Yes, No
    }

    public static bool Confirm(string title, ConfirmDefault confirmDefault = ConfirmDefault.None)
    {
        ConsoleKey response;

        switch (confirmDefault)
        {
            case ConfirmDefault.Yes:
                do
                {
                    Console.Write($"{title} [Y/n] ");
                    response = Console.ReadKey(false).Key;
                    if (response == ConsoleKey.Enter)
                    {
                        Console.WriteLine();
                        return true;
                    }
                } while (response != ConsoleKey.Y && response != ConsoleKey.N);
                break;
            case ConfirmDefault.No:
                do
                {
                    Console.Write($"{title} [y/N] ");
                    response = Console.ReadKey(false).Key;
                    if (response == ConsoleKey.Enter)
                    {
                        Console.WriteLine();
                        return false;
                    }
                } while (response != ConsoleKey.Y && response != ConsoleKey.N);
                break;
            default:
                do
                {
                    Console.Write($"{title} [y/n] ");
                    response = Console.ReadKey(false).Key;
                    Console.WriteLine();
                } while (response != ConsoleKey.Y && response != ConsoleKey.N);
                break;

        }
        return (response == ConsoleKey.Y);
    }

    public static void Write(char input)
    {
        Console.Write(input);
    }

    public static void Write(string input)
    {
        Console.Write(input);
    }

    public static void WriteLine()
    {
        Write(Environment.NewLine);
    }
    public static void WriteLine(string input)
    {
        Write(input + Environment.NewLine);
    }

    // stderr can be a file although stdout is the console
    private static void WriteToError(string text)
    {
        Console.Error.Write(Console.IsErrorRedirected ? text.Plain() : text);
    }

    public static void WriteError(string message)
    {
            WriteToError($"{message.Pastel(ColorTheme.Error1)}\n");
    }

    /// <summary>Writes the message of an exception. The stack trace is only shown if CONSOLEUTILS_DEBUG=1.</summary>
    public static void WriteError(Exception ex)
    {
        WriteToError($"{ex.Message.Pastel(ColorTheme.Error1)}\n");
        if (Environment.GetEnvironmentVariable("CONSOLEUTILS_DEBUG") == "1")
            Console.Error.Write($"{ex.StackTrace}\n");
    }

    public static void WriteErrorDog(string message)
    {
        string doggo = "            \\\n             \\\n            /^-----^\\\n            V  o o  V\n             |  Y  |\n              \\ Q /\n              / - \\\n              |    \\\n              |     \\     )\n              || (___\\====";
        string msg = message.Length < 12 ? message.PadLeft(11) : message;
        WriteToError($"\n   {msg.Pastel(ColorTheme.Error1)}\n{doggo.Pastel(ColorTheme.Text)}\n\n");
    }

    public static void WriteErrorTRex(string message)
    {
        string doggo = "                      \n           ████████   \n          ███▄███████ \n          ███████████ \n          ███████████ \n          ██████      \n          █████████   \n█       ███████       \n██    ████████████    \n███  ██████████  █    \n███████████████       \n███████████████       \n █████████████        \n  ███████████         \n    ████████          \n     ███  ██          \n     ██    █          \n     █     █          \n     ██    ██         \n                     ";
        string msg = message.Length < 12 ? message.PadLeft(11) : message;
        WriteToError($"\n   {msg.Pastel(ColorTheme.Error1)}\n{doggo.Pastel(ColorTheme.Text)}\n\n");
    }

    // ---- console environment ----------------------------------------------------------------
    // Console.WindowWidth, CursorVisible, Clear() ... throw when the output or input is redirected (pipe, file, CI).
    // These helpers never throw.

    /// <summary>Width of the console. 80 (or $COLUMNS) when there is no console window, e.g. when the output is redirected.</summary>
    public static int Width
    {
        get
        {
            try
            {
                int width = Console.WindowWidth;
                if (width > 0)
                    return width;
            }
            catch (IOException) { }
            catch (PlatformNotSupportedException) { }
            return int.TryParse(Environment.GetEnvironmentVariable("COLUMNS"), out int columns) && columns > 0 ? columns : 80;
        }
    }

    /// <summary>Height of the console. 25 (or $LINES) when there is no console window.</summary>
    public static int Height
    {
        get
        {
            try
            {
                int height = Console.WindowHeight;
                if (height > 0)
                    return height;
            }
            catch (IOException) { }
            catch (PlatformNotSupportedException) { }
            return int.TryParse(Environment.GetEnvironmentVariable("LINES"), out int lines) && lines > 0 ? lines : 25;
        }
    }

    /// <summary>True if a person can interact: neither the input nor the output is redirected.</summary>
    public static bool IsInteractive => !Console.IsInputRedirected && !Console.IsOutputRedirected;

    /// <summary>Clears the console if there is one.</summary>
    public static void TryClear()
    {
        try { Console.Clear(); }
        catch (IOException) { }
    }

    /// <summary>Shows or hides the cursor if there is a console.</summary>
    public static void TrySetCursorVisible(bool visible)
    {
        try { Console.CursorVisible = visible; }
        catch (IOException) { }
        catch (PlatformNotSupportedException) { }
    }

    /// <summary>
    /// Runs the program of a tool. Errors that are not handled by the tool are shown as one readable line with exit code 1
    /// instead of a stack trace. Set the environment variable CONSOLEUTILS_DEBUG=1 to see the complete exception.
    /// </summary>
    public static int Run(Func<int> main)
    {
        try
        {
            return main();
        }
        catch (Exception ex) when (!System.Diagnostics.Debugger.IsAttached)
        {
            Exception error = ex;
            while ((error is AggregateException || error is System.Reflection.TargetInvocationException) && error.InnerException != null)
                error = error.InnerException;

            if (Environment.GetEnvironmentVariable("CONSOLEUTILS_DEBUG") == "1")
                Console.Error.WriteLine(error.ToString().Pastel(ColorTheme.Error1));
            else
                WriteError(error.Message);
            return 1;
        }
    }

    public static string GetVersionString()
    {
        return GetVersionString(ColorTheme.Default1, ColorTheme.Default2);
    }

    public static string GetVersionString(string color1, string color2)
    {
        return "ConsoleUtils".Pastel(color1) + " (" + "https://github.com/j-zero/ConsoleUtils".Pastel(color2) + ")";
    }

    // Enumerate by nearest space
    // Split String value by closest to length spaces
    // e.g. for length = 3 
    // "abcd efghihjkl m n p qrstsf" -> "abcd", "efghihjkl", "m n", "p", "qrstsf" 
    public static IEnumerable<String> SplitByNearestSpace(String value, int length)
    {
        if (String.IsNullOrEmpty(value))
            yield break;

        int bestDelta = int.MaxValue;
        int bestSplit = -1;

        int from = 0;

        for (int i = 0; i < value.Length; ++i)
        {
            var Ch = value[i];

            if (Ch != ' ')
                continue;

            int size = (i - from);
            int delta = (size - length > 0) ? size - length : length - size;

            if ((bestSplit < 0) || (delta < bestDelta))
            {
                bestSplit = i;
                bestDelta = delta;
            }
            else
            {
                yield return value.Substring(from, bestSplit - from);

                i = bestSplit;

                from = i + 1;
                bestSplit = -1;
                bestDelta = int.MaxValue;
            }
        }

        // String's tail
        if (from < value.Length)
        {
            if (bestSplit >= 0)
            {
                if (bestDelta < value.Length - from)
                    yield return value.Substring(from, bestSplit - from);

                from = bestSplit + 1;
            }

            if (from < value.Length)
                yield return value.Substring(from);
        }
    }

    public static bool WriteSplittedText(string input, int length, string prefix, int offset, string color)
    {
        if (input == null)
            return false;

        string spaces = "".PadLeft(offset, ' ');

        if (input.Length > length)
        {
            var strings = SplitByNearestSpace(input, length).ToArray();

            if (strings.Length == 1 && strings[0].Length > length)
                strings = StringHelper.SplitInParts(strings[0], length).ToArray() ;

            for (int i = 0; i < strings.Length; i++)
            {
                Console.Write(spaces + prefix + strings[i].Pastel(color));
                if (i != strings.Length - 1)
                    Console.WriteLine();
            }
        }
        else
        {
            Console.Write(spaces + prefix + input.Pastel(color));
        }
        return true;
    }

    /// <summary>
    /// Writes "key   value1, value2, ..." and wraps at <paramref name="length"/>; the following lines start at column <paramref name="offset"/>.
    /// The position is calculated from the visible width, so it works with colors and when the output is redirected.
    /// </summary>
    public static bool WriteSplittedKeyValue(string key, string[] values, string delimiter, int length, int offset)
    {
        string spaces = new string(' ', offset);
        int keyWidth = key.VisibleLength();
        Console.Write(key + new string(' ', Math.Max(0, offset - keyWidth)));
        int pos = Math.Max(offset, keyWidth);

        for (int i = 0; i < values.Length; i++)
        {
            string value = values[i];
            int width = value.VisibleLength();

            if (pos > offset && pos + width >= length) // line break, the value goes to the next line
            {
                Console.WriteLine();
                Console.Write(spaces);
                pos = offset;
            }

            Console.Write(value);
            pos += width;
            if (i < values.Length - 1)
            {
                Console.Write(delimiter);
                pos += delimiter.Length;
            }
        }

        return true;
    }

    public static bool WriteSplittedKeyValue(string key, string value, int length, int offset)
    {
        return WriteSplittedKeyValue(key, new string[] { value },"", length,offset);
    }

        public static void BinDump(byte[] bytes, int lineLength = 0)
    {   if(lineLength == 0)
            lineLength = Width - (Width % 2) - 1;
        if (bytes == null) return;
        for (int i = 0; i < bytes.Length; i += lineLength)
        {
            string line = "";
            for (int j = 0; j < lineLength; j++)
            {
                if (!(i + j >= bytes.Length))
                {
                    byte b = bytes[i + j];
                    string color = ColorTheme.GetColor(b, j % 2 == 0);

                    line += ("" + (b < 32 ? nonPrintableChar : (char)b)).Pastel(color);
                }
                else
                {
                    line += spaceChar;
                }
            }
            Console.WriteLine(line);
        }
    }

    public static void VerySimpleHexDump(byte[] bytes, int bytesPerLine = 16)
    {
        if (bytes == null)
        {
            Console.WriteLine("<null>");
            return;
        }
        int bytesLength = bytes.Length;

        char[] HexChars = "0123456789ABCDEF".ToCharArray();

        int firstHexColumn =
              8                   // 8 characters for the address
            + 3;                  // 3 spaces

        int firstCharColumn = firstHexColumn
            + bytesPerLine * 3       // - 2 digit for the hexadecimal value and 1 space
            + (bytesPerLine - 1) / 8 // - 1 extra space every 8 characters from the 9th
            + 2;                  // 2 spaces 

        int lineLength = firstCharColumn
            + bytesPerLine           // - characters to show the ascii value
            + Environment.NewLine.Length; // Carriage return and line feed (should normally be 2)

        char[] line = (new String(' ', lineLength - Environment.NewLine.Length) + Environment.NewLine).ToCharArray();
        int expectedLines = (bytesLength + bytesPerLine - 1) / bytesPerLine;
        StringBuilder result = new StringBuilder(expectedLines * lineLength);

        for (int i = 0; i < bytesLength; i += bytesPerLine)
        {
            line[0] = HexChars[(i >> 28) & 0xF];
            line[1] = HexChars[(i >> 24) & 0xF];
            line[2] = HexChars[(i >> 20) & 0xF];
            line[3] = HexChars[(i >> 16) & 0xF];
            line[4] = HexChars[(i >> 12) & 0xF];
            line[5] = HexChars[(i >> 8) & 0xF];
            line[6] = HexChars[(i >> 4) & 0xF];
            line[7] = HexChars[(i >> 0) & 0xF];

            int hexColumn = firstHexColumn;
            int charColumn = firstCharColumn;

            for (int j = 0; j < bytesPerLine; j++)
            {
                if (j > 0 && (j & 7) == 0) hexColumn++;
                if (i + j >= bytesLength)
                {
                    line[hexColumn] = ' ';
                    line[hexColumn + 1] = ' ';
                    line[charColumn] = ' ';
                }
                else
                {
                    byte b = bytes[i + j];
                    line[hexColumn] = HexChars[(b >> 4) & 0xF];
                    line[hexColumn + 1] = HexChars[b & 0xF];
                    line[charColumn] = (b < 32 ? '·' : (char)b);
                }
                hexColumn += 3;
                charColumn++;
            }
            result.Append(line);
        }
        Console.WriteLine(result.ToString());
    }

    public static bool IsPrintable(char c)
    {
        // The set of Unicode character categories containing non-rendering,
        // unknown, or incomplete characters.
        // !! Unicode.Format and Unicode.PrivateUse can NOT be included in
        // !! this set, because they may (private-use) or do (format)
        // !! contain at least *some* rendering characters.
        var nonRenderingCategories = new UnicodeCategory[] {
            UnicodeCategory.Control,
            UnicodeCategory.OtherNotAssigned,
            UnicodeCategory.Surrogate, UnicodeCategory.OtherSymbol, UnicodeCategory.PrivateUse,
        };

        // Char.IsWhiteSpace() includes the ASCII whitespace characters that
        // are categorized as control characters. Any other character is
        // printable, unless it falls into the non-rendering categories.
        var isPrintable = (c == 0x0a || c == 0x09) || !nonRenderingCategories.Contains(Char.GetUnicodeCategory(c));


        return isPrintable;
    }

    public static void HexDump(byte[] bytes, int bytesPerLine = 16)
    {
        HexDump(new Blob(bytes), bytesPerLine);
    }

    public static void HexDump(string str, int bytesPerLine = 16)
    {
        HexDump(new Blob(Encoding.UTF8.GetBytes(str)), bytesPerLine);
    }

    static int SetBytesPerLine(int bPerLine)
    {
        return SetBytesPerLine(bPerLine, false);
    }
    static int SetBytesPerLine(int bPerLine, bool noAscii)
    {
        bytesPerLine = bPerLine;

        firstCharColumn = firstHexColumn
                            + bytesPerLine * 3       // - 2 digit for the hexadecimal value and 1 space
                            + (bytesPerLine - 1) / dynamicSteps // - 1 extra space every 8 characters from the 9th
                            + 2;                  // 2 spaces 

        lineLength = firstCharColumn + (!noAscii ? bytesPerLine : 0) + Environment.NewLine.Length;       // - characters to show the ascii value + Carriage return and line feed (should normally be 2)

        return lineLength;
    }


    public static void HexDump(Blob bytes, int BytesPerLine, bool header = false, ulong largestOffset = 0, bool zeroOffset = false, int highlightOffset = -1, int highlightLength = -1, OutputMode outputMode = OutputMode.Hex, bool noOffset = false, bool noText = false, bool paging = false)

    {
        if (!Console.IsOutputRedirected)
        {
            windowHeight = Height;
            windowWidth = Width;
        }


        if (bytes == null) return;

        int pagingCounter = 0;

        string spacer = "   ";
        string offsetPrefix = "0x";
        int bytesLength = bytes.Length;

        int offsetLength = largestOffset != 0 ? (largestOffset).ToString("X").Length : (bytes.Offset + bytes.Length - 1).ToString("X").Length;

        if (offsetLength % 2 != 0) offsetLength++;

        int padding = 2;
        if (outputMode == OutputMode.Hex || outputMode == OutputMode.Hybrid)
            padding = 2;
        else if (outputMode == OutputMode.Dec || outputMode == OutputMode.Oct)
            padding = 3;
        else if (outputMode == OutputMode.Bin)
            padding = 8;

        noText = noText | outputMode == OutputMode.Hybrid;

        if (BytesPerLine == 0)  // dynamic
        {
            int dynWidth = windowWidth;
            int minWidth = 32;
            while (lineLength < dynWidth - dynamicSteps - Environment.NewLine.Length)
            {
                SetBytesPerLine(bytesPerLine += dynamicSteps, noText);
                if (lineLength > dynWidth)
                {
                    SetBytesPerLine(bytesPerLine -= dynamicSteps, noText);
                    break;
                }

            }
            if (lineLength < minWidth)
                SetBytesPerLine(dynamicSteps, noText);
        }
        else
        {
            SetBytesPerLine(BytesPerLine, noText);
        }



        //Console.WriteLine(bytes.Length.ToString("X"));

        // header
        if (header)
        {
            for (int i = 0; i < offsetLength + offsetPrefix.Length; i++)
                Write(spaceChar);
            Write(spacer); // spacer
            for (int j = 0; j < bytesPerLine; j++)
            {
                if (j > 0 && (j & (dynamicSteps - 1)) == 0)
                    Write(spaceChar);
                Write(j.ToString("X").ToLower().PadLeft(padding, '0').Pastel(j % 2 == 0 ? ColorTheme.OffsetColor : ColorTheme.OffsetColor2) + spaceChar);
            }
            Write(spacer); // spacer
            if(!noText)
                for (int j = 0; j < bytesPerLine; j++)
                {
                    Write((j % 16).ToString("X").ToLower().Pastel(ColorTheme.OffsetColor));
                }
            WriteLine();
            pagingCounter++;
        }
        int lineCounter = 0;
        for (int i = 0; i < bytesLength; i += bytesPerLine)
        {
            
            lineCounter++;
            string offsetPart = string.Empty;
            string hexPart = string.Empty;
            string asciiPart = string.Empty;

            offsetPart = (i + (zeroOffset ? 0 : Math.Abs(bytes.Offset))).ToString("X").ToLower().PadLeft(offsetLength, '0');

            for (int j = 0; j < bytesPerLine; j++)
            {
                int pos = i + j;
                int relativePos = pos + (int)bytes.Offset;

                if (j > 0 && (j & (dynamicSteps - 1)) == 0)
                    hexPart += spaceChar;

                if (pos >= bytesLength)
                {
                    for (int s = 0; s <= padding; s++) hexPart += spaceChar; // Spaces before ascii-part 
                }
                else
                {

                    byte b = bytes.Data[pos];
                    int first = (b >> 4) & 0xF;
                    int second = b & 0xF;

                    string newHexPart = string.Empty;


                    if (outputMode == OutputMode.Dec)
                    {
                        newHexPart += b.ToString().PadLeft(3, '0');
                    }
                    else if (outputMode == OutputMode.Oct)
                    {
                        newHexPart += Convert.ToString(b, 8).PadLeft(3, '0');
                    }

                    else if (outputMode == OutputMode.Bin)
                    {
                        newHexPart += Convert.ToString(first, 2).PadLeft(4, '0');
                        newHexPart += Convert.ToString(second, 2).PadLeft(4, '0');
                    }
                    else if(outputMode == OutputMode.Hybrid)
                    {
                        if(b < 32 || b >= 0x7f)
                        {
                            newHexPart += HexChars[first];
                            newHexPart += HexChars[second];
                        }
                        else
                        {
                            newHexPart += ((char)b).ToString().PadLeft(2, ' ');
                        }


                        //newHexPart += " (" +b.ToString().PadLeft(3, '0') + ")";
                    }
                    else //(outputMode == OutputMode.Hex)
                    {

                        newHexPart += HexChars[first];
                        newHexPart += HexChars[second];

                        //newHexPart += " (" +b.ToString().PadLeft(3, '0') + ")";
                    }

                    string color = ColorTheme.GetColor(b, j % 2 == 0);

                    if ((highlightOffset != -1 && highlightLength != -1))
                    {
                        if ((relativePos < highlightOffset) || (relativePos >= (highlightOffset + highlightLength)))
                            color = "bright-black";
                    }

                    hexPart += newHexPart.Pastel(color);
                    hexPart += spaceChar;
                    var isPrintable = b < 32 || b >= 0x7f;


                    asciiPart += ("" + (isPrintable ? nonPrintableChar : (char)b)).Pastel(color);

                }
            }
            WriteLine((noOffset ? string.Empty : (offsetPrefix + offsetPart).Pastel(lineCounter % 2  == 0 ? ColorTheme.OffsetColor : ColorTheme.OffsetColor2) + spacer) + hexPart + (noText ? string.Empty : spacer + asciiPart));
            pagingCounter++;

            if (paging && (pagingCounter >= Height - 1))
            {
                PagingWait();
                pagingCounter = 0;
            }
        }
    }
    public static string PagingWait()
    {
        var key = Console.ReadKey(true);
        return null;
    }
}

