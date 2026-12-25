using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using ByStemo.Forge.Core;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Windows;

/// <summary>A file in the list of a template.</summary>
public class TemplateFile : INotifyPropertyChanged
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public required string Hint { get; init; }

    private bool _edited;
    public bool Edited
    {
        get => _edited;
        set { if (_edited != value) { _edited = value; PropertyChanged?.Invoke(this, new(nameof(Edited))); } }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Writes a template of the library: its files, its variable parts and its card, beside the page they make.</summary>
public partial class TemplateWindow : Window
{
    private readonly TemplateEditor _editor;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(400) };
    // One for each file, so that Ctrl+Z still works after looking at another.
    private readonly Dictionary<string, TextDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private string? _file, _unknown;
    private string _fieldShape = string.Empty;
    private double _pageWidth = 1280;
    private bool _loading;

    public TemplateWindow(TemplateEditor editor)
    {
        InitializeComponent();
        Ui.TintCaption(this);
        _editor = editor;
        Width = Math.Max(MinWidth, Math.Min(1560, SystemParameters.WorkArea.Width * .95));
        Height = Math.Max(MinHeight, Math.Min(900, SystemParameters.WorkArea.Height * .92));
        _typing.Tick += (_, _) => Refresh();
        Editor.TextChanged += (_, _) => Written();

        _loading = true;
        BaseBox.ItemsSource = Workspace.Library.Templates.Where(t => t.IsBase && t.FitsWith(editor.Template)).ToList();
        BaseBox.SelectedIndex = 0;
        BaseBox.Visibility = editor.Template.IsBase || BaseBox.Items.Count < 2 ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
        PageToggle.IsChecked = editor.Template.IsHtml;
        ShowPage();
        ShowCard();
        var files = editor.Files();
        ShowFiles(files.FirstOrDefault(f => f == "sezione.html") ?? files.FirstOrDefault(f => f.EndsWith("/index.html")) ?? files[0]);
        Loaded += (_, _) => { Refresh(); Editor.Focus(); };
    }

    // ---- Files

    private TemplateFile? Current => FileList.SelectedItem as TemplateFile;

    private void ShowFiles(string? selected)
    {
        var joints = _editor.Template.Joints ?? new();
        var rows = _editor.Files().Select(f =>
        {
            var card = f == Core.Template.FileName;
            var joint = joints.FirstOrDefault(j => j.Value.Replace('\\', '/') == f).Key;
            var name = TemplateEditor.InProject(f);
            return new TemplateFile
            {
                Path = f, Name = name, Edited = _editor.IsEdited(f),
                Group = card ? "Scheda" : joint != null ? "Da inserire nella base" : "Da copiare nel progetto",
                Hint = joint != null ? $"{name}: entra nel punto \"{joint}\"" : name
            };
        }).ToList();
        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TemplateFile.Group)));
        _loading = true;
        FileList.ItemsSource = view;
        FileList.SelectedItem = rows.FirstOrDefault(r => r.Path == selected) ?? rows[0];
        _loading = false;
        ShowFile();
    }

    private void File_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading && Current != null) ShowFile(); }

    private void ShowFile()
    {
        Commit();
        _file = Current?.Path;
        string? text = null;
        try { if (_file != null) text = _editor.Read(_file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("File del modello non leggibile", ex); }
        if (text == null) Editor.Visibility = Visibility.Collapsed;
        else
        {
            if (!_documents.TryGetValue(_file!, out var document)) _documents[_file!] = document = new TextDocument(text);
            _loading = true;
            Editor.SyntaxHighlighting = null;
            Editor.Document = document;
            _loading = false;
            Editor.ColorAs(_file);
            Editor.Visibility = Visibility.Visible;
        }
        NoText.Visibility = text == null ? Visibility.Visible : Visibility.Collapsed;
        FileTitle.Text = Current?.Name;
        FileTitle.ToolTip = Current?.Hint;
        RenameButton.IsEnabled = DeleteButton.IsEnabled = _file != Core.Template.FileName;
        ShowState();
    }

    private bool HasText => _file != null && Editor.Visibility == Visibility.Visible;

    private void Written()
    {
        if (_loading || !HasText) return;
        _typing.Stop();
        _typing.Start();
        _editor.Write(_file!, Editor.Text);
        ShowState();
    }

    private void Commit() { if (_typing.IsEnabled) Refresh(); }

    private void AddFile_Click(object sender, RoutedEventArgs e) => AskFile(null);
    private void Rename_Click(object sender, RoutedEventArgs e) { if (_file != Core.Template.FileName) AskFile(_file); }

    private void AskFile(string? file)
    {
        var window = new FileWindow(_editor, file) { Owner = this };
        if (window.ShowDialog() != true) return;
        // The text moves with the file, and so does what can be undone.
        if (file != null && _documents.Remove(file, out var document)) _documents[window.Result!] = document;
        Changed(window.Result);
        Editor.Focus();
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteFile();

    private void DeleteFile()
    {
        if (Current is not { } row || row.Path == Core.Template.FileName || MessageBox.Show(this, $"Spostare {row.Name} nel Cestino?", "Elimina il file", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!Try(() => _editor.Delete(row.Path, path => FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException)), "Il file non si può spostare. Forse è aperto in un altro programma.")) return;
        _documents.Remove(row.Path);
        _file = null;
        Changed(null);
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Importa nel modello", Multiselect = true };
        if (dialog.ShowDialog(this) == true) await ImportAsync(dialog.FileNames);
    }

    private void Files_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Files_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        await ImportAsync((e.Data.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>()).Where(File.Exists).ToArray());
    }

    private async Task ImportAsync(IReadOnlyList<string> files)
    {
        string? last = null;
        foreach (var file in files)
        {
            // Photos are lightened like the ones of a client.
            var picture = ImageStore.Accepts(file);
            string? copy = null;
            try
            {
                if (picture) copy = await Task.Run(() => ImageStore.Import(file));
                else if (new FileInfo(file).Length > 40_000_000) throw new ForgeException($"{Path.GetFileName(file)} è troppo grande: il massimo è 40 MB.");
            }
            catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
            {
                Tell(ex, $"{Path.GetFileName(file)} non è leggibile.");
                continue;
            }
            if (!Try(() => last = _editor.Import(copy ?? file, picture ? "assets/immagini" : "assets", copy == null ? null : Path.GetFileNameWithoutExtension(file) + Path.GetExtension(copy)), $"{Path.GetFileName(file)} non è stato importato.")) break;
            if (copy != null) try { File.Delete(copy); } catch (IOException) { /* cleaned up at the next start */ }
        }
        if (last != null) Changed(last);
    }

    private void Files_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2) Rename_Click(sender, e);
        else if (e.Key == Key.Delete) DeleteFile();
    }

    // ---- Variable parts

    private void ShowFields(Dictionary<string, int> uses)
    {
        var fields = _editor.Template.Fields;
        // Rebuilt only when something in it changed, so the keyboard stays where it is.
        var shape = string.Join("|", fields.Select(f => $"{f.Key}:{f.Label}:{f.Type}:{f.Required}:{uses.GetValueOrDefault(f.Key)}"));
        if (shape == _fieldShape && FieldPanel.Children.Count > 0) return;
        _fieldShape = shape;
        FieldPanel.Children.Clear();
        foreach (var field in fields)
        {
            var head = new DockPanel();
            void Tool(string icon, string name, Action act)
            {
                var button = new Button { Style = Ui.Style("IconButton"), Width = 26, Height = 24, ToolTip = name };
                Ui.SetIcon(button, Ui.Glyph(icon));
                System.Windows.Automation.AutomationProperties.SetName(button, $"{name}: {field.Label}");
                button.Click += (_, _) => act();
                DockPanel.SetDock(button, Dock.Right);
                head.Children.Add(button);
            }
            Tool("trash", "Togli", () => RemoveField(field));
            Tool("settings", "Modifica", () => EditField(field));
            var insert = new Button { Style = Ui.Style("LinkButton"), Content = field.Label, ToolTip = $"Scrivi __{field.Key}__ nel codice", HorizontalAlignment = HorizontalAlignment.Left };
            insert.Click += (_, _) => Insert(field);
            head.Children.Add(insert);
            var used = uses.GetValueOrDefault(field.Key);
            var info = Ui.Label(FieldType.NameOf(field.Type) + (field.Required ? ", obbligatoria" : "") + (used == 0 ? ", mai usata" : used == 1 ? ", usata una volta" : $", usata {used} volte"), "Muted");
            var key = Ui.Label($"__{field.Key}__", "Muted");
            (key.FontFamily, key.FontSize) = ((System.Windows.Media.FontFamily)FindResource("font-code"), 12);
            var row = new Border { Padding = new Thickness(16, 8, 10, 9), BorderThickness = new Thickness(0, 1, 0, 0), Child = new StackPanel { Children = { head, key, info } } };
            row.SetResourceReference(BorderBrushProperty, "color-border");
            FieldPanel.Children.Add(row);
        }
    }

    private void AddField_Click(object sender, RoutedEventArgs e) => EditField(null);

    private void EditField(TemplateField? field, string? key = null)
    {
        if (new FieldWindow(_editor, field, key) { Owner = this }.ShowDialog() == true) CardChanged();
    }

    private void RemoveField(TemplateField field)
    {
        var used = _editor.Uses().GetValueOrDefault(field.Key);
        if (used > 0 && MessageBox.Show(this, $"Togliere \"{field.Label}\"?\n\n__{field.Key}__ è ancora nel codice, e resterebbe scritto così nella pagina.", "Togli la parte variabile", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (Try(() => _editor.Change(card => card.Fields.RemoveAll(f => f.Key == field.Key)), "La scheda del modello non è scrivibile.")) CardChanged();
    }

    private void Insert(TemplateField field)
    {
        if (!HasText || _file == Core.Template.FileName) return;
        var marker = $"__{field.Key}__";
        // In a page an image needs its tag, and a list of them the block to repeat.
        if (field.IsPicture && Path.GetExtension(_file) is ".html" or ".htm")
        {
            marker = $"<img src=\"{marker}\" alt=\"__{field.Key}:descrizione__\">";
            if (field.Type == TemplateField.Images) marker = $"<!-- forge:ripeti {field.Key} -->\n{marker}\n<!-- forge:fine {field.Key} -->";
        }
        Editor.TextArea.Selection.ReplaceSelectionWithText(marker);
        Editor.Focus();
    }

    // ---- Card

    private void Panel_Checked(object sender, RoutedEventArgs e)
    {
        if (CardScroll == null) return;
        FieldsScroll.Visibility = FieldsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CardScroll.Visibility = CardTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowCard()
    {
        _loading = true;
        NameBox.Text = _editor.Template.Name;
        DescriptionBox.Text = _editor.Template.Description;
        StepsBox.Text = string.Join("\r\n", _editor.Template.Steps);
        _loading = false;
        Title = _editor.Template.Name + ", modello";
    }

    private List<string> Steps => StepsBox.Text.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
    private bool CardIsDirty => NameBox.Text.Trim() != _editor.Template.Name || DescriptionBox.Text.Trim() != _editor.Template.Description || !Steps.SequenceEqual(_editor.Template.Steps);
    private bool IsDirty => _editor.IsDirty || CardIsDirty;

    private void Card_Changed(object sender, TextChangedEventArgs e) { if (!_loading) ShowState(); }

    // ---- Saving

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private bool Save()
    {
        if (!IsDirty) return true;
        _typing.Stop();
        var (name, description, steps) = (NameBox.Text.Trim(), DescriptionBox.Text.Trim(), Steps);
        var saved = Try(() => _editor.Save(!CardIsDirty ? null : card => (card.Name, card.Description, card.Steps) = (name, description, steps)), "Un file del modello non è scrivibile.", "Non salvato: ");
        if (!saved) { Refresh(); return false; }
        ShowCard();
        CardChanged();
        return true;
    }

    /// <summary>The card was written again: the editor must not keep the old one.</summary>
    private void CardChanged()
    {
        _documents.Remove(Core.Template.FileName);
        if (_file == Core.Template.FileName)
        {
            var at = Editor.CaretOffset;
            ShowFile();
            Editor.CaretOffset = Math.Min(at, Editor.Document.TextLength);
        }
        Workspace.Reload();
        Refresh();
    }

    private void Changed(string? file)
    {
        _documents.Remove(Core.Template.FileName);
        ShowFiles(file);
        Workspace.Reload();
        Refresh();
    }

    private bool Try(Action act, string otherwise, string before = "")
    {
        try
        {
            act();
            return true;
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Tell(ex, otherwise, before);
            return false;
        }
    }

    private void Tell(Exception ex, string otherwise, string before = "")
    {
        Log.Write("Modello non modificato", ex);
        var text = ex is ForgeException ? ex.Message : otherwise;
        // Reasons from the card start small, to follow the name of a template.
        MessageBox.Show(this, before.Length > 0 ? before + char.ToLower(text[0]) + text[1..] : char.ToUpper(text[0]) + text[1..], "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Revert_Click(object sender, RoutedEventArgs e)
    {
        if (!HasText) return;
        // Through the document, so that Ctrl+Z brings the changes back.
        Editor.Document.Text = _editor.Saved(_file!) ?? string.Empty;
        Editor.Focus();
    }

    private void ShowState()
    {
        SaveButton.IsEnabled = IsDirty;
        RevertButton.IsEnabled = HasText && _editor.IsEdited(_file!);
        foreach (var row in FileList.Items.OfType<TemplateFile>()) row.Edited = _editor.IsEdited(row.Path);
    }

    // ---- Preview

    private void Refresh()
    {
        _typing.Stop();
        ShowState();
        try
        {
            var uses = _editor.Uses();
            ShowFields(uses);
            // What the base already asks for reaches the module too.
            var known = _editor.Template.Fields.Concat((BaseBox.SelectedItem as Core.Template)?.Fields ?? new()).Select(f => f.Key).ToHashSet();
            _unknown = uses.Keys.FirstOrDefault(k => !known.Contains(k));
            NoteBar.Visibility = _unknown == null ? Visibility.Collapsed : Visibility.Visible;
            NoteText.Text = $"__{_unknown}__ non è tra le parti variabili.";
            NoteButton.Content = "Aggiungila";
            if (PageToggle.IsChecked == true) _ = ShowPreviewAsync();
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            Log.Write("Anteprima del modello non riuscita", ex);
            Preview.ShowMessage(ex is ForgeException ? ex.Message : "Un file del modello non è leggibile.");
        }
    }

    private async Task ShowPreviewAsync()
    {
        var template = _editor.Template;
        var page = template.IsBase ? template : BaseBox.SelectedItem as Core.Template;
        if (page == null) { Preview.ShowMessage("Serve una base compatibile per vedere questo modulo."); return; }
        try
        {
            var modules = template.IsBase ? new List<Core.Template>() : new List<Core.Template> { template };
            await Preview.ShowAsync(Composer.Compose(page, modules, new Dictionary<string, string>(), preview: true, _editor.Edits.Copy()), modules.Prepend(page), template.IsBase ? null : template.Id);
        }
        catch (Exception ex)
        {
            Log.Write("Anteprima del modello non riuscita", ex);
            Preview.ShowMessage(ex is ForgeException ? ex.Message : "L'anteprima di questo modello non è disponibile.");
        }
    }

    private void Note_Click(object sender, RoutedEventArgs e) { if (_unknown != null) EditField(null, _unknown); }
    private void Base_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) Refresh(); }

    private void PageToggle_Click(object sender, RoutedEventArgs e) { ShowPage(); Refresh(); }

    private void ShowPage()
    {
        var shown = PageToggle.IsChecked == true;
        PagePanel.Visibility = PageSplitter.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        PageColumn.MinWidth = shown ? 240 : 0;
        PageColumn.Width = shown ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }

    private void Width_Checked(object sender, RoutedEventArgs e)
    {
        _pageWidth = double.Parse((string)((RadioButton)sender).Tag);
        if (Preview != null) FitPage();
    }

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs e) => FitPage();

    private void FitPage()
    {
        Frame.Width = Math.Min(Math.Max(200, Stage.ActualWidth - 24), _pageWidth);
        Preview.LayoutWidth = _pageWidth;
    }

    // ---- Window

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        Save();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (IsDirty)
        {
            var answer = MessageBox.Show(this, $"Salvare le modifiche a \"{_editor.Template.Name}\"?", "Modello", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || answer == MessageBoxResult.Yes && !Save()) { e.Cancel = true; return; }
        }
        _typing.Stop();
        Preview.Close();
    }
}
