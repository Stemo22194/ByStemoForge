using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI;

/// <summary>
/// The images chosen for the projects being prepared. A copy is kept, lighter when needed, so that the
/// original can be moved and is never changed.
/// </summary>
public static class ImageStore
{
    private const int LongestSide = 2000;
    private const long LargestFile = 40_000_000;
    private static readonly string Folder = Path.Combine(AppPaths.Data, "immagini");

    public const string Filter = "Immagini|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.svg;*.avif;*.heic;*.heif;*.bmp;*.tif;*.tiff";
    private static readonly string[] Converted = { ".heic", ".heif", ".bmp", ".tif", ".tiff" };

    public static bool Accepts(string file) => Picture.IsPicture(file) || Converted.Contains(Path.GetExtension(file).ToLowerInvariant());

    /// <summary>Copies an image into the store and returns the copy.</summary>
    public static string Import(string file)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        if (!Accepts(file)) throw new ForgeException($"{Path.GetFileName(file)} non è un'immagine che Forge può usare.");
        try
        {
            if (new FileInfo(file).Length > LargestFile) throw new ForgeException($"{Path.GetFileName(file)} è troppo grande: il massimo è 40 MB.");
            Directory.CreateDirectory(Folder);
            string Target(string ending) => Path.Combine(Folder, Guid.NewGuid().ToString("N") + ending);
            if (extension is not (".jpg" or ".jpeg" or ".png") && !Converted.Contains(extension))
            {
                var same = Target(extension);
                File.Copy(file, same);
                return same;
            }
            var frame = Open(file);
            var image = Turn(frame);
            var scale = Math.Min(1, (double)LongestSide / Math.Max(image.PixelWidth, image.PixelHeight));
            if (scale < 1) image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            if (extension == ".png")
            {
                var kept = Target(".png");
                if (scale < 1) Write(new PngBitmapEncoder(), image, null, kept); else File.Copy(file, kept);
                return kept;
            }
            // Written again even when small: photos taken with a phone carry the place where they were taken.
            var profile = frame.ColorContexts;
            if (image.Format == PixelFormats.Cmyk32) (image, profile) = (new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0), null);
            var target = Target(".jpg");
            Write(new JpegBitmapEncoder { QualityLevel = 88 }, image, profile, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            throw new ForgeException(extension is ".heic" or ".heif"
                ? $"Windows non riesce ad aprire {Path.GetFileName(file)}. Salvala come JPG e riprova."
                : $"{Path.GetFileName(file)} non è leggibile.", ex);
        }
    }

    private static BitmapFrame Open(string file)
    {
        using var stream = File.OpenRead(file);
        return BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
    }

    // Phones store photos lying down, with a note on how to turn them. The note is lost, so the photo is turned.
    private static BitmapSource Turn(BitmapFrame frame)
    {
        ushort way = 1;
        try { if (frame.Metadata is BitmapMetadata data && data.GetQuery("System.Photo.Orientation") is ushort value) way = value; }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or IOException) { }
        var turn = new TransformGroup();
        if (way is 2 or 4 or 5 or 7) turn.Children.Add(new ScaleTransform(way == 4 ? 1 : -1, way == 4 ? -1 : 1));
        if (way is 3) turn.Children.Add(new RotateTransform(180));
        if (way is 6 or 7) turn.Children.Add(new RotateTransform(90));
        if (way is 5 or 8) turn.Children.Add(new RotateTransform(270));
        return turn.Children.Count == 0 ? frame : new TransformedBitmap(frame, turn);
    }

    private static void Write(BitmapEncoder encoder, BitmapSource image, System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? profile, string target)
    {
        encoder.Frames.Add(BitmapFrame.Create(image, null, null, profile));
        using var stream = File.Create(target);
        encoder.Save(stream);
    }

    /// <summary>A small image for the lists, or null when Windows cannot draw it (such as SVG).</summary>
    public static ImageSource? Thumbnail(string file)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 96;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Size in pixels, as the image is seen.</summary>
    public static (int Width, int Height)? Size(string file)
    {
        try
        {
            var image = Turn(Open(file));
            return (image.PixelWidth, image.PixelHeight);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Copies no longer used by the project being prepared.</summary>
    public static void CleanUp(IEnumerable<string> values)
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            var used = string.Join('\n', values);
            foreach (var file in new DirectoryInfo(Folder).GetFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2) && !used.Contains(f.Name)))
                file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Vecchie immagini non eliminate", ex);
        }
    }
}
