using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

/// <param name="Left">Files of the project that the single page cannot carry.</param>
public record SinglePage(byte[] Content, IReadOnlyList<string> Left);

/// <summary>Turns a composition into something to be used outside Forge. Nothing here changes the project.</summary>
public static class Exporter
{
    // ---- Site

    /// <summary>The files to publish: without Forge's comments and the parts still to be placed by hand.</summary>
    public static List<OutputFile> Site(Composition composition) => composition.Files
        .Where(f => !IsAside(f.Path))
        .Select(f => ForgeFiles.ReadText(f.Content) is { } text && Composer.WithoutJoints(text.Text) is var clean && clean != text.Text ? f with { Content = text.ToBytes(clean) } : f)
        .ToList();

    /// <summary>Modules with a part that the base cannot receive: it stays out of the site.</summary>
    public static List<string> Aside(Composition composition) => composition.Files.Where(f => IsAside(f.Path)).Select(f => f.Path.Replace('\\', '/')).ToList();

    private static bool IsAside(string path) => path.Replace('\\', '/').StartsWith(Composer.ByHandFolder + "/", StringComparison.OrdinalIgnoreCase);

    public static void Zip(string path, IReadOnlyList<OutputFile> files) => ForgeFiles.Replace(path, stream =>
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        foreach (var file in files)
        {
            using var entry = zip.CreateEntry(file.Path.Replace('\\', '/')).Open();
            entry.Write(file.Content);
        }
    });

    /// <summary>The data with an example wherever one is missing, for what is shown before the project is complete.</summary>
    public static Dictionary<string, string> WithExamples(IEnumerable<TemplateField> fields, IReadOnlyDictionary<string, string> data)
    {
        var all = new Dictionary<string, string>(data);
        foreach (var field in fields.Where(f => !f.IsPicture))
            if (field.Resolve(data.GetValueOrDefault(field.Key)).Length == 0 || field.Problem(data.GetValueOrDefault(field.Key)) != null)
                all[field.Key] = field.Example;
        return all;
    }

    // ---- One page, one file

    private const string Attributes = @"(?:[^>""']|""[^""]*""|'[^']*')*";
    private static readonly Regex Token = new($@"<!--.*?-->|<script\b(?<script>{Attributes})>(?<code>.*?)</script\s*>|<style\b(?<style>{Attributes})>(?<css>.*?)</style\s*>|<(?<tag>[a-z][\w:-]*)(?<attributes>{Attributes})>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Attribute = new(@"(?<=\s)(?<name>[\w:-]+)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'>]+))", RegexOptions.Compiled);
    private static readonly Regex CssAddress = new(@"/\*.*?\*/|@import\s+(?:url\(\s*)?(?:""(?<import>[^""]*)""|'(?<import>[^']*)'|(?<import>[^\s""');]+))\s*\)?|url\(\s*(?:""(?<url>[^""]*)""|'(?<url>[^']*)'|(?<url>[^)""'\s]+))\s*\)",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The page with its styles, scripts, fonts and images inside.</summary>
    public static SinglePage Page(Composition composition)
    {
        if (composition.Page?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) != true)
            throw new ForgeException("Questo progetto non ha una pagina web da raccogliere in un file.");
        var files = Site(composition).ToDictionary(f => f.Path.Replace('\\', '/'), f => f.Content, StringComparer.OrdinalIgnoreCase);
        var page = composition.Page.Replace('\\', '/');
        var source = ForgeFiles.ReadText(files[page])!;
        var html = new Inliner(files, page).Html(source.Text, out var used);
        // An older encoding may not have the characters of the files now inside: the mark at the start wins over what the page declares.
        var encoding = source.Encoding is UTF8Encoding ? source.Encoding : Encoding.UTF8;
        return new(new TextContent(html, encoding).ToBytes(html), files.Keys.Where(f => !used.Contains(f)).ToList());
    }

    private class Inliner(IReadOnlyDictionary<string, byte[]> files, string page)
    {
        private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase) { page };
        private readonly Stack<string> _open = new();

        public string Html(string text, out HashSet<string> used)
        {
            used = _used;
            return Token.Replace(text, match =>
            {
                if (match.Groups["script"].Success)
                    // As an address the script keeps "defer" and "module"; written in the page it would run too early.
                    return Tag("script", match.Groups["script"].Value, (name, value) => name == "src" ? Data(page, value) : null) + match.Groups["code"].Value + "</script>";
                if (match.Groups["style"].Success)
                    return $"<style{match.Groups["style"].Value}>{Css(match.Groups["css"].Value, page)}</style>";
                if (!match.Groups["tag"].Success) return match.Value;
                var (tag, attributes) = (match.Groups["tag"].Value, match.Groups["attributes"].Value);
                return tag.Equals("link", StringComparison.OrdinalIgnoreCase) ? Link(match.Value, attributes) : Tag(tag, attributes, (name, value) => name switch
                {
                    "src" when tag.ToLowerInvariant() is not ("iframe" or "frame") => Data(page, value),
                    "poster" => Data(page, value),
                    "srcset" => Regex.Replace(value, @"(?<=^|,)(\s*)([^\s,]\S*)", m => m.Groups[1].Value + (Data(page, m.Groups[2].Value.TrimEnd(',')) ?? m.Groups[2].Value)),
                    "href" or "xlink:href" when tag.Equals("image", StringComparison.OrdinalIgnoreCase) => Data(page, value),
                    // A link to the page itself would look for a file that is no longer there.
                    "href" when tag.Equals("a", StringComparison.OrdinalIgnoreCase) && Find(page, value, out var fragment) == page => fragment.Length > 0 ? fragment : "#",
                    "style" when value.Contains("url(", StringComparison.OrdinalIgnoreCase) => Css(value, page),
                    _ => null
                });
            });
        }

        // The change receives the value already decoded, and null leaves the attribute as it is.
        private static string Tag(string name, string attributes, Func<string, string, string?> change) => $"<{name}" + Attribute.Replace(attributes, m =>
            change(m.Groups["name"].Value.ToLowerInvariant(), WebUtility.HtmlDecode(m.Groups["value"].Value)) is { } value ? $"{m.Groups["name"].Value}=\"{Placeholders.Encode(value)}\"" : m.Value) + ">";

        private string Link(string original, string attributes)
        {
            var values = Attribute.Matches(attributes).GroupBy(m => m.Groups["name"].Value.ToLowerInvariant()).ToDictionary(g => g.Key, g => WebUtility.HtmlDecode(g.First().Groups["value"].Value));
            if (!values.TryGetValue("href", out var address) || Find(page, address, out _) is not { } file) return original;
            var kinds = values.GetValueOrDefault("rel", "").ToLowerInvariant().Split(' ');
            if (kinds.Contains("stylesheet") && !kinds.Contains("alternate"))
            {
                var css = Sheet(file);
                return $"<style{(values.TryGetValue("media", out var media) ? $" media=\"{Placeholders.Encode(media)}\"" : "")}>\n{css.Replace("</", "<\\/")}\n</style>";
            }
            // Hints to fetch files early, and the card for installing the page: useless without the files beside it.
            if (kinds.Any(k => k is "preload" or "prefetch" or "modulepreload" or "manifest")) return "";
            return Tag("link", attributes, (name, value) => name == "href" ? Data(page, value) : null);
        }

        private string Sheet(string file)
        {
            _used.Add(file);
            if (_open.Contains(file)) return "";
            _open.Push(file);
            try { return ForgeFiles.ReadText(files[file]) is { } text ? Css(text.Text, file) : ""; }
            finally { _open.Pop(); }
        }

        private string Css(string css, string from) => CssAddress.Replace(css, m =>
            m.Groups["import"].Success ? Data(from, m.Groups["import"].Value) is { } sheet ? $"@import url(\"{sheet}\")" : m.Value
            : m.Groups["url"].Success && Data(from, m.Groups["url"].Value) is { } data ? $"url(\"{data}\")" : m.Value);

        private string? Data(string from, string address)
        {
            if (Find(from, address, out var fragment) is not { } file || file == page) return null;
            _used.Add(file);
            var bytes = file.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8.GetBytes(Sheet(file)) : files[file];
            return $"data:{TypeOf(file)};base64,{Convert.ToBase64String(bytes)}{fragment}";
        }

        /// <summary>The file of the project an address leads to, or null when it leads elsewhere.</summary>
        private string? Find(string from, string address, out string fragment)
        {
            fragment = "";
            address = address.Trim();
            if (address.Length == 0 || address[0] == '#' || address.StartsWith("//") || Regex.IsMatch(address, "^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)) return null;
            if (address.IndexOf('#') is >= 0 and var hash) (address, fragment) = (address[..hash], address[hash..]);
            if (address.IndexOf('?') is >= 0 and var query) address = address[..query];
            if (address.Length == 0) return from;
            var parts = new List<string>();
            var folder = address.StartsWith('/') ? "" : from.Contains('/') ? from[..from.LastIndexOf('/')] : "";
            foreach (var part in $"{folder}/{Uri.UnescapeDataString(address)}".Split('/', '\\'))
            {
                if (part == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                else if (part.Length > 0 && part is not ("." or "..")) parts.Add(part);
            }
            var path = string.Join('/', parts);
            if (!files.ContainsKey(path) && address.EndsWith('/')) path = path.Length == 0 ? "index.html" : path + "/index.html";
            return files.Keys.FirstOrDefault(f => f.Equals(path, StringComparison.OrdinalIgnoreCase));
        }

        private static string TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".css" => "text/css;charset=utf-8", ".js" or ".mjs" => "text/javascript;charset=utf-8", ".json" => "application/json",
            ".svg" => "image/svg+xml", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", ".avif" => "image/avif", ".ico" => "image/x-icon",
            ".woff2" => "font/woff2", ".woff" => "font/woff", ".ttf" => "font/ttf", ".otf" => "font/otf",
            ".mp4" => "video/mp4", ".webm" => "video/webm", ".mp3" => "audio/mpeg", ".ogg" => "audio/ogg", ".wav" => "audio/wav", ".vtt" => "text/vtt",
            _ => "application/octet-stream"
        };
    }

    // ---- One block

    private static readonly Regex Uses = new(@"var\(\s*(--[\w-]+)", RegexOptions.Compiled), Defines = new(@"(?<![\w-])(--[\w-]+)\s*:\s*([^;}]+)", RegexOptions.Compiled);

    /// <summary>A module on its own: its code already filled in, its files, the values it takes from the base and a page to try it.</summary>
    public static List<OutputFile> Block(Composition composition, Template module)
    {
        var parts = composition.Parts.Where(p => p.Template == module.Id).ToList();
        var pictures = module.Fields.Where(f => f.IsPicture).SelectMany(f => composition.Pictures.GetValueOrDefault(f.Key) ?? new()).Select(p => p.File.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = composition.Files.Where(f => !IsAside(f.Path) && (composition.Owners.GetValueOrDefault(f.Path) == module.Id || pictures.Contains(f.Path.Replace('\\', '/'))
            || parts.Any(p => p.Text.Contains(Placeholders.Link(p.Target ?? "index.html", f.Path), StringComparison.OrdinalIgnoreCase) && f.Path != p.Target))).ToList();
        if (parts.Count == 0 && files.Count == 0)
            throw new ForgeException($"\"{module.Name}\" non contiene niente da esportare.");

        // The parts stay as deep as the page, so the addresses inside them keep working.
        var folder = Path.GetDirectoryName(composition.Page ?? "") ?? "";
        var names = new HashSet<string>(files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        string Free(string name)
        {
            var path = Path.Combine(folder, name);
            for (var n = 2; !names.Add(path); n++) path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}-{n}{Path.GetExtension(name)}");
            return path;
        }
        var page = composition.Files.FirstOrDefault(f => f.Path == composition.Page) is { } found ? ForgeFiles.ReadText(found.Content)?.Text ?? "" : "";
        var headEnd = page.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        bool InHead(ModulePart p) => p.Target == composition.Page && page.IndexOf($"forge:{p.Joint}", StringComparison.Ordinal) is >= 0 and var at && at < headEnd;

        var notes = new StringBuilder($"{module.Name}\r\n\r\nQuesto blocco è stato esportato da ByStemo Forge, con i dati già inseriti.\r\n\r\n");
        var placed = new List<(ModulePart Part, string Path)>();
        foreach (var part in parts)
        {
            var path = Free(Path.GetFileName(part.File));
            placed.Add((part, path));
            files.Add(new(path, Encoding.UTF8.GetBytes(part.Text)));
            notes.Append($"- {path.Replace('\\', '/')}: ").Append(InHead(part) ? "va nella testa della pagina, prima di </head>."
                : part.Target == composition.Page ? part.Joint == Composer.SectionJoint ? "va nel corpo della pagina, dove vuoi il blocco." : "va in fondo alla pagina, prima di </body>."
                : part.Target != null ? $"nel progetto stava in {part.Target.Replace('\\', '/')}." : $"va nel punto \"{part.Joint}\".").Append("\r\n");
        }

        // Colours and fonts live in the base: without them the block would look different.
        var values = new Dictionary<string, string>();
        foreach (var css in composition.Files.Where(f => f.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)).Select(f => ForgeFiles.ReadText(f.Content)?.Text).Append(page))
            foreach (Match m in Defines.Matches(css ?? ""))
                values.TryAdd(m.Groups[1].Value, m.Groups[2].Value.Trim());
        var own = string.Concat(files.Select(f => ForgeFiles.ReadText(f.Content)?.Text));
        var needed = new List<string>();
        void Need(string text)
        {
            foreach (Match m in Uses.Matches(text))
                if (!needed.Contains(m.Groups[1].Value) && values.TryGetValue(m.Groups[1].Value, out var value))
                {
                    needed.Add(m.Groups[1].Value);
                    Need(value);
                }
        }
        Need(own);
        needed.RemoveAll(n => Regex.IsMatch(own, $@"(?<![\w-]){n}\s*:"));
        string? variables = null;
        if (needed.Count > 0)
        {
            variables = Free("variabili.css");
            files.Add(new(variables, Encoding.UTF8.GetBytes($"/* Colori, caratteri e misure che il blocco prende dalla base */\n:root {{\n{string.Concat(needed.Select(n => $"  {n}: {values[n]};\n"))}}}\n")));
            notes.Append($"- {variables.Replace('\\', '/')}: colori, caratteri e misure che il blocco prende dalla base. Collegalo alla pagina, o cambia i valori con i tuoi.\r\n");
        }
        if (module.IsHtml)
        {
            static string Wrap(ModulePart p) => Path.GetExtension(p.Target ?? "").ToLowerInvariant() switch { ".css" => $"<style>\n{p.Text}\n</style>", ".js" => $"<script>\n{p.Text}\n</script>", _ => p.Text.Trim('\r', '\n') };
            bool Above((ModulePart Part, string) x) => InHead(x.Part) || x.Part.Target?.EndsWith(".css", StringComparison.OrdinalIgnoreCase) == true;
            var trial = Free("prova.html");
            files.Add(new(trial, Encoding.UTF8.GetBytes($"""
                <!doctype html>
                <html lang="it">
                <head>
                  <meta charset="utf-8">
                  <meta name="viewport" content="width=device-width, initial-scale=1">
                  <title>{Placeholders.Encode(module.Name)}</title>
                  <style>body {"{"} margin: 0; font: 17px/1.6 system-ui, sans-serif; {"}"} *, *::before, *::after {"{"} box-sizing: border-box; {"}"}</style>
                {(variables != null ? "  <link rel=\"stylesheet\" href=\"variabili.css\">\n" : "")}{string.Join('\n', placed.Where(Above).Select(x => Wrap(x.Part)))}
                </head>
                <body>
                {string.Join('\n', placed.Where(x => !Above(x)).OrderBy(x => x.Part.Joint == Composer.SectionJoint ? 0 : 1).Select(x => Wrap(x.Part)))}
                </body>
                </html>

                """.Replace("\r\n", "\n"))));
            notes.Append($"- {trial.Replace('\\', '/')}: una pagina con il solo blocco, per vederlo nel browser.\r\n");
        }
        if (module.Steps.Count > 0)
            notes.Append("\r\nDa completare a mano:\r\n").Append(string.Concat(module.Steps.Select(s => $"- {s}\r\n")));
        files.Add(new(Path.Combine(folder, "LEGGIMI.txt"), Encoding.UTF8.GetBytes(notes.ToString())));
        return files;
    }

    // ---- List for the client

    /// <summary>What is left to do, in a form that opens everywhere and can be pasted into a message.</summary>
    public static string Steps(string project, IReadOnlyCollection<ManualStep> steps, IReadOnlySet<string> done, DateOnly today)
    {
        var text = new StringBuilder($"{project}: cose da fare\r\nAggiornato al {today:dd/MM/yyyy}\r\n");
        void Group(string title, char mark, IEnumerable<string> lines)
        {
            var list = lines.Distinct().ToList();
            if (list.Count > 0) text.Append($"\r\n{title}\r\n").Append(string.Concat(list.Select(l => $"[{mark}] {l}\r\n")));
        }
        Group("Da completare", ' ', steps.Where(s => !done.Contains(s.Text)).Select(s => s.Text));
        Group("Già fatto", 'x', steps.Where(s => done.Contains(s.Text)).Select(s => s.Text));
        if (steps.Count == 0) text.Append("\r\nNon c'è niente da completare.\r\n");
        return text.ToString();
    }
}
