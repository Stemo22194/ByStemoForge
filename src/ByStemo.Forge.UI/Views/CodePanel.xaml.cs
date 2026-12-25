using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ByStemo.Forge.Core;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace ByStemo.Forge.UI.Views;

/// <summary>
/// Edits the source of the blocks. In a project the changes belong to that project and are applied while
/// writing; in the library they change the template, and only when saved.
/// </summary>
public partial class CodePanel : UserControl
{
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _loading;
    private string _saved = string.Empty;
    private Core.Template? _block;
    private string? _file;

    public event Action? CloseRequested;
    /// <summary>The user chose another block from the list.</summary>
    public event Action<string>? BlockChosen;

    /// <summary>True when the template itself is edited.</summary>
    public bool OnLibrary { get; private set; }
    public bool IsDirty => OnLibrary && _block != null && Editor.Text != _saved;
    public string Text { get => Editor.Text; set => Editor.Text = value; }

    public CodePanel()
    {
        InitializeComponent();
        Editor.Options.EnableHyperlinks = Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 2;
        Editor.TextArea.SelectionCornerRadius = 0;
        Editor.TextArea.SelectionBorder = null;
        Editor.TextArea.SelectionForeground = null;
        Editor.TextArea.SetResourceReference(ICSharpCode.AvalonEdit.Editing.TextArea.SelectionBrushProperty, "color-selected");
        Editor.TextArea.TextView.LineTransformers.Add(new MarkerColorizer());
        SearchPanel.Install(Editor);
        Editor.TextChanged += (_, _) => { if (!_loading) { _typing.Stop(); _typing.Start(); ShowState(); } };
        _typing.Tick += (_, _) => Commit();
        Skin.Changed += OnSkin;
        // In a narrow window the names of block and file matter more than the note.
        SizeChanged += (_, e) =>
        {
            var room = e.NewSize.Width >= 620;
            StateText.Visibility = room ? Visibility.Visible : Visibility.Collapsed;
            StateColumn.Width = room ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            if (OnLibrary) SaveToTemplate(); else Commit();
        };
    }

    private void OnSkin()
    {
        Editor.TextArea.TextView.Redraw();
        ShowState();
    }

    /// <summary>Lets the window go: the palette outlives it.</summary>
    public void Release() { _typing.Stop(); Skin.Changed -= OnSkin; }

    public void OpenProject(IReadOnlyList<Core.Template> blocks, string? selected)
    {
        Commit();
        OnLibrary = false;
        var id = selected ?? _block?.Id;
        _loading = true;
        BlockBox.ItemsSource = blocks;
        BlockBox.SelectedItem = blocks.FirstOrDefault(b => b.Id == id) ?? blocks.FirstOrDefault();
        _loading = false;
        ShowBlock(BlockBox.SelectedItem as Core.Template);
    }

    /// <summary>Forgets the block: the project it belongs to is about to change.</summary>
    public void Leave()
    {
        Commit();
        (_block, _file) = (null, null);
    }

    public void OpenLibrary(Core.Template template)
    {
        OnLibrary = true;
        BlockBox.Visibility = CloseButton.Visibility = Visibility.Collapsed;
        BlockColumn.Width = new GridLength(0);
        ShowBlock(template);
    }

    private void ShowBlock(Core.Template? block)
    {
        var same = _block?.Id == block?.Id;
        _block = block;
        _loading = true;
        var files = new List<string>();
        if (block != null)
        {
            files = block.SourceFiles();
            // The card describes every project made from the template, so it is edited only there.
            if (OnLibrary) files.Add(Core.Template.FileName);
        }
        FileBox.ItemsSource = files;
        FileBox.SelectedItem = same && _file != null && files.Contains(_file) ? _file
            : files.FirstOrDefault(f => f == "sezione.html") ?? files.FirstOrDefault(f => f.EndsWith("/index.html")) ?? files.FirstOrDefault();
        _loading = false;
        ShowFile();
    }

    private void ShowFile()
    {
        _file = FileBox.SelectedItem as string;
        var text = string.Empty;
        string? problem = _block == null ? "Nessun blocco da mostrare." : _file == null ? "Questo blocco non contiene file di testo." : null;
        if (problem == null)
            try
            {
                _saved = _block!.ReadSource(_file!).Text;
                text = OnLibrary ? _saved : Workspace.Draft.Edits.Find(_block.Id, _file!) ?? _saved;
            }
            catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
            {
                Log.Write("Codice non leggibile", ex);
                problem = "Il file non è leggibile.";
            }
        Editor.IsReadOnly = problem != null;
        if (Editor.Text != text)
        {
            _loading = true;
            Editor.SyntaxHighlighting = null;
            Editor.Document = new TextDocument(text);
            _loading = false;
        }
        Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(_file ?? string.Empty) switch
        {
            ".svg" or ".xaml" => ".xml", ".astro" or ".vue" => ".html", ".mjs" or ".ts" or ".tsx" or ".jsx" => ".js", var other => other
        });
        ShowState();
        if (problem != null) Note(problem);
    }

    private void Block_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || BlockBox.SelectedItem is not Core.Template block) return;
        Commit();
        ShowBlock(block);
        BlockChosen?.Invoke(block.Id);
    }

    private void File_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || FileBox.SelectedItem is not string file || file == _file) return;
        if (!CanLeave())
        {
            _loading = true;
            FileBox.SelectedItem = _file;
            _loading = false;
            return;
        }
        Commit();
        ShowFile();
    }

    /// <summary>Asks about changes not saved in the library. False means stay here.</summary>
    public bool CanLeave()
    {
        if (!IsDirty) return true;
        return MessageBox.Show(Window.GetWindow(this)!, $"Salvare le modifiche a {_file}?", "Modifica il codice", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => SaveToTemplate(),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    /// <summary>Hands what is written to the project.</summary>
    public void Commit()
    {
        _typing.Stop();
        if (OnLibrary || _block == null || _file == null || Editor.IsReadOnly) return;
        Workspace.SetEdit(_block.Id, _file, Editor.Text == _saved ? null : Editor.Text);
        ShowState();
    }

    private void ShowState()
    {
        var changed = _block != null && _file != null && Editor.Text != _saved;
        SaveButton.Content = OnLibrary ? "Salva" : "Salva nel modello";
        SaveButton.ToolTip = OnLibrary ? "Salva il modello (Ctrl+S)" : "Porta questa modifica nella libreria, per tutti i prossimi progetti";
        SaveButton.IsEnabled = RevertButton.IsEnabled = changed;
        StateText.Text = !changed ? OnLibrary ? "Vale per tutti i prossimi progetti" : "Codice del modello"
            : OnLibrary ? "Modifiche da salvare" : "Solo in questo progetto";
        StateText.SetResourceReference(TextBlock.ForegroundProperty, changed ? "color-link" : "color-text-muted");

        if (_block == null) return;
        var known = (OnLibrary ? _block.Fields : Workspace.Fields).Select(f => f.Key).ToHashSet();
        var unknown = _file == Core.Template.FileName ? new() : Placeholders.KeysIn(Editor.Text).Where(k => !known.Contains(k)).ToList();
        Note(unknown.Count == 0 ? string.Empty
            : $"{string.Join(", ", unknown.Select(k => $"__{k}__"))}: {(unknown.Count == 1 ? "non è un campo previsto e resterà scritto" : "non sono campi previsti e resteranno scritti")} così nella pagina.");
    }

    private void Note(string text)
    {
        NoteText.Text = text;
        NoteBar.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Revert_Click(object sender, RoutedEventArgs e)
    {
        // Through the document, so that Ctrl+Z brings the changes back.
        Editor.Document.Text = _saved;
        Commit();
        Editor.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (OnLibrary) { SaveToTemplate(); return; }
        if (_block != null && MessageBox.Show(Window.GetWindow(this)!, $"Salvare questa modifica nel modello \"{_block.Name}\"?\n\nVarrà per tutti i prossimi progetti. Quelli già creati non cambiano.",
                "Salva nel modello", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) SaveToTemplate();
    }

    public bool SaveToTemplate()
    {
        if (_block == null || _file == null || Editor.Text == _saved) return true;
        _typing.Stop();
        try
        {
            _block.WriteSource(_file, Editor.Text);
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            Log.Write("Codice non salvato", ex);
            Note("Non salvato: " + (ex is ForgeException ? ex.Message : "il file non è scrivibile."));
            return false;
        }
        _saved = Editor.Text;
        if (!OnLibrary) Workspace.SetEdit(_block.Id, _file, null);
        Workspace.Reload();
        ShowState();
        return true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) { Commit(); CloseRequested?.Invoke(); }

    /// <summary>Shows the variable parts, and keeps the language colours readable on dark backgrounds.</summary>
    private class MarkerColorizer : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (Skin.Dark)
                ChangeLinePart(line.Offset, line.EndOffset, element =>
                {
                    if (element.TextRunProperties.ForegroundBrush is not SolidColorBrush { Color: var c }) return;
                    if (c.R * .299 + c.G * .587 + c.B * .114 >= 140) return;
                    byte Lift(byte x) => (byte)(x + (255 - x) * .58);
                    var brush = new SolidColorBrush(Color.FromRgb(Lift(c.R), Lift(c.G), Lift(c.B)));
                    brush.Freeze();
                    element.TextRunProperties.SetForegroundBrush(brush);
                });
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(CurrentContext.Document.GetText(line), "__[A-Z][A-Z0-9_]*?(?::[a-z]+)?__"))
                ChangeLinePart(line.Offset + match.Index, line.Offset + match.Index + match.Length, element =>
                {
                    element.TextRunProperties.SetForegroundBrush((Brush)Application.Current.Resources["color-link"]);
                    element.TextRunProperties.SetBackgroundBrush((Brush)Application.Current.Resources["color-selected"]);
                });
        }
    }
}
