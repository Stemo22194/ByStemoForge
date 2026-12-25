using System.IO;
using System.Reflection;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI;

/// <summary>What the three sections share: the library and the project being composed.</summary>
public static class Workspace
{
    public static Settings Settings { get; private set; } = new();
    public static TemplateLibrary Library { get; private set; } = new();
    public static Draft Draft { get; private set; } = new();

    /// <summary>The library or the composition changed.</summary>
    public static event Action? Changed;

    public static void Start(Settings settings)
    {
        Settings = settings;
        Draft = Draft.Load();
        InstallFirstTemplates(settings.Library);
        Reload();
    }

    public static void UseLibrary(string folder)
    {
        if (folder.Equals(Settings.Library, StringComparison.OrdinalIgnoreCase)) return;
        InstallFirstTemplates(folder);
        Settings.Library = folder;
        Reload();
    }

    public static void Reload()
    {
        Library = TemplateLibrary.Load(Settings.Library);
        foreach (var problem in Library.Problems)
            Log.Write("Modello ignorato: " + problem);
        Repair();
        Changed?.Invoke();
    }

    public static Template? Find(string? id) => Library.Templates.FirstOrDefault(t => t.Id == id);
    public static Template? Base => Find(Draft.Base);
    public static List<Template> Modules => Draft.Modules.Select(Find).OfType<Template>().ToList();
    public static List<Template> Chosen => Base is { } b ? Modules.Prepend(b).ToList() : new();
    public static List<TemplateField> Fields => Composer.Fields(Chosen);
    public static List<TemplateField> Missing => Fields.Where(f => f.Problem(Draft.Values.GetValueOrDefault(f.Key)) != null).ToList();

    public static List<Template> Available => Base is { } b
        ? Library.Templates.Where(t => t.FitsWith(b) && !Draft.Modules.Contains(t.Id)).ToList()
        : new();

    public static void SetBase(string id)
    {
        if (Draft.Base == id || Find(id)?.IsBase != true) return;
        Draft.Base = id;
        Commit();
    }

    /// <summary>Adds a module or moves one already placed. The position counts the modules as they are now.</summary>
    public static bool Place(string id, int position)
    {
        if (Base is not { } b || Find(id) is not { } module || !module.FitsWith(b)) return false;
        var now = Draft.Modules.IndexOf(id);
        position = Math.Clamp(position, 0, Draft.Modules.Count);
        if (now >= 0)
        {
            Draft.Modules.RemoveAt(now);
            if (now < position) position--;
            if (now == position)
            {
                Draft.Modules.Insert(position, id);
                return false;
            }
        }
        Draft.Modules.Insert(position, id);
        Commit();
        return true;
    }

    public static void Remove(string id)
    {
        if (Draft.Modules.Remove(id)) Commit();
    }

    /// <summary>Starts from a template chosen in the library.</summary>
    public static void Use(Template template)
    {
        if (template.IsBase)
            Draft.Base = template.Id;
        else
        {
            if (Base?.FitsWith(template) != true)
                Draft.Base = Library.Templates.FirstOrDefault(t => t.FitsWith(template))?.Id ?? Draft.Base;
            if (Base?.FitsWith(template) == true && !Draft.Modules.Contains(template.Id))
                Draft.Modules.Add(template.Id);
        }
        Commit();
    }

    /// <summary>A datum changed; the composition is the same.</summary>
    public static event Action? DataChanged;

    public static void SetValue(string key, string value)
    {
        Draft.Values[key] = value;
        DataChanged?.Invoke();
    }

    /// <summary>The code of a block changed for this project; null goes back to the template.</summary>
    public static event Action? CodeChanged;

    public static void SetEdit(string template, string file, string? text)
    {
        if (Draft.Edits.Find(template, file) == text) return;
        Draft.Edits.Set(template, file, text);
        Draft.Save();
        CodeChanged?.Invoke();
    }

    public static void SetDone(string step, bool done)
    {
        if (done) Draft.Done.Add(step); else Draft.Done.Remove(step);
        Draft.Save();
        DataChanged?.Invoke();
    }

    public static void ClearData()
    {
        Draft.Values.Clear();
        Draft.Done.Clear();
        Draft.Edits.Clear();
        Commit();
    }

    private static void Commit()
    {
        Repair();
        Draft.Save();
        Changed?.Invoke();
    }

    // Templates can disappear from the folder at any time.
    private static void Repair()
    {
        Draft.Base = Base?.IsBase == true ? Draft.Base : Library.Templates.FirstOrDefault(t => t.IsBase)?.Id;
        Draft.Modules = Draft.Modules.Distinct().Where(id => Base is { } b && Find(id)?.FitsWith(b) == true).ToList();
    }

    private static void InstallFirstTemplates(string library)
    {
        if (Directory.Exists(library)) return;
        var assembly = Assembly.GetExecutingAssembly();
        const string prefix = "modelli/";
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix)))
        {
            var path = ForgeFiles.Inside(library, name[prefix.Length..].Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source = assembly.GetManifestResourceStream(name)!;
            using var target = File.Create(path);
            source.CopyTo(target);
        }
    }
}
