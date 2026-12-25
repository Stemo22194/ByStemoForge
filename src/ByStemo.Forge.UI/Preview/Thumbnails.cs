using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Preview;

/// <summary>Small pictures of the projects, kept with the disposable files. One per project; its name tells which files it was taken from.</summary>
public static class Thumbnails
{
    private const int PageWidth = 1280, PageHeight = 800;
    private static readonly string Root = Path.Combine(AppPaths.Cache, "miniature");
    private static readonly SemaphoreSlim Turn = new(1);
    // What could not be photographed is not tried again until its files change.
    private static readonly Dictionary<string, string> Failed = new();

    private static string Key(string folder) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..24];

    private static string? Kept(string folder) => Directory.Exists(Root) ? Directory.EnumerateFiles(Root, Key(folder) + "-*.png").FirstOrDefault() : null;

    /// <summary>The picture taken last time, even if the project has changed since then.</summary>
    public static ImageSource? Last(string folder)
    {
        try
        {
            if (Kept(folder) is not { } file) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(File.ReadAllBytes(file));
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            Log.Write("Miniatura non leggibile", ex);
            return null;
        }
    }

    /// <summary>Takes the picture again if the project has changed.</summary>
    /// <returns>True when there is a new one.</returns>
    public static async Task<bool> UpdateAsync(PreviewHost camera, string folder, Func<bool> wanted)
    {
        await Turn.WaitAsync();
        string? stamp = null;
        try
        {
            if (!wanted()) return false;
            stamp = await Task.Run(() => RecentProjects.Stamp(folder));
            var file = Path.Combine(Root, $"{Key(folder)}-{stamp}.png");
            if (File.Exists(file) || Failed.GetValueOrDefault(folder) == stamp || !wanted()) return false;

            var library = Workspace.Library;
            var (project, page) = await Task.Run(() =>
            {
                var opened = OpenedProject.Open(folder, library);
                return (opened, Composer.Compose(opened.Base, Array.Empty<Template>(), new Dictionary<string, string>()));
            });
            if (page.Page?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) != true)
            {
                Failed[folder] = stamp;
                return false;
            }
            camera.Visibility = System.Windows.Visibility.Visible;
            var picture = await camera.CaptureAsync(page, new[] { project.Base }, PageWidth, PageHeight, scale: .5);
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Root);
                foreach (var old in Directory.GetFiles(Root, Key(folder) + "-*.png")) File.Delete(old);
                ForgeFiles.Replace(file, s => s.Write(picture));
            });
            return true;
        }
        catch (Exception ex)
        {
            // A card without a picture still opens its project.
            Log.Write("Miniatura non creata: " + folder, ex);
            if (stamp != null) Failed[folder] = stamp;
            return false;
        }
        finally
        {
            camera.Visibility = System.Windows.Visibility.Collapsed;
            Turn.Release();
        }
    }

    /// <summary>Removes the pictures of projects no longer listed.</summary>
    public static void Keep(IEnumerable<string> folders)
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            var keys = folders.Select(Key).ToHashSet();
            foreach (var file in Directory.GetFiles(Root, "*.png").Where(f => !keys.Contains(Path.GetFileName(f).Split('-')[0]))) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Vecchie miniature non eliminate", ex);
        }
    }
}
