using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Pastel;

namespace bits
{
    /// <summary>Draws functions with braille characters, each has 2 x 4 points.</summary>
    static class Plot
    {
        static readonly string[] Colors = { "bright-green", "bright-magenta", "bright-yellow", "bright-cyan" };

        public static string Draw(Expr[] functions, string x, double from, double to, int width, int height = 16)
        {
            width = Math.Clamp(width - 12, 20, 100);
            int columns = width * 2, rows = height * 4;
            var values = functions.Select(f => Enumerable.Range(0, columns).Select(i =>
                Numeric.TryEval(f, out var v, x, from + (to - from) * i / (columns - 1)) && Math.Abs(v.Imaginary) < 1e-9 ? v.Real : double.NaN).ToArray()).ToArray();
            var all = values.SelectMany(v => v).Where(v => !double.IsNaN(v)).OrderBy(v => v).ToArray();
            if (all.Length == 0)
                throw new CalcException("there is nothing to draw between the limits");

            // a pole must not flatten everything else
            double low = all[0], high = all[^1], l = all[all.Length / 20], h = all[all.Length - 1 - all.Length / 20];
            if (high - low > 10 * (h - l) && h > l)
                (low, high) = (Math.Max(low, l - (h - l) / 2), Math.Min(high, h + (h - l) / 2));
            if (high - low < 1e-12 * Math.Max(1, Math.Abs(high)))
                (low, high) = (low - 1, high + 1);

            var dots = new int[height, width];
            var colors = new int[height, width];
            void Set(int px, int py, int color)
            {
                if (py < 0 || py >= rows)
                    return;
                int[] bits = { 0x01, 0x02, 0x04, 0x40, 0x08, 0x10, 0x20, 0x80 };
                if (color < 0 && dots[py / 4, px / 2] != 0)
                    return;
                dots[py / 4, px / 2] |= bits[px % 2 * 4 + py % 4];
                colors[py / 4, px / 2] = color;
            }
            int Row(double v) => (int)Math.Round((high - v) / (high - low) * (rows - 1));

            for (int f = 0; f < values.Length; f++)
                for (int i = 0; i < columns; i++)
                {
                    double v = values[f][i];
                    if (double.IsNaN(v))
                        continue;
                    int y = (int)Math.Clamp((high - v) / (high - low) * (rows - 1), -rows, 2 * rows);
                    y = v <= high && v >= low ? Row(v) : y;
                    Set(i, y, f);
                    if (i == 0 || double.IsNaN(values[f][i - 1]))
                        continue;
                    int before = (int)Math.Clamp(Math.Round((high - values[f][i - 1]) / (high - low) * (rows - 1)), -rows, 2 * rows);
                    if (Math.Abs(before - y) < rows) // a jump is no line
                        for (int k = Math.Min(before, y) + 1; k < Math.Max(before, y); k++)
                            Set(i, k, f);
                }

            // the axes, where there is still space
            int zeroRow = low < 0 && high > 0 ? Row(0) / 4 : -1, zeroColumn = from < 0 && to > 0 ? (int)(-from / (to - from) * (columns - 1)) / 2 : -1;
            var text = new StringBuilder();
            for (int r = 0; r < height; r++)
            {
                string label = r == 0 ? Label(high) : r == height - 1 ? Label(low) : r == zeroRow ? "0" : "";
                text.Append(label.PadLeft(10)).Append(' ');
                for (int c = 0; c < width; c++)
                    if (dots[r, c] != 0)
                        text.Append(((char)(0x2800 + dots[r, c])).ToString().Pastel(Colors[colors[r, c] % Colors.Length]));
                    else if (r == zeroRow || c == zeroColumn)
                        text.Append((r == zeroRow && c == zeroColumn ? "┼" : r == zeroRow ? "─" : "│").Pastel(ColorTheme.DarkText));
                    else
                        text.Append(' ');
                text.Append('\n');
            }
            string start = Label(from), end = Label(to);
            text.Append(' ', 11).Append(start).Append(' ', Math.Max(1, width - start.Length - end.Length)).Append(end);
            if (functions.Length > 1)
                text.Append('\n').Append(' ', 11).Append(string.Join("   ", functions.Select((f, i) => f.ToString().Pastel(Colors[i % Colors.Length]))));
            return text.ToString();
        }

        static string Label(double v) => v.ToString("G4", System.Globalization.CultureInfo.InvariantCulture);
    }
}
