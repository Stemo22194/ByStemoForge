namespace ByStemo.Forge.Core;

/// <summary>A project Forge remembers. Hidden ones were taken off the list by the user, though they may still be on disk.</summary>
public record RecentProject(string Folder, DateTime When, bool Hidden = false);

public enum ProjectState { Ready, Missing, Unreadable }

/// <summary>A line of the list. The base is an id: its template may no longer be in the library.</summary>
public record ProjectSummary(string Folder, string Name, DateTime When, ProjectState State, string? Base = null, int Modules = 0, int Left = 0);

/// <summary>The projects to go back to: those used lately, wherever they are, and those in the usual folder.</summary>
public static class RecentProjects
{
    private const int Limit = 200;

    /// <summary>Moves a project to the top, and brings it back if it had been taken off the list.</summary>
    public static void Remember(List<RecentProject> projects, string folder, DateTime when) => Put(projects, new(Clean(folder), when));

    /// <summary>Takes a project off the list. Nothing on disk changes.</summary>
    public static void Hide(List<RecentProject> projects, string folder, DateTime when) => Put(projects, new(Clean(folder), when, Hidden: true));

    /// <summary>Remembers the projects found in a folder, as old as they are: those already known keep their place.</summary>
    public static void Adopt(List<RecentProject> projects, string folder)
        => projects.AddRange(List(Array.Empty<RecentProject>(), folder).Where(f => projects.All(p => p?.Folder == null || !Same(p.Folder, f.Folder))).Select(f => new RecentProject(f.Folder, f.When)).ToList());

    private static void Put(List<RecentProject> projects, RecentProject project)
    {
        projects.RemoveAll(p => p?.Folder == null || Same(p.Folder, project.Folder));
        projects.Insert(0, project);
        if (projects.Count > Limit) projects.RemoveRange(Limit, projects.Count - Limit);
    }

    /// <summary>The list, latest first. A project that cannot be read stays in it, with the reason: vanishing would only worry.</summary>
    public static List<ProjectSummary> List(IEnumerable<RecentProject> projects, string usual)
    {
        var known = new Dictionary<string, RecentProject>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects)
            if (!string.IsNullOrWhiteSpace(project?.Folder)) known.TryAdd(Clean(project.Folder), project);

        var folders = known.Where(k => !k.Value.Hidden).Select(k => k.Key).ToList();
        try
        {
            if (Directory.Exists(usual))
                folders.AddRange(Directory.GetDirectories(usual).Select(Clean).Where(d => !known.ContainsKey(d) && File.Exists(Path.Combine(d, ProjectRecord.FileName))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return folders.Select(f => Read(f, known.GetValueOrDefault(f)?.When)).OrderByDescending(p => p.When).ToList();
    }

    private static ProjectSummary Read(string folder, DateTime? used)
    {
        var name = Path.GetFileName(folder);
        try
        {
            if (!File.Exists(Path.Combine(folder, ProjectRecord.FileName)))
                return new(folder, name, used ?? DateTime.MinValue, ProjectState.Missing);
            var record = OpenedProject.Read(folder);
            var client = record.Values.GetValueOrDefault("NOME_CLIENTE")?.Trim();
            var changed = record.Updated ?? record.Created;
            return new(folder, string.IsNullOrEmpty(client) ? name : client, used > changed ? used.Value : changed, ProjectState.Ready,
                record.Base.Id, record.Modules.Count, record.Steps.Count(s => !s.Done));
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            return new(folder, name, used ?? DateTime.MinValue, ProjectState.Unreadable);
        }
    }

    /// <summary>Changes whenever a file of the project does: names, sizes and dates are enough, nothing is opened.</summary>
    public static string Stamp(string folder)
    {
        var files = Extractor.ListProject(folder).Order(StringComparer.Ordinal).Select(f => (Name: f, Info: new FileInfo(Path.Combine(folder, f))));
        var text = string.Join('\n', files.Select(f => $"{f.Name}|{f.Info.Length}|{f.Info.LastWriteTimeUtc.Ticks}"));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
    }

    public static bool Same(string a, string b) => Clean(a).Equals(Clean(b), StringComparison.OrdinalIgnoreCase);

    // The list comes from a file: an impossible path must not stop the others.
    private static string Clean(string folder)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return folder;
        }
    }
}
