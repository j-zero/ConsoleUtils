using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace lognote
{
    /// <summary>A text of several lines with a cursor. It does not draw itself, so the shell and the overlay share it.</summary>
    internal sealed class TextEditor
    {
        public string Text { get; private set; } = "";
        public int Cursor { get; private set; }

        public void Set(string text)
        {
            Text = text;
            Cursor = text.Length;
        }

        public void Insert(string text)
        {
            text = string.Concat(text.Replace("\r\n", "\n").Replace('\r', '\n').Where(c => c is '\n' or '\t' || !char.IsControl(c)));
            Text = Text.Insert(Cursor, text);
            Cursor += text.Length;
        }

        /// <summary>Replaces the text between a position and the cursor, for the completion.</summary>
        public void ReplaceBefore(int start, string text)
        {
            Text = Text.Remove(start, Cursor - start);
            Cursor = start;
            Insert(text);
        }

        // what a person sees as one character can be several of them
        int Left(int from) => from == 0 ? 0 : from - LastElement(Text.Substring(LineStart(from) == from ? from - 1 : LineStart(from), from - (LineStart(from) == from ? from - 1 : LineStart(from))));
        int Right(int from) => from == Text.Length ? from : from + StringInfo.GetNextTextElementLength(Text, from);

        static int LastElement(string text)
        {
            int[] starts = StringInfo.ParseCombiningCharacters(text);
            return text.Length - starts[^1];
        }

        int LineStart(int at) => at == 0 ? 0 : Text.LastIndexOf('\n', at - 1) + 1;
        int LineEnd(int at) => Text.IndexOf('\n', at) is >= 0 and var end ? end : Text.Length;

        int WordLeft()
        {
            int at = Cursor;
            while (at > 0 && char.IsWhiteSpace(Text[at - 1])) at--;
            while (at > 0 && !char.IsWhiteSpace(Text[at - 1])) at--;
            return at;
        }

        int WordRight()
        {
            int at = Cursor;
            while (at < Text.Length && !char.IsWhiteSpace(Text[at])) at++;
            while (at < Text.Length && char.IsWhiteSpace(Text[at])) at++;
            return at;
        }

        void Remove(int from, int to)
        {
            Text = Text.Remove(from, to - from);
            Cursor = from;
        }

        /// <summary>To the line above or below.</summary>
        /// <returns>False in the first or last line.</returns>
        public bool MoveLine(int step)
        {
            int start = LineStart(Cursor), end = LineEnd(Cursor), column = new StringInfo(Text.Substring(start, Cursor - start)).LengthInTextElements;
            if (step < 0 ? start == 0 : end == Text.Length)
                return false;
            int target = step < 0 ? LineStart(start - 1) : end + 1, stop = LineEnd(target);
            for (; column > 0 && target < stop; column--)
                target = Right(target);
            Cursor = target;
            return true;
        }

        /// <returns>False if the key does not belong to the editor.</returns>
        public bool Handle(ConsoleKeyInfo key)
        {
            bool control = key.Modifiers.HasFlag(ConsoleModifiers.Control), alt = key.Modifiers.HasFlag(ConsoleModifiers.Alt);
            switch (key.Key)
            {
                case ConsoleKey.LeftArrow: Cursor = control ? WordLeft() : Left(Cursor); return true;
                case ConsoleKey.RightArrow: Cursor = control ? WordRight() : Right(Cursor); return true;
                case ConsoleKey.Home: Cursor = control ? 0 : LineStart(Cursor); return true;
                case ConsoleKey.End: Cursor = control ? Text.Length : LineEnd(Cursor); return true;
                case ConsoleKey.Backspace: Remove(control || alt ? WordLeft() : Left(Cursor), Cursor); return true;
                case ConsoleKey.Delete: Remove(Cursor, control ? WordRight() : Right(Cursor)); return true;
            }
            if (control && !alt)
                switch (key.Key)
                {
                    case ConsoleKey.A: Cursor = LineStart(Cursor); return true;
                    case ConsoleKey.E: Cursor = LineEnd(Cursor); return true;
                    case ConsoleKey.U: Remove(LineStart(Cursor), Cursor); return true;
                    case ConsoleKey.K: Remove(Cursor, LineEnd(Cursor)); return true;
                    case ConsoleKey.W: Remove(WordLeft(), Cursor); return true;
                    case ConsoleKey.H: Remove(Left(Cursor), Cursor); return true;
                }
            // AltGr is Ctrl+Alt on Windows, so @ and [ come with both
            if (key.KeyChar == '\0' || char.IsControl(key.KeyChar) || control != alt)
                return false;
            Text = Text.Insert(Cursor++, key.KeyChar.ToString());
            return true;
        }

        /// <summary>The lines as they are drawn, without control characters.</summary>
        public (List<string> Rows, int Row, int Column) Layout(int width)
        {
            width = Math.Max(2, width);
            var rows = new List<string>();
            var row = new StringBuilder();
            int column = 0, cursorRow = 0, cursorColumn = 0;
            void NewRow()
            {
                rows.Add(row.ToString());
                row.Clear();
                column = 0;
            }
            for (int at = 0; at <= Text.Length;)
            {
                string element = at == Text.Length ? "" : Text.Substring(at, StringInfo.GetNextTextElementLength(Text, at));
                int cells = element is "" or "\n" ? 0 : Cells(ref element);
                if (column + Math.Max(1, cells) > width && element != "\n")
                    NewRow();
                if (at <= Cursor && Cursor < at + Math.Max(1, element.Length))
                    (cursorRow, cursorColumn) = (rows.Count, column);
                if (element == "")
                    break;
                at += StringInfo.GetNextTextElementLength(Text, at);
                if (element == "\n")
                    NewRow();
                else
                {
                    row.Append(element);
                    column += cells;
                }
            }
            NewRow();
            return (rows, cursorRow, cursorColumn);
        }

        /// <summary>The width like in <see cref="Canvas"/>.</summary>
        static int Cells(ref string element)
        {
            if (element == "\t")
                element = " ";
            Rune.DecodeFromUtf16(element, out Rune first, out _);
            return Math.Max(1, TextDecoder.Width(first.Value));
        }
    }

    /// <summary>A note while it is written: the text and the images in it, which are saved together with it.</summary>
    internal sealed class Draft
    {
        readonly List<ImageData> _images = new();
        readonly Func<ClipboardContent> _clipboard;

        public TextEditor Editor { get; } = new TextEditor();

        public Draft(Func<ClipboardContent> clipboard) => _clipboard = clipboard;

        static string Placeholder(int number) => $"[image {number}]";

        public void Clear()
        {
            Editor.Set("");
            _images.Clear();
        }

        public void Insert(ImageData image)
        {
            _images.Add(image);
            Editor.Insert((Editor.Cursor > 0 && !char.IsWhiteSpace(Editor.Text[Editor.Cursor - 1]) ? " " : "") + Placeholder(_images.Count) + " ");
        }

        /// <param name="textFirst">Ctrl+V: only an image if there is no text. Alt+V: the other way round.</param>
        public void Paste(bool textFirst)
        {
            var content = _clipboard();
            if (content.Images.Count > 0 && (!textFirst || content.Text == ""))
                content.Images.ForEach(Insert);
            else if (content.Text != "")
                Editor.Insert(content.Text);
            else
                throw new ArgumentException("There is no image and no text on the clipboard.");
        }

        public static bool IsPaste(ConsoleKeyInfo key, out bool textFirst)
        {
            bool control = key.Modifiers.HasFlag(ConsoleModifiers.Control), alt = key.Modifiers.HasFlag(ConsoleModifiers.Alt);
            textFirst = !alt;
            return key.Key == ConsoleKey.V && control != alt || key.KeyChar == '\u0016';
        }

        public bool HasImages => _images.Where((_, i) => Editor.Text.Contains(Placeholder(i + 1))).Any();

        /// <summary>Saves the images that are still in the text and puts their names there.</summary>
        public string Finish(string text, Store store, string topic)
        {
            Store.Clean(text); // no images without a note
            for (int i = 0; i < _images.Count; i++)
                if (text.Contains(Placeholder(i + 1)))
                    text = text.Replace(Placeholder(i + 1), Note.ImageReference(store.SaveImage(topic, _images[i].Data, _images[i].Extension)));
            return text;
        }
    }
}
