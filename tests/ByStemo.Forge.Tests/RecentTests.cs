using ByStemo.Forge.Core;

namespace ByStemo.Forge.Tests;

/// <summary>The projects listed in the home page.</summary>
public sealed class RecentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forge-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Usual => Path.Combine(_root, "progetti");
    private readonly List<RecentProject> _known = new();

    private static string Project(string folder, string client, string created, string more = "")
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "forge.json"), $$"""{"formato":1,"creato":"{{created}}T10:00:00","base":{"id":"vetrina","versione":1},"moduli":[{"id":"listino","versione":1}],"valori":{"NOME_CLIENTE":"{{client}}"}{{more}}}""");
        return folder;
    }

    [Fact]
    public void The_list_joins_the_usual_folder_and_the_projects_opened_elsewhere()
    {
        Project(Path.Combine(Usual, "bar"), "Bar Rosa", "2026-03-01", """,  "passaggi":[{"modello":"V","testo":"Uno","fatto":true},{"modello":"V","testo":"Due"}]""");
        Directory.CreateDirectory(Path.Combine(Usual, "altro"));
        var away = Project(Path.Combine(_root, "clienti", "pizzeria"), "", "2026-01-01");
        RecentProjects.Remember(_known, away + "\\", new DateTime(2026, 5, 1));

        var list = RecentProjects.List(_known, Usual);
        Assert.Equal(new[] { "pizzeria", "Bar Rosa" }, list.Select(p => p.Name));
        Assert.Equal(new DateTime(2026, 5, 1), list[0].When);
        Assert.Equal(("vetrina", 1, ProjectState.Ready), (list[1].Base, list[1].Modules, list[1].State));
        Assert.Equal(1, list[1].Left);
    }

    [Fact]
    public void Opening_again_moves_to_the_top_without_doubles()
    {
        var bar = Project(Path.Combine(Usual, "bar"), "Bar", "2026-01-01");
        var pub = Project(Path.Combine(Usual, "pub"), "Pub", "2026-01-02");
        RecentProjects.Remember(_known, bar, new DateTime(2026, 2, 1));
        RecentProjects.Remember(_known, pub, new DateTime(2026, 2, 2));
        RecentProjects.Remember(_known, bar.ToUpperInvariant(), new DateTime(2026, 2, 3));
        Assert.Equal(new[] { "Bar", "Pub" }, RecentProjects.List(_known, Usual).Select(p => p.Name));
    }

    [Fact]
    public void A_project_taken_off_stays_on_disk_and_returns_when_opened()
    {
        var bar = Project(Path.Combine(Usual, "bar"), "Bar", "2026-01-01");
        RecentProjects.Hide(_known, bar, DateTime.Now);
        Assert.Empty(RecentProjects.List(_known, Usual));
        Assert.True(File.Exists(Path.Combine(bar, "forge.json")));
        RecentProjects.Remember(_known, bar, DateTime.Now);
        Assert.Single(RecentProjects.List(_known, Usual));
    }

    [Fact]
    public void The_stamp_changes_only_with_the_files()
    {
        var bar = Project(Path.Combine(Usual, "bar"), "Bar", "2026-01-01");
        var page = Path.Combine(bar, "index.html");
        File.WriteAllText(page, "<p>uno</p>");
        var first = RecentProjects.Stamp(bar);
        Assert.Equal(first, RecentProjects.Stamp(bar));
        File.WriteAllText(page, "<p>diverso</p>");
        Assert.NotEqual(first, RecentProjects.Stamp(bar));
    }

    [Fact]
    public void Changing_the_usual_folder_loses_no_project()
    {
        Project(Path.Combine(Usual, "bar"), "Bar", "2026-01-01");
        var pub = Project(Path.Combine(Usual, "pub"), "Pub", "2026-01-02");
        RecentProjects.Hide(_known, pub, DateTime.Now);
        RecentProjects.Adopt(_known, Usual);
        RecentProjects.Adopt(_known, Usual);
        Assert.Equal(new[] { "Bar" }, RecentProjects.List(_known, Path.Combine(_root, "nuova")).Select(p => p.Name));
    }

    [Fact]
    public void Lost_and_broken_projects_are_told_apart_and_stop_nothing()
    {
        var bad = Project(Path.Combine(Usual, "rotto"), "Rotto", "2026-01-01");
        File.WriteAllText(Path.Combine(bad, "forge.json"), "{");
        Project(Path.Combine(Usual, "bar"), "Bar", "2026-01-01");
        RecentProjects.Remember(_known, Path.Combine(_root, "sparito"), new DateTime(2026, 6, 1));
        _known.Add(new RecentProject("C:\\non\0valido", DateTime.MinValue));
        _known.Add(null!);

        var list = RecentProjects.List(_known, Usual).ToDictionary(p => p.Name, p => p.State);
        Assert.Equal(ProjectState.Missing, list["sparito"]);
        Assert.Equal(ProjectState.Unreadable, list["rotto"]);
        Assert.Equal(ProjectState.Ready, list["Bar"]);
        Assert.Single(RecentProjects.List(new List<RecentProject> { new(Path.Combine(_root, "x"), DateTime.Now) }, Path.Combine(_root, "manca")));
    }
}
