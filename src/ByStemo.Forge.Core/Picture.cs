using System.Text.Json;
using System.Text.Json.Serialization;

namespace ByStemo.Forge.Core;

/// <summary>
/// An image chosen for a project, with its description. While composing, the file is a full path on this computer;
/// in forge.json it is the place inside the project. The value of an image field is a list of these, as JSON.
/// </summary>
public record Picture([property: JsonPropertyName("file")] string File, [property: JsonPropertyName("descrizione")] string Text)
{
    public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".svg", ".avif" };

    public static bool IsPicture(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The images in a value; null when the value is something else.</summary>
    public static List<Picture>? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<Picture?>>(value);
            return list?.All(p => p?.File != null && IsPicture(p.File)) == true ? list.Select(p => p! with { Text = p.Text ?? string.Empty }).ToList() : null;
        }
        catch (JsonException) { return null; }
    }

    public static string Write(IReadOnlyCollection<Picture> pictures) => pictures.Count == 0 ? string.Empty : JsonSerializer.Serialize(pictures, Compact);

    private static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
