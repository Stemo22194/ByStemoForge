using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ByStemo.Forge.Core;
using ICSharpCode.AvalonEdit.Document;

namespace ByStemo.Forge.UI.Views;

/// <summary>
/// Edits the source of the blocks of a project. The changes belong to that project and are applied while writing.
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

    public CodePanel()
    {
        InitializeComponent();
        Editor.TextChanged += (_, _) => { if (!_loading) { _typing.Stop(); _typing.Start(); ShowState(); } };
        _typing.Tick += (_, _) => Commit();
        Skin.Changed += ShowState;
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
            Commit();
        };
    }

    public void OpenProject(IReadOnlyList<Core.Template> blocks, string? selected)
    {
        Commit();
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

    private void ShowBlock(Core.Template? block)
    {
        var same = _block?.Id == block?.Id;
        _block = block;
        _loading = true;
        // The card describes every project made from the template, so it is edited only in the library.
        var files = block?.SourceFiles() ?? new();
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
                text = Workspace.Draft.Edits.Find(_block.Id, _file!) ?? _saved;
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
        Editor.ColorAs(_file);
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
        Commit();
        ShowFile();
    }

    /// <summary>Hands what is written to the project.</summary>
    public void Commit()
    {
        _typing.Stop();
        if (_block == null || _file == null || Editor.IsReadOnly) return;
        Workspace.SetEdit(_block.Id, _file, Editor.Text == _saved ? null : Editor.Text);
        ShowState();
    }

    private void ShowState()
    {
        var changed = _block != null && _file != null && Editor.Text != _saved;
        SaveButton.IsEnabled = RevertButton.IsEnabled = changed;
        StateText.Text = changed ? "Solo in questo progetto" : "Codice del modello";
        StateText.SetResourceReference(TextBlock.ForegroundProperty, changed ? "color-link" : "color-text-muted");

        if (_block == null) return;
        var known = Workspace.Fields.Select(f => f.Key).ToHashSet();
        var unknown = Placeholders.KeysIn(Editor.Text).Where(k => !known.Contains(k)).ToList();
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
        if (_block != null && MessageBox.Show(Window.GetWindow(this)!, $"Salvare questa modifica nel modello \"{_block.Name}\"?\n\nVarrà per tutti i prossimi progetti. Quelli già creati non cambiano.",
                "Salva nel modello", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) SaveToTemplate();
    }

    private void SaveToTemplate()
    {
        if (_block == null || _file == null || Editor.Text == _saved) return;
        _typing.Stop();
        try
        {
            _block.WriteSource(_file, Editor.Text);
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            Log.Write("Codice non salvato", ex);
            Note("Non salvato: " + (ex is ForgeException ? ex.Message : "il file non è scrivibile."));
            return;
        }
        _saved = Editor.Text;
        Workspace.SetEdit(_block.Id, _file, null);
        Workspace.Reload();
        ShowState();
    }

    private void Close_Click(object sender, RoutedEventArgs e) { Commit(); CloseRequested?.Invoke(); }
}
