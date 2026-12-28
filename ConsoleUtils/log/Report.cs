using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace lognote
{
    /// <summary>Makes a document of the notes: HTML in one file with the images inside, or Markdown.</summary>
    internal sealed class Report
    {
        readonly Store store;
        readonly List<Note> notes;
        readonly CultureInfo culture;
        readonly bool german;

        public string Title { get; init; }
        public string Author { get; init; } = "";
        public bool WithIndicators { get; init; } = true;

        public Report(Store store, IEnumerable<Note> notes, string language)
        {
            this.store = store;
            this.notes = notes.OrderBy(n => n.Time).ToList(); // the time counts, not the order in the file
            german = language == "de";
            culture = CultureInfo.InvariantCulture;
        }

        string Say(string english, string other) => german ? other : english;

        static readonly string[] Weekdays = { "Sonntag", "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag" };

        string Day(DateTime time) => german ? $"{Weekdays[(int)time.DayOfWeek]}, {time:dd'.'MM'.'yyyy}" : time.ToString("dddd, yyyy-MM-dd", culture);
        string Moment(DateTime time) => time.ToString(german ? "dd'.'MM'.'yyyy HH':'mm" : "yyyy-MM-dd HH':'mm", culture);

        /// <summary>The notes have no time zone, they were written in the one of this computer.</summary>
        static string Zone(DateTime time)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(time);
            return $"UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}";
        }

        List<(string Name, string Value)> Facts()
        {
            var facts = new List<(string, string)>();
            if (Author != "") facts.Add((Say("Author", "Verfasst von"), Author));
            string first = Zone(notes[0].Time), last = Zone(notes[^1].Time);
            facts.Add((Say("Period", "Zeitraum"), $"{Moment(notes[0].Time)} – {Moment(notes[^1].Time)} ({(first == last ? first : first + " / " + last)})"));
            facts.Add((Say("Entries", "Einträge"), notes.Count.ToString(culture)));
            facts.Add((Say("Created", "Erstellt"), Moment(store.Now())));
            return facts;
        }

        // ---- the parts of a note ------------------------------------------------------------------

        enum Kind { Text, Code, Image, Task, Bullet }

        /// <summary>A note that begins with ## is the heading of a section.</summary>
        static string Heading(Note note) => note.Text.StartsWith("## ") ? note.Text.Split('\n')[0].Substring(3).Trim() : null;

        static IEnumerable<(Kind Kind, string Text)> Parts(Note note)
        {
            var lines = note.Text.Split('\n').Skip(Heading(note) != null ? 1 : 0).ToList();
            var text = new List<string>();
            var result = new List<(Kind, string)>();
            void Flush()
            {
                string joined = string.Join("\n", text).Trim('\n');
                if (joined.Trim() != "") result.Add((Kind.Text, joined));
                text.Clear();
            }
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].StartsWith("```"))
                {
                    int end = lines.FindIndex(i + 1, l => l.TrimEnd() == "```");
                    if (end > 0)
                    {
                        Flush();
                        result.Add((Kind.Code, string.Join("\n", lines.GetRange(i + 1, end - i - 1))));
                        i = end;
                        continue;
                    }
                }
                if (Regex.IsMatch(lines[i], @"^\[[ xX]\](\s|$)"))
                {
                    Flush();
                    result.Add((Kind.Task, lines[i]));
                    continue;
                }
                if (Regex.IsMatch(lines[i], @"^[-*] \S"))
                {
                    Flush();
                    result.Add((Kind.Bullet, lines[i].Substring(2)));
                    continue;
                }
                var images = Note.ImagesOf(lines[i]).ToList();
                string rest = images.Count == 0 ? lines[i] : Regex.Replace(Note.ReplaceImages(lines[i], _ => " "), " {2,}", " ").Trim();
                if (images.Count == 0 || rest != "")
                    text.Add(rest);
                if (images.Count > 0)
                    Flush();
                result.AddRange(images.Select(name => (Kind.Image, name)));
            }
            Flush();
            return result;
        }

        List<(string Name, string Hash)> ImageHashes() => notes.SelectMany(n => n.Images.Select(i => (Name: i, Path: store.FindImage(n.Topic, i)))).Where(i => i.Path != null).DistinctBy(i => i.Name)
            .Select(i => (i.Name, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(i.Path))))).ToList();

        /// <summary>How many images are missing, for a warning.</summary>
        public int MissingImages => notes.SelectMany(n => n.Images.Select(i => store.FindImage(n.Topic, i))).Count(p => p == null);

        // ---- HTML ---------------------------------------------------------------------------------

        static string Escape(string text) => WebUtility.HtmlEncode(text);

        /// <summary>`code` is the only markup inside of a line. There are no links, nobody should click an address of an attacker.</summary>
        static string Inline(string text) => string.Concat(Regex.Split(text, "(`[^`\n]+`)").Select(p => p.Length > 2 && p[0] == '`' && p[^1] == '`' ? $"<code>{Escape(p.Trim('`'))}</code>" : Escape(p)));

        const string Style = """
            :root { color-scheme: light; --text: #24292f; --dim: #6a737d; --line: #d8dee4; --soft: #f6f8fa; --accent: #b3164f; }
            * { box-sizing: border-box; }
            body { font: 15px/1.55 "Segoe UI", "Noto Sans", Helvetica, Arial, sans-serif; color: var(--text); background: #fff; max-width: 1000px; margin: 0 auto; padding: 40px 28px 80px; }
            h1 { font-size: 28px; line-height: 1.25; margin: 0 0 14px; overflow-wrap: anywhere; }
            h2 { font-size: 21px; margin: 44px 0 14px; padding-bottom: 6px; border-bottom: 2px solid var(--accent); overflow-wrap: anywhere; }
            h3 { font-size: 15px; margin: 28px 0 10px; color: var(--dim); font-weight: 600; }
            dl { display: grid; grid-template-columns: max-content 1fr; gap: 3px 18px; margin: 0 0 10px; }
            dt { color: var(--dim); } dd { margin: 0; }
            nav ol { margin: 0; padding-left: 22px; } nav a { color: inherit; }
            .entry { display: grid; grid-template-columns: 74px minmax(0, 1fr); gap: 18px; padding: 9px 0; border-top: 1px solid var(--line); }
            .entry > time { color: var(--dim); font: 13px/1.8 Consolas, "Noto Sans Mono", Menlo, monospace; }
            .entry p { margin: 0 0 8px; white-space: pre-wrap; overflow-wrap: anywhere; }
            .entry ul { margin: 0 0 8px; padding-left: 20px; } .entry li { overflow-wrap: anywhere; }
            .entry ul.tasks { list-style: none; padding-left: 0; }
            .entry > div > :last-child { margin-bottom: 0; }
            .topic { color: var(--dim); font-size: 13px; }
            code, pre { font-family: Consolas, "Noto Sans Mono", Menlo, monospace; font-size: 13px; }
            code { background: var(--soft); padding: 1px 4px; border-radius: 4px; }
            pre { background: var(--soft); border: 1px solid var(--line); border-radius: 6px; padding: 10px 12px; margin: 0 0 8px; white-space: pre-wrap; overflow-wrap: anywhere; line-height: 1.45; }
            figure { margin: 4px 0 10px; } figure img { max-width: 100%; height: auto; border: 1px solid var(--line); border-radius: 6px; display: block; }
            figcaption { color: var(--dim); font-size: 13px; margin-top: 5px; overflow-wrap: anywhere; }
            table { border-collapse: collapse; width: 100%; } th, td { text-align: left; vertical-align: top; padding: 5px 12px 5px 0; border-top: 1px solid var(--line); }
            th { color: var(--dim); font-weight: 600; border-top: 0; } td.value { font-family: Consolas, "Noto Sans Mono", Menlo, monospace; font-size: 13px; overflow-wrap: anywhere; }
            td:not(.value) { white-space: nowrap; } .note { color: var(--dim); font-size: 13px; }
            @media (max-width: 600px) { body { padding: 20px 14px; } .entry { grid-template-columns: 1fr; gap: 2px; } }
            @media print { body { max-width: none; padding: 0; font-size: 11pt; } h2, h3 { break-after: avoid; } figure, tr { break-inside: avoid; } figure img { max-height: 22cm; width: auto; } @page { margin: 18mm 16mm; } }
            """;

        public string ToHtml()
        {
            var html = new StringBuilder();
            // no scripts and nothing from other servers, whatever somebody has pasted
            html.Append($"<!DOCTYPE html>\n<html lang=\"{(german ? "de" : "en")}\">\n<head>\n<meta charset=\"utf-8\">\n<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\">\n")
                .Append($"<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>{Escape(Title)}</title>\n<style>\n{Style}\n</style>\n</head>\n<body>\n<header>\n<h1>{Escape(Title)}</h1>\n<dl>\n");
            foreach (var (name, value) in Facts())
                html.Append($"<dt>{Escape(name)}</dt><dd>{Escape(value)}</dd>\n");
            html.Append("</dl>\n</header>\n");

            var indicators = WithIndicators ? Indicators.Find(notes) : new();
            var hashes = ImageHashes();
            var headings = notes.Select(Heading).Where(h => h != null).ToList();
            if (headings.Count > 1)
            {
                html.Append($"<nav>\n<h2>{Say("Contents", "Inhalt")}</h2>\n<ol>\n");
                for (int i = 0; i < headings.Count; i++)
                    html.Append($"<li><a href=\"#s{i + 1}\">{Escape(headings[i])}</a></li>\n");
                if (indicators.Count > 0) html.Append($"<li><a href=\"#indicators\">{Say("Indicators", "Indikatoren")}</a></li>\n");
                if (hashes.Count > 0) html.Append($"<li><a href=\"#images\">{Say("Images", "Abbildungen")}</a></li>\n");
                html.Append("</ol>\n</nav>\n");
            }

            html.Append("<main>\n");
            if (Heading(notes[0]) == null)
                html.Append($"<h2>{Say("Timeline", "Verlauf")}</h2>\n");
            int section = 0, figure = 0;
            DateTime day = default;
            bool severalTopics = notes.Select(n => n.Topic).Distinct().Count() > 1;
            foreach (var note in notes)
            {
                if (Heading(note) is { } heading)
                {
                    html.Append($"<h2 id=\"s{++section}\">{Escape(heading)}</h2>\n");
                    day = default;
                }
                var parts = Parts(note).ToList();
                if (parts.Count == 0)
                    continue;
                if (note.Time.Date != day)
                    html.Append($"<h3>{Day(day = note.Time.Date)}</h3>\n");
                html.Append($"<div class=\"entry\">\n<time datetime=\"{note.Time:yyyy-MM-dd'T'HH:mm:ss}\">{note.Time:HH':'mm':'ss}</time>\n<div>\n");
                if (severalTopics)
                    html.Append($"<div class=\"topic\">{Escape(note.Topic)}</div>\n");
                for (int i = 0; i < parts.Count; i++)
                {
                    var (kind, text) = parts[i];
                    if (kind == Kind.Text) html.Append($"<p>{Inline(text)}</p>\n");
                    else if (kind == Kind.Code) html.Append($"<pre>{Escape(text)}</pre>\n");
                    else if (kind == Kind.Image) AppendImage(html, note, text, ++figure);
                    else
                    {
                        if (i == 0 || parts[i - 1].Kind != kind) html.Append(kind == Kind.Task ? "<ul class=\"tasks\">\n" : "<ul>\n");
                        html.Append(kind == Kind.Task ? $"<li>{(text[1] == ' ' ? "☐" : "☑")} {Inline(text.Substring(3).Trim())}</li>\n" : $"<li>{Inline(text)}</li>\n");
                        if (i == parts.Count - 1 || parts[i + 1].Kind != kind) html.Append("</ul>\n");
                    }
                }
                html.Append("</div>\n</div>\n");
            }
            html.Append("</main>\n");

            if (indicators.Count > 0)
            {
                html.Append($"<section>\n<h2 id=\"indicators\">{Say("Indicators", "Indikatoren")}</h2>\n<p class=\"note\">{IndicatorNote}</p>\n<table>\n<tr><th>{Say("Type", "Typ")}</th><th>{Say("Value", "Wert")}</th><th>{Say("First mentioned", "Zuerst erwähnt")}</th></tr>\n");
                foreach (var (kind, value, first) in indicators)
                    html.Append($"<tr><td>{kind}</td><td class=\"value\">{Escape(Indicators.Defang(kind, value))}</td><td>{Moment(first.Time)}</td></tr>\n");
                html.Append("</table>\n</section>\n");
            }
            if (hashes.Count > 0)
            {
                html.Append($"<section>\n<h2 id=\"images\">{Say("Images", "Abbildungen")}</h2>\n<table>\n<tr><th>{Say("File", "Datei")}</th><th>SHA-256</th></tr>\n");
                foreach (var (name, hash) in hashes)
                    html.Append($"<tr><td>{Escape(name)}</td><td class=\"value\">{hash}</td></tr>\n");
                html.Append("</table>\n</section>\n");
            }
            return html.Append("</body>\n</html>\n").ToString();
        }

        string IndicatorNote => Say("Found automatically in the entries, please check. Dots are written as [.] so that nothing can be clicked by accident.",
            "Automatisch aus den Einträgen gesammelt, bitte prüfen. Punkte stehen als [.], damit nichts versehentlich angeklickt wird.");

        void AppendImage(StringBuilder html, Note note, string name, int figure)
        {
            string path = store.FindImage(note.Topic, name), label = Say("Figure", "Abbildung");
            if (path == null)
            {
                html.Append($"<p><em>{label} {figure}: {Escape(name)} – {Say("the file is missing", "die Datei fehlt")}</em></p>\n");
                return;
            }
            string type = Path.GetExtension(path).ToLowerInvariant() switch { ".jpg" or ".jpeg" => "jpeg", ".svg" => "svg+xml", ".tif" or ".tiff" => "tiff", var other => other.Substring(1) };
            html.Append($"<figure>\n<img alt=\"{label} {figure}\" src=\"data:image/{type};base64,").Append(Convert.ToBase64String(File.ReadAllBytes(path)))
                .Append($"\">\n<figcaption>{label} {figure}: {Escape(name)}</figcaption>\n</figure>\n");
        }

        // ---- Markdown -----------------------------------------------------------------------------

        /// <param name="imagePath">The path of an image for the document.</param>
        public string ToMarkdown(Func<string, string> imagePath)
        {
            static string Plain(string text) => Regex.Replace(text, @"([\\*_<>\[\]#|])", @"\$1");
            static string Line(string text) => string.Concat(Regex.Split(text, "(`[^`\n]+`)").Select(p => p.Length > 2 && p[0] == '`' && p[^1] == '`' ? p : Plain(p)));
            static string Fence(string text) => new string('`', Math.Max(3, Regex.Matches(text, "`+").Select(m => m.Length + 1).DefaultIfEmpty().Max()));

            var md = new StringBuilder($"# {Plain(Title)}\n\n");
            foreach (var (name, value) in Facts())
                md.Append($"- **{name}:** {Plain(value)}\n");
            if (Heading(notes[0]) == null)
                md.Append($"\n## {Say("Timeline", "Verlauf")}\n");
            DateTime day = default;
            int figure = 0;
            bool severalTopics = notes.Select(n => n.Topic).Distinct().Count() > 1;
            foreach (var note in notes)
            {
                if (Heading(note) is { } heading)
                {
                    md.Append($"\n## {Plain(heading)}\n");
                    day = default;
                }
                var parts = Parts(note).ToList();
                if (parts.Count == 0)
                    continue;
                if (note.Time.Date != day)
                    md.Append($"\n### {Day(day = note.Time.Date)}\n");
                md.Append($"\n**{note.Time:HH':'mm':'ss}**{(severalTopics ? " · " + Plain(note.Topic) : "")}\n");
                Kind? before = null;
                foreach (var (kind, text) in parts)
                {
                    if (kind != before || kind is not (Kind.Task or Kind.Bullet))
                        md.Append('\n');
                    before = kind;
                    if (kind == Kind.Text) md.Append(Line(text).Replace("\n", "  \n")).Append('\n');
                    else if (kind == Kind.Code) md.Append($"{Fence(text)}\n{text}\n{Fence(text)}\n");
                    else if (kind == Kind.Task) md.Append($"- [{(text[1] == ' ' ? ' ' : 'x')}] {Line(text.Substring(3).Trim())}\n");
                    else if (kind == Kind.Bullet) md.Append($"- {Line(text)}\n");
                    else
                    {
                        string label = $"{Say("Figure", "Abbildung")} {++figure}: {Plain(text)}", path = store.FindImage(note.Topic, text);
                        md.Append(path == null ? $"*{label} – {Say("the file is missing", "die Datei fehlt")}*\n" : $"![{label}](<{imagePath(path).Replace('\\', '/')}>)\n");
                    }
                }
            }
            var indicators = WithIndicators ? Indicators.Find(notes) : new();
            if (indicators.Count > 0)
            {
                md.Append($"\n## {Say("Indicators", "Indikatoren")}\n\n{Plain(IndicatorNote)}\n\n| {Say("Type", "Typ")} | {Say("Value", "Wert")} | {Say("First mentioned", "Zuerst erwähnt")} |\n|---|---|---|\n");
                foreach (var (kind, value, first) in indicators)
                    md.Append($"| {kind} | `{Indicators.Defang(kind, value).Replace("|", "%7C").Replace("`", "%60")}` | {Moment(first.Time)} |\n");
            }
            var hashes = ImageHashes();
            if (hashes.Count > 0)
            {
                md.Append($"\n## {Say("Images", "Abbildungen")}\n\n| {Say("File", "Datei")} | SHA-256 |\n|---|---|\n");
                foreach (var (name, hash) in hashes)
                    md.Append($"| {Plain(name)} | `{hash}` |\n");
            }
            return md.ToString();
        }
    }
}
