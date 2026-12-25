using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

/// <summary>A value found in a finished project that becomes a field of the new template.</summary>
public class Variable
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Type { get; set; } = TemplateField.Text;
    public string Value { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool Required { get; set; }
    /// <summary>For images: the proportions kept by the neutral picture that takes their place.</summary>
    public int Width { get; set; } = 1200;
    public int Height { get; set; } = 800;
}

public record SourceFile(string Path, TextContent? Text);

/// <summary>A stretch of a file that would be replaced, or a leftover word to read again.</summary>
public record Hit(int Index, int Length, string? Marker, string? Key);

/// <summary>Turns a finished project into a template. The project itself is only read.</summary>
public class Extractor
{
    private const int MaxFiles = 3000;
    private const long MaxBytes = 300_000_000;
    private static readonly string[] SkippedFolders = { ".git", ".svn", ".vs", ".idea", "node_modules", "bin", "obj", ".next", ".astro", ".vercel", ".wrangler", ".cache", "__pycache__" };
    private static readonly string[] BuiltFolders = { "dist", "build", "out" };
    private static readonly string[] SecretEndings = { ".pem", ".key", ".pfx", ".p12", ".keystore", ".jks" };
    private static readonly string[] CommonWords = { "della", "delle", "dello", "degli", "alla", "alle", "dalla", "nella", "sulla", "casa", "bar", "con", "per", "the", "and" };

    public string Root { get; }
    public List<SourceFile> Files { get; } = new();
    public List<string> Skipped { get; } = new();

    public Extractor(string root)
    {
        Root = root;
        if (!Directory.Exists(root))
            throw new ForgeException("La cartella non esiste.");
        var built = File.Exists(Path.Combine(root, "package.json"));
        List<string> list;
        try
        {
            list = ForgeFiles.List(root, relative =>
            {
                var skip = IsSkipped(relative, built);
                if (skip) Skipped.Add(relative);
                return skip;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Una parte della cartella non è leggibile.", ex);
        }
        if (list.Count == 0)
            throw new ForgeException("La cartella non contiene file da usare.");
        if (list.Count > MaxFiles || list.Sum(f => new FileInfo(Path.Combine(root, f)).Length) > MaxBytes)
            throw new ForgeException("La cartella è troppo grande per un modello. Scegli quella di un singolo progetto.");
        foreach (var file in list)
            Files.Add(new(file, ForgeFiles.ReadText(File.ReadAllBytes(Path.Combine(root, file)))));
    }

    /// <summary>Tools, builds, secrets and Forge's own files: never part of a template nor of a preview.</summary>
    internal static bool IsSkipped(string relative, bool built)
    {
        var name = Path.GetFileName(relative);
        return SkippedFolders.Contains(name, StringComparer.OrdinalIgnoreCase)
            || built && BuiltFolders.Contains(relative, StringComparer.OrdinalIgnoreCase)
            || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)
            || SecretEndings.Contains(Path.GetExtension(name).ToLowerInvariant())
            || name.StartsWith("id_rsa", StringComparison.OrdinalIgnoreCase) || name.StartsWith("id_ed25519", StringComparison.OrdinalIgnoreCase)
            || name is ProjectRecord.FileName or ProjectRecord.StepsName or "Thumbs.db" or ".DS_Store";
    }

    /// <summary>The files of a finished project, without what is skipped.</summary>
    internal static List<string> ListProject(string root)
    {
        var built = File.Exists(Path.Combine(root, "package.json"));
        var list = ForgeFiles.List(root, relative => IsSkipped(relative, built));
        if (list.Count > MaxFiles || list.Sum(f => new FileInfo(Path.Combine(root, f)).Length) > MaxBytes)
            throw new ForgeException("La cartella è troppo grande. Scegli quella di un singolo progetto.");
        return list;
    }

    public string? MainPage => Files.Where(f => f.Text != null && f.Path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        .OrderBy(f => f.Path.Equals("index.html", StringComparison.OrdinalIgnoreCase) ? 0 : 1 + f.Path.Count(ch => ch == '\\')).FirstOrDefault()?.Path;

    // ---- Suggestions

    public List<Variable> Suggest()
    {
        var found = new List<Variable>();
        var page = Files.FirstOrDefault(f => f.Path == MainPage)?.Text?.Text ?? string.Empty;
        var all = string.Join("\n", Files.Where(f => f.Text != null && IsWeb(f.Path)).Select(f => f.Text!.Text));
        void Add(string key, string label, string type, string? value, bool required = false, bool enabled = true)
        {
            value = value == null ? null : Regex.Replace(Placeholders.Decode(value), @"\s+", " ").Trim();
            if (value is { Length: >= 2 and <= 200 } && found.All(v => v.Key != key && v.Value != value))
                found.Add(new() { Key = key, Label = label, Type = type, Value = value, Required = required, Enabled = enabled });
        }
        string? First(string text, string pattern) => Regex.Match(text, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } m ? m.Groups[1].Value : null;

        var title = First(page, "<title[^>]*>(.*?)</title>");
        Add("NOME_CLIENTE", "Nome", TemplateField.Text, title == null ? null : Regex.Split(title, @"\s+[-—–|·]\s+|\s*[—|]\s*")[0], required: true);
        var phone = First(all, @"href=[""']tel:[^""']*[""'][^>]*>[^<\d+]*(\+?\d[\d\s./-]{5,}\d)") ?? First(all, @"href=[""']tel:(\+?[\d\s./-]{6,})[""']");
        Add("TELEFONO", "Telefono", TemplateField.Phone, phone, required: true);
        // Other numbers of the same client, such as a mobile phone.
        foreach (var other in Regex.Matches(Regex.Replace(page, "<(script|style)[^>]*>.*?</\\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase),
                     @"(?<![\w#.,/=-])(?:\+39[ .]?)?(?:3\d{2}|0\d{1,3})[ ./-]?\d{3,4}[ .-]?\d{3,4}(?![\w-])").Select(m => m.Value)
                 .Where(n => phone != null && Placeholders.Tel(n) != Placeholders.Tel(phone)).DistinctBy(Placeholders.Tel).Take(2).ToList())
            Add(found.Any(v => v.Key == "TELEFONO_2") ? "TELEFONO_3" : "TELEFONO_2", found.Any(v => v.Key == "TELEFONO_2") ? "Terzo telefono" : "Secondo telefono", TemplateField.Phone, other);
        Add("EMAIL", "Email", TemplateField.Email, First(all, @"mailto:([^""'?\s>]+@[^""'?\s>]+)"), required: true);
        Add("INDIRIZZO", "Indirizzo", TemplateField.Text, First(all, "\"streetAddress\"\\s*:\\s*\"([^\"]+)\"") ?? First(all, "<address[^>]*>([^<]+)</address>"));

        // Colours declared once at the top of the style sheets.
        var colors = Regex.Matches(string.Concat(Regex.Matches(all, @":root\s*\{([^}]*)\}").Select(m => m.Groups[1].Value)), @"--([\w-]+)\s*:\s*(#[0-9a-fA-F]{6})\b")
            .Select(m => (Name: m.Groups[1].Value, Hex: m.Groups[2].Value)).DistinctBy(c => c.Hex.ToUpperInvariant()).ToList();
        // The main colour is the vivid one used the most, not simply the brightest.
        var main = colors.OrderByDescending(c => Vividness(c.Hex) >= 70 ? 1 + Regex.Matches(all, $@"var\(\s*--{Regex.Escape(c.Name)}\s*[,)]").Count : 0)
            .ThenByDescending(c => Vividness(c.Hex)).FirstOrDefault();
        if (main.Hex != null)
        {
            var ground = colors.FirstOrDefault(c => Regex.IsMatch(c.Name, "^(bg|back|sfondo|paper|cream|bone|chalk|sand|colore-sfondo)", RegexOptions.IgnoreCase) && c != main);
            var ink = colors.FirstOrDefault(c => Regex.IsMatch(c.Name, "^(ink|text|testo|colore-testo)", RegexOptions.IgnoreCase) && c != main);
            Add("COLORE_PRINCIPALE", "Colore principale", TemplateField.Color, main.Hex);
            if (ground.Hex != null) Add("COLORE_SFONDO", "Colore di sfondo", TemplateField.Color, ground.Hex);
            if (ink.Hex != null) Add("COLORE_TESTO", "Colore del testo", TemplateField.Color, ink.Hex, enabled: false);
            foreach (var color in colors.Where(c => c != main && c != ground && c != ink).Take(5))
                Add("COLORE_" + KeyFrom(color.Name), $"Colore {color.Name}", TemplateField.Color, color.Hex, enabled: false);
        }
        return found;
    }

    /// <summary>Images shown by the pages. The user says which ones change from client to client.</summary>
    public List<Variable> SuggestPictures()
    {
        var found = new List<Variable>();
        foreach (var path in Files.Select(f => f.Path).Where(Picture.IsPicture))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var label = name.Contains("logo", StringComparison.OrdinalIgnoreCase) ? "Logo" : Regex.Replace(name, @"[-_\s]+", " ").Trim();
            if (label.Length == 0) label = "Immagine";
            label = char.ToUpper(label[0]) + label[1..];
            var variable = new Variable { Type = TemplateField.Image, Value = path.Replace('\\', '/'), Enabled = true };
            if (!Files.Any(f => f.Text != null && f.Path != path && FindPicture(f.Text.Text, f.Path, variable.Value).Any())) continue;
            for (var n = 1; variable.Key.Length == 0 || found.Any(v => v.Key == variable.Key); n++)
                (variable.Label, variable.Key) = n == 1 ? (label, KeyFrom(label)) : ($"{label} {n}", KeyFrom($"{label} {n}"));
            variable.Enabled = false;
            found.Add(variable);
        }
        return found;
    }

    // The same image may be written from the page, from the root of the site or from a style sheet beside it.
    private static IEnumerable<Match> FindPicture(string text, string path, string picture)
    {
        var near = Placeholders.Link(path, picture.Replace('/', '\\'));
        var far = Placeholders.Link("index.html", picture.Replace('/', '\\'));
        string Forms(string link) => string.Join('|', new[] { link, Uri.UnescapeDataString(link), Placeholders.Encode(Uri.UnescapeDataString(link)) }.Distinct().Select(Regex.Escape));
        return Regex.Matches(text, $@"(?<=^|[""'(\s=,])(?:(?:\./)?(?:{Forms(near)})|/(?:{Forms(far)}))(?=[""')\s?#,]|$)");
    }

    public static string KeyFrom(string label)
    {
        var key = Placeholders.Slug(label).Replace('-', '_').ToUpperInvariant();
        return key.Length == 0 ? "CAMPO" : char.IsDigit(key[0]) ? "CAMPO_" + key : key;
    }

    private static bool IsWeb(string path) => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm" or ".css" or ".astro" or ".vue" or ".php" or ".jsx" or ".tsx";

    private static double Vividness(string hex)
    {
        var c = new[] { 1, 3, 5 }.Select(i => Convert.ToInt32(hex.Substring(i, 2), 16)).ToArray();
        return c.Max() - c.Min();
    }

    // ---- Replacement

    /// <summary>Where the variables appear in a file. A single pass, longest value first, so nothing is replaced twice.</summary>
    public static List<Hit> Find(string text, string path, IEnumerable<Variable> variables)
    {
        var html = Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm" or ".xml" or ".svg" or ".php" or ".astro" or ".vue";
        var hits = new List<Hit>();
        var active = variables.Where(v => v.Enabled && v.Value.Trim().Length >= 2).ToList();
        void Take(int index, int length, string marker, string key)
        {
            if (hits.All(h => index >= h.Index + h.Length || index + length <= h.Index))
                hits.Add(new(index, length, marker, key));
        }
        foreach (var variable in active.OrderByDescending(v => v.Value.Length))
        {
            var value = variable.Value.Trim();
            if (variable.Type == TemplateField.Image)
            {
                foreach (var match in FindPicture(text, path, value)) Take(match.Index, match.Length, $"__{variable.Key}__", variable.Key);
                continue;
            }
            // The same number may be written in several ways: with the prefix, without spaces, inside links.
            if (variable.Type == TemplateField.Phone)
                foreach (Match match in Regex.Matches(text, @"(?<![\w#.])\+?\d[\d ./-]{5,}\d(?!\w)"))
                {
                    if (match.Value == value || Placeholders.Tel(match.Value) != Placeholders.Tel(value)) continue;
                    var compact = !match.Value.Any(ch => ch is ' ' or '.' or '/' or '-');
                    var form = match.Value.StartsWith('+') || compact && Before(text, match.Index, "tel:") ? ":tel"
                        : compact && "+" + match.Value == Placeholders.Tel(value) ? ":cifre" : "";
                    Take(match.Index, match.Length, $"__{variable.Key}{form}__", variable.Key);
                }
            var forms = new List<(string Text, string Form)> { (value, "") };
            if (html) forms.Add((Placeholders.Encode(value), ""));
            if (html) forms.Add((value.Replace("&", "&amp;"), ""));
            if (Uri.EscapeDataString(value) != value) forms.Add((Uri.EscapeDataString(value), ":url"));
            var compare = variable.Type == TemplateField.Color ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var (form, suffix) in forms.Distinct())
                for (var i = text.IndexOf(form, compare); i >= 0; i = text.IndexOf(form, i + form.Length, compare))
                    if (WholeWord(text, i, form.Length))
                        Take(i, form.Length, $"__{variable.Key}{suffix}__", variable.Key);
        }
        // Words of the client's name left in the copy: a person has to read them again.
        if (active.FirstOrDefault(v => v.Key == "NOME_CLIENTE") is { } name)
            foreach (var word in Regex.Matches(name.Value, @"\p{L}{4,}").Select(m => m.Value).Where(w => !CommonWords.Contains(w.ToLowerInvariant())).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (Match match in Regex.Matches(text, $@"(?<!\p{{L}}){Regex.Escape(word)}(?!\p{{L}})", RegexOptions.IgnoreCase))
                    if (hits.All(h => match.Index >= h.Index + h.Length || match.Index + match.Length <= h.Index))
                        hits.Add(new(match.Index, match.Length, null, null));
        hits.Sort((a, b) => a.Index.CompareTo(b.Index));
        return hits;
    }

    private static bool Before(string text, int index, string value) => index >= value.Length && string.CompareOrdinal(text, index - value.Length, value, 0, value.Length) == 0;

    private static bool WholeWord(string text, int index, int length)
        => !(index > 0 && char.IsLetterOrDigit(text[index - 1]) && char.IsLetterOrDigit(text[index]))
        && !(index + length < text.Length && char.IsLetterOrDigit(text[index + length]) && char.IsLetterOrDigit(text[index + length - 1]));

    public static string Replace(string text, string path, IEnumerable<Variable> variables)
    {
        foreach (var hit in Enumerable.Reverse(Find(text, path, variables)))
            if (hit.Marker != null)
                text = text.Remove(hit.Index, hit.Length).Insert(hit.Index, hit.Marker);
        return text;
    }

    // ---- Saving

    public Template Save(string library, string name, string description, string kind, string technology, IReadOnlyList<Variable> variables, IReadOnlyList<string> scope, IReadOnlyList<string> steps)
    {
        var id = Placeholders.Slug(name);
        if (id.Length == 0)
            throw new ForgeException("Scrivi il nome del modello.");
        if (Path.GetFullPath(library + "\\").StartsWith(Path.GetFullPath(Root + "\\"), StringComparison.OrdinalIgnoreCase))
            throw new ForgeException("La cartella scelta contiene la libreria stessa. Scegli quella di un singolo progetto.");
        var target = Path.Combine(library, id);
        if (Directory.Exists(target))
            throw new ForgeException("Esiste già un modello con questo nome.");
        var used = variables.Where(v => v.Enabled && Files.Any(f => f.Text != null && Find(f.Text.Text, f.Path, variables).Any(h => h.Key == v.Key))).ToList();
        foreach (var variable in used)
            if (!Placeholders.IsKey(variable.Key))
                throw new ForgeException($"La chiave {variable.Key} non è valida.");
        if (used.GroupBy(v => v.Key).Any(g => g.Count() > 1))
            throw new ForgeException("Due parti variabili hanno lo stesso nome.");

        var template = new Template
        {
            Id = id, Kind = kind, Name = name.Trim(), Description = description.Trim(), Technology = technology,
            Verified = DateOnly.FromDateTime(DateTime.Today), Scope = scope.ToList(), Steps = steps.ToList(),
            Fields = used.Select(v => new TemplateField { Key = v.Key, Label = v.Label, Type = v.Type, Required = v.Required, Example = ExampleFor(v) }).ToList()
        };

        var draft = Path.Combine(library, $".{id}.{Guid.NewGuid().ToString("N")[..8]}");
        try
        {
            template.Folder = draft;
            Directory.CreateDirectory(template.FilesPath);
            var pictures = used.Where(v => v.Type == TemplateField.Image).ToDictionary(v => v.Value.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
            foreach (var (original, variable) in pictures)
            {
                // The previous client's image stays out, and so does its name: a neutral one keeps its place and its shape.
                var stem = Path.Combine(Path.GetDirectoryName(original) ?? "", Placeholders.Slug(variable.Key));
                var sample = stem + ".svg";
                for (var n = 2; !sample.Equals(original, StringComparison.OrdinalIgnoreCase) && Files.Any(f => f.Path.Equals(sample, StringComparison.OrdinalIgnoreCase))
                    || File.Exists(Path.Combine(template.FilesPath, sample)); n++)
                    sample = stem + $"-{n}.svg";
                var place = ForgeFiles.Inside(template.FilesPath, sample);
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.WriteAllText(place, Neutral(variable));
                template.Fields.Single(f => f.Key == variable.Key).Example = sample.Replace('\\', '/');
            }
            foreach (var file in Files.Where(f => !pictures.ContainsKey(f.Path)))
            {
                // A module made of parts keeps them beside its card.
                var joint = kind == Template.ModuleKind && JointOf(file.Path) is { } j ? j : null;
                if (joint != null)
                    (template.Joints ??= new())[joint] = file.Path;
                var path = ForgeFiles.Inside(joint != null ? draft : template.FilesPath, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (file.Text == null)
                {
                    File.Copy(Path.Combine(Root, file.Path), path);
                    continue;
                }
                var text = Replace(file.Text.Text, file.Path, variables);
                if (kind == Template.BaseKind && template.IsHtml && file.Path == MainPage)
                    text = AddJoints(text, used);
                File.WriteAllBytes(path, file.Text.ToBytes(text));
            }
            template.Save();
            Template.Load(draft);
            Directory.Move(draft, target);
            return Template.Load(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Non è stato possibile salvare il modello nella libreria.", ex);
        }
        finally
        {
            try { if (Directory.Exists(draft)) Directory.Delete(draft, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string? JointOf(string path) => path.ToLowerInvariant() switch
    {
        "stile.html" => "stile", "sezione.html" => Composer.SectionJoint, "script.html" => "script", _ => null
    };

    private static string Neutral(Variable v) => $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{v.Width}\" height=\"{v.Height}\" viewBox=\"0 0 {v.Width} {v.Height}\">"
        + $"<rect width=\"100%\" height=\"100%\" fill=\"#C9CDD3\"/><text x=\"50%\" y=\"50%\" dy=\".35em\" text-anchor=\"middle\" font-family=\"sans-serif\" font-size=\"{Math.Max(8, Math.Min(v.Width / 12, v.Height / 4))}\" fill=\"#4A505A\">{Placeholders.Encode(v.Label)}</text></svg>";

    // The previous client's data must not travel inside the template.
    private static string ExampleFor(Variable v) => v.Type switch
    {
        TemplateField.Color => v.Value,
        TemplateField.Phone => "+39 02 0000000",
        TemplateField.Email => "info@example.com",
        TemplateField.Url => "https://example.com",
        _ => v.Key switch { "NOME_CLIENTE" => "Nome del cliente", "INDIRIZZO" => "Via Esempio 1, Milano", _ => v.Label }
    };

    /// <summary>Lets a page accept modules, giving them its own colours.</summary>
    private static string AddJoints(string text, List<Variable> variables)
    {
        string Before(string text, string joint, string addition, params string[] anchors)
        {
            if (Composer.HasJoint(text, joint)) return text;
            var at = anchors.Select(a => Regex.Matches(text, a, RegexOptions.IgnoreCase).LastOrDefault()?.Index ?? -1).FirstOrDefault(i => i >= 0, -1);
            if (at < 0) return text;
            var line = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
            return text.Insert(text[line..at].Trim().Length == 0 ? line : at, addition + $"<!-- forge:{joint} -->\n");
        }
        var shared = variables.Where(v => v.Type == TemplateField.Color && v.Key is "COLORE_PRINCIPALE" or "COLORE_SFONDO" or "COLORE_TESTO")
            .Select(v => (Name: "--" + v.Key.ToLowerInvariant().Replace('_', '-'), v.Key)).Where(v => !text.Contains(v.Name + ":")).ToList();
        var style = shared.Count == 0 ? string.Empty : $"<style>:root{{{string.Join(";", shared.Select(v => $"{v.Name}:__{v.Key}__"))}}}</style>\n";
        text = Before(text, "stile", style, "</head>");
        text = Before(text, "script", string.Empty, "</body>");
        return Before(text, Composer.SectionJoint, string.Empty, "<footer", "</main>", "<!-- forge:script -->", "</body>");
    }
}
