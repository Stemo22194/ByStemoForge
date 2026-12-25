using System.IO;
using System.Windows;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Shows what would change in an opened project, then changes it.</summary>
public partial class UpdateWindow : Window
{
    private readonly OpenedProject _project = Workspace.Opened!;
    private string? _copies;

    public UpdateWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        PathText.Text = _project.Folder;
        try
        {
            var plan = _project.Plan(Workspace.Modules, Workspace.Draft.Values, Workspace.Draft.Edits);
            if (Workspace.Modules.Count > 0) Section("Moduli da aggiungere", Workspace.Modules.Select(m => m.Name));
            Section("File modificati", plan.Changed.Select(f => f.Path).Append(ProjectRecord.FileName)
                .Concat(File.Exists(Path.Combine(_project.Folder, ProjectRecord.StepsName)) ? new[] { ProjectRecord.StepsName } : Array.Empty<string>()));
            if (plan.Added.Count > 0) Section("File nuovi", plan.Added.Select(f => f.Path));
            PlanPanel.Children.Add(Ui.Label("Il resto del progetto non cambia. Prima di scrivere, Forge conserva una copia dei file modificati.", "Muted", new Thickness(0, 4, 0, 0)));
        }
        catch (ForgeException ex)
        {
            Fail(ex);
            UpdateButton.IsEnabled = false;
        }
    }

    private void Section(string title, IEnumerable<string> lines)
    {
        PlanPanel.Children.Add(Ui.Label(title, "Strong", new Thickness(0, 0, 0, 4)));
        var all = lines.ToList();
        foreach (var line in all.Take(12)) PlanPanel.Children.Add(Ui.Label(line, null, new Thickness(0, 0, 0, 2)));
        if (all.Count > 12) PlanPanel.Children.Add(Ui.Label($"e altri {all.Count - 12}", "Muted"));
        ((FrameworkElement)PlanPanel.Children[^1]).Margin = new Thickness(0, 0, 0, 12);
    }

    private void Fail(Exception ex)
    {
        Log.Write("Progetto non aggiornato", ex);
        ErrorText.Text = ex is ForgeException ? ex.Message : "Non è stato possibile aggiornare il progetto.";
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_copies != null) { DialogResult = true; return; }
        ErrorText.Text = string.Empty;
        UpdateButton.IsEnabled = CancelButton.IsEnabled = false;
        try
        {
            var modules = Workspace.Modules;
            var values = new Dictionary<string, string>(Workspace.Draft.Values);
            var done = new HashSet<string>(Workspace.Draft.Done);
            var edits = Workspace.Draft.Edits.Copy();
            _copies = await Task.Run(() => _project.Update(Path.Combine(AppPaths.Data, "copie"), modules, values, done, edits));
        }
        catch (Exception ex)
        {
            Fail(ex);
            UpdateButton.IsEnabled = CancelButton.IsEnabled = true;
            return;
        }
        // Now the additions belong to the project.
        Workspace.Draft.Modules.Clear();
        Workspace.Draft.Edits.Clear();
        TitleText.Text = Title = "Progetto aggiornato";
        PlanPanel.Children.Clear();
        PlanPanel.Children.Add(Ui.Label("I file di prima sono conservati in:"));
        PlanPanel.Children.Add(Ui.Label(_copies, "Muted", new Thickness(0, 4, 0, 0)));
        CancelButton.Visibility = Visibility.Collapsed;
        CopiesButton.Visibility = Visibility.Visible;
        UpdateButton.Content = "Chiudi";
        UpdateButton.IsEnabled = true;
    }

    private void Copies_Click(object sender, RoutedEventArgs e) => Ui.OpenFolder(_copies!);

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_copies == null && !CancelButton.IsEnabled) e.Cancel = true; // Still writing.
        else if (_copies != null && DialogResult != true) DialogResult = true;
    }
}
