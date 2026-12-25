using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;

namespace ByStemo.Forge.UI;

/// <summary>The three By Stemo palettes, each in a light and a dark version.</summary>
public static class Skin
{
    public record Palette(string Id, string Name, string Ink, string Paper, string Accent, string OnLight, string OnDark);

    public static readonly Palette[] Palettes =
    {
        new("core", "Core", "#17191E", "#F4F4F1", "#4778E8", "#2C5AC4", "#8FB0F6"),
        new("dynamic", "Dynamic", "#151515", "#F5F5F2", "#B8D96B", "#4C6712", "#C3E07E"),
        new("signature", "Signature", "#171D2A", "#F2F0EA", "#C58B63", "#8A5229", "#DDAA86")
    };

    public static Palette Current { get; private set; } = Palettes[0];
    public static bool Dark { get; private set; }
    public static event Action? Changed;

    public static void Apply(string palette, bool dark)
    {
        Current = Palettes.FirstOrDefault(p => p.Id == palette) ?? Palettes[0];
        Dark = dark;
        Color ink = Parse(Current.Ink), paper = Parse(Current.Paper), accent = Parse(Current.Accent), white = Colors.White;
        void Set(string key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        Set("color-surface", dark ? Mix(ink, white, .94) : white);
        Set("color-panel", dark ? ink : paper);
        Set("color-canvas", dark ? Mix(ink, Colors.Black, .76) : Mix(ink, paper, .07));
        Set("color-text", dark ? Parse("#ECEDEE") : ink);
        Set("color-text-muted", dark ? Parse("#A6AAB2") : Mix(ink, white, .68));
        Set("color-border", dark ? Mix(ink, white, .84) : Mix(ink, paper, .13));
        Set("color-control-border", dark ? Mix(ink, white, .68) : Mix(ink, paper, .30));
        Set("color-hover", dark ? Mix(ink, white, .89) : Mix(ink, white, .05));
        Set("color-selected", dark ? Mix(accent, ink, .28) : Mix(accent, white, .17));
        Set("color-accent", accent);
        Set("color-link", Parse(dark ? Current.OnDark : Current.OnLight));
        Set("color-button", dark ? Parse("#ECEDEE") : ink);
        Set("color-button-hover", dark ? white : Mix(ink, white, .86));
        Set("color-on-button", dark ? ink : white);
        Set("color-danger", Parse(dark ? "#FFB4A8" : "#B3261E"));
        Set("color-warning", Parse(dark ? "#F0B878" : "#8F4A06"));
        Changed?.Invoke();
    }

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color Mix(Color a, Color b, double share)
    {
        byte Of(byte x, byte y) => (byte)Math.Round(x * share + y * (1 - share));
        return Color.FromRgb(Of(a.R, b.R), Of(a.G, b.G), Of(a.B, b.B));
    }

    public static Color Get(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;
}

/// <summary>Attached properties used by the templates, and small helpers.</summary>
public static class Ui
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(Geometry), typeof(Ui), new PropertyMetadata(null));
    public static Geometry? GetIcon(DependencyObject d) => (Geometry?)d.GetValue(IconProperty);
    public static void SetIcon(DependencyObject d, Geometry? value) => d.SetValue(IconProperty, value);

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Ui), new PropertyMetadata(null));
    public static string? GetPlaceholder(DependencyObject d) => (string?)d.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject d, string? value) => d.SetValue(PlaceholderProperty, value);

    /// <summary>Text made of pieces with different looks, for the code view.</summary>
    public static readonly DependencyProperty PiecesProperty = DependencyProperty.RegisterAttached("Pieces", typeof(IReadOnlyList<Piece>), typeof(Ui),
        new PropertyMetadata(null, (d, e) =>
        {
            if (d is not TextBlock block) return;
            block.Inlines.Clear();
            foreach (var piece in e.NewValue as IReadOnlyList<Piece> ?? Array.Empty<Piece>())
            {
                var run = new Run(piece.Text);
                switch (piece.Look)
                {
                    case Look.Old:
                        run.SetResourceReference(TextElement.ForegroundProperty, "color-text-muted");
                        run.TextDecorations = TextDecorations.Strikethrough;
                        break;
                    case Look.New:
                        run.SetResourceReference(TextElement.ForegroundProperty, "color-link");
                        run.SetResourceReference(TextElement.BackgroundProperty, "color-selected");
                        run.FontWeight = FontWeights.SemiBold;
                        break;
                    case Look.Leftover:
                        run.SetResourceReference(TextElement.ForegroundProperty, "color-warning");
                        run.TextDecorations = TextDecorations.Underline;
                        run.ToolTip = "Ripete una parola del nome: da rileggere a mano";
                        break;
                }
                block.Inlines.Add(run);
            }
        }));
    public static IReadOnlyList<Piece>? GetPieces(DependencyObject d) => (IReadOnlyList<Piece>?)d.GetValue(PiecesProperty);
    public static void SetPieces(DependencyObject d, IReadOnlyList<Piece>? value) => d.SetValue(PiecesProperty, value);

    public enum Look { Plain, Old, New, Leftover }
    public record Piece(string Text, Look Look = Look.Plain);

    public static Geometry Glyph(string name) => (Geometry)Application.Current.FindResource("icon-" + name);
    public static Style Style(string name) => (Style)Application.Current.FindResource(name);

    public static TextBlock Label(string text, string? style = null, Thickness margin = default)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
        if (style != null) block.Style = Style(style);
        return block;
    }

    public static T? Above<T>(object? source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T found) return found;
        return null;
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } });
        }
        catch (Exception ex)
        {
            Log.Write("Cartella non aperta", ex);
        }
    }

    /// <summary>Opens the folder with the file, or the folder itself, already selected.</summary>
    public static void ShowInFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
        }
        catch (Exception ex)
        {
            Log.Write("Cartella non aperta", ex);
        }
    }

    public static string Count(int n, string one, string many) => n == 1 ? "1 " + one : $"{n} {many}";

    // ---- Native window details

    private struct Area { public int Left, Top, Right, Bottom; }
    private struct MonitorInfo { public int Size; public Area Whole, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Area area);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int fallback);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);

    // The size remembered may be too much for the screen the window opens on: its title bar would end up out of reach.
    private static void KeepOnScreen(Window window)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (window.WindowState != WindowState.Normal || !GetWindowRect(hwnd, out var now) || !GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return;
        var work = info.Work;
        var (width, height) = (Math.Min(now.Right - now.Left, work.Right - work.Left), Math.Min(now.Bottom - now.Top, work.Bottom - work.Top));
        var (x, y) = (Math.Clamp(now.Left, work.Left, work.Right - width), Math.Clamp(now.Top, work.Top, work.Bottom - height));
        if (x == now.Left && y == now.Top && width == now.Right - now.Left && height == now.Bottom - now.Top) return;
        const int keepOrder = 0x4, keepFocus = 0x10;
        SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, keepOrder | keepFocus);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Makes the native title bar follow the palette (Windows 11; ignored elsewhere).</summary>
    public static void TintCaption(Window window)
    {
        window.Loaded += (_, _) => KeepOnScreen(window);
        void Apply()
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            var c = Skin.Get("color-surface");
            int color = c.R | (c.G << 8) | (c.B << 16), dark = Skin.Dark ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 35, ref color, sizeof(int));
        }
        window.SourceInitialized += (_, _) => Apply();
        Skin.Changed += Apply;
        window.Closed += (_, _) => Skin.Changed -= Apply;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ChooseColorData
    {
        public int Size; public IntPtr Owner, Instance; public int Result; public IntPtr Custom; public int Flags; public IntPtr Data, Hook, Template;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ChooseColorW(ref ChooseColorData data);

    private static readonly int[] CustomColors = Enumerable.Repeat(0xFFFFFF, 16).ToArray();

    /// <summary>The Windows colour picker. Returns null when cancelled.</summary>
    public static string? PickColor(Window owner, string current)
    {
        var handle = GCHandle.Alloc(CustomColors, GCHandleType.Pinned);
        try
        {
            var c = Skin.Parse(current);
            var data = new ChooseColorData
            {
                Size = Marshal.SizeOf<ChooseColorData>(), Owner = new WindowInteropHelper(owner).Handle,
                Result = c.R | (c.G << 8) | (c.B << 16), Custom = handle.AddrOfPinnedObject(), Flags = 0x1 | 0x2
            };
            return ChooseColorW(ref data) ? $"#{data.Result & 0xFF:X2}{(data.Result >> 8) & 0xFF:X2}{(data.Result >> 16) & 0xFF:X2}" : null;
        }
        finally
        {
            handle.Free();
        }
    }
}

/// <summary>Line icon on a 24x24 grid, in the inherited text colour.</summary>
public class Icon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Data == null || ActualWidth <= 0) return;
        var scale = Math.Min(ActualWidth, ActualHeight) / 24d;
        var pen = new Pen(Foreground, 1.3 / scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, pen, Data);
        dc.Pop();
    }
}
