using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ByStemo.Forge.UI;

public partial class MainWindow : Window
{
    public int Section { get; private set; }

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
            if (template.IsBase && Workspace.Opened != null)
            {
                if (!Project.CanLeave()) return;
                Project.CloseProject();
            }
            if (!Workspace.Use(template))
            {
                MessageBox.Show(this, $"\"{template.Name}\" fa già parte del progetto aperto, o usa una tecnologia diversa.", "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Open(1);
            Project.SelectModule(template.IsBase ? null : template.Id);
        };
        Models.StatusChanged += ShowState;
        Extract.StatusChanged += ShowState;
        Extract.Saved += template => { Workspace.Reload(); Open(0); Models.Select(template.Id); };
        Models.CreateRequested += CreateTemplate;
        Extract.CreateRequested += CreateTemplate;
        Workspace.Changed += ShowState;
        Workspace.DataChanged += ShowState;
        // Templates may have been edited by hand in the meantime.
        var away = DateTime.Now;
        Deactivated += (_, _) => away = DateTime.Now;
        Activated += (_, _) => { if (DateTime.Now - away > TimeSpan.FromSeconds(3)) Workspace.Reload(); };
        ModelsTab.IsChecked = true;
    }

    private void CreateTemplate()
    {
        var window = new Windows.NewTemplateWindow { Owner = this };
        if (window.ShowDialog() != true || window.Created is not { } editor) return;
        Workspace.Reload();
        Open(0);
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

    public void Open(int section) => (section switch { 0 => ModelsTab, 1 => ProjectTab, _ => ExtractTab }).IsChecked = true;

    private void Section_Checked(object sender, RoutedEventArgs e)
    {
        Section = int.Parse((string)((RadioButton)sender).Tag);
        Models.Visibility = Section == 0 ? Visibility.Visible : Visibility.Collapsed;
        Project.Visibility = Section == 1 ? Visibility.Visible : Visibility.Collapsed;
        Extract.Visibility = Section == 2 ? Visibility.Visible : Visibility.Collapsed;
        ShowState();
    }

    private void ShowState()
    {
        ActionButton.Visibility = Section == 0 ? Visibility.Collapsed : Visibility.Visible;
        ActionButton.Content = Section == 2 ? "Salva modello" : Workspace.Opened != null ? "Aggiorna progetto" : "Crea progetto";
        ActionButton.IsEnabled = Section == 2 ? Extract.HasProject : Workspace.Opened != null ? Workspace.HasChanges : Workspace.Base != null;
        var name = Workspace.Draft.Values.GetValueOrDefault("NOME_CLIENTE")?.Trim();
        TitleText.Text = Section switch { 1 => string.IsNullOrEmpty(name) ? "Progetto senza nome" : name, 2 => Extract.ProjectName, _ => string.Empty };

        StatusPanel.Children.Clear();
        void Say(string text)
        {
            var label = Ui.Label(text, "Muted", new Thickness(0, 0, 18, 0));
            label.VerticalAlignment = VerticalAlignment.Center;
            StatusPanel.Children.Add(label);
        }
        switch (Section)
        {
            case 0:
                Say(Models.Summary);
                if (Workspace.Library.Problems.Count > 0)
                {
                    var link = Link(Workspace.Library.Problems.Count == 1 ? "Un modello non è leggibile" : $"{Workspace.Library.Problems.Count} modelli non sono leggibili");
                    link.Click += (_, _) => MessageBox.Show(this, string.Join("\n\n", Workspace.Library.Problems), "Modelli da correggere", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                break;
            case 1 when Workspace.Opened is { } opened:
                Say(opened.Folder);
                Say(Workspace.Modules.Count == 0 ? "Nessun modulo da aggiungere" : Ui.Count(Workspace.Modules.Count, "modulo da aggiungere", "moduli da aggiungere"));
                if (Workspace.Missing.Count is > 0 and var left) Link(left == 1 ? "Un dato da completare" : $"{left} dati da completare").Click += (_, _) => Project.ShowFirstMissing();
                break;
            case 1 when Workspace.Base is { } b:
                Say($"{b.Name}, {Ui.Count(Workspace.Modules.Count, "modulo", "moduli")}");
                Say(Workspace.Chosen.Sum(t => t.FileCount) + " file");
                var missing = Workspace.Missing.Count;
                if (missing == 0) Say("Dati completi");
                else Link(missing == 1 ? "Un dato da completare" : $"{missing} dati da completare").Click += (_, _) => Project.ShowFirstMissing();
                break;
            case 1:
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
        if (Section == 2) { Extract.Save(); return; }
        Project.CommitCode();
        if (Workspace.Missing.Count > 0) { Project.ShowFirstMissing(); return; }
        if (Workspace.Opened == null) new Windows.CreateWindow { Owner = this }.ShowDialog();
        else if (new Windows.UpdateWindow { Owner = this }.ShowDialog() == true) Project.OpenProject(Workspace.Opened.Folder);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => new Windows.SettingsWindow { Owner = this }.ShowDialog();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key is Key.D1 or Key.D2 or Key.D3) { Open(e.Key - Key.D1); e.Handled = true; }
        else if (e.Key == Key.O && Section == 1) { Project.OpenProject(); e.Handled = true; }
        else if (e.Key == Key.F && Section == 0) { Models.FocusSearch(); e.Handled = true; }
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
        Models.Preview.Close();
        Project.Preview.Close();
    }
}
