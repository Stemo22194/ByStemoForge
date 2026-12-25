using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Windows;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        LibraryBox.Text = Workspace.Settings.Library;
        ProjectsBox.Text = Workspace.Settings.Projects;
        VersionText.Text = "Forge " + typeof(App).Assembly.GetName().Version?.ToString(3);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var box = (string)((Button)sender).Tag == "library" ? LibraryBox : ProjectsBox;
        var dialog = new OpenFolderDialog { Title = "Scegli la cartella", InitialDirectory = Directory.Exists(box.Text) ? box.Text : string.Empty };
        if (dialog.ShowDialog(this) == true) box.Text = dialog.FolderName;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string library = LibraryBox.Text.Trim(), projects = ProjectsBox.Text.Trim();
        if (!Path.IsPathFullyQualified(library) || !Path.IsPathFullyQualified(projects) || Path.GetDirectoryName(library) == null)
        {
            ErrorText.Text = "Scrivi percorsi completi, come C:\\Progetti.";
            return;
        }
        try
        {
            Workspace.UseLibrary(library);
            Workspace.Settings.Projects = projects;
            Workspace.Settings.Save();
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Write("Libreria non cambiata", ex);
            ErrorText.Text = "La cartella della libreria non è utilizzabile. Scegline un'altra.";
        }
    }
}
