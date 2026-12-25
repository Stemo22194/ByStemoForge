using System.IO;
using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Windows;

public partial class ExportTemplatesWindow : Window
{
    private List<CheckBox> Boxes => Options.Children.OfType<CheckBox>().ToList();

    public ExportTemplatesWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        foreach (var template in Workspace.Library.Templates.OrderByDescending(t => t.IsBase).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var box = new CheckBox { Content = template.Name + (template.IsBase ? ", base" : ""), Tag = template, IsChecked = true, Margin = new Thickness(0, 0, 0, 9) };
            box.Click += (_, _) => Count();
            Options.Children.Add(box);
        }
        Count();
    }

    private void Count()
    {
        var chosen = Boxes.Count(b => b.IsChecked == true);
        AllBox.IsChecked = chosen == Boxes.Count;
        ExportButton.IsEnabled = chosen > 0;
    }

    private void All_Click(object sender, RoutedEventArgs e)
    {
        var all = AllBox.IsChecked == true;
        foreach (var box in Boxes) box.IsChecked = all;
        Count();
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var templates = Boxes.Where(b => b.IsChecked == true).Select(b => (Template)b.Tag).ToList();
        var dialog = new SaveFileDialog
        {
            Title = "Dove salvare i modelli", Filter = "Archivio ZIP|*.zip", InitialDirectory = Directory.Exists(Workspace.Settings.Exports) ? Workspace.Settings.Exports : AppPaths.Documents,
            FileName = templates.Count == 1 ? $"modello-{templates[0].Id}.zip" : $"modelli-forge-{DateTime.Today:yyyy-MM-dd}.zip"
        };
        if (dialog.ShowDialog(this) != true) return;
        IsEnabled = false;
        try
        {
            await Task.Run(() => TemplateArchive.Export(dialog.FileName, templates));
            Ui.ShowInFolder(dialog.FileName);
            DialogResult = true;
        }
        catch (ForgeException ex)
        {
            Log.Write("Modelli non esportati", ex);
            ErrorText.Text = ex.Message;
            IsEnabled = true;
        }
    }
}
