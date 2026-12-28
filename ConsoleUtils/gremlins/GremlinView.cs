using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Pastel;

namespace gremlins
{
    /// <summary>What to look for and how to show it, the names are those of the options.</summary>
    internal class ViewOptions
    {
        public bool All, Invert, Plain, Hex, Decimal, NoHex, NoCr, NoLf, NoSpace, NoTab, NoLineNumbers, Summary;
        public bool IgnoreLatin, NoEmptyLines, NoSpaceOnLineEnd, RegexOnly;
        public bool CrLf;           // the expected line end, otherwise LF
        public bool TrimStart, TrimEnd, RemoveCr;
        public List<Regex> Patterns = new();
    }

    /// <summary>
    /// Finds and shows characters that are usually invisible. The marks are those of the text mode of hexe:
    /// kinds of line ends, tabs, trailing and special spaces, control and format characters, and bytes that are no valid text.
    /// </summary>
    internal class GremlinView
    {
        const int TabSize = 8, MinRun = 4;
        const int Invalid = -1;

        /// <summary>A character and its bytes in the file.</summary>
        readonly record struct Cell(int Char, int At, int Length);

        /// <summary>A line from Start up to End, its line end has EndLength bytes.</summary>
        readonly record struct Line(int Start, int End, int EndLength);

        readonly byte[] _data;
        readonly TextDecoder _decoder;
        readonly ViewOptions _options;
        readonly Stream _output;
        readonly List<Line> _lines = new();
        readonly int _bom;

        // the line that is being written: parts with the same color
        readonly StringBuilder _text = new(), _part = new();
        string _color;
        int _column;

        public GremlinView(byte[] data, TextDecoder decoder, ViewOptions options, Stream output)
        {
            _data = data;
            _decoder = decoder;
            _options = options;
            _output = output;
            int used = data.Length == 0 ? 0 : decoder.Decode(data, out int first) is var n && first == 0xfeff ? n : 0;
            _bom = used;
            FindLines();
        }

        int Next(int at, out int c) => _decoder.Decode(_data.AsSpan(at), out c);

        void FindLines()
        {
            int start = _bom;
            for (int at = _bom; at < _data.Length;)
            {
                int length = Next(at, out int c);
                if (c == '\r' && at + length < _data.Length && Next(at + length, out int lf) is var more && lf == '\n')
                    length += more;
                if (c is '\r' or '\n')
                {
                    _lines.Add(new Line(start, at, length));
                    start = at + length;
                }
                at += length;
            }
            if (start < _data.Length)
                _lines.Add(new Line(start, _data.Length, 0));
        }

        /// <param name="start">The first line, negative numbers count from the end.</param>
        /// <param name="count">0 for all.</param>
        public void Run(int start, int count)
        {
            int first = start < 0 ? Math.Max(0, _lines.Count + start) : start;
            int last = count <= 0 ? _lines.Count : (int)Math.Min(_lines.Count, (long)first + count);
            int width = Math.Max(5, _lines.Count.ToString().Length);
            int found = 0, lf = 0, crlf = 0, cr = 0, invalid = 0;
            bool ascii = _bom == 0;

            // without a byte order mark nobody would recognize UTF-16, in UTF-8 it is not needed
            if (_options.Plain && _bom > 0 && _decoder.UnitSize > 1)
                _output.Write(_data, 0, _bom);

            var cells = new List<Cell>();
            for (int l = first; l < last; l++)
            {
                var line = _lines[l];
                cells.Clear();
                for (int at = line.Start; at < line.End;)
                {
                    int length = Next(at, out int c);
                    cells.Add(new Cell(c, at, length));
                    at += length;
                    ascii &= c is >= 0 and < 0x80;
                    if (c == Invalid) invalid += length;
                }
                string end = line.EndLength == 0 ? "" : line.EndLength > _decoder.UnitSize ? "\r\n" : Next(line.End, out int e) > 0 && e == '\r' ? "\r" : "\n";
                if (end == "\n") lf++;
                else if (end == "\r\n") crlf++;
                else if (end == "\r") cr++;

                bool wrongEnd = end != "" && end != (_options.CrLf ? "\r\n" : "\n");
                bool isGremlin = !_options.RegexOnly && (wrongEnd || IsGremlin(cells));
                if (_options.Patterns.Count > 0)
                {
                    string text = string.Concat(cells.Select(c => c.Char == Invalid ? "\ufffd" : char.ConvertFromUtf32(c.Char)));
                    isGremlin |= _options.Patterns.Any(p => p.IsMatch(text));
                }
                if (isGremlin)
                    found++;
                if (!_options.All && isGremlin == _options.Invert)
                    continue;

                int from = 0, to = cells.Count;
                if (_options.TrimEnd)
                    while (to > from && IsSpace(cells[to - 1])) to--;
                if (_options.TrimStart)
                    while (from < to && IsSpace(cells[from])) from++;

                if (_options.Plain)
                    WritePlain(line, cells, from, to, end);
                else
                    WriteMarked(l, l == 0 && _bom > 0, isGremlin, cells, from, to, _options.RemoveCr && end != "" ? "\n" : end, wrongEnd && !_options.RegexOnly, width);
            }

            if (_options.Summary)
                WriteSummary(last - first, found, lf, crlf, cr, invalid, ascii);
            _output.Flush();
        }

        // ---- finding ------------------------------------------------------------------------------

        static bool IsSpace(Cell c) => c.Char is ' ' or '\t';

        static bool IsWhiteSpace(Cell c) => c.Char is >= 0 and <= 0xffff && char.IsWhiteSpace((char)c.Char);

        bool IsGremlin(List<Cell> cells) =>
            !_options.NoEmptyLines && cells.All(IsWhiteSpace)
            || !_options.NoSpaceOnLineEnd && cells.Count > 0 && IsSpace(cells[^1])
            || cells.Any(c => IsGremlin(c.Char));

        bool IsGremlin(int c) => c != '\t' && (c == Invalid || c == 0x7f || TextDecoder.IsInvisible(c) || c > (_options.IgnoreLatin ? 0xff : 0x7f));

        // ---- writing ------------------------------------------------------------------------------

        /// <summary>The bytes as they are in the file.</summary>
        void WritePlain(Line line, List<Cell> cells, int from, int to, string end)
        {
            if (to > from)
                _output.Write(_data, cells[from].At, cells[to - 1].At + cells[to - 1].Length - cells[from].At);
            if (_options.RemoveCr && end == "\r\n")
                _output.Write(_data, line.End + _decoder.UnitSize, _decoder.UnitSize);
            else if (_options.RemoveCr && end == "\r")
                _output.Write(_decoder.EncodeLineFeed());
            else
                _output.Write(_data, line.End, line.EndLength);
        }

        void WriteMarked(int number, bool bom, bool isGremlin, List<Cell> cells, int from, int to, string end, bool wrongEnd, int width)
        {
            if (!_options.NoLineNumbers)
                Add((number + 1).ToString().PadLeft(width) + "  ", isGremlin ? ColorTheme.HighLight2 : ColorTheme.DarkText);
            _column = 0;
            if (bom)
                Mark("<bom>", 1, ColorTheme.DarkText);

            int trailing = to;
            while (trailing > from && IsSpace(cells[trailing - 1])) trailing--;

            bool afterText = false; // is there something that an accent can stand on?
            for (int i = from; i < to; i++)
            {
                int c = cells[i].Char;
                bool isMark = false;
                if (c == ' ')
                    Mark(i >= trailing && !_options.NoSpace ? "·" : " ", 1, ColorTheme.HighLight2);
                else if (c == '\t')
                {
                    int tab = TabSize - _column % TabSize;
                    if (_options.NoTab) Add("\t", null);
                    else Add("→".PadRight(tab), i >= trailing ? ColorTheme.HighLight2 : ColorTheme.DarkText);
                    _column += tab;
                }
                else if (c == Invalid)
                {
                    string bytes = Convert.ToHexString(_data, cells[i].At, cells[i].Length).ToLowerInvariant();
                    Mark($"<{bytes}>", Repeated(cells, ref i, to), ColorTheme.Error1);
                }
                else if (c == 0xa0 && !_options.Hex && !_options.Decimal && !_options.NoHex)
                    Mark("⍽", 1, ColorTheme.HighLight2);
                else if (c == 0x7f || TextDecoder.IsInvisible(c) || IsGremlin(c) && (_options.Hex || _options.Decimal))
                {
                    if (_options.NoHex)
                        Mark(char.ConvertFromUtf32(c), 1, ColorTheme.HighLight2);
                    else
                        Mark("<" + (_options.Decimal ? c.ToString() : c.ToString(c < 0x80 ? "x2" : "x4")) + ">", Repeated(cells, ref i, to), ColorTheme.HighLight2);
                }
                else
                {
                    bool combining = TextDecoder.IsCombining(c);
                    Add((combining && !afterText ? "◌" : "") + char.ConvertFromUtf32(c), c > 0x7f ? ColorTheme.HighLight1 : ColorTheme.Text);
                    _column += combining && !afterText ? 1 : TextDecoder.Width(c);
                    isMark = true;
                }
                afterText = isMark;
            }

            string endColor = wrongEnd ? ColorTheme.HighLight2 : ColorTheme.DarkText;
            if (end.Contains('\r') && !_options.NoCr) Add("␍", endColor);
            if (end.Contains('\n') && !_options.NoLf) Add("␊", endColor);
            Add("\n", null);
            WriteText();
        }

        /// <summary>How often the character at i follows itself. Moves i to the last one if they are shown as one mark.</summary>
        int Repeated(List<Cell> cells, ref int i, int to)
        {
            int count = 1;
            while (i + count < to && cells[i + count].Char == cells[i].Char
                && (cells[i].Char != Invalid || _data.AsSpan(cells[i].At, cells[i].Length).SequenceEqual(_data.AsSpan(cells[i + count].At, cells[i + count].Length))))
                count++;
            if (count < MinRun)
                return 1;
            i += count - 1;
            return count;
        }

        void Mark(string text, int count, string color)
        {
            if (count > 1)
                text += "×" + count;
            Add(text, color);
            _column += text.Length;
        }

        void Add(string text, string color)
        {
            if (color != _color)
                EndPart();
            _color = color;
            _part.Append(text);
        }

        void EndPart()
        {
            if (_part.Length > 0)
                _text.Append(_color == null ? _part.ToString() : _part.ToString().Pastel(_color));
            _part.Clear();
        }

        void WriteText()
        {
            EndPart();
            _output.Write(Encoding.UTF8.GetBytes(_text.ToString()));
            _text.Clear();
        }

        void WriteSummary(int lines, int found, int lf, int crlf, int cr, int invalid, bool ascii)
        {
            var kinds = new List<string>();
            if (lf > 0) kinds.Add("LF " + lf);
            if (crlf > 0) kinds.Add("CRLF " + crlf);
            if (cr > 0) kinds.Add("CR " + cr);

            Add($"{found} of {lines} line(s) with gremlins", ColorTheme.DarkText);
            if (kinds.Count > 0)
                Add(", line ends: " + string.Join(", ", kinds), ColorTheme.DarkText);
            if (kinds.Count > 1)
                Add(" (mixed)", ColorTheme.HighLight2);
            if (_lines.Count > 0 && _lines[^1].EndLength == 0)
                Add(", no line end at the end", ColorTheme.DarkText);
            Add(", " + (ascii && _decoder.Name == "UTF-8" ? "ASCII" : _decoder.Name) + (_bom > 0 ? " with BOM" : ""), ColorTheme.DarkText);
            if (invalid > 0)
                Add($", {invalid} invalid byte(s)", ColorTheme.Error1);
            Add("\n", null);
            WriteText();
        }
    }
}
