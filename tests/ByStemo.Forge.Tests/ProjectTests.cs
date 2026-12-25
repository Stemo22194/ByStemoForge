using System.Text;
using ByStemo.Forge.Core;
using Microsoft.Data.Sqlite;

namespace ByStemo.Forge.Tests;

/// <summary>Projects opened again, and consultations taken from Scope.</summary>
public sealed class ProjectTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forge-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly TemplateLibrary Library = TemplateLibrary.Load(Models());
    private static readonly Dictionary<string, string> Data = new() { ["NOME_CLIENTE"] = "Bar Rosa", ["TELEFONO"] = "02 1234567", ["EMAIL"] = "rosa@example.com" };
    private static readonly HashSet<string> None = new();
    private string Copies => Path.Combine(_root, "copie");

    private static string Models()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "ByStemo.Forge.slnx"))) folder = Path.GetDirectoryName(folder)!;
        return Path.Combine(folder, "modelli");
    }

    private static Template Get(string id) => Library.Templates.Single(t => t.Id == id);
    private string Create(params string[] modules) => ProjectWriter.Create(Path.Combine(_root, "bar"), Get("vetrina-locale"), modules.Select(Get).ToList(), Data);
    private static Dictionary<string, string> Snapshot(string folder) => ForgeFiles.List(folder).ToDictionary(f => f, f => Convert.ToBase64String(File.ReadAllBytes(Path.Combine(folder, f))));

    [Fact]
    public void A_module_is_added_without_touching_what_was_edited_by_hand()
    {
        var folder = Create("listino");
        var page = Path.Combine(folder, "index.html");
        File.WriteAllText(page, File.ReadAllText(page).Replace("Prima categoria", "Pizze __EMAIL_NON_MIA__"));
        File.WriteAllText(Path.Combine(folder, "note.txt"), "__EMAIL__ resta così");
        var css = File.ReadAllText(Path.Combine(folder, "assets", "site.css"));

        var project = OpenedProject.Open(folder, Library);
        Assert.Equal("Bar Rosa", project.Base.Name);
        Assert.True(project.Uses("listino"));
        var added = new[] { Get("galleria"), Get("form-contatto") };
        var plan = project.Plan(added, Data);
        Assert.Equal(new[] { "index.html" }, plan.Changed.Select(f => f.Path));
        Assert.Equal(4, plan.Added.Count);
        var before = File.ReadAllText(page);
        var copy = project.Update(Copies, added, Data, None);

        var now = File.ReadAllText(page);
        Assert.Contains("Pizze __EMAIL_NON_MIA__", now);
        Assert.Contains("rosa@example.com", now);
        Assert.True(now.IndexOf("Pizze", StringComparison.Ordinal) < now.IndexOf("class=\"galleria", StringComparison.Ordinal));
        Assert.DoesNotContain("forge-inizio", now);
        Assert.True(File.Exists(Path.Combine(folder, "assets", "galleria", "foto-1.svg")));
        Assert.Equal("__EMAIL__ resta così", File.ReadAllText(Path.Combine(folder, "note.txt")));
        Assert.Equal(css, File.ReadAllText(Path.Combine(folder, "assets", "site.css")));
        Assert.Equal(before, File.ReadAllText(Path.Combine(copy, "index.html")));

        var again = OpenedProject.Open(folder, Library);
        Assert.Equal(new[] { "listino", "galleria", "form-contatto" }, again.Record.Modules.Select(m => m.Id));
        Assert.Equal("rosa@example.com", again.Record.Values["EMAIL"]);
        Assert.Throws<ForgeException>(() => again.Plan(new[] { Get("galleria") }, Data));
    }

    [Fact]
    public void Steps_follow_the_list_ticked_by_hand_and_keep_its_notes()
    {
        var folder = Create("listino");
        var list = Path.Combine(folder, "DA-FARE.md");
        var first = Get("vetrina-locale").Steps[0];
        File.WriteAllText(list, File.ReadAllText(list).Replace("- [ ] " + first, "- [x] " + first) + "\nChiamare Rosa lunedì.\n");
        var project = OpenedProject.Open(folder, Library);
        Assert.True(project.Record.Steps.Single(s => s.Text == first).Done);

        var other = Get("listino").Steps[0];
        project.Update(Copies, new[] { Get("recensioni") }, Data, new HashSet<string> { other });
        var text = File.ReadAllText(list);
        Assert.Contains("- [ ] " + first, text);
        Assert.Contains("- [x] " + other, text);
        Assert.Contains("- [ ] " + Get("recensioni").Steps[0], text);
        Assert.Contains("Chiamare Rosa lunedì.", text);
        Assert.True(text.IndexOf(Get("recensioni").Steps[0], StringComparison.Ordinal) < text.IndexOf("Questo file", StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_already_there_is_never_overwritten()
    {
        var folder = Create();
        Directory.CreateDirectory(Path.Combine(folder, "assets", "galleria"));
        File.WriteAllText(Path.Combine(folder, "assets", "galleria", "foto-1.svg"), "mia");
        var before = Snapshot(folder);
        var project = OpenedProject.Open(folder, Library);
        Assert.Contains("foto-1.svg", Assert.Throws<ForgeException>(() => project.Update(Copies, new[] { Get("galleria") }, Data, None)).Message);
        Assert.Equal(before, Snapshot(folder));
    }

    [Fact]
    public void An_error_while_writing_puts_everything_back()
    {
        var folder = Create();
        var before = Snapshot(folder);
        var record = new FileInfo(Path.Combine(folder, "forge.json")) { IsReadOnly = true };
        try
        {
            Assert.Throws<ForgeException>(() => OpenedProject.Open(folder, Library).Update(Copies, new[] { Get("galleria") }, Data, None));
            Assert.Equal(before, Snapshot(folder));
        }
        finally { record.IsReadOnly = false; }
    }

    [Fact]
    public void A_page_without_joints_gets_the_parts_aside()
    {
        var folder = Create();
        var page = Path.Combine(folder, "index.html");
        File.WriteAllText(page, "<h1>Rifatta</h1>");
        OpenedProject.Open(folder, Library).Update(Copies, new[] { Get("listino") }, Data, None);
        Assert.Equal("<h1>Rifatta</h1>", File.ReadAllText(page));
        Assert.True(File.Exists(Path.Combine(folder, "da-inserire", "listino", "sezione.html")));
        Assert.Contains("Inserisci a mano", File.ReadAllText(Path.Combine(folder, "DA-FARE.md")));
    }

    [Theory]
    [InlineData(null, "non è un progetto")]
    [InlineData("{", "errore")]
    [InlineData("{\"formato\":9}", "più recente")]
    [InlineData("{\"formato\":1,\"moduli\":null}", "non indica la base")]
    public void Folders_that_are_not_projects_are_explained(string? record, string reason)
    {
        if (record != null) File.WriteAllText(Path.Combine(_root, "forge.json"), record);
        Assert.Contains(reason, Assert.Throws<ForgeException>(() => OpenedProject.Open(_root, Library)).Message);
    }

    [Fact]
    public void Projects_of_the_first_version_open_even_without_their_base()
    {
        var folder = Create();
        var file = Path.Combine(folder, "forge.json");
        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), "\\s*\"tecnologia\": \"html\",", ""));
        Assert.DoesNotContain("tecnologia", File.ReadAllText(file));
        var project = OpenedProject.Open(folder, new TemplateLibrary());
        Assert.Equal("html", project.Base.Technology);
        Assert.True(project.Base.FitsWith(Get("listino")));
    }

    // ---- Scope

    private string Archive()
    {
        var file = Path.Combine(_root, "data.db");
        using var conn = new SqliteConnection($"Data Source={file};Pooling=False");
        conn.Open();
        using var command = conn.CreateCommand();
        command.CommandText = """
            CREATE TABLE Clients (Id INTEGER PRIMARY KEY, CompanyName TEXT, ContactName TEXT, Email TEXT, Phone TEXT, WebsiteUrl TEXT);
            CREATE TABLE Projects (Id INTEGER PRIMARY KEY, ClientId INTEGER, Title TEXT, ProjectType TEXT, Status TEXT, UpdatedAt TEXT);
            CREATE TABLE Features (Id INTEGER PRIMARY KEY, Name TEXT, SortOrder INTEGER, IsActive INTEGER);
            CREATE TABLE ProjectFeatures (ProjectId INTEGER, FeatureId INTEGER, Priority TEXT);
            INSERT INTO Clients VALUES (1, 'Bar Rosa', NULL, 'rosa@example.com', '02 1234567', '');
            INSERT INTO Projects VALUES (7, 1, 'Sito nuovo', 'Vetrina', 'Accepted', '2026-12-20 10:00:00');
            INSERT INTO Features VALUES (1, 'Blog', 2, 1), (2, 'Form contatto', 1, 1), (3, 'Multilingua', 3, 1), (4, 'Vecchia', 4, 0);
            INSERT INTO ProjectFeatures VALUES (7, 1, 'Could'), (7, 2, 'Must'), (7, 3, 'Wont');
            """;
        command.ExecuteNonQuery();
        return file;
    }

    [Fact]
    public void A_consultation_brings_data_modules_and_what_is_left()
    {
        var file = Archive();
        var before = File.ReadAllBytes(file);
        var c = Assert.Single(ScopeArchive.Read(file));
        Assert.Equal(("Bar Rosa", "Sito vetrina", "Accettata"), (c.Client, c.Type, c.Status));
        Assert.Equal(new[] { "NOME_CLIENTE", "EMAIL", "TELEFONO" }, c.Values.Keys);
        Assert.Equal(new[] { new ScopeFeature("Form contatto", "Essenziale"), new("Blog", "Opzionale") }, c.Features);

        var template = ScopeMatch.BestBase(c, Library.Templates)!;
        Assert.Equal("vetrina-locale", template.Id);
        var requested = ScopeMatch.Requested(c, template, Library.Templates);
        Assert.Equal("form-contatto", Assert.Single(requested).Id);
        Assert.DoesNotContain(requested[0], ScopeMatch.Related(c, template, Library.Templates));
        Assert.Contains(Get("galleria"), ScopeMatch.Related(c, template, Library.Templates));
        Assert.Equal("Blog", Assert.Single(ScopeMatch.Uncovered(c, requested.Prepend(template))).Name);
        Assert.Null(ScopeMatch.BestBase(c with { Type = "Gestionale", Features = Array.Empty<ScopeFeature>() }, Library.Templates));

        var names = ScopeArchive.Names(file);
        Assert.Contains("Sito vetrina", names.Services);
        Assert.Equal(new[] { "Blog", "Form contatto", "Multilingua" }, names.Features);
        Assert.Equal(before, File.ReadAllBytes(file));

        var folder = ProjectWriter.Create(Path.Combine(_root, "da-scope"), template, requested, c.Values, extraSteps: new[] { new ManualStep("Scope", "Realizza: Blog") });
        Assert.Contains("- [ ] Realizza: Blog (Scope)", File.ReadAllText(Path.Combine(folder, "DA-FARE.md")));
    }

    [Fact]
    public void A_missing_or_unknown_archive_is_explained()
    {
        Assert.Contains("Non trovo", Assert.Throws<ForgeException>(() => ScopeArchive.Read(Path.Combine(_root, "no.db"))).Message);
        File.WriteAllText(Path.Combine(_root, "altro.db"), new string('x', 5000));
        Assert.Contains("non è leggibile", Assert.Throws<ForgeException>(() => ScopeArchive.Read(Path.Combine(_root, "altro.db"))).Message);
    }
}
