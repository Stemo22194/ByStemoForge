using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ByStemo.Forge.Core;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Windows;

public record ProjectRow(string Name, string Folder, DateTime When)
{
    public string Date => When.ToString("dd/MM/yyyy");
}

/// <summary>The projects found where Forge creates them, or any other folder.</summary>
public partial class ProjectsWindow : Window
{
    public string? Folder { get; private set; }

    public ProjectsWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        PlaceText.Text = "Progetti in " + Workspace.Settings.Projects;
        var rows = new List<ProjectRow>();
        try
        {
            if (Directory.Exists(Workspace.Settings.Projects))
                rows = Directory.GetDirectories(Workspace.Settings.Projects)
                    .Select(d => (Folder: d, Card: new FileInfo(Path.Combine(d, ProjectRecord.FileName)))).Where(x => x.Card.Exists)
                    .Select(x => new ProjectRow(Path.GetFileName(x.Folder), x.Folder, x.Card.LastWriteTime)).OrderByDescending(r => r.When).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Elenco dei progetti non leggibile", ex);
        }
        List.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => OpenButton.IsEnabled = List.SelectedItem != null;
    private void List_DoubleClick(object sender, MouseButtonEventArgs e) { if (Ui.Above<ListBoxItem>(e.OriginalSource) != null) Choose((List.SelectedItem as ProjectRow)?.Folder); }
    private void Open_Click(object sender, RoutedEventArgs e) => Choose((List.SelectedItem as ProjectRow)?.Folder);

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Cartella del progetto" };
        if (dialog.ShowDialog(this) == true) Choose(dialog.FolderName);
    }

    private void Choose(string? folder)
    {
        if (folder == null) return;
        Folder = folder;
        DialogResult = true;
    }
}
