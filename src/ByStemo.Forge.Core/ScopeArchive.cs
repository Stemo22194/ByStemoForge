using Microsoft.Data.Sqlite;

namespace ByStemo.Forge.Core;

public record ScopeFeature(string Name, string Priority);

/// <summary>A consultation made with ByStemo Scope, with what Forge can use.</summary>
public record Consultation(int Id, string Title, string Client, string Type, string Status, DateTime Updated,
    IReadOnlyDictionary<string, string> Values, IReadOnlyList<ScopeFeature> Features);

/// <summary>Reads the archive of ByStemo Scope. It is opened read only: Forge never writes there.</summary>
public static class ScopeArchive
{
    /// <summary>The services of Scope, worded as Scope shows them.</summary>
    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Vetrina"] = "Sito vetrina", ["ECommerce"] = "E-commerce", ["Gestionale"] = "Gestionale",
        ["AppMobile"] = "App mobile", ["IntegrazioneApi"] = "Integrazione API", ["Custom"] = "Su misura"
    };
    private static readonly Dictionary<string, string> States = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Draft"] = "Bozza", ["Proposed"] = "Proposta", ["Accepted"] = "Accettata", ["InProgress"] = "In corso", ["Completed"] = "Completata", ["Rejected"] = "Rifiutata"
    };
    private static readonly Dictionary<string, string> Priorities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Must"] = "Essenziale", ["Should"] = "Importante", ["Could"] = "Opzionale"
    };

    public static List<Consultation> Read(string file) => Query(file, conn =>
    {
        var features = new Dictionary<long, List<ScopeFeature>>();
        // What was put off with the client is not part of the project.
        using (var rows = Rows(conn, @"SELECT pf.ProjectId, f.Name, pf.Priority FROM ProjectFeatures pf JOIN Features f ON f.Id = pf.FeatureId
                WHERE lower(pf.Priority) <> 'wont' ORDER BY CASE lower(pf.Priority) WHEN 'must' THEN 0 WHEN 'should' THEN 1 ELSE 2 END, f.SortOrder, f.Name"))
            while (rows.Read())
            {
                if (!features.TryGetValue(rows.GetInt64(0), out var list)) features[rows.GetInt64(0)] = list = new();
                if (list.All(f => f.Name != Text(rows, 1))) list.Add(new(Text(rows, 1), Label(Priorities, Text(rows, 2))));
            }
        var found = new List<Consultation>();
        using var projects = Rows(conn, @"SELECT p.Id, p.Title, p.ProjectType, p.Status, p.UpdatedAt, c.CompanyName, c.ContactName, c.Email, c.Phone, c.WebsiteUrl
            FROM Projects p LEFT JOIN Clients c ON c.Id = p.ClientId ORDER BY p.UpdatedAt DESC, p.Id DESC");
        while (projects.Read())
        {
            var values = new Dictionary<string, string>();
            foreach (var (key, column) in new[] { ("NOME_CLIENTE", 5), ("REFERENTE", 6), ("EMAIL", 7), ("TELEFONO", 8), ("SITO", 9) })
                if (Text(projects, column).Trim() is { Length: > 0 } value) values[key] = value;
            var updated = DateTime.TryParse(Text(projects, 4), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var date) ? date : default;
            found.Add(new(projects.GetInt32(0), Text(projects, 1), Text(projects, 5), Label(Types, Text(projects, 2)), Label(States, Text(projects, 3)), updated,
                values, features.GetValueOrDefault(projects.GetInt64(0)) ?? new()));
        }
        return found;
    });

    /// <summary>The names a template can be linked to: services first, then the features of the catalogue.</summary>
    public static (IReadOnlyList<string> Services, IReadOnlyList<string> Features) Names(string file) => Query(file, conn =>
    {
        var names = new List<string>();
        using var rows = Rows(conn, "SELECT DISTINCT Name FROM Features WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE");
        while (rows.Read()) names.Add(Text(rows, 0));
        return ((IReadOnlyList<string>)Types.Values.ToList(), (IReadOnlyList<string>)names);
    });

    private static T Query<T>(string file, Func<SqliteConnection, T> read)
    {
        if (!File.Exists(file))
            throw new ForgeException("Non trovo l'archivio di ByStemo Scope. Installalo e crea la prima consulenza.");
        try
        {
            using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            conn.Open();
            return read(conn);
        }
        catch (SqliteException ex)
        {
            throw new ForgeException("L'archivio di ByStemo Scope non è leggibile. Apri Scope una volta, così lo aggiorna, e riprova.", ex);
        }
    }

    private static SqliteDataReader Rows(SqliteConnection conn, string sql)
    {
        // Not disposed here: that would close the reader too. The connection takes care of it.
        var command = conn.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private static string Text(SqliteDataReader row, int column) => row.IsDBNull(column) ? string.Empty : row.GetString(column);
    private static string Label(Dictionary<string, string> labels, string value) => labels.GetValueOrDefault(value, value);
}

/// <summary>Which templates of the library answer to a consultation. The link is the "scope" list in each card.</summary>
public static class ScopeMatch
{
    private static bool Has(Template t, string name) => t.Scope.Any(s => string.Equals(s?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The base that covers most, or null when none is linked to this kind of work.</summary>
    public static Template? BestBase(Consultation c, IEnumerable<Template> library) => library.Where(t => t.IsBase)
        .Select(t => (Template: t, Score: (Has(t, c.Type) ? 100 : 0) + c.Features.Count(f => Has(t, f.Name))))
        .Where(x => x.Score > 0).OrderByDescending(x => x.Score).FirstOrDefault().Template;

    /// <summary>Modules for a feature of the consultation.</summary>
    public static List<Template> Requested(Consultation c, Template template, IEnumerable<Template> library)
        => library.Where(t => !t.IsBase && t.FitsWith(template) && c.Features.Any(f => Has(t, f.Name) && !Has(template, f.Name))).ToList();

    /// <summary>Modules linked only to the kind of work: they may help, but nobody asked for them.</summary>
    public static List<Template> Related(Consultation c, Template template, IEnumerable<Template> library)
        => library.Where(t => !t.IsBase && t.FitsWith(template) && Has(t, c.Type)).Except(Requested(c, template, library)).ToList();

    /// <summary>What the chosen templates leave to do.</summary>
    public static List<ScopeFeature> Uncovered(Consultation c, IEnumerable<Template> chosen)
        => c.Features.Where(f => !chosen.Any(t => Has(t, f.Name))).ToList();
}
