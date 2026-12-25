using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

/// <summary>A problem the user can act on; the message is shown as it is.</summary>
public class ForgeException : Exception
{
    public ForgeException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>A variable part of a template, written __CHIAVE__ in its files.</summary>
public class TemplateField
{
    public const string Text = "testo", LongText = "testo-lungo", Email = "email", Phone = "telefono",
        Url = "url", Color = "colore", Choice = "scelta", Image = "immagine", Images = "immagini";
    public static readonly string[] Types = { Text, LongText, Email, Phone, Url, Color, Choice, Image, Images };

    [JsonPropertyName("chiave")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("etichetta")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("tipo")] public string Type { get; set; } = Text;
    [JsonPropertyName("esempio")] public string Example { get; set; } = string.Empty;
    [JsonPropertyName("obbligatorio")] public bool Required { get; set; }
    [JsonPropertyName("opzioni"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Options { get; set; }

    [JsonIgnore] public bool IsPicture => Type is Image or Images;
    /// <summary>For images, the example is the file used until one is chosen; several are separated by commas.</summary>
    [JsonIgnore] public List<string> ExampleFiles => IsPicture ? Example.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList() : new();

    /// <summary>Returns what is wrong with a value, or null.</summary>
    public string? Problem(string? value)
    {
        value = value?.Trim() ?? string.Empty;
        if (value.Length == 0)
            return !Required ? null : IsPicture ? "Da scegliere." : "Da compilare.";
        return Type switch
        {
            Email when !Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]+$") => "Email non valida.",
            Phone when !Regex.IsMatch(value, @"^\+?[\d\s./-]{6,}$") => "Usa solo cifre, spazi e il + iniziale.",
            Color when !Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$") => "Scrivi il colore come #1E5A4A.",
            Url when !(Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") => "L'indirizzo deve iniziare con https://.",
            Image or Images when Picture.Parse(value) is not { } list || Type == Image && list.Count > 1 => "Scegli di nuovo l'immagine.",
            Choice when Options?.Contains(value) != true => "Scegli una delle opzioni.",
            _ => null
        };
    }

    /// <summary>Colours and choices always have a value; any other empty field stays empty.</summary>
    public string Resolve(string? value) => !string.IsNullOrWhiteSpace(value) ? value.Trim()
        : Type is Color or Choice ? Example : string.Empty;
}

/// <summary>The card of a template (modello.json).</summary>
public class Template
{
    public const int CurrentFormat = 1;
    public const string FileName = "modello.json", FilesFolder = "file", PreviewName = "anteprima.png", BaseKind = "base", ModuleKind = "modulo";

    [JsonPropertyName("formato")] public int Format { get; set; } = CurrentFormat;
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("tipo")] public string Kind { get; set; } = BaseKind;
    [JsonPropertyName("nome")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("descrizione")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("versione")] public int Version { get; set; } = 1;
    [JsonPropertyName("verificato")] public DateOnly? Verified { get; set; }
    [JsonPropertyName("tecnologia")] public string Technology { get; set; } = "html";
    [JsonPropertyName("scope")] public List<string> Scope { get; set; } = new();
    [JsonPropertyName("campi")] public List<TemplateField> Fields { get; set; } = new();
    [JsonPropertyName("innesti"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string>? Joints { get; set; }
    [JsonPropertyName("passaggi")] public List<string> Steps { get; set; } = new();

    [JsonIgnore] public string Folder { get; set; } = string.Empty;
    [JsonIgnore] public int FileCount { get; set; }
    [JsonIgnore] public bool IsBase => Kind == BaseKind;
    /// <summary>True for a project already created, opened as the base of what is added to it.</summary>
    [JsonIgnore] public bool IsProject { get; init; }
    [JsonIgnore] public string FilesPath => IsProject ? Folder : Path.Combine(Folder, FilesFolder);
    [JsonIgnore] public bool IsHtml => Technology.Equals("html", StringComparison.OrdinalIgnoreCase);

    public bool IsOld(DateOnly today) => Verified == null || Verified < today.AddMonths(-6);

    public bool FitsWith(Template other) => Kind != other.Kind && Technology.Equals(other.Technology, StringComparison.OrdinalIgnoreCase);

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static Template Load(string folder)
    {
        Template template;
        try
        {
            template = JsonSerializer.Deserialize<Template>(File.ReadAllText(Path.Combine(folder, FileName)), Json)
                ?? throw new ForgeException("la scheda è vuota.");
        }
        catch (JsonException ex)
        {
            throw new ForgeException($"la scheda contiene un errore alla riga {ex.LineNumber + 1}.", ex);
        }
        template.Folder = folder;
        template.Validate();
        template.FileCount = (Directory.Exists(template.FilesPath) ? ForgeFiles.List(template.FilesPath).Count : 0) + (template.Joints?.Count ?? 0);
        return template;
    }

    /// <summary>The files that can be edited as text, relative to the template's folder and written with '/'.</summary>
    public List<string> SourceFiles()
    {
        var files = (Joints ?? new()).Values.Select(f => f.Replace('\\', '/')).ToList();
        if (Directory.Exists(FilesPath))
            files.AddRange(ForgeFiles.List(FilesPath).Where(f => new FileInfo(Path.Combine(FilesPath, f)).Length < 1_000_000
                && ForgeFiles.ReadText(File.ReadAllBytes(Path.Combine(FilesPath, f))) != null).Select(f => FilesFolder + "/" + f.Replace('\\', '/')));
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public TextContent ReadSource(string file) => ForgeFiles.ReadText(File.ReadAllBytes(ForgeFiles.Inside(Folder, file)))
        ?? throw new ForgeException($"{file} non è un file di testo.");

    /// <summary>Writes a file of the template and raises its version. A card with mistakes is refused and nothing changes.</summary>
    public void WriteSource(string file, string text)
    {
        var path = ForgeFiles.Inside(Folder, file);
        var before = File.ReadAllBytes(path);
        var bytes = ReadSource(file).ToBytes(text);
        if (before.AsSpan().SequenceEqual(bytes)) return;
        try
        {
            File.WriteAllBytes(path, bytes);
            var updated = Load(Folder);
            if (updated.Id != Id)
                throw new ForgeException("l'id del modello non si può cambiare: i progetti lo usano per riconoscerlo.");
            updated.Version = Math.Max(updated.Version, Version + 1);
            updated.Save();
            Version = updated.Version;
        }
        catch
        {
            File.WriteAllBytes(path, before);
            throw;
        }
    }

    /// <summary>Tells whether the content is still the same, whatever the line endings, the links to Scope and the date of the last check.</summary>
    public string Fingerprint()
    {
        var card = JsonSerializer.Deserialize<Template>(JsonSerializer.Serialize(this, Json), Json)!;
        (card.Scope, card.Verified) = (new(), null);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void Add(string name, byte[] bytes)
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(name + "\n"));
            hash.AppendData(bytes.Where(b => b != '\r').ToArray());
        }
        Add(FileName, JsonSerializer.SerializeToUtf8Bytes(card, Json));
        foreach (var file in ForgeFiles.List(Folder).Select(f => f.Replace('\\', '/')).Where(f => f != FileName).Order(StringComparer.Ordinal))
            Add(file, File.ReadAllBytes(Path.Combine(Folder, file)));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public void Save() => File.WriteAllText(Path.Combine(Folder, FileName), JsonSerializer.Serialize(this, Json));

    private void Validate()
    {
        if (Format != CurrentFormat)
            throw new ForgeException($"il formato {Format} non è supportato da questa versione di Forge.");
        if (!Regex.IsMatch(Id, "^[a-z0-9]+(-[a-z0-9]+)*$"))
            throw new ForgeException("l'id può contenere solo minuscole, cifre e trattini.");
        if (Kind is not (BaseKind or ModuleKind))
            throw new ForgeException("il tipo deve essere \"base\" o \"modulo\".");
        if (string.IsNullOrWhiteSpace(Name))
            throw new ForgeException("manca il nome.");
        // The file may contain explicit nulls.
        Scope ??= new();
        Steps ??= new();
        Fields ??= new();
        Description ??= string.Empty;
        if (string.IsNullOrWhiteSpace(Technology))
            throw new ForgeException("manca la tecnologia.");
        foreach (var field in Fields)
        {
            if (field.Key == null || !Placeholders.IsKey(field.Key))
                throw new ForgeException($"la chiave \"{field.Key}\" non è valida: usa maiuscole, cifre e trattini bassi singoli.");
            if (!TemplateField.Types.Contains(field.Type))
                throw new ForgeException($"il campo {field.Key} ha un tipo sconosciuto: \"{field.Type}\".");
            field.Example ??= string.Empty;
            if (string.IsNullOrWhiteSpace(field.Label))
                field.Label = field.Key;
            if (field.Type == TemplateField.Color && (field.Example.Length == 0 || field.Problem(field.Example) != null))
                throw new ForgeException($"il campo {field.Key} deve avere un colore di esempio, come #1E5A4A.");
        }
        foreach (var field in Fields)
            if (field.ExampleFiles.FirstOrDefault(f => !File.Exists(ForgeFiles.Inside(FilesPath, f))) is { } missing)
                throw new ForgeException($"il campo {field.Key} indica un'immagine che non c'è: {missing}.");
        if (Fields.GroupBy(f => f.Key).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ForgeException($"il campo {twice.Key} compare due volte.");
        foreach (var (name, file) in Joints ?? new())
        {
            if (!Regex.IsMatch(name, "^[a-z0-9-]+$"))
                throw new ForgeException($"il punto di innesto \"{name}\" non è valido.");
            if (!File.Exists(ForgeFiles.Inside(Folder, file)))
                throw new ForgeException($"manca il file di innesto \"{file}\".");
        }
        if (IsBase && !Directory.Exists(FilesPath))
            throw new ForgeException("manca la cartella \"file\".");
    }
}

/// <summary>The folder with all the templates.</summary>
public class TemplateLibrary
{
    public List<Template> Templates { get; } = new();
    /// <summary>Folders that could not be read, with the reason.</summary>
    public List<string> Problems { get; } = new();

    public static TemplateLibrary Load(string root)
    {
        var library = new TemplateLibrary();
        if (!Directory.Exists(root))
            return library;
        foreach (var folder in Directory.GetDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith('.') || !File.Exists(Path.Combine(folder, Template.FileName)))
                continue;
            try
            {
                var template = Template.Load(folder);
                if (library.Templates.Any(t => t.Id == template.Id))
                    throw new ForgeException($"l'id \"{template.Id}\" è già usato da un altro modello.");
                library.Templates.Add(template);
            }
            catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
            {
                library.Problems.Add($"{name}: {(ex is ForgeException ? ex.Message : "non è leggibile.")}");
            }
        }
        return library;
    }
}
