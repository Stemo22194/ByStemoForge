using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

public record OutputFile(string Path, byte[] Content);

public class Composition
{
    public List<OutputFile> Files { get; } = new();
    /// <summary>What is left to do by hand, with the template it comes from.</summary>
    public List<ManualStep> Steps { get; } = new();
    /// <summary>The page that receives the modules.</summary>
    public string? Page { get; set; }
    /// <summary>Files of the base that received a part of a module.</summary>
    public HashSet<string> Touched { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The images chosen, with their place in the project.</summary>
    public Dictionary<string, List<Picture>> Pictures { get; } = new();
}

public record ManualStep([property: JsonPropertyName("modello")] string Template, [property: JsonPropertyName("testo")] string Text)
{
    [JsonPropertyName("fatto")] public bool Done { get; set; }
}

/// <summary>Source files changed for one project only: template id, then file, then its whole text.</summary>
public class SourceEdits : Dictionary<string, Dictionary<string, string>>
{
    public string? Find(string template, string file) => TryGetValue(template, out var files) && files.TryGetValue(file, out var text) ? text : null;

    public void Set(string template, string file, string? text)
    {
        if (text != null)
        {
            if (!TryGetValue(template, out var files)) this[template] = files = new();
            files[file] = text;
        }
        else if (TryGetValue(template, out var files) && files.Remove(file) && files.Count == 0)
            Remove(template);
    }

    public SourceEdits Copy()
    {
        var copy = new SourceEdits();
        foreach (var (template, files) in this) copy[template] = new(files);
        return copy;
    }
}

/// <summary>Puts a base and its modules together. Works in memory: nothing is written here.</summary>
public static class Composer
{
    public const string SectionJoint = "sezioni", ByHandFolder = "da-inserire";

    public static List<TemplateField> Fields(IEnumerable<Template> templates) => templates.SelectMany(t => t.Fields)
        .GroupBy(f => f.Key)
        // The same datum in several templates is asked once, and is required if any of them requires it.
        .Select(g => new TemplateField
        {
            Key = g.Key, Label = g.First().Label, Type = g.First().Type, Example = g.First().Example,
            Options = g.First().Options, Required = g.Any(f => f.Required)
        }).ToList();

    /// <summary>Images still to be chosen: the project keeps the placeholder of the template.</summary>
    public static List<ManualStep> PictureSteps(IReadOnlyList<Template> templates, IReadOnlyDictionary<string, string> data) => templates
        .SelectMany(t => t.Fields.Where(f => f.ExampleFiles.Count > 0 && Picture.Parse(data.GetValueOrDefault(f.Key)) is not { Count: > 0 }).Select(f => (t.Name, Field: f)))
        .DistinctBy(x => x.Field.Key).Select(x => new ManualStep(x.Name, $"Sostituisci l'immagine provvisoria: {x.Field.Label.ToLowerInvariant()}.")).ToList();

    /// <param name="preview">Uses the examples for the missing values and marks fields and modules.</param>
    public static Composition Compose(Template template, IReadOnlyList<Template> modules, IReadOnlyDictionary<string, string> data, bool preview = false, SourceEdits? edits = null)
    {
        var result = new Composition();
        var values = new Dictionary<string, string>();
        var examples = new HashSet<string>();
        foreach (var field in Fields(modules.Prepend(template)).Where(f => !f.IsPicture))
        {
            var value = field.Resolve(data.GetValueOrDefault(field.Key));
            if (preview && (value.Length == 0 || field.Problem(value) != null))
            {
                value = field.Example;
                examples.Add(field.Key);
            }
            values[field.Key] = value;
        }

        var texts = new Dictionary<string, (string Text, TextContent Source)>(StringComparer.OrdinalIgnoreCase);
        var binaries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        void Collect(Template source)
        {
            if (!Directory.Exists(source.FilesPath)) return;
            foreach (var file in source.IsProject ? Extractor.ListProject(source.Folder) : ForgeFiles.List(source.FilesPath))
            {
                var target = source.IsProject ? file : Placeholders.FillPath(file, values);
                var bytes = File.ReadAllBytes(Path.Combine(source.FilesPath, file));
                if (texts.ContainsKey(target) || binaries.ContainsKey(target))
                    throw new ForgeException($"\"{source.Name}\" contiene il file {target}, già presente nel progetto. Togli uno dei due modelli o rinomina il file.");
                if (ForgeFiles.ReadText(bytes) is { } text)
                    texts[target] = (edits?.Find(source.Id, Template.FilesFolder + "/" + file.Replace('\\', '/')) ?? text.Text, text);
                else binaries[target] = bytes;
            }
        }
        Collect(template);
        var own = texts.Keys.ToList();
        foreach (var module in modules) Collect(module);

        var pictures = PlacePictures(modules.Prepend(template).ToList(), data, values, texts, binaries, result, template.IsProject, preview);
        own.RemoveAll(f => !texts.ContainsKey(f));

        result.Page = own.Where(f => HasJoint(texts[f].Text, SectionJoint)).OrderBy(Rank).FirstOrDefault()
            ?? own.Where(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase)).OrderBy(Rank).FirstOrDefault();

        foreach (var module in modules)
        {
            foreach (var (joint, file) in module.Joints ?? new())
            {
                var part = module.ReadSource(file);
                var code = edits?.Find(module.Id, file.Replace('\\', '/')) ?? part.Text;
                var target = result.Page != null && HasJoint(texts[result.Page].Text, joint)
                    ? result.Page
                    : own.Where(f => HasJoint(texts[f].Text, joint)).OrderBy(Rank).FirstOrDefault();
                if (target == null)
                {
                    var saved = Path.Combine(ByHandFolder, module.Id, Path.GetFileName(file));
                    texts[saved] = (code, part);
                    result.Steps.Add(new(module.Name, $"Inserisci a mano il contenuto di {saved.Replace('\\', '/')}: la base non ha il punto \"{joint}\"."));
                    continue;
                }
                var content = code.Trim('\r', '\n');
                if (preview && joint == SectionJoint)
                    content = $"<!--forge-inizio:{module.Id}-->{content}<!--forge-fine:{module.Id}-->";
                texts[target] = (Insert(texts[target].Text, joint, content), texts[target].Source);
                result.Touched.Add(target);
            }
        }

        foreach (var (path, (text, source)) in texts)
        {
            // In a project already created, a file without new parts stays exactly as it is.
            var filled = template.IsProject && own.Contains(path) && !result.Touched.Contains(path) ? text
                : Placeholders.Fill(Placeholders.Repeat(text, pictures), path, values, preview, examples, pictures);
            result.Files.Add(new(path, source.ToBytes(filled)));
        }
        foreach (var (path, bytes) in binaries)
            result.Files.Add(new(path, bytes));
        result.Files.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));

        result.Steps.InsertRange(0, modules.Prepend(template).SelectMany(t => t.Steps.Select(s => new ManualStep(t.Name, s))));
        result.Steps.AddRange(PictureSteps(modules.Prepend(template).ToList(), data));
        return result;
    }

    // Chosen images take the place of the examples; without a choice the examples stay.
    private static Dictionary<string, IReadOnlyList<Picture>> PlacePictures(List<Template> templates, IReadOnlyDictionary<string, string> data, Dictionary<string, string> values,
        Dictionary<string, (string Text, TextContent Source)> texts, Dictionary<string, byte[]> binaries, Composition result, bool inProject, bool preview)
    {
        var placed = new Dictionary<string, IReadOnlyList<Picture>>();
        foreach (var field in Fields(templates).Where(f => f.IsPicture))
        {
            var samples = templates.SelectMany(t => t.Fields).Where(f => f.Key == field.Key).SelectMany(f => f.ExampleFiles)
                .Select(f => Placeholders.FillPath(f.Replace('/', '\\'), values)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var chosen = Picture.Parse(data.GetValueOrDefault(field.Key)) ?? new();
            if (field.Type == TemplateField.Image) chosen = chosen.Take(1).ToList();
            // An image of the opened project is already in its place; one deleted since then does not count.
            var there = new HashSet<string>(texts.Keys.Concat(binaries.Keys), StringComparer.OrdinalIgnoreCase);
            chosen = chosen.Where(p => Path.IsPathFullyQualified(p.File) ? !preview || File.Exists(p.File) : inProject && there.Contains(p.File.Replace('/', '\\'))).ToList();
            if (chosen.Count == 0)
            {
                placed[field.Key] = samples.Select((s, i) => new Picture(s, samples.Count == 1 ? field.Label : $"{field.Label} {i + 1}")).ToList();
                continue;
            }
            // The example goes away, unless the template also uses it on its own.
            foreach (var sample in samples.Where(s => !texts.Any(t => t.Value.Text.Contains(Path.GetFileName(s), StringComparison.OrdinalIgnoreCase))))
            {
                texts.Remove(sample);
                binaries.Remove(sample);
            }
            var folder = samples.Count > 0 ? Path.GetDirectoryName(samples[0]) ?? "" : Path.Combine("assets", "immagini");
            var name = field.Type == TemplateField.Image && samples.Count > 0 ? Path.GetFileNameWithoutExtension(samples[0]) : Placeholders.Slug(field.Key);
            var list = new List<Picture>();
            foreach (var picture in chosen)
            {
                if (!Path.IsPathFullyQualified(picture.File)) { list.Add(picture); continue; }
                byte[] bytes;
                try { bytes = File.ReadAllBytes(picture.File); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new ForgeException($"{field.Label}: un'immagine scelta non c'è più. Sceglila di nuovo.", ex);
                }
                var stem = field.Type == TemplateField.Image ? name : $"{name}-{list.Count + 1}";
                string Target(int n) => Path.Combine(folder, stem + (n == 1 ? "" : $"-{n}") + Path.GetExtension(picture.File).ToLowerInvariant());
                var number = 1;
                while (texts.ContainsKey(Target(number)) || binaries.ContainsKey(Target(number))) number++;
                binaries[Target(number)] = bytes;
                list.Add(picture with { File = Target(number) });
            }
            placed[field.Key] = list;
            result.Pictures[field.Key] = list.Select(p => p with { File = p.File.Replace('\\', '/') }).ToList();
        }
        return placed;
    }

    /// <summary>What a project remembers of a datum: for images, their place inside it.</summary>
    internal static string Remember(TemplateField field, IReadOnlyDictionary<string, string> data, Composition composition)
        => field.IsPicture ? Picture.Write(composition.Pictures.GetValueOrDefault(field.Key) ?? new()) : field.Resolve(data.GetValueOrDefault(field.Key));

    private static int Rank(string path) => path.Equals("index.html", StringComparison.OrdinalIgnoreCase) ? 0 : 1 + path.Count(ch => ch is '\\' or '/');

    // A comment of any language: "<!-- forge:sezioni -->", "// forge:rotte", "# forge:voci"...
    private static Regex Joint(string name) => new($@"<!--[ \t]*forge:{Regex.Escape(name)}[ \t]*-->|\{{?/\*[ \t]*forge:{Regex.Escape(name)}[ \t]*\*/\}}?|(?://|#|--)[ \t]*forge:{Regex.Escape(name)}(?=[ \t]*\r?$)", RegexOptions.Multiline);

    public static bool HasJoint(string text, string name) => Joint(name).IsMatch(text);

    /// <summary>Adds a part above the comment, which stays in place for the next one.</summary>
    private static string Insert(string text, string joint, string part)
    {
        var match = Joint(joint).Match(text);
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lineStart = match.Index == 0 ? 0 : text.LastIndexOf('\n', match.Index - 1) + 1;
        var indent = text[lineStart..match.Index];
        part = Regex.Replace(part, "\r?\n", newline);
        return indent.Trim().Length == 0
            ? text.Insert(lineStart, part + newline)
            : text.Insert(match.Index, part);
    }
}

/// <summary>The memory left in a created project (forge.json).</summary>
public class ProjectRecord
{
    public const string FileName = "forge.json", StepsName = "DA-FARE.md";

    public record Used([property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("versione")] int Version);

    [JsonPropertyName("formato")] public int Format { get; set; } = 1;
    [JsonPropertyName("creato")] public DateTime Created { get; set; } = DateTime.Now;
    [JsonPropertyName("aggiornato"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTime? Updated { get; set; }
    /// <summary>Missing in the projects made by the first version.</summary>
    [JsonPropertyName("tecnologia"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Technology { get; set; }
    [JsonPropertyName("base")] public Used Base { get; set; } = null!;
    [JsonPropertyName("moduli")] public List<Used> Modules { get; set; } = new();
    [JsonPropertyName("valori")] public Dictionary<string, string> Values { get; set; } = new();
    /// <summary>Files whose code was changed for this project, as "id/file".</summary>
    [JsonPropertyName("modificati")] public List<string> Edited { get; set; } = new();
    [JsonPropertyName("passaggi")] public List<ManualStep> Steps { get; set; } = new();

    internal static string StepLine(ManualStep s) => $"- [{(s.Done ? 'x' : ' ')}] {s.Text} ({s.Template})";
    internal static string StepsPage(IEnumerable<ManualStep> steps) => "# Da completare a mano\n\n"
        + string.Concat(steps.Select(s => StepLine(s) + "\n"))
        + "\nQuesto file e forge.json servono a te: non pubblicarli insieme al sito.\n";
}

public static class ProjectWriter
{
    /// <summary>Creates the project in one move: a failure leaves nothing behind, and nothing is overwritten.</summary>
    public static string Create(string destination, Template template, IReadOnlyList<Template> modules, IReadOnlyDictionary<string, string> data, IReadOnlySet<string>? done = null, SourceEdits? edits = null, IReadOnlyList<ManualStep>? extraSteps = null)
    {
        foreach (var field in Composer.Fields(modules.Prepend(template)))
            if (field.Problem(data.GetValueOrDefault(field.Key)) is { } problem)
                throw new ForgeException($"{field.Label}: {problem}");

        string target;
        try
        {
            if (!Path.IsPathFullyQualified(destination.Trim())) throw new ArgumentException("relative");
            target = Path.GetFullPath(destination.Trim()).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ForgeException("La cartella di destinazione non è valida. Scrivi un percorso completo, come C:\\Progetti\\nome.", ex);
        }
        if (Path.GetDirectoryName(target) is not { } parent)
            throw new ForgeException("Scegli una cartella, non un intero disco.");
        if (File.Exists(target))
            throw new ForgeException("Esiste già un file con questo nome.");
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            throw new ForgeException("La cartella contiene già qualcosa. Scegline un'altra: Forge non sovrascrive.");

        var composition = Composer.Compose(template, modules, data, edits: edits);
        composition.Steps.AddRange((extraSteps ?? Array.Empty<ManualStep>()).Select(s => new ManualStep(s.Template, s.Text)));
        foreach (var step in composition.Steps)
            step.Done = done?.Contains(step.Text) == true;
        if (composition.Files.FirstOrDefault(f => f.Path.Equals(ProjectRecord.FileName, StringComparison.OrdinalIgnoreCase) || f.Path.Equals(ProjectRecord.StepsName, StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw new ForgeException($"Il modello contiene {reserved.Path}, un nome riservato a Forge.");
        var record = new ProjectRecord
        {
            Technology = template.Technology,
            Base = new(template.Id, template.Version),
            Modules = modules.Select(m => new ProjectRecord.Used(m.Id, m.Version)).ToList(),
            Values = Composer.Fields(modules.Prepend(template)).ToDictionary(f => f.Key, f => Composer.Remember(f, data, composition)),
            Edited = (edits ?? new()).Where(e => modules.Prepend(template).Any(t => t.Id == e.Key)).SelectMany(e => e.Value.Keys.Select(f => $"{e.Key}/{f}")).ToList(),
            Steps = composition.Steps
        };

        var draft = Path.Combine(parent, $".{Path.GetFileName(target)}.forge-{Guid.NewGuid().ToString("N")[..8]}");
        try
        {
            Directory.CreateDirectory(draft);
            foreach (var file in composition.Files)
            {
                var path = ForgeFiles.Inside(draft, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }
            File.WriteAllText(Path.Combine(draft, ProjectRecord.FileName), JsonSerializer.Serialize(record, Template.Json));
            if (composition.Steps.Count > 0)
                File.WriteAllText(Path.Combine(draft, ProjectRecord.StepsName), ProjectRecord.StepsPage(composition.Steps));
            if (Directory.Exists(target))
                Directory.Delete(target); // Empty, checked above: a file added meanwhile makes this fail.
            Directory.Move(draft, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Non è stato possibile scrivere nella cartella scelta. Controlla lo spazio e i permessi, o scegline un'altra.", ex);
        }
        finally
        {
            try { if (Directory.Exists(draft)) Directory.Delete(draft, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
