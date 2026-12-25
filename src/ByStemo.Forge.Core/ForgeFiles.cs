using System.Text;

namespace ByStemo.Forge.Core;

/// <summary>File access shared by the library, the composer and the extractor.</summary>
public static class ForgeFiles
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>All files as relative paths. Links are skipped: they may lead outside the folder.</summary>
    public static List<string> List(string root, Func<string, bool>? skip = null)
    {
        var files = new List<string>();
        void Walk(string folder)
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var relative = Path.GetRelativePath(root, entry.FullName);
                if (entry.LinkTarget != null || skip?.Invoke(relative) == true)
                    continue;
                if (entry is DirectoryInfo)
                    Walk(entry.FullName);
                else
                    files.Add(relative);
            }
        }
        Walk(root);
        return files;
    }

    /// <summary>The full path of a relative one, refusing anything that leaves the root.</summary>
    public static string Inside(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative ?? string.Empty));
        var limit = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (string.IsNullOrWhiteSpace(relative) || !full.StartsWith(limit, StringComparison.OrdinalIgnoreCase))
            throw new ForgeException($"il percorso \"{relative}\" esce dalla cartella del modello.");
        return full;
    }

    /// <summary>Checks a folder still to be created. Forge never writes over something that is already there.</summary>
    public static string NewFolder(string destination)
    {
        string target;
        try
        {
            if (!Path.IsPathFullyQualified(destination.Trim())) throw new ArgumentException("relative");
            target = Path.GetFullPath(destination.Trim()).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ForgeException("La cartella di destinazione non è valida. Scrivi un percorso completo, come C:\\Progetti\\nome.", ex);
        }
        if (Path.GetDirectoryName(target) == null)
            throw new ForgeException("Scegli una cartella, non un intero disco.");
        if (File.Exists(target))
            throw new ForgeException("Esiste già un file con questo nome.");
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            throw new ForgeException("La cartella contiene già qualcosa. Scegline un'altra: Forge non sovrascrive.");
        return target;
    }

    /// <summary>Creates a folder in one move: a failure leaves nothing behind.</summary>
    public static string CreateFolder(string destination, IEnumerable<OutputFile> files)
    {
        var target = NewFolder(destination);
        var draft = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.forge-{Guid.NewGuid().ToString("N")[..8]}");
        try
        {
            Directory.CreateDirectory(draft);
            foreach (var file in files)
            {
                var path = Inside(draft, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }
            if (Directory.Exists(target))
                Directory.Delete(target); // Empty, checked above: a file added meanwhile makes this fail.
            Directory.Move(draft, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Non è stato possibile scrivere nella cartella scelta. Controlla lo spazio e i permessi, o scegline un'altra.", ex);
        }
        finally
        {
            try { if (Directory.Exists(draft)) Directory.Delete(draft, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Writes a single file whole or not at all; the user has already agreed to replace it.</summary>
    public static void Replace(string path, Action<Stream> write)
    {
        var draft = path + $".{Guid.NewGuid().ToString("N")[..8]}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(draft)) write(stream);
            File.Move(draft, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ForgeException("Non è stato possibile scrivere il file. Forse è aperto in un altro programma, o la cartella è protetta.", ex);
        }
        finally
        {
            try { File.Delete(draft); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Decodes a text file, or returns null when it is not text.</summary>
    public static TextContent? ReadText(byte[] bytes)
    {
        if (bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0))
            return null;
        var bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        try
        {
            return new TextContent(StrictUtf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), bom ? Encoding.UTF8 : StrictUtf8);
        }
        catch (DecoderFallbackException)
        {
            // Older pages: one byte per character, written back unchanged.
            return new TextContent(Encoding.Latin1.GetString(bytes), Encoding.Latin1);
        }
    }
}

public record TextContent(string Text, Encoding Encoding)
{
    public byte[] ToBytes(string text) => Encoding.GetPreamble().Concat(Encoding.GetBytes(text)).ToArray();
}
