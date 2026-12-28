using System;
using System.Linq;

namespace events
{
    /// <summary>The colors are RGB values or names of the terminal colors, see Pastel. null is the background of the terminal.</summary>
    internal class Theme
    {
        public static readonly string[] Names = { "monokai", "terminal" };

        /// <summary>The same colors as in hexe.</summary>
        static readonly Theme Monokai = new Theme
        {
            Background = "272822", Bar = "3e3d32", Selection = "49483e",
            Text = "f8f8f2", Dim = "75715e", Accent = "f92672", Key = "fd971f", Value = "e6db74", Error = "f92672",
            Time = "66d9ef", Channel = "ae81ff", Provider = "a6e22e", Id = "ae81ff", User = "e6db74",
            Levels = new[] { "f8f8f2", "bold reverse f92672", "bold f92672", "fd971f", "66d9ef", "75715e" },
            Banner = new[] { "f92672", "fd971f", "e6db74", "a6e22e", "66d9ef", "ae81ff" }
        };

        static readonly Theme Terminal = new Theme
        {
            Background = null, Bar = "reverse", Selection = "reverse",
            Text = "default", Dim = "bright-black", Accent = "red", Key = "yellow", Value = "bright-yellow", Error = "bright-red",
            Time = "cyan", Channel = "default", Provider = "default", Id = "default", User = "default",
            Levels = new[] { "default", "red", "bright-red", "bright-yellow", "bright-blue", "cyan" },
            Banner = new[] { "red", "red", "bright-red", "yellow", "yellow", "yellow" }
        };

        public string Background, Bar, Selection, Text, Dim, Accent, Key, Value, Error, Time, Channel, Provider, Id, User;
        public string[] Banner;
        string[] Levels;

        public string Level(int? level) => level is >= 0 and <= 5 ? Levels[level.Value] : Dim;

        public static Theme Get(string name) => name == "terminal" ? Terminal : Monokai;
    }
}
