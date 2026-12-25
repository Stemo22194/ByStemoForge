using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Links a template to services and features, with the names used by Scope.</summary>
public partial class ScopeNamesWindow : Window
{
    private readonly List<(FrameworkElement Title, List<CheckBox> Boxes)> _groups = new();

    public List<string> Names => _groups.SelectMany(g => g.Boxes).Where(b => b.IsChecked == true).Select(b => (string)b.Content).ToList();

    public ScopeNamesWindow(IReadOnlyList<string> chosen)
    {
        InitializeComponent();
        Ui.TintCaption(this);
        IReadOnlyList<string> services = Array.Empty<string>(), features = Array.Empty<string>();
        try
        {
            (services, features) = ScopeArchive.Names(ScopeData.Archive);
        }
        catch (ForgeException ex)
        {
            Log.Write("Catalogo di Scope non letto", ex);
            ErrorText.Text = ex.Message;
        }
        Group("Servizi", services, chosen);
        Group("Funzionalità", features, chosen);
        // Names no longer in Scope stay until they are removed on purpose.
        Group("Altri collegamenti", chosen.Where(n => !services.Concat(features).Contains(n, StringComparer.OrdinalIgnoreCase)).ToList(), chosen);
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void Group(string title, IReadOnlyList<string> names, IReadOnlyList<string> chosen)
    {
        if (names.Count == 0) return;
        var label = Ui.Label(title, "Strong", new Thickness(0, Options.Children.Count == 0 ? 0 : 12, 0, 8));
        Options.Children.Add(label);
        var boxes = names.Select(n => new CheckBox { Content = n, IsChecked = chosen.Contains(n, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 0, 9) }).ToList();
        foreach (var box in boxes) Options.Children.Add(box);
        _groups.Add((label, boxes));
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        var words = SearchBox.Text.Trim();
        foreach (var (title, boxes) in _groups)
        {
            foreach (var box in boxes)
                box.Visibility = ((string)box.Content).Contains(words, StringComparison.CurrentCultureIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
            title.Visibility = boxes.Any(b => b.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
