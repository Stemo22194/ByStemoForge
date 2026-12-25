using System.IO;
using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Views;

public record CodeLine(int Number, IReadOnlyList<Ui.Piece> Pieces, bool Changed);
public record FileRow(string Path, int Count, int Leftovers)
{
    public string CountText => Count > 0 ? Count.ToString() : string.Empty;
}

public partial class ExtractView : UserControl
{
    // A single line of a minified file would freeze the view.
    private const int LongestLine = 4000;

    private Extractor? _extractor;
    private List<Variable> _variables = new(), _pictures = new();
    private List<Variable> All => _variables.Concat(_pictures).ToList();
    private List<string> _scope = new();
    private bool _loading;

    public event Action? StatusChanged;
    public event Action<Template>? Saved;
    public event Action? CreateRequested;

    public ExtractView()
    {
        InitializeComponent();
        KindBox.SelectionChanged += (_, _) => ModuleNote.Visibility = KindBox.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        NameBox.TextChanged += (_, _) => NameError.Text = string.Empty;
    }

    public bool HasProject => _extractor != null;
    public string ProjectName => _extractor == null ? string.Empty : Path.GetFileName(_extractor.Root.TrimEnd('\\', '/'));
    public string Summary { get; private set; } = "Scegli un lavoro finito";

    private void Create_Click(object sender, RoutedEventArgs e) => CreateRequested?.Invoke();

    private async void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Cartella del progetto finito" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await OpenAsync(dialog.FolderName);
    }

    public async Task OpenAsync(string folder)
    {
        StartError.Text = string.Empty;
        try
        {
            (_extractor, _variables, _pictures) = await Task.Run(() =>
            {
                var x = new Extractor(folder);
                var pictures = x.SuggestPictures();
                foreach (var picture in pictures)
                    if (ImageStore.Size(Path.Combine(x.Root, picture.Value)) is { } size) (picture.Width, picture.Height) = size;
                return (x, x.Suggest(), pictures);
            });
        }
        catch (ForgeException ex)
        {
            if (_extractor == null) StartError.Text = ex.Message;
            else MessageBox.Show(Window.GetWindow(this)!, ex.Message, "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Start.Visibility = Visibility.Collapsed;
        Work.Visibility = Visibility.Visible;
        PathText.Text = _extractor.Root;
        NameBox.Text = DescriptionBox.Text = StepsBox.Text = NameError.Text = NewError.Text = string.Empty;
        TechnologyBox.Text = Guess(_extractor);
        ShowScope(new());
        KindBox.SelectedIndex = _extractor.Files.Any(f => f.Path.Equals("sezione.html", StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        SkippedText.Text = _extractor.Skipped.Count == 0 ? string.Empty
            : "Esclusi: " + string.Join(", ", _extractor.Skipped.Take(4)) + (_extractor.Skipped.Count > 4 ? $" e altri {_extractor.Skipped.Count - 4}" : "") + ".";
        OnlyHits.IsChecked = false;
        ShowVariables();
        ShowPictures();
        ShowFiles();
    }

    private void ShowScope(List<string> names)
    {
        _scope = names;
        ScopeText.Text = names.Count == 0 ? "Nessun collegamento" : string.Join(", ", names);
    }

    private void Scope_Click(object sender, RoutedEventArgs e)
    {
        var window = new Windows.ScopeNamesWindow(_scope) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true) ShowScope(window.Names);
    }

    private static string Guess(Extractor extractor)
    {
        var package = extractor.Files.FirstOrDefault(f => f.Path == "package.json")?.Text?.Text;
        if (package != null)
            foreach (var (name, label) in new[] { ("\"next\"", "next.js"), ("\"astro\"", "astro"), ("\"expo\"", "expo"), ("\"hono\"", "hono"), ("\"vue\"", "vue"), ("\"react\"", "react") })
                if (package.Contains(name)) return label;
        if (extractor.Files.Any(f => f.Path.EndsWith(".csproj"))) return "dotnet";
        return extractor.MainPage != null ? "html" : "altro";
    }

    // ---- Files and code

    private void ShowFiles()
    {
        if (_extractor == null) return;
        var selected = (FileList.SelectedItem as FileRow)?.Path;
        var rows = _extractor.Files.Where(f => f.Text != null).Select(f =>
        {
            var hits = Extractor.Find(f.Text!.Text, f.Path, All);
            return new FileRow(f.Path, hits.Count(h => h.Marker != null), hits.Count(h => h.Marker == null));
        }).OrderByDescending(r => r.Count + r.Leftovers > 0).ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
        _loading = true;
        FileList.ItemsSource = rows;
        FileList.SelectedItem = rows.FirstOrDefault(r => r.Path == selected) ?? rows.FirstOrDefault(r => r.Path == _extractor.MainPage) ?? rows.FirstOrDefault();
        _loading = false;
        FilesTitle.Text = $"{Ui.Count(_extractor.Files.Count, "file", "file")}, {rows.Count(r => r.Count > 0)} con parti variabili";
        var words = rows.Sum(r => r.Leftovers);
        Summary = $"{Ui.Count(All.Count(v => v.Enabled), "parte variabile", "parti variabili")}, {Ui.Count(rows.Sum(r => r.Count), "sostituzione", "sostituzioni")}"
            + (words > 0 ? $", {Ui.Count(words, "parola da rileggere", "parole da rileggere")}" : string.Empty);
        ShowCode();
        StatusChanged?.Invoke();
    }

    private void File_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) ShowCode(); }
    private void OnlyHits_Click(object sender, RoutedEventArgs e) => ShowCode();

    private void ShowCode()
    {
        if (_extractor == null || FileList.SelectedItem is not FileRow row) { Code.ItemsSource = null; return; }
        FileTitle.Text = row.Path;
        var lines = Lines(_extractor.Files.First(f => f.Path == row.Path).Text!.Text, row.Path, All);
        Code.ItemsSource = OnlyHits.IsChecked == true ? lines.Where(l => l.Changed).ToList() : lines;
    }

    public static List<CodeLine> Lines(string text, string path, IEnumerable<Variable> variables)
    {
        var hits = Extractor.Find(text, path, variables);
        var lines = new List<CodeLine>();
        for (int start = 0, number = 1, h = 0; start <= text.Length; number++)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            var pieces = new List<Ui.Piece>();
            var at = start;
            var changed = false;
            void Plain(int to)
            {
                var part = text[at..Math.Max(at, to)].TrimEnd('\r').Replace("\t", "  ");
                if (part.Length > LongestLine) part = part[..(LongestLine / 2)] + " … " + part[^(LongestLine / 2)..];
                if (part.Length > 0) pieces.Add(new(part));
                at = Math.Max(at, to);
            }
            for (; h < hits.Count && hits[h].Index < end; h++)
            {
                var hit = hits[h];
                Plain(hit.Index);
                var old = text.Substring(hit.Index, hit.Length);
                if (hit.Marker == null) pieces.Add(new(old, Ui.Look.Leftover));
                else
                {
                    pieces.Add(new(old, Ui.Look.Old));
                    pieces.Add(new(" "));
                    pieces.Add(new(hit.Marker, Ui.Look.New));
                }
                changed = true;
                at = hit.Index + hit.Length;
            }
            Plain(end);
            lines.Add(new(number, pieces, changed));
            start = Math.Max(end, at) + 1;
        }
        return lines;
    }

    // ---- Variables

    private void ShowVariables()
    {
        VariablePanel.Children.Clear();
        if (_variables.Count == 0)
            VariablePanel.Children.Add(Ui.Label("Nessuna riconosciuta. Aggiungile qui sotto.", "Muted", new Thickness(16, 12, 16, 12)));
        foreach (var variable in _variables)
        {
            var count = _extractor!.Files.Where(f => f.Text != null).Sum(f => Extractor.Find(f.Text!.Text, f.Path, new[] { new Variable { Key = variable.Key, Type = variable.Type, Value = variable.Value } }).Count(h => h.Marker != null));
            var text = new StackPanel();
            text.Children.Add(Ui.Label(variable.Label, "Strong"));
            text.Children.Add(Ui.Label(variable.Value, "Muted"));
            var box = new CheckBox { Content = text, IsChecked = variable.Enabled };
            System.Windows.Automation.AutomationProperties.SetName(box, $"{variable.Label}: {variable.Value}");
            box.Click += (_, _) => { variable.Enabled = box.IsChecked == true; ShowFiles(); };
            var line = new DockPanel();
            UIElement right = Ui.Label(count == 1 ? "1 volta" : $"{count} volte", "Muted", new Thickness(8, 0, 0, 0));
            if (variable.Type == TemplateField.Color)
            {
                var pair = new StackPanel { Orientation = Orientation.Horizontal };
                pair.Children.Add(new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Top, Background = new System.Windows.Media.SolidColorBrush(Skin.Parse(variable.Value)) });
                pair.Children.Add(right);
                right = pair;
            }
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
            line.Children.Add(box);
            var border = new Border { Padding = new Thickness(16, 9, 16, 9), BorderThickness = new Thickness(0, 0, 0, 1), Child = line };
            border.SetResourceReference(Border.BorderBrushProperty, "color-border");
            VariablePanel.Children.Add(border);
        }
    }

    private void ShowPictures()
    {
        PicturePanel.Children.Clear();
        if (_pictures.Count == 0) return;
        var bar = new Border { Style = Ui.Style("Bar"), Child = Ui.Label("Immagini che cambiano", "Strong") };
        ((TextBlock)bar.Child).VerticalAlignment = VerticalAlignment.Center;
        PicturePanel.Children.Add(bar);
        PicturePanel.Children.Add(Ui.Label("Scegli logo e foto del cliente. Nel modello resterà un'immagine neutra al loro posto.", "Muted", new Thickness(16, 10, 16, 4)));
        foreach (var picture in _pictures)
        {
            var text = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            var name = Ui.Label(picture.Label, "Strong");
            text.Children.Add(name);
            text.Children.Add(Ui.Label(picture.Value, "Muted"));
            var rename = new TextBox { Text = picture.Label, MaxLength = 40, Margin = new Thickness(0, 6, 0, 0), Visibility = picture.Enabled ? Visibility.Visible : Visibility.Collapsed, ToolTip = "Il nome che vedrai compilando un progetto" };
            System.Windows.Automation.AutomationProperties.SetName(rename, "Nome di " + picture.Value);
            var error = Ui.Label(string.Empty, "FieldError");
            rename.LostFocus += (_, _) =>
            {
                var label = rename.Text.Trim();
                var key = Extractor.KeyFrom(label);
                error.Text = label.Length == 0 ? "Scrivi un nome." : All.Any(v => v != picture && v.Key == key) ? "C'è già una parte con questo nome." : string.Empty;
                if (error.Text.Length > 0 || label == picture.Label) return;
                (picture.Label, picture.Key, name.Text) = (label, key, label);
                ShowFiles();
            };
            var content = new DockPanel();
            var frame = new Border { Width = 48, Height = 48, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(4) };
            frame.SetResourceReference(BackgroundProperty, "color-canvas");
            if (ImageStore.Thumbnail(Path.Combine(_extractor!.Root, picture.Value)) is { } thumbnail) frame.Child = new Image { Source = thumbnail };
            content.Children.Add(frame);
            content.Children.Add(text);
            var box = new CheckBox { Content = content, IsChecked = picture.Enabled };
            System.Windows.Automation.AutomationProperties.SetName(box, "Immagine " + picture.Value);
            box.Click += (_, _) =>
            {
                picture.Enabled = box.IsChecked == true;
                rename.Visibility = picture.Enabled ? Visibility.Visible : Visibility.Collapsed;
                ShowFiles();
            };
            var all = new StackPanel();
            all.Children.Add(box);
            all.Children.Add(rename);
            all.Children.Add(error);
            var border = new Border { Padding = new Thickness(16, 9, 16, 9), BorderThickness = new Thickness(0, 0, 0, 1), Child = all };
            border.SetResourceReference(Border.BorderBrushProperty, "color-border");
            PicturePanel.Children.Add(border);
        }
    }

    private void AddVariable_Click(object sender, RoutedEventArgs e)
    {
        NewError.Text = AddVariable(NewValueBox.Text, NewLabelBox.Text) ?? string.Empty;
        if (NewError.Text.Length == 0) NewValueBox.Text = NewLabelBox.Text = string.Empty;
    }

    /// <summary>Returns what is wrong, or null.</summary>
    public string? AddVariable(string value, string label)
    {
        value = value.Trim();
        label = label.Trim();
        if (value.Length < 2) return "Scrivi il testo, di almeno due caratteri.";
        if (label.Length == 0) return "Dai un nome a questa parte.";
        var key = Extractor.KeyFrom(label);
        if (!Placeholders.IsKey(key)) return "Usa un nome con almeno una lettera.";
        if (All.Any(v => v.Key == key)) return "C'è già una parte con questo nome.";
        if (_variables.Any(v => v.Value == value)) return "Questo testo è già una parte variabile.";
        var type = System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$") ? TemplateField.Color
            : value.Contains('@') && new TemplateField { Type = TemplateField.Email }.Problem(value) == null ? TemplateField.Email
            : value.StartsWith("http") && new TemplateField { Type = TemplateField.Url }.Problem(value) == null ? TemplateField.Url : TemplateField.Text;
        var variable = new Variable { Key = key, Label = label, Type = type, Value = value };
        if (!_extractor!.Files.Any(f => f.Text != null && Extractor.Find(f.Text.Text, f.Path, new[] { variable }).Any(h => h.Marker != null)))
            return "Questo testo non compare nei file.";
        _variables.Add(variable);
        ShowVariables();
        ShowFiles();
        return null;
    }

    // ---- Saving

    public void Save()
    {
        if (_extractor == null) return;
        if (NameBox.Text.Trim().Length == 0)
        {
            NameError.Text = "Scrivi il nome del modello.";
            Panel.ScrollToTop();
            NameBox.Focus();
            return;
        }
        try
        {
            Directory.CreateDirectory(Workspace.Settings.Library);
            var technology = TechnologyBox.Text.Trim().ToLowerInvariant();
            var template = _extractor.Save(Workspace.Settings.Library, NameBox.Text, DescriptionBox.Text, KindBox.SelectedIndex == 1 ? Core.Template.ModuleKind : Core.Template.BaseKind,
                technology.Length == 0 ? "altro" : technology, All, _scope,
                StepsBox.Text.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList());
            Reset();
            Saved?.Invoke(template);
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            Log.Write("Modello non salvato", ex);
            NameError.Text = ex is ForgeException ? ex.Message : "Non è stato possibile salvare il modello nella libreria.";
            Panel.ScrollToTop();
        }
    }

    private void Reset()
    {
        _extractor = null;
        (_variables, _pictures) = (new(), new());
        PicturePanel.Children.Clear();
        Code.ItemsSource = null;
        FileList.ItemsSource = null;
        Summary = "Scegli un lavoro finito";
        Start.Visibility = Visibility.Visible;
        Work.Visibility = Visibility.Collapsed;
    }
}
