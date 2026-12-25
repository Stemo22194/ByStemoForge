using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ByStemo.Forge.UI;

/// <summary>In the order of the tabs.</summary>
public enum Section { Home, Models, Project, Extract }

public partial class MainWindow : Window
{
    public Section Section { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Ui.TintCaption(this);
        var settings = Workspace.Settings;
        Width = Math.Max(MinWidth, Math.Min(settings.Width, SystemParameters.WorkArea.Width));
        Height = Math.Max(MinHeight, Math.Min(settings.Height, SystemParameters.WorkArea.Height));
        if (settings.Maximized) WindowState = WindowState.Maximized;

        foreach (var palette in Skin.Palettes)
        {
            var dot = new RadioButton { Style = Ui.Style("Swatch"), Background = new SolidColorBrush(Skin.Parse(palette.Accent)), ToolTip = palette.Name, GroupName = "Palette", IsChecked = palette == Skin.Current };
            System.Windows.Automation.AutomationProperties.SetName(dot, "Palette " + palette.Name);
            dot.Checked += (_, _) => ApplySkin(palette.Id, Skin.Dark);
            PalettePanel.Children.Add(dot);
        }
        ModeButton.Content = Skin.Dark ? "Chiaro" : "Scuro";

        Models.UseRequested += template =>
        {
            // A base starts a new project: the opened one is left first.
            if (template.IsBase && !LeaveOpened()) return;
            if (!Workspace.Use(template))
            {
                MessageBox.Show(this, $"\"{template.Name}\" fa già parte del progetto aperto, o usa una tecnologia diversa.", "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Open(Section.Project);
            Project.SelectModule(template.IsBase ? null : template.Id);
        };
        Home.Camera = Camera;
        Home.OpenRequested += OpenProject;
        Home.ResumeRequested += () => { if (LeaveOpened()) Open(Section.Project); };
        Home.NewRequested += StartNew;
        Home.ScopeRequested += () => { if (Project.FromScope()) Open(Section.Project); };
        Home.StatusChanged += ShowState;
        Models.StatusChanged += ShowState;
        Extract.StatusChanged += ShowState;
        Extract.Saved += template => { Workspace.Reload(); Open(Section.Models); Models.Select(template.Id); };
        Models.CreateRequested += CreateTemplate;
        Extract.CreateRequested += CreateTemplate;
        Workspace.Changed += ShowState;
        Workspace.DataChanged += ShowState;
        // Templates may have been edited by hand in the meantime.
        var away = DateTime.Now;
        Deactivated += (_, _) => away = DateTime.Now;
        Activated += (_, _) => { if (DateTime.Now - away > TimeSpan.FromSeconds(3)) Workspace.Reload(); };
        HomeTab.IsChecked = true;
    }

    /// <summary>Goes back to the new project, if another is open. False means stay.</summary>
    private bool LeaveOpened()
    {
        if (Workspace.Opened == null) return true;
        if (!Project.CanLeave()) return false;
        Project.CloseProject();
        return true;
    }

    private void OpenProject(string folder)
    {
        // Already open: opening it again would lose what is being added.
        var same = Workspace.Opened is { } opened && Core.RecentProjects.Same(opened.Folder, folder);
        if (same || Project.OpenProject(folder)) Open(Section.Project);
        else Home.Refresh();
    }

    private void StartNew()
    {
        if (!Project.CanLeave()) return;
        if (Workspace.HasPending && MessageBox.Show(this, $"\"{Workspace.PendingName}\" è in preparazione e non è ancora stato creato. Abbandonarlo e ricominciare da capo?",
            "ByStemo Forge", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Project.StartNew();
        Open(Section.Project);
    }

    private void CreateTemplate()
    {
        var window = new Windows.NewTemplateWindow { Owner = this };
        if (window.ShowDialog() != true || window.Created is not { } editor) return;
        Workspace.Reload();
        Open(Section.Models);
        Models.Select(editor.Template.Id);
        new Windows.TemplateWindow(editor) { Owner = this }.ShowDialog();
    }

    private void ApplySkin(string palette, bool dark)
    {
        Skin.Apply(palette, dark);
        (Workspace.Settings.Palette, Workspace.Settings.Dark) = (palette, dark);
        Workspace.Settings.Save();
        ModeButton.Content = dark ? "Chiaro" : "Scuro";
    }

    private void Mode_Click(object sender, RoutedEventArgs e) => ApplySkin(Skin.Current.Id, !Skin.Dark);

    public void Open(Section section) => (section switch { Section.Home => HomeTab, Section.Models => ModelsTab, Section.Project => ProjectTab, _ => ExtractTab }).IsChecked = true;

    private void Section_Checked(object sender, RoutedEventArgs e)
    {
        Section = (Section)int.Parse((string)((RadioButton)sender).Tag);
        Home.Visibility = Section == Section.Home ? Visibility.Visible : Visibility.Collapsed;
        Models.Visibility = Section == Section.Models ? Visibility.Visible : Visibility.Collapsed;
        Project.Visibility = Section == Section.Project ? Visibility.Visible : Visibility.Collapsed;
        Extract.Visibility = Section == Section.Extract ? Visibility.Visible : Visibility.Collapsed;
        ShowState();
    }

    private void ShowState()
    {
        ActionButton.Visibility = Section is Section.Home or Section.Models ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.Visibility = Section == Section.Project ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = Workspace.Base != null;
        ActionButton.Content = Section == Section.Extract ? "Salva modello" : Workspace.Opened != null ? "Aggiorna progetto" : "Crea progetto";
        ActionButton.IsEnabled = Section == Section.Extract ? Extract.HasProject : Workspace.Opened != null ? Workspace.HasChanges : Workspace.Base != null;
        var name = Workspace.Draft.Values.GetValueOrDefault("NOME_CLIENTE")?.Trim();
        TitleText.Text = Section switch { Section.Project => string.IsNullOrEmpty(name) ? "Progetto senza nome" : name, Section.Extract => Extract.ProjectName, _ => string.Empty };

        StatusPanel.Children.Clear();
        void Say(string text)
        {
            var label = Ui.Label(text, "Muted", new Thickness(0, 0, 18, 0));
            label.VerticalAlignment = VerticalAlignment.Center;
            StatusPanel.Children.Add(label);
        }
        switch (Section)
        {
            case Section.Home:
                Say(Home.Summary);
                break;
            case Section.Models:
                Say(Models.Summary);
                if (Workspace.Library.Problems.Count > 0)
                {
                    var link = Link(Workspace.Library.Problems.Count == 1 ? "Un modello non è leggibile" : $"{Workspace.Library.Problems.Count} modelli non sono leggibili");
                    link.Click += (_, _) => MessageBox.Show(this, string.Join("\n\n", Workspace.Library.Problems), "Modelli da correggere", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                break;
            case Section.Project when Workspace.Opened is { } opened:
                Say(opened.Folder);
                Say(Workspace.Modules.Count == 0 ? "Nessun modulo da aggiungere" : Ui.Count(Workspace.Modules.Count, "modulo da aggiungere", "moduli da aggiungere"));
                if (Workspace.Missing.Count is > 0 and var left) Link(left == 1 ? "Un dato da completare" : $"{left} dati da completare").Click += (_, _) => Project.ShowFirstMissing();
                break;
            case Section.Project when Workspace.Base is { } b:
                Say($"{b.Name}, {Ui.Count(Workspace.Modules.Count, "modulo", "moduli")}");
                Say(Workspace.Chosen.Sum(t => t.FileCount) + " file");
                var missing = Workspace.Missing.Count;
                if (missing == 0) Say("Dati completi");
                else Link(missing == 1 ? "Un dato da completare" : $"{missing} dati da completare").Click += (_, _) => Project.ShowFirstMissing();
                break;
            case Section.Project:
                Say("Nessuna base nella libreria");
                break;
            default:
                Say(Extract.Summary);
                break;
        }
    }

    private Button Link(string text)
    {
        var button = new Button { Style = Ui.Style("LinkButton"), Content = text, Height = 20, Margin = new Thickness(0, 0, 18, 0) };
        StatusPanel.Children.Add(button);
        return button;
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (Section == Section.Extract) { Extract.Save(); return; }
        Project.CommitCode();
        if (Workspace.Missing.Count > 0) { Project.ShowFirstMissing(); return; }
        if (Workspace.Opened == null) new Windows.CreateWindow { Owner = this }.ShowDialog();
        else if (new Windows.UpdateWindow { Owner = this }.ShowDialog() == true) Project.OpenProject(Workspace.Opened.Folder);
    }

    private void Export_Click(object sender, RoutedEventArgs e) => Export();

    private void Export()
    {
        if (Workspace.Base == null) return;
        Project.CommitCode();
        var window = new Windows.ExportWindow { Owner = this };
        window.ShowDialog();
        if (window.WantsData) Project.ShowFirstMissing();
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => new Windows.SettingsWindow { Owner = this }.ShowDialog();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.E && Section == Section.Project && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { Export(); e.Handled = true; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key is >= Key.D1 and <= Key.D4) { Open((Section)(e.Key - Key.D1)); e.Handled = true; }
        else if (e.Key == Key.O && Section == Section.Home) { Home.Browse(); e.Handled = true; }
        else if (e.Key == Key.O && Section == Section.Project) { Project.OpenProject(); e.Handled = true; }
        else if (e.Key == Key.F && Section == Section.Home) { Home.FocusSearch(); e.Handled = true; }
        else if (e.Key == Key.F && Section == Section.Models) { Models.FocusSearch(); e.Handled = true; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (!Project.CanLeave()) { e.Cancel = true; return; }
        Project.CommitCode();
        Workspace.Draft.Save();
        var settings = Workspace.Settings;
        settings.Maximized = WindowState == WindowState.Maximized;
        if (RestoreBounds is { IsEmpty: false } bounds) (settings.Width, settings.Height) = (bounds.Width, bounds.Height);
        settings.Save();
        Camera.Close();
        Models.Preview.Close();
        Project.Preview.Close();
    }
}
