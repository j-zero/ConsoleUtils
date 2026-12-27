using System;
using System.Collections.Generic;
using System.Linq;

namespace bits
{
    /// <summary>What the tab key offers: commands at the start of the line, functions, constants and everything that was defined.</summary>
    public class Completion : IAutoCompleteHandler
    {
        readonly string[] _commands;
        readonly Func<IEnumerable<string>> _defined, _units;

        public Completion(string[] commands, Func<IEnumerable<string>> defined, Func<IEnumerable<string>> units)
        {
            _commands = commands;
            _defined = defined;
            _units = units;
        }

        /// <summary>Everything that can not be part of a name.</summary>
        public char[] Separators { get; set; } = Enumerable.Range(32, 95).Select(c => (char)c).Where(c => !char.IsLetterOrDigit(c) && c != '_').Concat("π√·×÷−").ToArray();

        public string[] GetSuggestions(string text, int index)
        {
            string word = text.Substring(index);
            string digits = string.Concat(word.TakeWhile(char.IsAsciiDigit)); // 2sq is 2*sqrt(
            string name = word.Substring(digits.Length);
            if (digits.Length > 0 && name.Length == 0)
                return Array.Empty<string>();

            string before = text.Substring(0, index);
            if (before.EndsWith(" in ") || before.EndsWith(" to ")) // 5 km in mi
                return _units().Where(u => u.StartsWith(name, StringComparison.Ordinal)).OrderBy(u => u, StringComparer.OrdinalIgnoreCase).ToArray();

            var defined = _defined().Where(d => d != "ans" && d.StartsWith(name, StringComparison.Ordinal));
            var names = new List<string>();
            if (word.Length > 0 || index == 0)
            {
                if (index == 0 && digits.Length == 0)
                    names.AddRange(_commands);
                names.AddRange(Functions.Known.SelectMany(k => k[0].Split(' ')).Where(f => f is not ("and" or "or" or "xor" or "not")).Select(f => f + "("));
                names.AddRange(Calculator.SpecialNames.Select(f => (f == "n" ? "N" : f) + "("));
                names.AddRange(new[] { "pi", "ans", "inf", "today", "now" });
            }
            // Sol becomes Solve( like in Mathematica
            bool upper = name.Length > 0 && char.IsUpper(name[0]);
            return names.Where(n => n.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                .Select(n => upper ? char.ToUpperInvariant(n[0]) + n.Substring(1) : n)
                .Concat(defined).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => digits + n).ToArray();
        }
    }
}
