using System.IO.Compression;
using System.Text;

namespace ByStemo.Forge.Core;

public enum Arrival { New, Same, Different }

/// <param name="Existing">The template of the library with the same id.</param>
public record ArrivedTemplate(Template Template, Arrival Arrival, Template? Existing);

/// <summary>
/// Templates in a ZIP archive, to be copied on another computer or kept as a reserve.
/// An archive being imported is first unpacked in a hidden folder of the library: closing without choosing leaves no trace.
/// </summary>
public sealed class TemplateArchive : IDisposable
{
    private const int MaxFiles = 20_000;
    private const long MaxBytes = 500_000_000;

    private readonly string _root, _draft;
    public List<ArrivedTemplate> Templates { get; } = new();
    /// <summary>Folders of the archive that are not usable, with the reason.</summary>
    public List<string> Problems { get; } = new();

    private TemplateArchive(string root) => (_root, _draft) = (root, Path.Combine(root, $".importa-{Guid.NewGuid().ToString("N")[..8]}"));

    public static void Export(string path, IReadOnlyList<Template> templates)
    {
        if (templates.Count == 0) throw new ForgeException("Scegli almeno un modello.");
        try
        {
            Exporter.Zip(path, templates.SelectMany(t => ForgeFiles.List(t.Folder, f => Path.GetFileName(f) is "Thumbs.db" or ".DS_Store")
                .Select(f => new OutputFile(t.Id + "/" + f, File.ReadAllBytes(Path.Combine(t.Folder, f))))).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Una parte dei modelli non è leggibile.", ex);
        }
    }

    public static TemplateArchive Open(string file, string root)
    {
        var archive = new TemplateArchive(root);
        try
        {
            archive.Unpack(file);
            archive.Read(TemplateLibrary.Load(root));
            if (archive.Templates.Count == 0 && archive.Problems.Count == 0)
                throw new ForgeException("L'archivio non contiene modelli di Forge.");
            return archive;
        }
        catch (Exception ex)
        {
            archive.Dispose();
            if (ex is InvalidDataException) throw new ForgeException("Il file non è un archivio ZIP leggibile.", ex);
            if (ex is IOException or UnauthorizedAccessException) throw new ForgeException("Non è stato possibile leggere l'archivio.", ex);
            throw;
        }
    }

    private void Unpack(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        if (zip.Entries.Count > MaxFiles) throw new ForgeException("L'archivio contiene troppi file per essere una raccolta di modelli.");
        Directory.CreateDirectory(_draft);
        long total = 0;
        var buffer = new byte[81920];
        foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0 && !e.FullName.StartsWith("__MACOSX/")))
        {
            // Some names mean something else for Windows, such as a device or a hidden stream.
            if (entry.FullName.Split('/', '\\').Any(p => p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new ForgeException("L'archivio contiene un file con un nome non valido.");
            string path;
            try { path = ForgeFiles.Inside(_draft, entry.FullName); }
            catch (ForgeException ex) { throw new ForgeException("L'archivio contiene un file che uscirebbe dalla libreria.", ex); }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source = entry.Open();
            using var target = new FileStream(path, FileMode.CreateNew);
            // Counted while unpacking: the size declared by an archive may be false.
            for (int read; (read = source.Read(buffer)) > 0;)
            {
                if ((total += read) > MaxBytes) throw new ForgeException("L'archivio è troppo grande per essere una raccolta di modelli.");
                target.Write(buffer, 0, read);
            }
        }
    }

    private void Read(TemplateLibrary library)
    {
        var folders = new List<string>();
        foreach (var folder in ForgeFiles.List(_draft).Where(f => Path.GetFileName(f).Equals(Template.FileName, StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetDirectoryName(Path.Combine(_draft, f))!).OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            // A card inside another template is one of its files.
            if (!folders.Any(o => (folder + "\\").StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))) folders.Add(folder);
        foreach (var folder in folders)
            try
            {
                var template = Template.Load(folder);
                if (Templates.Any(t => t.Template.Id == template.Id)) throw new ForgeException($"l'id \"{template.Id}\" compare due volte.");
                var existing = library.Templates.FirstOrDefault(t => t.Id == template.Id);
                Templates.Add(new(template, existing == null ? Arrival.New : existing.Fingerprint() == template.Fingerprint() ? Arrival.Same : Arrival.Different, existing));
            }
            catch (ForgeException ex)
            {
                Problems.Add($"{Path.GetFileName(folder)}: {ex.Message}");
            }
    }

    /// <summary>Adds a template. With the same id as another one it becomes a copy with its own name.</summary>
    public string Add(ArrivedTemplate arrived)
    {
        var template = arrived.Template;
        if (arrived.Existing != null)
        {
            var used = TemplateLibrary.Load(_root).Templates;
            var (id, name) = (template.Id, template.Name);
            for (var n = 2; used.Any(t => t.Id == template.Id || t.Name.Equals(template.Name, StringComparison.CurrentCultureIgnoreCase)) || Directory.Exists(Path.Combine(_root, template.Id)); n++)
                (template.Id, template.Name) = ($"{id}-{n}", $"{name} {n}");
        }
        return Guard(() =>
        {
            if (arrived.Existing != null) template.Save();
            var target = Free(template.Id);
            Directory.Move(template.Folder, target);
            template.Folder = target;
            return template.Id;
        });
    }

    /// <summary>Puts a template in the place of the one with the same id.</summary>
    /// <param name="discard">Receives the old folder, with its own name, to be thrown away.</param>
    public string Replace(ArrivedTemplate arrived, Action<string> discard)
    {
        var (template, old) = (arrived.Template, arrived.Existing!);
        return Guard(() =>
        {
            var aside = Path.Combine(_root, $".sostituiti-{Guid.NewGuid().ToString("N")[..8]}");
            var kept = Path.Combine(aside, Path.GetFileName(old.Folder));
            Directory.CreateDirectory(aside);
            try
            {
                Directory.Move(old.Folder, kept);
                try { Directory.Move(template.Folder, old.Folder); }
                catch
                {
                    Directory.Move(kept, old.Folder);
                    throw;
                }
                template.Folder = old.Folder;
                discard(kept);
            }
            finally
            {
                // Not empty when the old template could not be thrown away: it stays there rather than being lost.
                if (!Directory.EnumerateFileSystemEntries(aside).Any()) Directory.Delete(aside);
            }
            return template.Id;
        });
    }

    private static string Guard(Func<string> work)
    {
        try { return work(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Non è stato possibile scrivere nella libreria. Forse un file del modello è aperto.", ex);
        }
    }

    // A folder may exist without being a readable template.
    private string Free(string id)
    {
        var path = Path.Combine(_root, id);
        for (var n = 2; Directory.Exists(path) || File.Exists(path); n++) path = Path.Combine(_root, $"{id}-{n}");
        return path;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_draft)) Directory.Delete(_draft, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
