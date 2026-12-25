using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ByStemo.Forge.Core;
using Microsoft.VisualBasic.FileIO;

namespace ByStemo.Forge.UI.Views;

public record TemplateRow(Template Template)
{
    public string Name => Template.Name;
    public string Kind => Template.IsBase ? "Base" : "Modulo";
    public string Technology => Technologies.Label(Template.Technology);
    public string Scope => string.Join(", ", Template.Scope);
    public DateOnly VerifiedOn => Template.Verified ?? DateOnly.MinValue;
    public string Verified => Template.Verified?.ToString("dd/MM/yyyy") ?? "Mai";
    public bool IsOld => Template.IsOld(DateOnly.FromDateTime(DateTime.Today));
}

public static class Technologies
{
    public static string Label(string value) => value.ToLowerInvariant() switch { "html" => "HTML", "next.js" => "Next.js", "astro" => "Astro", "react" => "React", "wpf" => "WPF", _ => value };
}

public partial class ModelsView : UserControl
{
    private string _kind = string.Empty, _technology = string.Empty;
    private bool _onlyOld, _loading;
    private string? _selected;

    public event Action<Template>? UseRequested;
    public event Action? CreateRequested;
    public event Action? StatusChanged;

    public ModelsView()
    {
        InitializeComponent();
        Loaded += (_, _) => Show();
        Workspace.Changed += Show;
    }

    private static List<TemplateRow> All => Workspace.Library.Templates.Select(t => new TemplateRow(t)).ToList();
    private Template? Current => (Table.SelectedItem as TemplateRow)?.Template;
    public string Summary { get; private set; } = string.Empty;

    private bool Matches(TemplateRow row, string? skip = null)
        => (skip == "kind" || _kind.Length == 0 || row.Template.Kind == _kind)
        && (skip == "tech" || _technology.Length == 0 || row.Technology == _technology)
        && (skip == "old" || !_onlyOld || row.IsOld)
        && $"{row.Name} {row.Template.Description} {row.Scope} {row.Technology}".Contains(SearchBox.Text.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private void Show()
    {
        if (!IsLoaded) return;
        var all = All;
        if (_technology.Length > 0 && all.All(r => r.Technology != _technology)) _technology = string.Empty;
        ShowFacets(all);

        var sort = Table.Items.SortDescriptions.ToList();
        var rows = all.Where(r => Matches(r)).OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _loading = true;
        Table.ItemsSource = rows;
        foreach (var column in Table.Columns)
            column.SortDirection = sort.FirstOrDefault(s => s.PropertyName == column.SortMemberPath) is { PropertyName: { } } s ? s.Direction : null;
        foreach (var description in sort) Table.Items.SortDescriptions.Add(description);
        _loading = false;
        Table.SelectedItem = rows.FirstOrDefault(r => r.Template.Id == _selected) ?? rows.FirstOrDefault();

        EmptyText.Text = all.Count == 0 ? "La libreria è vuota. Crea il primo modello da zero, o ricavalo da un lavoro finito in \"Nuovo modello\"." : "Nessun modello corrisponde. Togli un filtro o cambia la ricerca.";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Table.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Details.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Summary = rows.Count == all.Count ? Ui.Count(all.Count, "modello", "modelli") : $"{rows.Count} di {Ui.Count(all.Count, "modello", "modelli")}";
        StatusChanged?.Invoke();
    }

    private void ShowFacets(List<TemplateRow> all)
    {
        Facets.Children.Clear();
        void Group(string title, string name, IEnumerable<(string Label, bool Checked, Func<TemplateRow, bool> Matches, Action Choose)> options)
        {
            Facets.Children.Add(Ui.Label(title, "Muted", new Thickness(8, Facets.Children.Count == 0 ? 0 : 16, 0, 4)));
            foreach (var option in options)
            {
                var button = new RadioButton { Style = Ui.Style("Facet"), GroupName = name, Content = option.Label, Tag = all.Count(r => Matches(r, name) && option.Matches(r)).ToString(), IsChecked = option.Checked };
                button.Click += (_, _) => { option.Choose(); Show(); };
                Facets.Children.Add(button);
            }
        }
        Group("Tipo", "kind", new (string, bool, Func<TemplateRow, bool>, Action)[]
        {
            ("Tutti", _kind.Length == 0, _ => true, () => _kind = string.Empty),
            ("Basi", _kind == Core.Template.BaseKind, r => r.Template.IsBase, () => _kind = Core.Template.BaseKind),
            ("Moduli", _kind == Core.Template.ModuleKind, r => !r.Template.IsBase, () => _kind = Core.Template.ModuleKind)
        });
        Group("Tecnologia", "tech", all.Select(r => r.Technology).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(t => (t, _technology == t, (Func<TemplateRow, bool>)(r => r.Technology == t), (Action)(() => _technology = t)))
            .Prepend(("Tutte", _technology.Length == 0, _ => true, () => _technology = string.Empty)));
        Group("Stato", "old", new (string, bool, Func<TemplateRow, bool>, Action)[]
        {
            ("Tutti", !_onlyOld, _ => true, () => _onlyOld = false),
            ("Da verificare", _onlyOld, r => r.IsOld, () => _onlyOld = true)
        });
    }

    public void Select(string id)
    {
        (_kind, _technology, _onlyOld, _selected) = (string.Empty, string.Empty, false, id);
        SearchBox.Text = string.Empty;
        Show();
        if (Table.SelectedItem != null) Table.ScrollIntoView(Table.SelectedItem);
    }

    public void FocusSearch() => SearchBox.Focus();
    private void Search_Changed(object sender, TextChangedEventArgs e) => Show();

    private async void Table_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Current is not { } template) return;
        _selected = template.Id;
        NameText.Text = template.Name;
        DescriptionText.Text = template.Description;
        UseButton.Content = template.IsBase ? "Inizia un progetto" : "Aggiungi al progetto";
        var fits = Workspace.Library.Templates.Where(template.FitsWith).ToList();
        UseButton.IsEnabled = template.IsBase || fits.Count > 0;

        Facts.Children.Clear();
        Facts.RowDefinitions.Clear();
        void Fact(string label, string value, bool warn = false)
        {
            var row = Facts.RowDefinitions.Count;
            Facts.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var left = Ui.Label(label, "Muted", new Thickness(0, 0, 0, 6));
            var right = Ui.Label(value, warn ? "Strong" : null, new Thickness(0, 0, 0, 6));
            if (warn) right.SetResourceReference(TextBlock.ForegroundProperty, "color-warning");
            Grid.SetRow(left, row); Grid.SetRow(right, row); Grid.SetColumn(right, 1);
            Facts.Children.Add(left); Facts.Children.Add(right);
        }
        var info = new TemplateRow(template);
        Fact("Tecnologia", info.Technology);
        if (info.Scope.Length > 0) Fact("In Scope", info.Scope);
        Fact("Contenuto", $"{template.FileCount} file, versione {template.Version}");
        Fact("Verificato", info.Verified + (info.IsOld ? ", da ricontrollare" : ""), info.IsOld);

        More.Children.Clear();
        void Section(string title, IEnumerable<string> lines)
        {
            More.Children.Add(new Border { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 10, 0, 12) });
            ((Border)More.Children[^1]).SetResourceReference(Border.BorderBrushProperty, "color-border");
            More.Children.Add(Ui.Label(title, "Strong", new Thickness(0, 0, 0, 4)));
            foreach (var line in lines) More.Children.Add(Ui.Label(line, "Muted", new Thickness(0, 0, 0, 3)));
        }
        Section(template.IsBase ? "Moduli compatibili" : "Basi compatibili", new[] { fits.Count == 0 ? "Nessuno, per ora." : string.Join(", ", fits.Select(t => t.Name)) });
        if (template.Fields.Count > 0) Section("Dati richiesti", new[] { string.Join(", ", template.Fields.Select(f => f.Label)) });
        if (template.Steps.Count > 0) Section("Da completare a mano", template.Steps);

        try
        {
            var page = template.IsBase ? template : fits.FirstOrDefault();
            if (page == null) { Preview.ShowMessage("Serve una base compatibile per vedere questo modulo."); return; }
            var modules = template.IsBase ? new List<Template>() : new List<Template> { template };
            await Preview.ShowAsync(Composer.Compose(page, modules, new Dictionary<string, string>(), preview: true), modules.Prepend(page), template.IsBase ? null : template.Id);
        }
        catch (Exception ex)
        {
            Log.Write("Anteprima del modello non riuscita", ex);
            Preview.ShowMessage(ex is ForgeException ? ex.Message : "L'anteprima di questo modello non è disponibile.");
        }
    }

    private void Use_Click(object sender, RoutedEventArgs e) { if (Current is { } t) UseRequested?.Invoke(t); }

    private void Table_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Ui.Above<DataGridRow>(e.OriginalSource) != null && UseButton.IsEnabled && Current is { } t) UseRequested?.Invoke(t);
    }

    private void Create_Click(object sender, RoutedEventArgs e) => CreateRequested?.Invoke();

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (Workspace.Library.Templates.Count > 0) new Windows.ExportTemplatesWindow { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this)!;
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Scegli l'archivio dei modelli", Filter = "Archivio ZIP|*.zip" };
        if (dialog.ShowDialog(owner) != true) return;
        try
        {
            using var archive = TemplateArchive.Open(dialog.FileName, Workspace.Settings.Library);
            var window = new Windows.ImportWindow(archive) { Owner = owner };
            window.ShowDialog();
            if (window.Imported.Count == 0) return;
            Workspace.Reload();
            Select(window.Imported[0]);
        }
        catch (ForgeException ex)
        {
            Log.Write("Modelli non importati", ex);
            MessageBox.Show(owner, ex.Message, "Importa modelli", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Workspace.Settings.Library);
        Ui.OpenFolder(Workspace.Settings.Library);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Workspace.Reload();
    private void OpenFolder_Click(object sender, RoutedEventArgs e) { if (Current is { } t) Ui.OpenFolder(t.Folder); }

    private void EditCode_Click(object sender, RoutedEventArgs e) { if (Current is { } t) new Windows.TemplateWindow(new TemplateEditor(t)) { Owner = Window.GetWindow(this) }.ShowDialog(); }

    private void Scope_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } template) return;
        var window = new Windows.ScopeNamesWindow(template.Scope) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() != true) return;
        var before = template.Scope;
        try
        {
            template.Scope = window.Names;
            template.Save();
            Workspace.Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            template.Scope = before;
            Log.Write("Collegamento a Scope non salvato", ex);
            MessageBox.Show(Window.GetWindow(this)!, "Non è stato possibile aggiornare la scheda del modello.", "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Verify_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } template) return;
        var before = template.Verified;
        try
        {
            template.Verified = DateOnly.FromDateTime(DateTime.Today);
            template.Save();
            Workspace.Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            template.Verified = before;
            Log.Write("Verifica non salvata", ex);
            MessageBox.Show(Window.GetWindow(this)!, "Non è stato possibile aggiornare la scheda del modello.", "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } template || MessageBox.Show(Window.GetWindow(this)!, $"Spostare \"{template.Name}\" nel Cestino?\n\nI progetti già creati non cambiano.", "Togli dalla libreria",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            FileSystem.DeleteDirectory(template.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Write("Modello non eliminato", ex);
            MessageBox.Show(Window.GetWindow(this)!, "Non è stato possibile spostare il modello nel Cestino. Forse un suo file è aperto.", "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Workspace.Reload();
    }
}
