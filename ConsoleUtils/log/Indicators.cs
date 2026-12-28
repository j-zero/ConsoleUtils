using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace lognote
{
    /// <summary>
    /// Finds addresses, hashes and so on in the notes, also if they are written so that nobody clicks them (hxxp, [.]).
    /// This is only a help, a person has to check the list.
    /// </summary>
    internal static class Indicators
    {
        public static readonly string[] Kinds = { "IPv4", "IPv6", "URL", "Domain", "E-Mail", "MD5", "SHA-1", "SHA-256", "CVE" };

        const string Label = @"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?";
        static readonly RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Url = new Regex(@"\bhttps?://[^\s<>""'`]+", Options);
        static readonly Regex Mail = new Regex($@"\b[a-z0-9._%+-]+@(?:{Label}\.)+[a-z]{{2,24}}\b", Options);
        static readonly Regex Domain = new Regex($@"(?<![\w.\\/@-])(?:{Label}\.)+(?<top>[a-z]{{2,24}}|xn--[a-z0-9-]+)(?![\w\\(-]|\.\w)", Options);
        static readonly Regex V4 = new Regex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d]|\.\d)", Options);
        static readonly Regex V6 = new Regex(@"(?<![\w:.])[0-9a-f:]*:[0-9a-f:]*:[0-9a-f:]*(?:%\w+)?(?![\w:])", Options);
        static readonly Regex Hash = new Regex(@"(?<![0-9a-z])(?:[0-9a-f]{64}|[0-9a-f]{40}|[0-9a-f]{32})(?![0-9a-z])", Options);
        static readonly Regex Cve = new Regex(@"\bCVE-\d{4}-\d{4,7}\b", Options);

        // names of files look like domains
        static readonly HashSet<string> Files = new(("exe dll sys bat cmd ps1 psm1 vbs js jse wsf hta msi lnk scr txt log csv json xml yml yaml ini cfg conf doc docx docm xls xlsx xlsm ppt pptx pdf rtf " +
            "png jpg jpeg gif bmp webp svg ico zip rar gz tar iso img bin dat tmp bak evtx etl pcap pcapng dmp reg md html htm php asp aspx jsp css cs cpp java class jar py rb go rs sh so ko db sqlite sln csproj local localdomain lan internal").Split(' '), StringComparer.OrdinalIgnoreCase);

        /// <summary>hxxps://evil[.]example as it really is.</summary>
        static string Refang(string text) => Regex.Replace(Regex.Replace(Regex.Replace(text, @"\[\.\]|\(\.\)|\[dot\]", ".", Options), @"\bhxxp(?=s?(?:\[:\]|:))", "http", Options), @"\[:\]", ":").Replace("[@]", "@");

        /// <summary>Written so that no program makes a link of it.</summary>
        public static string Defang(string kind, string value) => kind switch
        {
            "URL" => Regex.Replace(value, @"^http(s?)://([^/?#]*)", m => $"hxxp{m.Groups[1].Value.ToLowerInvariant()}://{m.Groups[2].Value.Replace(".", "[.]")}", Options),
            "IPv4" or "Domain" => value.Replace(".", "[.]"),
            "E-Mail" => value.Replace("@", "[@]").Replace(".", "[.]"),
            "IPv6" => value.Replace(":", "[:]"),
            _ => value
        };

        /// <returns>Each value once, with the first note that has it.</returns>
        public static List<(string Kind, string Value, Note First)> Find(IEnumerable<Note> notes)
        {
            var found = new Dictionary<(string, string), Note>();
            foreach (var note in notes)
            {
                string text = Refang(Note.ReplaceImages(note.Text, _ => " ")); // names of images are no findings
                void Add(string kind, string value) => found.TryAdd((kind, kind == "URL" ? value : kind == "CVE" ? value.ToUpperInvariant() : value.ToLowerInvariant()), note);

                foreach (Match m in Url.Matches(text))
                {
                    string url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}');
                    Add("URL", url);
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                        AddHost(uri.Host.Trim('[', ']'));
                }
                text = Url.Replace(text, " ");
                foreach (Match m in Mail.Matches(text)) Add("E-Mail", m.Value);
                text = Mail.Replace(text, " ");
                foreach (Match m in V4.Matches(text)) AddHost(m.Value);
                foreach (Match m in V6.Matches(text)) AddHost(m.Value);
                foreach (Match m in Hash.Matches(text)) Add(m.Length == 32 ? "MD5" : m.Length == 40 ? "SHA-1" : "SHA-256", m.Value);
                foreach (Match m in Cve.Matches(text)) Add("CVE", m.Value);
                foreach (Match m in Domain.Matches(text))
                {
                    string top = m.Groups["top"].Value;
                    if (!Files.Contains(top) && (top == top.ToLowerInvariant() || m.Value == m.Value.ToUpperInvariant())) // not System.Drawing
                        Add("Domain", m.Value);
                }

                void AddHost(string host)
                {
                    if (V4.Match(host).Length == host.Length && host.Length > 0)
                    {
                        if (host.Split('.').All(p => int.Parse(p) <= 255 && (p.Length == 1 || p[0] != '0'))) Add("IPv4", host);
                    }
                    else if (host.Contains(':'))
                    {
                        if (host.Any(char.IsLetterOrDigit) && IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6) Add("IPv6", host);
                    }
                    else if (host.Contains('.'))
                        Add("Domain", host);
                }
            }
            return found.Select(f => (f.Key.Item1, f.Key.Item2, f.Value)).OrderBy(f => Array.IndexOf(Kinds, f.Item1)).ToList();
        }
    }
}
