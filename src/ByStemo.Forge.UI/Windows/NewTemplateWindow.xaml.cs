using System.IO;
using System.Windows;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Starts a template from an empty structure that already works.</summary>
public partial class NewTemplateWindow : Window
{
    /// <summary>The template just created, ready to be written.</summary>
    public TemplateEditor? Created { get; private set; }

    public NewTemplateWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        ShowNote();
        Loaded += (_, _) => NameBox.Focus();
    }

    private bool IsBase => KindBox.SelectedIndex == 0;

    private void Kind_Changed(object sender, RoutedEventArgs e) => ShowNote();
    private void Technology_Changed(object sender, RoutedEventArgs e) => ShowNote();

    private void ShowNote()
    {
        if (KindNote == null) return;
        var html = TechnologyBox.Text.Trim().Equals("html", StringComparison.OrdinalIgnoreCase);
        KindNote.Text = (IsBase ? "Un progetto completo da cui partire." : "Un pezzo da aggiungere a una base.") + " " + (!html ? "Parte vuoto: aggiungi tu i file."
            : IsBase ? "Parte da una pagina con i colori variabili e i punti in cui entrano i moduli." : "Parte da una sezione con un titolo e un testo variabile.");
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Workspace.Settings.Library);
            Created = TemplateEditor.Create(Workspace.Settings.Library, NameBox.Text, DescriptionBox.Text, IsBase ? Core.Template.BaseKind : Core.Template.ModuleKind, TechnologyBox.Text);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ForgeException or IOException or UnauthorizedAccessException)
        {
            Log.Write("Modello non creato", ex);
            ErrorText.Text = ex is ForgeException ? ex.Message : "La libreria non è scrivibile.";
        }
    }
}
