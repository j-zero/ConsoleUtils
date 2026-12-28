using System;
using System.Linq;

namespace events
{
    /// <summary>The colors of the overlay and of the parts of an event.</summary>
    internal class Theme : ScreenTheme
    {
        static readonly Theme Monokai = new Theme("monokai")
        {
            Time = "66d9ef", Channel = "ae81ff", Provider = "a6e22e", Id = "ae81ff", User = "e6db74",
            Levels = new[] { "f8f8f2", "bold reverse f92672", "bold f92672", "fd971f", "66d9ef", "75715e" },
            Banner = new[] { "f92672", "fd971f", "e6db74", "a6e22e", "66d9ef", "ae81ff" }
        };

        static readonly Theme Terminal = new Theme("terminal")
        {
            Time = "cyan", Channel = "default", Provider = "default", Id = "default", User = "default",
            Levels = new[] { "default", "red", "bright-red", "bright-yellow", "bright-blue", "cyan" },
            Banner = new[] { "red", "red", "bright-red", "yellow", "yellow", "yellow" }
        };

        public string Time, Channel, Provider, Id, User;
        public string[] Banner;
        string[] Levels;

        Theme(string name) : base(name) { }

        public string Level(int? level) => level is >= 0 and <= 5 ? Levels[level.Value] : Dim;

        public static Theme Get(string name) => name == "terminal" ? Terminal : Monokai;
    }
}
