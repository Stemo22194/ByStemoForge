using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Chooses a consultation of Scope and the templates that answer to it.</summary>
public partial class ScopeWindow : Window
{
    private List<Consultation> _all = new();
    private readonly List<(CheckBox Box, Template Template)> _modules = new();
    private readonly StackPanel _uncovered = new();
    private bool _loading;

    public Consultation? Chosen { get; private set; }
    public Template? Base { get; private set; }
    public IReadOnlyList<Template> Modules { get; private set; } = Array.Empty<Template>();

    public ScopeWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        BaseBox.ItemsSource = Workspace.Library.Templates.Where(t => t.IsBase).ToList();
        Loaded += async (_, _) =>
        {
            try
            {
                _all = await Task.Run(() => ScopeArchive.Read(ScopeData.Archive));
                Fill("In Scope non ci sono ancora consulenze.");
                SearchBox.Focus();
            }
            catch (Exception ex)
            {
                Log.Write("Archivio di Scope non letto", ex);
                Fill(ex is ForgeException ? ex.Message : "L'archivio di ByStemo Scope non è leggibile.");
                SearchBox.IsEnabled = false;
            }
        };
    }

    private void Fill(string whenEmpty)
    {
        var words = SearchBox.Text.Trim();
        var found = _all.Where(c => $"{c.Title} {c.Client}".Contains(words, StringComparison.CurrentCultureIgnoreCase)).ToList();
        List.ItemsSource = found;
        EmptyText.Text = _all.Count == 0 ? whenEmpty : "Nessuna consulenza corrisponde.";
        EmptyText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        List.SelectedItem = found.FirstOrDefault(c => c.Id == Chosen?.Id) ?? found.FirstOrDefault();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) Fill(string.Empty); }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Chosen = List.SelectedItem as Consultation;
        Details.Visibility = Chosen != null ? Visibility.Visible : Visibility.Collapsed;
        ReplaceText.Visibility = Chosen != null && Workspace.HasNewProject ? Visibility.Visible : Visibility.Collapsed;
        StartButton.IsEnabled = false;
        if (Chosen == null) return;
        TitleText.Text = Chosen.Title;
        InfoText.Text = string.Join(", ", new[] { Chosen.Client, Chosen.Type, Chosen.Status }.Where(t => t.Length > 0));
        _loading = true;
        var best = ScopeMatch.BestBase(Chosen, Workspace.Library.Templates);
        BaseBox.SelectedItem = best;
        BaseNote.Text = best != null ? string.Empty
            : $"Nessuna base della libreria è collegata a \"{Chosen.Type}\". Scegline una, o collegala da Modelli con \"Collega ai servizi di Scope\".";
        BaseNote.Visibility = best != null ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
        ShowMatches();
    }

    private void Base_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) ShowMatches(); }

    private void ShowMatches()
    {
        Base = BaseBox.SelectedItem as Template;
        StartButton.IsEnabled = Chosen != null && Base != null;
        Matches.Children.Clear();
        _modules.Clear();
        if (Chosen == null || Base == null) return;
        var library = Workspace.Library.Templates;
        Group("Moduli richiesti", ScopeMatch.Requested(Chosen, Base, library), true);
        Group("Altri moduli per questo servizio", ScopeMatch.Related(Chosen, Base, library), false);
        Matches.Children.Add(_uncovered);
        ShowUncovered();
    }

    private void Group(string title, List<Template> templates, bool chosen)
    {
        if (templates.Count == 0) return;
        Matches.Children.Add(Ui.Label(title, "Strong", new Thickness(0, 0, 0, 8)));
        foreach (var template in templates)
        {
            var text = new StackPanel();
            text.Children.Add(Ui.Label(template.Name));
            if (template.Description.Length > 0) text.Children.Add(Ui.Label(template.Description, "Muted"));
            var box = new CheckBox { Content = text, IsChecked = chosen, Margin = new Thickness(0, 0, 0, 10) };
            System.Windows.Automation.AutomationProperties.SetName(box, template.Name);
            box.Click += (_, _) => ShowUncovered();
            _modules.Add((box, template));
            Matches.Children.Add(box);
        }
        ((FrameworkElement)Matches.Children[^1]).Margin = new Thickness(0, 0, 0, 18);
    }

    private List<Template> Ticked => _modules.Where(m => m.Box.IsChecked == true).Select(m => m.Template).ToList();

    private void ShowUncovered()
    {
        _uncovered.Children.Clear();
        var left = ScopeMatch.Uncovered(Chosen!, Ticked.Prepend(Base!));
        if (left.Count == 0) return;
        _uncovered.Children.Add(Ui.Label("Senza un modello", "Strong", new Thickness(0, 0, 0, 2)));
        _uncovered.Children.Add(Ui.Label("Finiranno tra le cose da fare del progetto.", "Muted", new Thickness(0, 0, 0, 8)));
        foreach (var feature in left) _uncovered.Children.Add(Ui.Label($"{feature.Name}, {feature.Priority.ToLowerInvariant()}", null, new Thickness(0, 0, 0, 4)));
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        Modules = Ticked;
        DialogResult = true;
    }
}
