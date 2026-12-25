using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Takes the project out of Forge, in the form that is needed. What is on the page is what is exported.</summary>
public partial class ExportWindow : Window
{
    private enum Form { Site, Page, Block, Picture, Steps }

    private const string AsZip = "Archivio ZIP", AsFolder = "Cartella", Computer = "Come su computer", Phone = "Come su telefono";

    private readonly Template _base = Workspace.Base!;
    private readonly List<Template> _modules = Workspace.Modules;
    private readonly Dictionary<string, string> _values = new(Workspace.Draft.Values);
    private readonly SourceEdits _edits = Workspace.Draft.Edits.Copy();
    private readonly string _name, _file;
    private Form _form;
    private string _saved = string.Empty;
    private bool _busy;

    /// <summary>The user prefers to complete the data first.</summary>
    public bool WantsData { get; private set; }

    public ExportWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        var name = _values.GetValueOrDefault("NOME_CLIENTE")?.Trim();
        _name = Workspace.Opened?.Base.Name ?? (string.IsNullOrEmpty(name) ? "Progetto senza nome" : name);
        _file = Placeholders.Slug(_name) is { Length: > 0 } slug && slug != "progetto-senza-nome" ? slug : "progetto";
        ContentText.Text = _name + (Workspace.Opened != null && _modules.Count > 0 ? ". Comprende i moduli che stai aggiungendo, anche se non hai ancora aggiornato il progetto." : "");

        if (_base.IsHtml)
        {
            Choice(Form.Site, "Sito pronto da pubblicare", "Solo i file del sito, senza quelli di servizio di Forge.");
            Choice(Form.Page, "Pagina in un unico file", "Stili, immagini e script dentro un solo file HTML, comodo da inviare.");
        }
        else Choice(Form.Site, "Codice del progetto", "Tutti i file, senza quelli di servizio di Forge.");
        if (_modules.Count > 0) Choice(Form.Block, "Un solo blocco", "Il codice di un modulo con i suoi file, da usare in un altro lavoro.");
        if (_base.IsHtml) Choice(Form.Picture, "Immagine della pagina", "La pagina intera in PNG, da mostrare al cliente.");
        Choice(Form.Steps, "Elenco delle cose da fare", "Un file di testo con ciò che manca e ciò che è già fatto.");
        ((RadioButton)Choices.Children[0]).IsChecked = true;
        Closing += (_, e) => e.Cancel = _busy;
        Closed += (_, _) => Camera.Close();
    }

    private void Choice(Form form, string title, string description)
    {
        var text = new StackPanel();
        text.Children.Add(Ui.Label(title, "Strong"));
        text.Children.Add(Ui.Label(description, "Muted"));
        var button = new RadioButton { Style = Ui.Style("Segment"), GroupName = "Form", Content = text, Tag = form, Margin = new Thickness(0, 0, 0, 2), Padding = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        System.Windows.Automation.AutomationProperties.SetHelpText(button, description);
        button.Checked += (_, _) => Show(form);
        Choices.Children.Add(button);
    }

    private void Show(Form form)
    {
        _form = form;
        FormatBox.SelectionChanged -= Format_Changed;
        ErrorText.Text = string.Empty;
        FormatRow.Visibility = form is Form.Page or Form.Steps ? Visibility.Collapsed : Visibility.Visible;
        FormatLabel.Text = form == Form.Block ? "Blocco" : "Formato";
        System.Windows.Automation.AutomationProperties.SetName(FormatBox, FormatLabel.Text);
        FormatBox.ItemsSource = form switch { Form.Block => _modules.Select(m => m.Name).ToArray(), Form.Picture => new[] { Computer, Phone }, _ => new[] { AsZip, AsFolder } };
        FormatBox.SelectedIndex = 0;
        FormatBox.SelectionChanged += Format_Changed;
        ShowNote(form);
    }

    private void Format_Changed(object sender, SelectionChangedEventArgs e) => ShowNote(_form);

    private void ShowNote(Form form)
    {
        var missing = Workspace.Missing;
        var left = Workspace.Steps.Count(s => !Workspace.Draft.Done.Contains(s.Text));
        // Examples must not reach a client as if they were true, nor a site go out with a hole nobody noticed.
        IEnumerable<TemplateField> asked = form == Form.Block && _modules.Count > 0 ? _modules[Math.Max(0, FormatBox.SelectedIndex)].Fields : Workspace.Fields;
        var empty = asked.Where(f => !f.IsPicture && (f.Resolve(_values.GetValueOrDefault(f.Key)).Length == 0 || f.Problem(_values.GetValueOrDefault(f.Key)) != null)).Select(f => Lower(f.Label)).ToList();
        NoteText.Text = form switch
        {
            Form.Site or Form.Page when missing.Count > 0 => $"Prima vanno completati: {string.Join(", ", missing.Select(f => Lower(f.Label)))}.",
            Form.Site or Form.Page => string.Join(" ", new[]
            {
                empty.Count == 0 ? "" : $"Restano vuoti: {string.Join(", ", empty)}.",
                left == 0 ? "" : left == 1 ? "Resta una cosa da fare a mano: la trovi in \"Da fare\"." : $"Restano {left} cose da fare a mano: le trovi in \"Da fare\"."
            }.Where(t => t.Length > 0)),
            Form.Block or Form.Picture when empty.Count > 0 => $"Attenzione, sono dati di esempio e non del cliente: {string.Join(", ", empty)}.",
            _ => string.Empty
        };
        NoteText.Visibility = NoteText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.Content = NeedsData ? "Completa i dati" : "Scegli dove salvare";
    }

    // Only the first letter: names such as Google keep their own.
    private static string Lower(string label) => label.Length == 0 ? label : char.ToLower(label[0]) + label[1..];

    private bool NeedsData => _form is Form.Site or Form.Page && Workspace.Missing.Count > 0;

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (NeedsData)
        {
            WantsData = true;
            Close();
            return;
        }
        ErrorText.Text = string.Empty;
        var (form, format, index) = (_form, FormatBox.SelectedItem as string, FormatBox.SelectedIndex);
        var folder = form == Form.Site && format == AsFolder;
        if ((folder ? AskFolder() : AskFile(form, index)) is not { } target) return;

        _busy = true;
        Ask.IsEnabled = false;
        try
        {
            var note = await Task.Run(() => form switch
            {
                Form.Site => SaveSite(target, folder),
                Form.Page => SavePage(target),
                Form.Block => SaveBlock(target, _modules[index]),
                Form.Steps => null,
                _ => string.Empty
            });
            if (form == Form.Steps)
            {
                var text = Exporter.Steps(_name, Workspace.Steps, Workspace.Draft.Done, DateOnly.FromDateTime(DateTime.Today));
                ForgeFiles.Replace(target, s => s.Write(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()));
            }
            if (form == Form.Picture)
            {
                var composition = await Task.Run(() => Compose(examples: true));
                var picture = await Camera.CaptureAsync(composition, _modules.Prepend(_base), format == Phone ? 390 : 1280);
                ForgeFiles.Replace(target, s => s.Write(picture));
            }
            _saved = target;
            PathText.Text = target;
            ResultText.Text = note ?? string.Empty;
            ResultText.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
            if (Path.GetDirectoryName(target) is { } parent && parent != Workspace.Settings.Exports)
            {
                Workspace.Settings.Exports = parent;
                Workspace.Settings.Save();
            }
            (Ask.Visibility, Done.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            CloseButton.Focus();
        }
        catch (Exception ex)
        {
            Log.Write("Esportazione non riuscita", ex);
            ErrorText.Text = ex is ForgeException ? ex.Message : "Non è stato possibile esportare. Riprova.";
        }
        finally
        {
            _busy = false;
            Ask.IsEnabled = true;
        }
    }

    private Composition Compose(bool examples = false)
        => Composer.Compose(_base, _modules, examples ? Exporter.WithExamples(Composer.Fields(_modules.Prepend(_base)), _values) : _values, edits: _edits);

    private string SaveSite(string target, bool folder)
    {
        var composition = Compose();
        var files = Exporter.Site(composition);
        if (files.Count == 0) throw new ForgeException("Il progetto non contiene file da esportare.");
        if (folder) ForgeFiles.CreateFolder(target, files); else Exporter.Zip(target, files);
        var aside = Exporter.Aside(composition);
        return Ui.Count(files.Count, "file.", "file.") + (aside.Count == 0 ? "" : $" Restano fuori le parti da inserire a mano: {string.Join(", ", aside)}.");
    }

    private string SavePage(string target)
    {
        var page = Exporter.Page(Compose());
        ForgeFiles.Replace(target, s => s.Write(page.Content));
        var size = page.Content.Length;
        var text = size < 1_000_000 ? $"{Math.Max(1, size / 1000)} KB." : $"{size / 1_000_000.0:0.0} MB.";
        if (size > 10_000_000) text += " È pesante per un messaggio di posta: valuta di usare immagini più leggere.";
        return text + (page.Left.Count == 0 ? "" : $" Non sono nel file, perché la pagina non li contiene direttamente: {string.Join(", ", page.Left)}.");
    }

    private string SaveBlock(string target, Template module)
    {
        var files = Exporter.Block(Compose(examples: true), module);
        Exporter.Zip(target, files);
        return "In LEGGIMI.txt trovi dove va ogni file." + (module.IsHtml ? " Per vedere il blocco, estrai l'archivio e apri prova.html." : "");
    }

    // ---- Where

    private static string Start()
    {
        var folder = Workspace.Settings.Exports;
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return AppPaths.Documents; }
        return folder;
    }

    private string? AskFile(Form form, int index)
    {
        var (name, filter) = form switch
        {
            Form.Page => (_file + ".html", "Pagina HTML|*.html"),
            Form.Block => ($"{_file}-{_modules[index].Id}.zip", "Archivio ZIP|*.zip"),
            Form.Picture => ($"{_file}-{(index == 1 ? "telefono" : "computer")}.png", "Immagine PNG|*.png"),
            Form.Steps => (_file + "-da-fare.txt", "Testo|*.txt"),
            _ => (_file + ".zip", "Archivio ZIP|*.zip")
        };
        var dialog = new SaveFileDialog { Title = "Dove salvare", FileName = name, Filter = filter, InitialDirectory = Start() };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? AskFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Scegli dove creare la cartella del sito", InitialDirectory = Start() };
        if (dialog.ShowDialog(this) != true) return null;
        var path = Path.Combine(dialog.FolderName, _file);
        for (var n = 2; File.Exists(path) || Directory.Exists(path); n++) path = Path.Combine(dialog.FolderName, $"{_file}-{n}");
        return path;
    }

    private void Again_Click(object sender, RoutedEventArgs e) => (Ask.Visibility, Done.Visibility) = (Visibility.Visible, Visibility.Collapsed);
    private void Show_Click(object sender, RoutedEventArgs e) => Ui.ShowInFolder(_saved);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
