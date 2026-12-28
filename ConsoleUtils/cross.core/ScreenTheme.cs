/// <summary>
/// Colors of the tools that use the full screen: RGB values or names of the terminal colors, see Pastel.
/// null is the background of the terminal.
/// </summary>
public class ScreenTheme
{
    public static readonly string[] Names = { "monokai", "terminal" };

    public string Background, Bar, Selection, Text, Dim, Accent, Key, Value, Error, Good;

    public ScreenTheme(string name)
    {
        if (name == "terminal")
        {
            Background = null; Bar = "reverse"; Selection = "reverse";
            Text = "default"; Dim = "bright-black"; Accent = "red"; Key = "yellow"; Value = "bright-yellow"; Error = "bright-red"; Good = "bright-green";
        }
        else // the same colors as in hexe
        {
            Background = "272822"; Bar = "3e3d32"; Selection = "49483e";
            Text = "f8f8f2"; Dim = "75715e"; Accent = "f92672"; Key = "fd971f"; Value = "e6db74"; Error = "f92672"; Good = "a6e22e";
        }
    }
}
