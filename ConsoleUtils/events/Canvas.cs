using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Pastel;

namespace events
{
    /// <summary>The full screen as cells. Only the lines that have changed are written.</summary>
    internal class Canvas
    {
        record struct Cell(string Text, string Fg, string Bg);

        Cell[,] cells = new Cell[0, 0];
        string[] shown = Array.Empty<string>();

        public int Width { get; private set; }
        public int Height { get; private set; }

        public void Resize(int width, int height)
        {
            if (width == Width && height == Height)
                return;
            (Width, Height) = (width, height);
            cells = new Cell[height, width];
            shown = new string[height];
        }

        public void Fill(int y, string fg, string bg)
        {
            for (int x = 0; x < Width && y >= 0 && y < Height; x++)
                cells[y, x] = new Cell(" ", fg, bg);
        }

        /// <summary>Cuts what does not fit and returns the next column.</summary>
        public int Write(int x, int y, string text, string fg, string bg)
        {
            if (y < 0 || y >= Height)
                return x;
            for (var e = StringInfo.GetTextElementEnumerator(text); e.MoveNext();)
            {
                string element = e.GetTextElement();
                if (element == "\t")
                    element = " ";
                Rune.DecodeFromUtf16(element, out Rune first, out _);
                int width = Math.Max(1, TextDecoder.Width(first.Value));
                if (x < 0 || x + width > Width)
                    return Width;
                cells[y, x] = new Cell(element, fg, bg);
                if (width == 2)
                    cells[y, x + 1] = new Cell("", fg, bg);
                x += width;
            }
            return x;
        }

        /// <summary>The text of a line without colors.</summary>
        public string TextOf(int y)
        {
            var text = new StringBuilder();
            for (int x = 0; x < Width; x++)
                text.Append(cells[y, x].Text);
            return text.ToString().TrimEnd();
        }

        /// <summary>The escape sequences that bring the terminal to this state.</summary>
        public string Update()
        {
            var output = new StringBuilder();
            for (int y = 0; y < Height; y++)
            {
                var line = new StringBuilder();
                for (int x = 0; x < Width;)
                {
                    var (_, fg, bg) = cells[y, x];
                    var run = new StringBuilder();
                    for (; x < Width && cells[y, x].Fg == fg && cells[y, x].Bg == bg; x++)
                        run.Append(cells[y, x].Text);
                    // "reverse" is no color but a style, so it belongs to the text
                    if (bg == "reverse") line.Append(run.ToString().Pastel("reverse"));
                    else if (bg == null) line.Append(run.ToString().Pastel(fg));
                    else line.Append(run.ToString().Pastel(fg).PastelBg(bg));
                }
                string text = line.ToString();
                if (text == shown[y])
                    continue;
                shown[y] = text;
                output.Append("\u001b[").Append(y + 1).Append(";1H").Append(text);
            }
            return output.ToString();
        }
    }
}
