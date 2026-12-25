using System.IO;
using System.Windows;
using System.Windows.Input;
using ByStemo.Forge.Core;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Windows;

public partial class CreateWindow : Window
{
    private string? _created;

    public CreateWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        var changed = Workspace.Chosen.Count(t => Workspace.Draft.Edits.ContainsKey(t.Id));
        ContentText.Text = string.Join(", ", Workspace.Chosen.Select(t => t.Name)) + (changed == 0 ? "" : changed == 1 ? ". Un blocco ha il codice modificato." : $". {changed} blocchi hanno il codice modificato.");
        var name = Placeholders.Slug(Workspace.Draft.Values.GetValueOrDefault("NOME_CLIENTE") ?? string.Empty);
        FolderBox.Text = Path.Combine(Workspace.Settings.Projects, name.Length == 0 ? "nuovo-progetto" : name);
        var empty = Workspace.Fields.Where(f => !f.IsPicture && f.Resolve(Workspace.Draft.Values.GetValueOrDefault(f.Key)).Length == 0).Select(f => f.Label).ToList();
        EmptyText.Text = empty.Count == 0 ? string.Empty : $"Restano vuoti: {string.Join(", ", empty)}. Nell'anteprima vedi un esempio, nel progetto non ci sarà nulla.";
        EmptyText.Visibility = empty.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Dove creare il progetto" };
        if (dialog.ShowDialog(this) != true) return;
        var name = Path.GetFileName(FolderBox.Text.TrimEnd('\\', '/'));
        FolderBox.Text = Path.Combine(dialog.FolderName, name.Length == 0 ? "nuovo-progetto" : name);
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        CreateButton.IsEnabled = false;
        try
        {
            var (folder, template, modules) = (FolderBox.Text, Workspace.Base!, Workspace.Modules);
            var values = new Dictionary<string, string>(Workspace.Draft.Values);
            var done = new HashSet<string>(Workspace.Draft.Done);
            var edits = Workspace.Draft.Edits.Copy();
            var extra = Workspace.ExtraSteps;
            _created = await Task.Run(() => ProjectWriter.Create(folder, template, modules, values, done, edits, extra));
        }
        catch (Exception ex)
        {
            Log.Write("Progetto non creato", ex);
            ErrorText.Text = ex is ForgeException ? ex.Message : "Non è stato possibile creare il progetto. Riprova.";
            CreateButton.IsEnabled = true;
            return;
        }
        // The next project starts from the same place.
        if (Path.GetDirectoryName(_created) is { } parent && parent != Workspace.Settings.Projects)
        {
            Workspace.Settings.Projects = parent;
            Workspace.Settings.Save();
        }
        Title = "Progetto creato";
        PathText.Text = _created;
        var steps = Composer.Compose(Workspace.Base!, Workspace.Modules, Workspace.Draft.Values, edits: Workspace.Draft.Edits).Steps.Concat(Workspace.ExtraSteps).Where(s => !Workspace.Draft.Done.Contains(s.Text)).ToList();
        StepsPanel.Children.Add(Ui.Label(steps.Count == 0 ? "Non resta niente da fare a mano." : "Da completare a mano", "Strong", new Thickness(0, 0, 0, 8)));
        for (var i = 0; i < steps.Count; i++)
            StepsPanel.Children.Add(Ui.Label($"{i + 1}. {steps[i].Text}", null, new Thickness(0, 0, 0, 6)));
        if (steps.Count > 0) StepsPanel.Children.Add(Ui.Label("Trovi l'elenco anche nel progetto, in DA-FARE.md.", "Muted", new Thickness(0, 6, 0, 0)));
        Ask.Visibility = Visibility.Collapsed;
        Done.Visibility = Visibility.Visible;
        CloseButton.Focus();
    }

    private void Open_Click(object sender, RoutedEventArgs e) => Ui.OpenFolder(_created!);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        (Owner as MainWindow)?.Project.StartAgain();
        Close();
    }
}
