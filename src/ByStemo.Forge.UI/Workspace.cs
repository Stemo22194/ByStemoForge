using System.IO;
using System.Reflection;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI;

/// <summary>What the sections share: the library and the project being composed.</summary>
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
        ImageStore.CleanUp(Draft.Values.Values);
        RefreshExamples(settings.Library);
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
    /// <summary>The project opened again, or null while composing a new one.</summary>
    public static OpenedProject? Opened { get; private set; }
    public static Template? Base => Opened?.Base ?? Find(Draft.Base);
    public static List<Template> Modules => Draft.Modules.Select(Find).OfType<Template>().ToList();
    public static List<Template> Chosen => Base is { } b ? Modules.Prepend(b).ToList() : new();
    public static List<TemplateField> Fields => Composer.Fields(Chosen);
    public static List<TemplateField> Missing => Fields.Where(f => f.Problem(Draft.Values.GetValueOrDefault(f.Key)) != null).ToList();

    public static List<Template> Available => Base is { } b
        ? Library.Templates.Where(t => t.FitsWith(b) && !Draft.Modules.Contains(t.Id) && Opened?.Uses(t.Id) != true).ToList()
        : new();

    public static void SetBase(string id)
    {
        if (Opened != null || Draft.Base == id || Find(id)?.IsBase != true) return;
        Draft.Created = null;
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
        Draft.Created = null;
        Commit();
        return true;
    }

    // ---- A project already created

    private static Draft? _parked;

    /// <summary>Opens a created project; the one being composed waits.</summary>
    public static void OpenProject(string folder)
    {
        var project = OpenedProject.Open(folder, Library);
        if (Opened == null)
        {
            Draft.Save();
            _parked = Draft;
        }
        Opened = project;
        Draft = new Draft
        {
            Temporary = true, Values = new(project.Record.Values),
            Done = project.Record.Steps.Where(s => s.Done).Select(s => s.Text).ToHashSet()
        };
        Remember(project.Folder);
        Commit();
    }

    private static void Remember(string folder)
    {
        RecentProjects.Remember(Settings.Recent, folder, DateTime.Now);
        Settings.Save();
    }

    /// <summary>Changes the usual folder. What was found in the old one is remembered, or it would vanish from the home page.</summary>
    public static void UseProjects(string folder)
    {
        if (RecentProjects.Same(folder, Settings.Projects)) return;
        RecentProjects.Adopt(Settings.Recent, Settings.Projects);
        Settings.Projects = folder;
        Settings.Save();
    }

    /// <summary>The project being composed now has its folder.</summary>
    public static void MarkCreated(string folder)
    {
        Draft.Created = folder;
        Draft.Save();
        Remember(folder);
    }

    /// <summary>Whether a new project, open or waiting, still has to be created.</summary>
    public static bool HasPending => (HasNewProject || (_parked ?? Draft).Modules.Count > 0) && (_parked ?? Draft).Created == null;
    public static string PendingName => (_parked ?? Draft).Values.GetValueOrDefault("NOME_CLIENTE")?.Trim() is { Length: > 0 } name ? name : "Progetto senza nome";

    /// <summary>An empty project on the same base.</summary>
    public static void StartNew()
    {
        CloseProject();
        Draft = new Draft { Base = Draft.Base };
        Commit();
    }

    public static void CloseProject()
    {
        if (Opened == null) return;
        (Opened, Draft, _parked) = (null, _parked ?? Draft.Load(), null);
        Commit();
    }

    /// <summary>Whether the opened project would lose something by closing it now.</summary>
    public static bool HasChanges => Opened is { } p && (Draft.Modules.Count > 0 || p.Record.Steps.Any(s => s.Done != Draft.Done.Contains(s.Text)));

    /// <summary>Whether a new project, open or waiting, already holds data.</summary>
    public static bool HasNewProject => (_parked ?? Draft) is var d && (d.Edits.Count > 0 || d.Values.Values.Any(v => !string.IsNullOrWhiteSpace(v)));

    /// <summary>What is left to do by hand, with who asks for it.</summary>
    public static List<ManualStep> Steps => (Opened?.Record.Steps.Select(s => new ManualStep(s.Template, s.Text)) ?? Enumerable.Empty<ManualStep>())
        .Concat(Chosen.SelectMany(t => t.Steps.Select(s => new ManualStep(t.Name, s)))).Concat(ExtraSteps)
        .Concat(Composer.PictureSteps(Chosen, Draft.Values)).ToList();

    public static List<ManualStep> ExtraSteps => Draft.ToDo.Select(f => new ManualStep("Scope", "Realizza: " + f)).ToList();

    /// <summary>Starts a new project from a consultation of Scope.</summary>
    public static void StartFrom(Consultation consultation, Template template, IEnumerable<Template> modules)
    {
        var chosen = modules.ToList();
        CloseProject();
        Draft = new Draft
        {
            Base = template.Id, Modules = chosen.Select(m => m.Id).ToList(), Values = new(consultation.Values),
            ToDo = ScopeMatch.Uncovered(consultation, chosen.Prepend(template)).Select(f => f.Name).ToList()
        };
        Commit();
    }

    public static void Remove(string id)
    {
        if (!Draft.Modules.Remove(id)) return;
        Draft.Created = null;
        Commit();
    }

    /// <summary>Starts from a template chosen in the library.</summary>
    public static bool Use(Template template)
    {
        if (Opened != null && (template.IsBase || !template.FitsWith(Opened.Base) || Opened.Uses(template.Id))) return false;
        if (template.IsBase)
            Draft.Base = template.Id;
        else
        {
            if (Base?.FitsWith(template) != true)
                Draft.Base = Library.Templates.FirstOrDefault(t => t.FitsWith(template))?.Id ?? Draft.Base;
            if (Base?.FitsWith(template) == true && !Draft.Modules.Contains(template.Id))
                Draft.Modules.Add(template.Id);
        }
        Draft.Created = null;
        Commit();
        return true;
    }

    /// <summary>A datum changed; the composition is the same.</summary>
    public static event Action? DataChanged;

    public static void SetValue(string key, string value)
    {
        if ((Draft.Values.GetValueOrDefault(key) ?? string.Empty) != value) Draft.Created = null;
        Draft.Values[key] = value;
        DataChanged?.Invoke();
    }

    /// <summary>The code of a block changed for this project; null goes back to the template.</summary>
    public static event Action? CodeChanged;

    public static void SetEdit(string template, string file, string? text)
    {
        if (Draft.Edits.Find(template, file) == text) return;
        Draft.Edits.Set(template, file, text);
        Draft.Created = null;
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
        Draft.ToDo.Clear();
        Draft.Created = null;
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
        Draft.Base = Opened != null ? null : Base?.IsBase == true ? Draft.Base : Library.Templates.FirstOrDefault(t => t.IsBase)?.Id;
        Draft.Modules = Draft.Modules.Distinct().Where(id => Base is { } b && Find(id)?.FitsWith(b) == true && Opened?.Uses(id) != true).ToList();
    }

    // Examples as the first version installed them. Those never changed since then take the new form;
    // anything touched by the user, even a single character, is left alone.
    private static readonly Dictionary<string, string> FirstExamples = new()
    {
        ["galleria"] = "200FF55813B6239C5CB49D170889AA80A8076D1CD3181657AF732E3CF2F3745E", ["vetrina-locale"] = "0BB68BB03931F192E77D70BC23F2C569ADF46E9C91914BE02ECC31B3EAE26B3D"
    };

    private static void RefreshExamples(string library)
    {
        foreach (var (id, mark) in FirstExamples)
            try
            {
                var folder = Path.Combine(library, id);
                if (!File.Exists(Path.Combine(folder, Template.FileName)) || Template.Load(folder) is not { Version: 1 } old || old.Fingerprint() != mark) continue;
                Install(library, id + "/");
                // The links to Scope and the date of the check belong to the user.
                var now = Template.Load(folder);
                if (old.Scope.Count > 0) now.Scope = old.Scope;
                now.Verified = old.Verified;
                now.Save();
                Log.Write($"Esempio aggiornato: {id}");
            }
            catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
            {
                Log.Write($"Esempio non aggiornato: {id}", ex);
            }
    }

    private static void InstallFirstTemplates(string library)
    {
        if (!Directory.Exists(library)) Install(library, string.Empty);
    }

    private static void Install(string library, string only)
    {
        var assembly = Assembly.GetExecutingAssembly();
        const string prefix = "modelli/";
        // On the disk of the build the names may come with either slash.
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix) && n.Replace('\\', '/').StartsWith(prefix + only)))
        {
            var path = ForgeFiles.Inside(library, name[prefix.Length..].Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source = assembly.GetManifestResourceStream(name)!;
            using var target = File.Create(path);
            source.CopyTo(target);
        }
    }
}
