using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByStemo.Forge.Core;

/// <summary>Replaces __CHIAVE__ and __CHIAVE:forma__, adapting each value to the place it lands in.</summary>
public static partial class Placeholders
{
    [GeneratedRegex("__([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)*)(?::([a-z0-9]+))?__")]
    private static partial Regex Marker();

    [GeneratedRegex("^[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)*$")]
    private static partial Regex Key();

    public static bool IsKey(string value) => Key().IsMatch(value);

    public static IEnumerable<string> KeysIn(string text) => AllKeysIn(text).Distinct();
    /// <summary>One entry for each time a key is written.</summary>
    public static IEnumerable<string> AllKeysIn(string text) => Marker().Matches(text).Select(m => m.Groups[1].Value);

    /// <param name="markFields">For the preview: wraps visible values so that they can be clicked.</param>
    public static string Fill(string text, string fileName, IReadOnlyDictionary<string, string> values,
        bool markFields = false, IReadOnlySet<string>? examples = null, IReadOnlyDictionary<string, IReadOnlyList<Picture>>? pictures = null)
    {
        var place = PlaceOf(fileName);
        var html = place == Place.HtmlText ? new HtmlScanner(text) : null;
        return Marker().Replace(text, match =>
        {
            var key = match.Groups[1].Value;
            if (pictures?.TryGetValue(key, out var images) == true)
                return FromPictures(images, match.Groups[2].Value, fileName) is { } found ? Escape(found, html?.PlaceAt(match.Index) ?? place) : match.Value;
            if (!values.TryGetValue(key, out var value))
                return match.Value;
            var where = html?.PlaceAt(match.Index) ?? place;
            if (Transform(value, match.Groups[2].Value) is not { } transformed)
                return match.Value;
            var escaped = Escape(transformed, where);
            return markFields && where == Place.HtmlText
                ? $"<span data-forge-campo=\"{key}\"{(examples?.Contains(key) == true ? " data-forge-esempio" : "")}>{escaped}</span>"
                : escaped;
        });
    }

    // "" and "descrizione" are the first image; i2 and d2 are written by Repeat for the others.
    private static string? FromPictures(IReadOnlyList<Picture> images, string form, string fileName)
    {
        var number = 1;
        if (form.Length > 1 && form[0] is 'i' or 'd' && int.TryParse(form.AsSpan(1), out var n)) (number, form) = (n, form[0] == 'i' ? "" : "descrizione");
        if (form is not ("" or "descrizione")) return null;
        if (number < 1 || number > images.Count) return string.Empty;
        return form.Length > 0 ? images[number - 1].Text : Link(fileName, images[number - 1].File);
    }

    /// <summary>The address of a file of the project, as seen from another one.</summary>
    public static string Link(string from, string to)
    {
        // A part left aside will be pasted in the page, so it speaks from there.
        var folder = from.Replace('\\', '/').StartsWith(Composer.ByHandFolder + "/") ? "" : Path.GetDirectoryName(from) ?? "";
        const string root = @"C:\progetto";
        var relative = Path.GetRelativePath(Path.Combine(root, folder), Path.Combine(root, to));
        return string.Join('/', relative.Split('\\', '/').Select(p => p == ".." ? p : Uri.EscapeDataString(p)));
    }

    /// <summary>Writes what stands between "forge:ripeti CHIAVE" and "forge:fine CHIAVE" once for each image; with none it disappears.</summary>
    public static string Repeat(string text, IReadOnlyDictionary<string, IReadOnlyList<Picture>> pictures)
    {
        foreach (var (key, images) in pictures)
        {
            string Mark(string word) => $@"(?:<!--[ \t]*forge:{word}[ \t]+{key}[ \t]*-->|\{{?/\*[ \t]*forge:{word}[ \t]+{key}[ \t]*\*/\}}?)";
            // A comment alone on its line takes the line away with it.
            text = Regex.Replace(text, $@"(?:(?<=^|\n)[ \t]*{Mark("ripeti")}[ \t]*\r?\n|{Mark("ripeti")})(?<body>.*?)(?:(?<=\n)[ \t]*{Mark("fine")}[ \t]*(?:\r?\n|\z)|{Mark("fine")})",
                m => string.Concat(Enumerable.Range(1, images.Count).Select(n => m.Groups["body"].Value.Replace($"__{key}__", $"__{key}:i{n}__").Replace($"__{key}:descrizione__", $"__{key}:d{n}__"))),
                RegexOptions.Singleline);
        }
        return text;
    }

    /// <summary>File and folder names take the simplified form, the only one always allowed by Windows.</summary>
    public static string FillPath(string path, IReadOnlyDictionary<string, string> values)
        => Marker().Replace(path, m => values.TryGetValue(m.Groups[1].Value, out var value)
            ? Slug(value) is { Length: > 0 } slug ? slug : "senza-nome"
            : m.Value);

    private static string? Transform(string value, string form) => form switch
    {
        "" => value,
        "slug" => Slug(value),
        "url" => Uri.EscapeDataString(value),
        "tel" => Tel(value),
        "cifre" => Tel(value).TrimStart('+'),
        // Values inside scripts are already protected; the form only makes the intent explicit.
        "js" => value,
        _ => null
    };

    public static string Slug(string value)
    {
        var plain = new string(value.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        return Regex.Replace(plain, "[^a-z0-9]+", "-").Trim('-');
    }

    /// <summary>A number for links. Without an international prefix it is taken as Italian.</summary>
    public static string Tel(string value)
    {
        var digits = Regex.Replace(value, @"[^\d]", "");
        if (digits.Length == 0) return string.Empty;
        if (value.TrimStart().StartsWith('+')) return "+" + digits;
        if (digits.StartsWith("00")) return "+" + digits[2..];
        return digits.StartsWith("39") && digits.Length >= 11 ? "+" + digits : "+39" + digits;
    }

    internal enum Place { Plain, HtmlText, HtmlAttribute, HtmlRaw, Script, Style }

    private static Place PlaceOf(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".html" or ".htm" or ".xhtml" or ".xml" or ".svg" or ".astro" or ".vue" or ".svelte" or ".php" or ".cshtml" => Place.HtmlText,
        ".json" or ".js" or ".mjs" or ".cjs" or ".jsx" or ".ts" or ".tsx" or ".webmanifest" or ".cs" or ".swift" or ".kt" or ".dart" => Place.Script,
        ".css" or ".scss" or ".less" => Place.Style,
        _ => Place.Plain
    };

    private static string Escape(string value, Place place) => place switch
    {
        Place.HtmlText => Encode(value).Replace("\r\n", "\n").Replace("\n", "<br>"),
        Place.HtmlAttribute or Place.HtmlRaw => Encode(OneLine(value)),
        Place.Script => InString(value),
        Place.Style => Regex.Replace(value, @"[{}<>;""'\\\r\n]", ""),
        _ => value
    };

    // Only the characters that matter: accents stay readable in the source.
    public static string Encode(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    private static string OneLine(string value) => Regex.Replace(value, @"\s*[\r\n]+\s*", " ");

    // Valid inside single, double and template quotes, and in JSON.
    private static string InString(string value)
    {
        var json = JsonSerializer.Serialize(value, Template.Json)[1..^1];
        return json.Replace("\\\"", "\\u0022").Replace("'", "\\u0027").Replace("<", "\\u003C").Replace("`", "\\u0060").Replace("${", "\\u0024{")
            .Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029");
    }

    public static string Decode(string html) => WebUtility.HtmlDecode(html);

    /// <summary>Walks a page once, telling whether a position is text, an attribute, a script or a style.</summary>
    internal class HtmlScanner
    {
        private readonly string _text;
        private int _at;
        private Place _place = Place.HtmlText;
        private bool _inTag, _inComment;
        private char _quote;
        private string _tag = string.Empty;
        private string? _closing;

        public HtmlScanner(string text) => _text = text;

        public Place PlaceAt(int position)
        {
            while (_at < position)
                Step();
            return _inTag ? Place.HtmlAttribute : _inComment ? Place.HtmlRaw : _place;
        }

        private bool Here(string value) => string.Compare(_text, _at, value, 0, value.Length, StringComparison.OrdinalIgnoreCase) == 0;

        private void Step()
        {
            var ch = _text[_at];
            if (_inComment)
            {
                if (Here("-->")) { _inComment = false; _at += 3; } else _at++;
                return;
            }
            if (_inTag)
            {
                if (_quote != 0) { if (ch == _quote) _quote = '\0'; }
                else if (ch is '"' or '\'') _quote = ch;
                else if (ch == '>')
                {
                    _inTag = false;
                    var selfClosed = _text[_at - 1] == '/';
                    (_place, _closing) = selfClosed ? (Place.HtmlText, null) : _tag switch
                    {
                        "script" => (Place.Script, "</script"),
                        "style" => (Place.Style, "</style"),
                        "title" or "textarea" => (Place.HtmlRaw, "</" + _tag),
                        _ => (Place.HtmlText, (string?)null)
                    };
                }
                _at++;
                return;
            }
            if (ch == '<' && (_closing == null || Here(_closing)))
            {
                if (_closing == null && Here("<!--")) { _inComment = true; _at += 4; return; }
                var name = Regex.Match(_text.Substring(_at + 1, Math.Min(24, _text.Length - _at - 1)), "^/?[a-zA-Z!][a-zA-Z0-9-]*");
                if (name.Success)
                {
                    _inTag = true;
                    _tag = name.Value.ToLowerInvariant();
                    _at += 1 + name.Length;
                    return;
                }
            }
            _at++;
        }
    }
}
