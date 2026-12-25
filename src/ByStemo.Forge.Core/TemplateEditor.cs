using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

/// <summary>
/// Creates and changes a template of the library. The text being written waits in Edits until it is saved;
/// files and variable parts change at once. Whatever leaves the template unreadable is undone.
/// </summary>
public class TemplateEditor
{
    private readonly int _version;
    private readonly Dictionary<string, TextContent?> _saved = new(StringComparer.OrdinalIgnoreCase);

    public Template Template { get; private set; }
    /// <summary>Text not saved yet, in the form the composer uses for the preview.</summary>
    public SourceEdits Edits { get; } = new();

    /// <param name="isNew">A template just created stays at version 1 while it takes shape.</param>
    public TemplateEditor(Template template, bool isNew = false)
    {
        Template = template;
        _version = template.Version + (isNew ? 0 : 1);
    }

    // ---- Creation

    public static TemplateEditor Create(string library, string name, string description, string kind, string technology)
    {
        var id = Placeholders.Slug(name);
        if (id.Length == 0) throw new ForgeException("Scrivi il nome del modello.");
        if (string.IsNullOrWhiteSpace(technology)) throw new ForgeException("Scrivi la tecnologia.");
        var target = Path.Combine(library, id);
        if (Directory.Exists(target)) throw new ForgeException("Esiste già un modello con questo nome.");

        var template = new Template
        {
            Id = id, Kind = kind, Name = name.Trim(), Description = description.Trim(), Technology = technology.Trim(),
            Verified = DateOnly.FromDateTime(DateTime.Today)
        };
        var files = !template.IsHtml ? new() : template.IsBase ? BasePage(template) : Section(template);
        var draft = Path.Combine(library, $".{id}.{Guid.NewGuid().ToString("N")[..8]}");
        try
        {
            template.Folder = draft;
            Directory.CreateDirectory(template.FilesPath);
            foreach (var (path, text) in files)
            {
                var full = ForgeFiles.Inside(draft, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text.Replace("\r\n", "\n"));
            }
            template.Save();
            Template.Load(draft);
            Directory.Move(draft, target);
        }
        catch
        {
            if (Directory.Exists(draft)) Directory.Delete(draft, recursive: true);
            throw;
        }
        return new(Template.Load(target), isNew: true);
    }

    private static Dictionary<string, string> BasePage(Template template)
    {
        template.Fields = new()
        {
            new() { Key = "NOME_CLIENTE", Label = "Nome", Example = "Nome del cliente", Required = true },
            new() { Key = "DESCRIZIONE", Label = "Descrizione per Google", Type = TemplateField.LongText, Example = "Una frase che racconta l'attività." },
            new() { Key = "COLORE_PRINCIPALE", Label = "Colore principale", Type = TemplateField.Color, Example = "#24507A" },
            new() { Key = "COLORE_SU_PRINCIPALE", Label = "Testo sul colore principale", Type = TemplateField.Color, Example = "#FFFFFF" },
            new() { Key = "COLORE_SFONDO", Label = "Colore di sfondo", Type = TemplateField.Color, Example = "#FFFFFF" },
            new() { Key = "COLORE_TESTO", Label = "Colore del testo", Type = TemplateField.Color, Example = "#1C1F24" }
        };
        return new()
        {
            ["file/index.html"] = """
                <!doctype html>
                <html lang="it">
                <head>
                  <meta charset="utf-8">
                  <meta name="viewport" content="width=device-width, initial-scale=1">
                  <title>__NOME_CLIENTE__</title>
                  <meta name="description" content="__DESCRIZIONE__">
                  <link rel="stylesheet" href="assets/site.css">
                  <!-- forge:stile -->
                </head>
                <body>
                  <header class="testata">
                    <h1>__NOME_CLIENTE__</h1>
                    <p>__DESCRIZIONE__</p>
                  </header>

                  <main>
                    <!-- I moduli entrano sopra questo punto -->
                    <!-- forge:sezioni -->
                  </main>

                  <footer class="chiusura">
                    <p>__NOME_CLIENTE__</p>
                  </footer>

                  <!-- forge:script -->
                </body>
                </html>

                """,
            ["file/assets/site.css"] = """
                /* I moduli prendono colori e caratteri da questi nomi */
                :root {
                  --colore-principale: __COLORE_PRINCIPALE__;
                  --colore-su-principale: __COLORE_SU_PRINCIPALE__;
                  --colore-sfondo: __COLORE_SFONDO__;
                  --colore-testo: __COLORE_TESTO__;
                  --colore-tenue: color-mix(in srgb, var(--colore-testo) 70%, var(--colore-sfondo));
                  --font-titoli: "Segoe UI", system-ui, sans-serif;
                  --font-testo: "Segoe UI", system-ui, sans-serif;
                  --margine: clamp(20px, 6vw, 88px);
                }

                *, *::before, *::after { box-sizing: border-box; }
                body { margin: 0; background: var(--colore-sfondo); color: var(--colore-testo); font: 17px/1.6 var(--font-testo); }
                h1, h2, h3 { font-family: var(--font-titoli); line-height: 1.15; margin: 0; }
                p { margin: 0; }
                img { max-width: 100%; display: block; }

                .testata { padding: 88px var(--margine); background: var(--colore-principale); color: var(--colore-su-principale); }
                .testata h1 { font-size: clamp(36px, 7vw, 76px); }
                .testata p { margin-top: 16px; font-size: 20px; }
                .chiusura { padding: 40px var(--margine); background: var(--colore-testo); color: var(--colore-sfondo); }

                """
        };
    }

    private static Dictionary<string, string> Section(Template template)
    {
        // A class cannot start with a digit; a key of its own keeps the text apart from the other modules.
        var name = char.IsDigit(template.Id[0]) ? "m-" + template.Id : template.Id;
        var key = Extractor.KeyFrom(template.Id) + "_TESTO";
        template.Fields = new() { new() { Key = key, Label = "Testo di " + template.Name, Type = TemplateField.LongText, Example = "Scrivi qui il contenuto della sezione." } };
        template.Joints = new() { ["sezioni"] = "sezione.html", ["stile"] = "stile.html" };
        return new()
        {
            ["sezione.html"] = $"""
                    <section class="{name}" id="{name}">
                      <h2>{Placeholders.Encode(template.Name)}</h2>
                      <p>__{key}__</p>
                    </section>

                """,
            ["stile.html"] = $$"""
                  <style>
                    .{{name}} { padding: clamp(56px, 9vw, 112px) var(--margine, clamp(20px, 6vw, 88px)); }
                    .{{name}} h2 { margin: 0 0 20px; }
                  </style>

                """
        };
    }

    // ---- Reading

    /// <summary>Every file of the template, written with '/': the parts to insert, the files to copy, then the card.</summary>
    public List<string> Files()
    {
        var files = (Template.Joints ?? new()).Values.Select(f => f.Replace('\\', '/')).ToList();
        if (Directory.Exists(Template.FilesPath))
            files.AddRange(ForgeFiles.List(Template.FilesPath).Select(f => Template.FilesFolder + "/" + f.Replace('\\', '/')));
        return files.Append(Template.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The saved text of a file, or null when it is not text.</summary>
    public string? Saved(string file)
    {
        if (!_saved.TryGetValue(file, out var content))
        {
            var path = ForgeFiles.Inside(Template.Folder, file);
            _saved[file] = content = new FileInfo(path).Length < 1_000_000 ? ForgeFiles.ReadText(File.ReadAllBytes(path)) : null;
        }
        return content?.Text;
    }

    public string? Read(string file) => Edits.Find(Template.Id, file) ?? Saved(file);

    public void Write(string file, string text) => Edits.Set(Template.Id, file, text == Saved(file) ? null : text);

    public bool IsDirty => Edits.Count > 0;
    public bool IsEdited(string file) => Edits.Find(Template.Id, file) != null;

    /// <summary>How many times each key is written in the files or in their names.</summary>
    public Dictionary<string, int> Uses()
    {
        var uses = new Dictionary<string, int>();
        foreach (var file in Files().Where(f => f != Template.FileName))
            foreach (var key in Placeholders.AllKeysIn(file + "\n" + Read(file)))
                uses[key] = uses.GetValueOrDefault(key) + 1;
        return uses;
    }

    // ---- Changes

    /// <summary>Saves the text written so far, and the card when something in it changed.</summary>
    public void Save(Action<Template>? card = null)
    {
        var edits = Edits.TryGetValue(Template.Id, out var files) ? files.ToList() : new();
        if (edits.Count == 0 && card == null) return;
        Apply(() =>
        {
            foreach (var (file, text) in edits)
                File.WriteAllBytes(ForgeFiles.Inside(Template.Folder, file), Template.ReadSource(file).ToBytes(text));
            if (card == null) return;
            var updated = Template.Load(Template.Folder);
            card(updated);
            updated.Save();
        }, edits.Select(e => e.Key));
        Edits.Clear();
    }

    /// <summary>Changes the card alone: the text being written stays as it is.</summary>
    public void Change(Action<Template> card)
    {
        CardMustBeSaved();
        Apply(() => { card(Template); Template.Save(); }, Array.Empty<string>());
    }

    /// <param name="joint">Where a base receives the file; null for a file copied into the project.</param>
    public string Add(string path, string? joint = null, byte[]? content = null)
    {
        joint = joint?.Trim().ToLowerInvariant();
        var file = Clean(path, joint != null);
        if (joint != null)
        {
            CardMustBeSaved();
            if (!Regex.IsMatch(joint, "^[a-z0-9-]+$")) throw new ForgeException("Il nome del punto può contenere solo lettere, cifre e trattini.");
            if (Template.Joints?.ContainsKey(joint) == true) throw new ForgeException($"Il punto \"{joint}\" ha già il suo file.");
        }
        MustBeFree(file);
        Apply(() =>
        {
            var full = ForgeFiles.Inside(Template.Folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, content ?? Array.Empty<byte>());
            if (joint == null) return;
            (Template.Joints ??= new())[joint] = file;
            Template.Save();
        }, new[] { file });
        return file;
    }

    /// <summary>Adds a file of the computer, finding it a free name.</summary>
    public string Import(string source, string folder, string? name = null)
    {
        name ??= Path.GetFileName(source);
        var (stem, extension) = (Path.GetFileNameWithoutExtension(name), Path.GetExtension(name).ToLowerInvariant());
        // Names go into the addresses of the page: simple ones work everywhere.
        if (Placeholders.Slug(stem) is { Length: > 0 } simple) stem = simple;
        string Target(int n) => $"{folder}/{stem}{(n == 1 ? "" : "-" + n)}{extension}";
        var number = 1;
        while (File.Exists(ForgeFiles.Inside(Template.FilesPath, Target(number)))) number++;
        return Add(Target(number), content: File.ReadAllBytes(source));
    }

    /// <summary>Moves a file. The card follows it; addresses written in the other files do not.</summary>
    public string Rename(string file, string path)
    {
        var part = IsPart(file);
        var target = Clean(path, part);
        if (target == file) return file;
        if (!target.Equals(file, StringComparison.OrdinalIgnoreCase)) MustBeFree(target);
        var inCard = part || Template.Fields.Any(f => f.ExampleFiles.Contains(InProject(file), StringComparer.OrdinalIgnoreCase));
        if (inCard) CardMustBeSaved();
        var text = Edits.Find(Template.Id, file);
        Apply(() =>
        {
            var full = ForgeFiles.Inside(Template.Folder, target);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.Move(ForgeFiles.Inside(Template.Folder, file), full);
            RemoveEmptyFolders(file);
            if (!inCard) return;
            Follow(file, target);
            Template.Save();
        }, new[] { file, target });
        Edits.Set(Template.Id, file, null);
        if (text != null) Edits.Set(Template.Id, target, text);
        return target;
    }

    /// <param name="remove">How the file goes away, such as into the bin.</param>
    public void Delete(string file, Action<string>? remove = null)
    {
        if (file == Template.FileName) throw new ForgeException("La scheda non si può eliminare.");
        var inCard = IsPart(file) || Template.Fields.Any(f => f.ExampleFiles.Contains(InProject(file), StringComparer.OrdinalIgnoreCase));
        if (inCard) CardMustBeSaved();
        Apply(() =>
        {
            (remove ?? File.Delete)(ForgeFiles.Inside(Template.Folder, file));
            RemoveEmptyFolders(file);
            if (!inCard) return;
            Follow(file, null);
            Template.Save();
        }, new[] { file });
        Edits.Set(Template.Id, file, null);
    }

    // ---- Rules

    /// <summary>True for a part inserted in the base, false for a file copied as it is.</summary>
    public bool IsPart(string file) => Template.Joints?.Values.Any(f => f.Replace('\\', '/').Equals(file, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>The place a file will have in the project.</summary>
    public static string InProject(string file) => file.StartsWith(Template.FilesFolder + "/", StringComparison.OrdinalIgnoreCase) ? file[(Template.FilesFolder.Length + 1)..] : file;

    private static string Clean(string path, bool part)
    {
        var pieces = path.Replace('\\', '/').Split('/').Select(p => p.Trim()).ToList();
        if (pieces.All(p => p.Length == 0)) throw new ForgeException("Scrivi il nome del file.");
        if (pieces.Any(p => p.Length == 0 || p.EndsWith('.') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || Regex.IsMatch(p, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)))
            throw new ForgeException("Questo nome non è valido per un file.");
        var clean = string.Join('/', pieces);
        if (part)
        {
            if (pieces.Count > 1) throw new ForgeException("Un file da inserire non può stare in una cartella.");
            if (new[] { Template.FileName, Template.PreviewName, Template.FilesFolder }.Contains(clean, StringComparer.OrdinalIgnoreCase)) throw new ForgeException("Questo nome è riservato a Forge.");
            return clean;
        }
        if (new[] { ProjectRecord.FileName, ProjectRecord.StepsName }.Contains(clean, StringComparer.OrdinalIgnoreCase)) throw new ForgeException("Questo nome è riservato a Forge.");
        return Template.FilesFolder + "/" + clean;
    }

    private void MustBeFree(string file)
    {
        var full = ForgeFiles.Inside(Template.Folder, file);
        if (File.Exists(full) || Directory.Exists(full)) throw new ForgeException("Esiste già un file con questo nome.");
        for (var parent = Path.GetDirectoryName(full)!; parent.Length > Template.Folder.Length; parent = Path.GetDirectoryName(parent)!)
            if (File.Exists(parent)) throw new ForgeException($"\"{Path.GetFileName(parent)}\" è un file, non una cartella.");
    }

    private void CardMustBeSaved()
    {
        if (IsEdited(Template.FileName)) throw new ForgeException($"Salva prima le modifiche a {Template.FileName}.");
    }

    // Joints and example images name their files in the card.
    private void Follow(string file, string? target)
    {
        foreach (var (joint, name) in Template.Joints?.ToList() ?? new())
            if (name.Replace('\\', '/').Equals(file, StringComparison.OrdinalIgnoreCase))
                if (target == null) Template.Joints!.Remove(joint); else Template.Joints![joint] = target;
        foreach (var field in Template.Fields.Where(f => f.IsPicture))
            field.Example = string.Join(", ", field.ExampleFiles.Select(f => !f.Replace('\\', '/').Equals(InProject(file), StringComparison.OrdinalIgnoreCase) ? f : target == null ? "" : InProject(target)).Where(f => f.Length > 0));
    }

    private void RemoveEmptyFolders(string file)
    {
        var limit = Path.GetFullPath(Template.FilesPath);
        for (var folder = Path.GetDirectoryName(ForgeFiles.Inside(Template.Folder, file))!; folder.Length > limit.Length && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder)!)
            Directory.Delete(folder);
    }

    private void Apply(Action change, IEnumerable<string> touched)
    {
        var before = touched.Append(Template.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Select(f => ForgeFiles.Inside(Template.Folder, f))
            .ToDictionary(p => p, p => File.Exists(p) ? File.ReadAllBytes(p) : null);
        var folder = Template.Folder;
        try
        {
            change();
            var updated = Template.Load(folder);
            if (updated.Id != Template.Id) throw new ForgeException("L'id del modello non si può cambiare: i progetti lo usano per riconoscerlo.");
            // One session of changes is one new version, however many times it is saved.
            if (updated.Version < _version)
            {
                updated.Version = _version;
                updated.Save();
            }
            Template = updated;
        }
        catch
        {
            foreach (var (path, _) in before.Where(b => b.Value == null)) File.Delete(path);
            foreach (var (path, bytes) in before.Where(b => b.Value != null))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes!);
            }
            Template = Template.Load(folder);
            throw;
        }
        finally
        {
            _saved.Clear();
        }
    }
}
