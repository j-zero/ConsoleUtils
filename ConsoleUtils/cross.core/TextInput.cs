using System;

/// <summary>A line of text that is typed on the full screen.</summary>
public class TextInput
{
    public string Text { get; private set; }
    int _cursor;

    public TextInput(string text = "", bool atStart = false)
    {
        Text = text;
        _cursor = atStart ? 0 : text.Length;
    }

    public void Handle(ConsoleKeyInfo key)
    {
        switch (key.Key)
        {
            case ConsoleKey.LeftArrow: _cursor = Math.Max(0, _cursor - 1); return;
            case ConsoleKey.RightArrow: _cursor = Math.Min(Text.Length, _cursor + 1); return;
            case ConsoleKey.Home: _cursor = 0; return;
            case ConsoleKey.End: _cursor = Text.Length; return;
            case ConsoleKey.Backspace: if (_cursor > 0) Text = Text.Remove(--_cursor, 1); return;
            case ConsoleKey.Delete: if (_cursor < Text.Length) Text = Text.Remove(_cursor, 1); return;
        }
        if (!char.IsControl(key.KeyChar))
            Text = Text.Insert(_cursor++, key.KeyChar.ToString());
    }

    /// <summary>Shows the part around the cursor if the text is too long.</summary>
    public void Draw(Canvas canvas, int x, int y, string fg, string bg)
    {
        int room = Math.Max(1, canvas.Width - x - 1), from = Math.Max(0, _cursor - room + 1), cursor = _cursor - from;
        string shown = Text.Substring(from) + " ";
        x = canvas.Write(x, y, shown.Substring(0, cursor), fg, bg);
        x = canvas.Write(x, y, shown.Substring(cursor, 1), "reverse " + fg, bg);
        canvas.Write(x, y, shown.Substring(cursor + 1), fg, bg);
    }
}
