using System.IO;
using System.Text.Json;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI;

public static class AppPaths
{
    /// <summary>BYSTEMO_FORGE_DATA moves everything elsewhere, for tests.</summary>
    public static string Data { get; } = Environment.GetEnvironmentVariable("BYSTEMO_FORGE_DATA") is { Length: > 0 } folder
        ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ByStemo", "Forge");

    /// <summary>Browser files are bulky and disposable, so they stay out of the roaming folder.</summary>
    public static string Cache { get; } = Environment.GetEnvironmentVariable("BYSTEMO_FORGE_DATA") is { Length: > 0 } folder
        ? Path.Combine(folder, "cache")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ByStemo", "Forge");

    public static string Documents { get; } = Environment.GetEnvironmentVariable("BYSTEMO_FORGE_DATA") is { Length: > 0 } folder
        ? Path.Combine(folder, "documenti")
        : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
}

public static class ScopeData
{
    /// <summary>The archive of ByStemo Scope, found the same way Scope does.</summary>
    public static string Archive { get; } = Path.Combine(Environment.GetEnvironmentVariable("BYSTEMO_SCOPE_DATA") is { Length: > 0 } folder
        ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ByStemo", "Scope"), "data.db");
}

public static class Log
{
    private static readonly object Gate = new();

    public static void Write(string message, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Data);
                var file = Path.Combine(AppPaths.Data, "forge.log");
                if (File.Exists(file) && new FileInfo(file).Length > 1_000_000)
                    File.Move(file, file + ".old", overwrite: true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{(ex == null ? "" : Environment.NewLine + ex)}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

public class Settings
{
    public string Palette { get; set; } = "core";
    public bool Dark { get; set; }
    public string Library { get; set; } = Path.Combine(AppPaths.Documents, "ByStemo Forge", "Modelli");
    public string Projects { get; set; } = Path.Combine(AppPaths.Documents, "ByStemo Forge", "Progetti");
    public string Exports { get; set; } = Path.Combine(AppPaths.Documents, "ByStemo Forge", "Esportazioni");
    /// <summary>The home page shows cards with a picture instead of lines.</summary>
    public bool Cards { get; set; }
    public List<Core.RecentProject> Recent { get; set; } = new();
    public double Width { get; set; } = 1360;
    public double Height { get; set; } = 860;
    public bool Maximized { get; set; }

    private static string FilePath => Path.Combine(AppPaths.Data, "impostazioni.json");

    public static Settings Load()
    {
        var settings = Storage.Read<Settings>(FilePath) ?? new();
        settings.Recent ??= new();
        return settings;
    }
    public void Save() => Storage.Write(FilePath, this);
}

/// <summary>The project being composed, kept between one session and the next.</summary>
public class Draft
{
    public string? Base { get; set; }
    public List<string> Modules { get; set; } = new();
    public Dictionary<string, string> Values { get; set; } = new();
    public HashSet<string> Done { get; set; } = new();
    /// <summary>Code changed for this project only.</summary>
    public SourceEdits Edits { get; set; } = new();
    /// <summary>Features of the consultation that no template covers.</summary>
    public List<string> ToDo { get; set; } = new();
    /// <summary>Where the project was created. Empty again as soon as something changes: from then on it is another one.</summary>
    public string? Created { get; set; }
    /// <summary>What is being added to an opened project: it lives in that project, not here.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Temporary { get; init; }

    private static string FilePath => Path.Combine(AppPaths.Data, "bozza.json");

    public static Draft Load() => Storage.Read<Draft>(FilePath) ?? new();
    public void Save() { if (!Temporary) Storage.Write(FilePath, this); }
}

public static class Storage
{
    public static T? Read<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"{Path.GetFileName(file)} non leggibile: uso i valori iniziali", ex);
            return null;
        }
    }

    // Written aside first, so an interruption cannot leave half a file.
    public static bool Write<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(file + ".tmp", file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"{Path.GetFileName(file)} non salvato", ex);
            return false;
        }
    }
}
