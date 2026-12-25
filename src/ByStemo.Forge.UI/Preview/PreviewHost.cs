using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ByStemo.Forge.UI.Preview;

/// <summary>
/// Shows a composition as the page it really is. The files go to a private temporary folder,
/// served under a made-up address, and the page cannot open anything else.
/// </summary>
public class PreviewHost : Grid
{
    private const string Host = "anteprima.forge.example";
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "ByStemo.Forge");
    private static readonly string Script = ReadScript();
    private static Task<CoreWebView2Environment>? _environment;

    private readonly WebView2 _web = new() { DefaultBackgroundColor = System.Drawing.Color.White };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380, Margin = new Thickness(20) };
    private readonly Image _picture = new() { StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(20) };
    private readonly string _folder = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _written = new(StringComparer.OrdinalIgnoreCase);
    private Task<bool>? _ready;
    private int _turn;
    private double _layoutWidth = 1280;
    private string? _address;
    private Dictionary<string, string> _names = new();
    private string? _selected;

    public event Action<string>? FieldClicked;
    public event Action<string>? ModuleSelected;
    public event Action<string, int>? ModuleDropped;
    /// <summary>The page has been loaded; used to know when it can be looked at.</summary>
    public event Action? Ready;

    /// <summary>Whether modules and fields can be handled on the page.</summary>
    public bool Editable { get; set; }
    /// <summary>Shows the scroll bar and stays at the same height when the page is written again.</summary>
    public bool Scrolls { get; set; }

    public CoreWebView2? Browser => _web.CoreWebView2;
    public double Zoom => _web.ZoomFactor;

    public PreviewHost()
    {
        _message.SetResourceReference(TextBlock.ForegroundProperty, "color-text-muted");
        Children.Add(_picture);
        Children.Add(_message);
        Children.Add(_web);
        _web.Visibility = Visibility.Hidden;
        SizeChanged += (_, _) => ApplyZoom();
    }

    /// <summary>The width the page believes it has: a computer page is shown smaller, not cut.</summary>
    public double LayoutWidth
    {
        get => _layoutWidth;
        set { _layoutWidth = value; ApplyZoom(); }
    }

    private void ApplyZoom()
    {
        if (_web.CoreWebView2 != null && ActualWidth > 1)
            _web.ZoomFactor = Math.Clamp(ActualWidth / _layoutWidth, 0.25, 4);
    }

    public async Task ShowAsync(Composition composition, IEnumerable<Template> templates, string? solo = null)
    {
        var turn = ++_turn;
        if (composition.Page?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) != true)
        {
            var source = templates.FirstOrDefault();
            ShowPicture(source == null ? null : Path.Combine(source.Folder, Template.PreviewName),
                "Questo modello non è una pagina web: l'anteprima dal vivo non è disponibile. Puoi comunque ordinare i moduli nella struttura e creare il progetto.");
            return;
        }
        if (!await (_ready ??= StartAsync()))
            return;
        await Task.Run(() => WriteFiles(composition, turn));
        if (turn != _turn) return;

        _names = templates.ToDictionary(t => t.Id, t => t.Name);
        var address = $"https://{Host}/{string.Join('/', composition.Page.Split('\\', '/').Select(Uri.EscapeDataString))}?{(solo != null ? "solo=" + solo : Editable ? "modifica" : "vista")}{(Scrolls ? "&scorri" : "")}";
        if (address == _address) _web.CoreWebView2.Reload();
        else _web.CoreWebView2.Navigate(address);
        _address = address;
        _picture.Visibility = _message.Visibility = Visibility.Collapsed;
        _web.Visibility = Visibility.Visible;
    }

    /// <summary>The page as a PNG picture, as wide as asked: whole, or only its first part when a height is given.</summary>
    public async Task<byte[]> CaptureAsync(Composition composition, IEnumerable<Template> templates, int width, int? top = null, double scale = 1)
    {
        var loaded = new TaskCompletionSource();
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult();
        if (!await (_ready ??= StartAsync()))
            throw new ForgeException("Per creare l'immagine serve l'anteprima, che su questo computer non è disponibile.");
        var core = _web.CoreWebView2;
        core.NavigationCompleted += Completed;
        try
        {
            // The window is not the page: size and zoom are those of the device asked for.
            _web.ZoomFactor = 1;
            await core.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", JsonSerializer.Serialize(new { width, height = top ?? (width < 600 ? 844 : 800), deviceScaleFactor = width < 600 ? 2 : 1, mobile = false }));
            // Things that appear while scrolling would be missing from the picture; a page that asks for less motion shows them at once.
            await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", """{"features":[{"name":"prefers-reduced-motion","value":"reduce"}]}""");
            await ShowAsync(composition, templates);
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
            const string settle = """
                (async () => {
                  const wait = (ms) => new Promise((done) => setTimeout(done, ms));
                  for (const image of document.images) image.loading = 'eager';
                  for (let y = 0; y < document.documentElement.scrollHeight && y < 30000; y += innerHeight) { scrollTo({ top: y, behavior: 'instant' }); await wait(30); }
                  scrollTo({ top: 0, behavior: 'instant' });
                  await Promise.race([Promise.all([document.fonts.ready, ...[...document.images].map((i) => i.decode().catch(() => {}))]), wait(8000)]);
                  await wait(250);
                  return Math.min(16000, Math.max(document.documentElement.scrollHeight, 1));
                })()
                """;
            using var size = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = settle, awaitPromise = true, returnByValue = true })).WaitAsync(TimeSpan.FromSeconds(45)));
            var height = top ?? size.RootElement.GetProperty("result").GetProperty("value").GetDouble();
            using var shot = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",
                JsonSerializer.Serialize(new { format = "png", captureBeyondViewport = true, clip = new { x = 0, y = 0, width, height, scale } })).WaitAsync(TimeSpan.FromSeconds(30)));
            return Convert.FromBase64String(shot.RootElement.GetProperty("data").GetString()!);
        }
        catch (Exception ex) when (ex is TimeoutException or KeyNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            throw new ForgeException("L'immagine della pagina non è riuscita. Riprova.", ex);
        }
        finally
        {
            core.NavigationCompleted -= Completed;
        }
    }

    public void ShowMessage(string text)
    {
        _turn++;
        ShowPicture(null, text);
    }

    private void ShowPicture(string? file, string text)
    {
        _web.Visibility = Visibility.Hidden;
        _picture.Source = null;
        if (file != null && File.Exists(file))
            try
            {
                // Loaded at once: the file must stay free to be replaced.
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
                image.UriSource = new Uri(file);
                image.EndInit();
                _picture.Source = image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException)
            {
                Log.Write("Immagine di anteprima non leggibile", ex);
            }
        _picture.Visibility = _picture.Source != null ? Visibility.Visible : Visibility.Collapsed;
        _message.Text = text;
        _message.Visibility = _picture.Source == null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- Dragging from outside the page; the point is relative to this control

    public bool Contains(Point point) => _web.Visibility == Visibility.Visible && point.X >= 0 && point.Y >= 0 && point.X <= ActualWidth && point.Y <= ActualHeight;
    public void DragModuleOver(Point point, string name) => Post(new { tipo = "sopra", y = point.Y / Zoom, nome = name });
    public void DragModuleAway() => Post(new { tipo = "via" });
    public void DropModule(Point point, string id) => Post(new { tipo = "lascia", id, y = point.Y / Zoom });

    public void Select(string? id, bool show = false)
    {
        _selected = id;
        Post(new { tipo = "scegli", id, mostra = show });
    }

    private void Post(object message)
    {
        if (_web.CoreWebView2 != null)
            _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    }

    // ---- Browser

    private async Task<bool> StartAsync()
    {
        try
        {
            _environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.Cache, "WebView2"));
            await _web.EnsureCoreWebView2Async(await _environment);
            Directory.CreateDirectory(_folder);
            var core = _web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(Host, _folder, CoreWebView2HostResourceAccessKind.DenyCors);
            // The page is shown as a visitor with ordinary settings sees it, whatever the theme of Windows.
            core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Light;
            var settings = core.Settings;
            settings.AreDefaultContextMenusEnabled = settings.AreDevToolsEnabled = settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsStatusBarEnabled = settings.IsZoomControlEnabled = settings.IsPinchZoomEnabled = false;
            settings.AreDefaultScriptDialogsEnabled = settings.IsGeneralAutofillEnabled = settings.IsPasswordAutosaveEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (_, e) =>
                e.Cancel = !(Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Host == Host) && e.Uri != "about:blank";
            core.NavigationCompleted += (_, _) => ApplyZoom();
            core.WebMessageReceived += OnMessage;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Script);
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            await core.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled", "{\"cacheDisabled\":true}");
            ApplyZoom();
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Anteprima non disponibile", ex);
            ShowPicture(null, ex is WebView2RuntimeNotFoundException
                ? "Per vedere l'anteprima serve Microsoft Edge WebView2, gratuito sul sito di Microsoft. Il resto di Forge funziona anche senza."
                : "L'anteprima non è disponibile. Il resto di Forge funziona anche senza.");
            _environment = null;
            return false;
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Templates may contain their own scripts, so nothing here is trusted: callers check ids and keys.
        try
        {
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var root = json.RootElement;
            string Text(string name) => root.GetProperty(name).GetString() ?? string.Empty;
            switch (Text("tipo"))
            {
                case "pronta":
                    Post(new { tipo = "nomi", nomi = _names });
                    Post(new { tipo = "scegli", id = _selected, mostra = false });
                    Ready?.Invoke();
                    break;
                case "campo": FieldClicked?.Invoke(Text("chiave")); break;
                case "scegli": ModuleSelected?.Invoke(Text("id")); break;
                case "sposta": ModuleDropped?.Invoke(Text("id"), root.GetProperty("posizione").GetInt32()); break;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
    }

    // Only what changed is written, so the page reloads quickly while typing.
    private void WriteFiles(Composition composition, int turn)
    {
        lock (_written)
        {
            // A newer request may have been served already: older files must not cover it.
            if (turn != Volatile.Read(ref _turn)) return;
            var now = composition.Files.ToDictionary(f => f.Path, f => f.Content, StringComparer.OrdinalIgnoreCase);
            foreach (var old in _written.Keys.Where(p => !now.ContainsKey(p)).ToList())
            {
                File.Delete(Path.Combine(_folder, old));
                _written.Remove(old);
            }
            foreach (var (path, content) in now)
            {
                if (_written.TryGetValue(path, out var before) && before.AsSpan().SequenceEqual(content)) continue;
                var full = ForgeFiles.Inside(_folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, content);
                _written[path] = content;
            }
        }
    }

    /// <summary>Folders left by a session that was interrupted. Only old ones: another window may be open.</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(TempRoot)) return;
            foreach (var folder in new DirectoryInfo(TempRoot).GetDirectories().Where(d => d.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2)))
                folder.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Vecchie anteprime non eliminate", ex);
        }
    }

    public void Close()
    {
        // Whatever is still being prepared must not write any more.
        Interlocked.Increment(ref _turn);
        _web.Dispose();
        try
        {
            lock (_written)
                if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Cartella dell'anteprima non eliminata", ex);
        }
    }

    private static string ReadScript()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("pagina.js")!;
        return new StreamReader(stream).ReadToEnd();
    }
}
