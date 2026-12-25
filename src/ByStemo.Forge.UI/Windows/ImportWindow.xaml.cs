using System.IO;
using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;
using Microsoft.VisualBasic.FileIO;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Shows what an archive contains and asks what to do where the library already has that template.</summary>
public partial class ImportWindow : Window
{
    private const string Take = "Importa", Skip = "Non importare", Keep = "Tieni il tuo", Swap = "Sostituisci il tuo", Both = "Tieni entrambi";

    private readonly TemplateArchive _archive;
    private readonly List<(ArrivedTemplate Item, ComboBox Box)> _rows = new();

    /// <summary>The templates that entered the library.</summary>
    public List<string> Imported { get; } = new();

    public ImportWindow(TemplateArchive archive)
    {
        InitializeComponent();
        Ui.TintCaption(this);
        _archive = archive;
        foreach (var item in archive.Templates) Row(item);
        if (archive.Problems.Count > 0)
        {
            Rows.Children.Add(Ui.Label("Non utilizzabili", "Strong", new Thickness(0, 8, 0, 4)));
            foreach (var problem in archive.Problems) Rows.Children.Add(Ui.Label(problem, "Muted", new Thickness(0, 0, 0, 4)));
        }
        Count();
    }

    private void Row(ArrivedTemplate item)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = new GridLength(176) });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(Ui.Label(item.Template.Name, "Strong"));
        text.Children.Add(Ui.Label((item.Template.IsBase ? "Base. " : "Modulo. ") + item.Arrival switch
        {
            Arrival.New => "Nuovo.", Arrival.Same => "Già nella libreria, identico.",
            _ when item.Existing!.Version == item.Template.Version => $"Nella libreria ce n'è uno diverso, con lo stesso numero di versione.",
            _ => $"Nella libreria ce n'è uno diverso: il tuo è alla versione {item.Existing.Version}, questo alla {item.Template.Version}."
        }, "Muted"));
        row.Children.Add(text);
        if (item.Arrival != Arrival.Same)
        {
            var box = new ComboBox { ItemsSource = item.Arrival == Arrival.New ? new[] { Take, Skip } : new[] { Keep, Swap, Both }, SelectedIndex = 0, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(box, item.Template.Name);
            box.SelectionChanged += (_, _) => Count();
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            _rows.Add((item, box));
        }
        Rows.Children.Add(row);
    }

    private void Count() => ImportButton.IsEnabled = _rows.Any(r => r.Box.SelectedItem is Take or Swap or Both);

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        foreach (var row in _rows.Where(r => r.Box.SelectedItem is Take or Swap or Both).ToList())
            try
            {
                Imported.Add(row.Box.SelectedItem is Swap ? _archive.Replace(row.Item, Discard) : _archive.Add(row.Item));
                // Not a second time, if another one stops the import and the user tries again.
                _rows.Remove(row);
                row.Box.IsEnabled = false;
            }
            catch (ForgeException ex)
            {
                Log.Write($"Modello non importato: {row.Item.Template.Id}", ex);
                ErrorText.Text = $"{row.Item.Template.Name}: {char.ToLower(ex.Message[0])}{ex.Message[1..]}";
                return;
            }
        DialogResult = true;
    }

    private static void Discard(string folder)
    {
        try { FileSystem.DeleteDirectory(folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException); }
        catch (OperationCanceledException ex) { throw new IOException("Cestino non disponibile", ex); }
    }
}
