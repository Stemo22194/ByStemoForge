using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

/// <summary>What an update would write: the user sees it before confirming.</summary>
public record UpdatePlan(IReadOnlyList<OutputFile> Added, IReadOnlyList<OutputFile> Changed, IReadOnlyList<ManualStep> NewSteps, Composition Composition);

/// <summary>
/// A project created by Forge and opened again. Its files may have been edited by hand since then, so nothing is
/// generated again: new modules go into the joints still present in the pages, and the rest is left as it is.
/// </summary>
public class OpenedProject
{
    public string Folder { get; }
    public ProjectRecord Record { get; private set; }
    /// <summary>The project itself, used as the base of what is added.</summary>
    public Template Base { get; }

    private OpenedProject(string folder, ProjectRecord record, Template template) => (Folder, Record, Base) = (folder, record, template);

    public bool Uses(string module) => Record.Modules.Any(m => m.Id == module);

    public static OpenedProject Open(string folder, TemplateLibrary library)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\', '/');
        var record = Read(folder);
        try
        {
            var files = Extractor.ListProject(folder);
            var origin = library.Templates.FirstOrDefault(t => t.IsBase && t.Id == record.Base.Id);
            // The first version did not write the technology.
            var technology = record.Technology ?? origin?.Technology
                ?? (files.Any(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) ? "html" : "altro");
            var name = record.Values.GetValueOrDefault("NOME_CLIENTE");
            return new(folder, record, new Template
            {
                IsProject = true, Folder = folder, Id = record.Base.Id, Kind = Template.BaseKind, Technology = technology,
                Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(folder) : name, Version = record.Base.Version, FileCount = files.Count
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Una parte del progetto non è leggibile.", ex);
        }
    }

    internal static ProjectRecord Read(string folder)
    {
        var file = Path.Combine(folder, ProjectRecord.FileName);
        if (!File.Exists(file))
            throw new ForgeException("Questa cartella non è un progetto creato con Forge: manca forge.json.");
        ProjectRecord record;
        try
        {
            record = JsonSerializer.Deserialize<ProjectRecord>(File.ReadAllText(file), Template.Json) ?? throw new JsonException();
        }
        catch (JsonException ex)
        {
            throw new ForgeException("Il file forge.json di questo progetto contiene un errore.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Il file forge.json di questo progetto non è leggibile.", ex);
        }
        if (record.Format != 1)
            throw new ForgeException("Questo progetto è stato creato con una versione più recente di Forge.");
        // The file may contain explicit nulls.
        record.Modules = (record.Modules ?? new()).Where(m => m?.Id != null).ToList();
        record.Values ??= new();
        // Images are only taken from inside the project, whatever the file says.
        foreach (var (key, value) in record.Values.ToList())
            if (value?.StartsWith("[{") == true && Picture.Parse(value) is { } pictures)
                record.Values[key] = Picture.Write(pictures.Where(p => !Path.IsPathRooted(p.File) && !p.File.Split('/', '\\').Contains("..")).ToList());
        record.Edited ??= new();
        record.Steps = (record.Steps ?? new()).Where(s => s?.Text != null).ToList();
        if (record.Base?.Id == null)
            throw new ForgeException("Il file forge.json di questo progetto non indica la base.");
        // The list is a file to tick by hand, so what it says counts more.
        var page = Path.Combine(folder, ProjectRecord.StepsName);
        if (File.Exists(page))
        {
            var text = File.ReadAllText(page);
            foreach (var step in record.Steps)
                if (Line(step).Match(text) is { Success: true } line) step.Done = line.Groups[1].Value != " ";
        }
        return record;
    }

    private static Regex Line(ManualStep step) => new($@"^[-*] \[([ xX])\] {Regex.Escape($"{step.Text} ({step.Template})")}[ \t]*\r?$", RegexOptions.Multiline);

    /// <summary>Works out what would be written, without writing.</summary>
    public UpdatePlan Plan(IReadOnlyList<Template> modules, IReadOnlyDictionary<string, string> data, SourceEdits? edits = null)
    {
        foreach (var field in Composer.Fields(modules))
            if (field.Problem(data.GetValueOrDefault(field.Key)) is { } problem)
                throw new ForgeException($"{field.Label}: {problem}");
        if (modules.FirstOrDefault(m => Uses(m.Id)) is { } twice)
            throw new ForgeException($"\"{twice.Name}\" fa già parte del progetto.");
        try
        {
            var result = Composer.Compose(Base, modules, data, edits: edits);
            List<OutputFile> added = new(), changed = new();
            foreach (var file in result.Files)
            {
                var path = ForgeFiles.Inside(Folder, file.Path);
                if (result.Touched.Contains(file.Path)) changed.Add(file);
                else if (!File.Exists(path)) added.Add(file);
                else if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(file.Content))
                    throw new ForgeException($"Nel progetto esiste già il file {file.Path}. Forge non lo sovrascrive: rinominalo o togli il modulo.");
            }
            return new(added, changed, result.Steps, result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Una parte del progetto non è leggibile.", ex);
        }
    }

    /// <summary>Adds the modules and records the steps done. The files that change are copied first; an error puts everything back.</summary>
    /// <returns>The folder with the copies.</returns>
    public string Update(string copies, IReadOnlyList<Template> modules, IReadOnlyDictionary<string, string> data, IReadOnlySet<string> done, SourceEdits? edits = null)
    {
        Record = Read(Folder);
        var plan = Plan(modules, data, edits);
        var record = Read(Folder);
        record.Updated = DateTime.Now;
        record.Technology = Base.Technology;
        record.Modules.AddRange(modules.Select(m => new ProjectRecord.Used(m.Id, m.Version)));
        foreach (var field in Composer.Fields(modules))
            record.Values[field.Key] = Composer.Remember(field, data, plan.Composition);
        record.Edited.AddRange((edits ?? new()).Where(e => modules.Any(m => m.Id == e.Key)).SelectMany(e => e.Value.Keys.Select(f => $"{e.Key}/{f}")));
        record.Steps.AddRange(plan.NewSteps);
        foreach (var step in record.Steps) step.Done = done.Contains(step.Text);

        var writes = plan.Added.Concat(plan.Changed).ToList();
        writes.Add(new(ProjectRecord.FileName, JsonSerializer.SerializeToUtf8Bytes(record, Template.Json)));
        try
        {
            var page = Path.Combine(Folder, ProjectRecord.StepsName);
            var before = File.Exists(page) ? ForgeFiles.ReadText(File.ReadAllBytes(page)) : null;
            if (before != null)
                writes.Add(new(ProjectRecord.StepsName, before.ToBytes(MergeSteps(before.Text, record.Steps, plan.NewSteps))));
            else if (plan.NewSteps.Count > 0)
                writes.Add(new(ProjectRecord.StepsName, System.Text.Encoding.UTF8.GetBytes(ProjectRecord.StepsPage(record.Steps))));

            var copy = Path.Combine(copies, $"{Path.GetFileName(Folder)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
            Write(writes, copy);
            Record = record;
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Non è stato possibile aggiornare il progetto, che resta com'era. Controlla che i suoi file non siano aperti o protetti.", ex);
        }
    }

    private void Write(List<OutputFile> writes, string copy)
    {
        var originals = new Dictionary<string, byte[]?>();
        Directory.CreateDirectory(copy);
        foreach (var file in writes)
        {
            var path = ForgeFiles.Inside(Folder, file.Path);
            originals[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
            if (originals[path] is not { } old) continue;
            var saved = ForgeFiles.Inside(copy, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.WriteAllBytes(saved, old);
        }
        var written = new List<string>();
        try
        {
            foreach (var file in writes)
            {
                var path = ForgeFiles.Inside(Folder, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Listed first: even a file written by half is put back.
                written.Add(path);
                File.WriteAllBytes(path, file.Content);
            }
        }
        catch
        {
            foreach (var path in written)
                try
                {
                    if (originals[path] is { } old) File.WriteAllBytes(path, old); else File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    // Notes written by hand in the list stay where they are.
    private static string MergeSteps(string text, IEnumerable<ManualStep> all, IReadOnlyList<ManualStep> added)
    {
        foreach (var step in all)
            text = Line(step).Replace(text, m => m.Value[..3] + (step.Done ? "x" : " ") + m.Value[4..]);
        var missing = added.Where(s => !Line(s).IsMatch(text)).ToList();
        if (missing.Count == 0) return text;
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = string.Concat(missing.Select(s => ProjectRecord.StepLine(s) + newline));
        var last = Regex.Matches(text, @"^[-*] \[[ xX]\].*(?:\n|\z)", RegexOptions.Multiline).LastOrDefault();
        if (last == null) return text.TrimEnd() + newline + newline + lines;
        return text.Insert(last.Index + last.Length, (last.Value.EndsWith('\n') ? "" : newline) + lines);
    }
}
