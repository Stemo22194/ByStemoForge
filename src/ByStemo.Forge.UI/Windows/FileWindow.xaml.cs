using System.IO;
using System.Windows;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Asks the name of a new file of a template, or another name for one it has.</summary>
public partial class FileWindow : Window
{
    private readonly TemplateEditor _editor;
    private readonly string? _file;

    /// <summary>The file created or renamed.</summary>
    public string? Result { get; private set; }

    public FileWindow(TemplateEditor editor, string? file = null)
    {
        InitializeComponent();
        Ui.TintCaption(this);
        (_editor, _file) = (editor, file);
        Title = HeadText.Text = file == null ? "Nuovo file" : "Rinomina il file";
        ConfirmButton.Content = file == null ? "Aggiungi" : "Rinomina";
        PathBox.Text = file == null ? string.Empty : TemplateEditor.InProject(file);
        if (file != null) PathNote.Text = "Se altri file lo richiamano, correggi l'indirizzo anche lì.";
        JointPanel.Visibility = file == null && !editor.Template.IsBase ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            PathBox.Focus();
            // The name alone, without folder and extension, is what usually changes.
            var start = PathBox.Text.LastIndexOf('/') + 1;
            PathBox.Select(start, Math.Max(0, (PathBox.Text.LastIndexOf('.') is var dot && dot > start ? dot : PathBox.Text.Length) - start));
        };
    }

    private void Place_Checked(object sender, RoutedEventArgs e) { if (JointInput != null) JointInput.Visibility = JointChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Result = _file != null ? _editor.Rename(_file, PathBox.Text) : _editor.Add(PathBox.Text, JointChoice.IsChecked == true ? JointBox.Text : null);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            Log.Write("File del modello non cambiato", ex);
            ErrorText.Text = ex is ForgeException ? ex.Message : "Il file non è scrivibile. Forse è aperto in un altro programma.";
        }
    }
}
