using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ByStemo.Forge.Core;
using ByStemo.Forge.UI.Preview;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Views;

/// <summary>Not a record: two rows with the same content must stay distinct, or screen readers are given the buttons of the old one.</summary>
public sealed class HomeRow(ProjectSummary project, bool isOpen) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private ImageSource? _picture;
    private bool _tried;

    /// <summary>Arrives after the row, when it is ready.</summary>
    public ImageSource? Picture => _picture;
    public string PictureNote => _picture != null ? string.Empty : _tried || !IsReady ? "Nessuna anteprima" : "Preparo l'anteprima";
    public string CardNote => IsReady && !IsOpen ? Date : Note;

    public void Show(ImageSource? picture, bool tried)
    {
        (_picture, _tried) = (picture ?? _picture, tried);
        PropertyChanged?.Invoke(this, new(null));
    }

    public ProjectSummary Project => project;
    public bool IsOpen => isOpen;
    public bool Looks(HomeRow other) => (Project, Base, Note, Date) == (other.Project, other.Base, other.Note, other.Date);
    public override string ToString() => Name;
    public string Name => Project.Name;
    public string Folder => Project.Folder;
    public bool IsReady => Project.State == ProjectState.Ready;
    public bool IsFound => Project.State != ProjectState.Missing;
    public string Base => Project.Base is { } id ? Workspace.Find(id)?.Name ?? id : string.Empty;
    public string Note => Project.State switch
    {
        ProjectState.Missing => "Non trovato",
        ProjectState.Unreadable => "Non leggibile",
        _ when IsOpen => "Aperto",
        _ => Project.Left == 0 ? "Completo" : Project.Left == 1 ? "Una cosa da fare" : $"{Project.Left} cose da fare"
    };
    public string Date => Project.When == DateTime.MinValue ? string.Empty
        : Project.When.Date == DateTime.Today ? $"Oggi, {Project.When:HH:mm}"
        : Project.When.Date == DateTime.Today.AddDays(-1) ? $"Ieri, {Project.When:HH:mm}" : Project.When.ToString("dd/MM/yyyy");
    public string OpenLabel => "Apri " + Name;
    public string FolderLabel => "Cartella di " + Name;
    public string HideLabel => $"Togli {Name} dall'elenco";
}

/// <summary>Where Forge starts: the projects to go back to, and the ways to begin another.</summary>
public partial class HomeView : UserControl
{
    private List<ProjectSummary> _projects = new();
    private int _asked, _round;
    private bool _read;

    /// <summary>Takes the pictures of the cards.</summary>
    public PreviewHost? Camera { get; set; }

    public event Action<string>? OpenRequested;
    public event Action? NewRequested, ScopeRequested, ResumeRequested, StatusChanged;

    public HomeView()
    {
        InitializeComponent();
        (Workspace.Settings.Cards ? CardChoice : ListChoice).IsChecked = true;
        IsVisibleChanged += (_, _) => Refresh();
        Workspace.Changed += Refresh;
    }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>Reads the list again. A folder on a disconnected disk can take long to answer, so the window does not wait.</summary>
    public async void Refresh()
    {
        if (!IsVisible) return;
        ShowDraft();
        var asked = ++_asked;
        var (known, usual) = (Workspace.Settings.Recent.ToList(), Workspace.Settings.Projects);
        try
        {
            var projects = await Task.Run(() => RecentProjects.List(known, usual));
            if (asked != _asked) return;
            (_projects, _read) = (projects, true);
            ShowList();
            await Task.Run(() => Thumbnails.Keep(projects.Select(p => p.Folder)));
        }
        catch (Exception ex)
        {
            Log.Write("Elenco dei progetti non leggibile", ex);
        }
    }

    private void ShowDraft()
    {
        DraftPanel.Visibility = Workspace.HasPending ? Visibility.Visible : Visibility.Collapsed;
        DraftName.Text = Workspace.PendingName;
    }

    private void ShowList()
    {
        if (!_read) return;
        var search = SearchBox.Text.Trim();
        var rows = _projects.Select(p => new HomeRow(p, Workspace.Opened is { } o && RecentProjects.Same(o.Folder, p.Folder)))
            .Where(r => $"{r.Name} {r.Base} {r.Folder}".Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        // Drawing the same rows again would take the keyboard focus away from them.
        var (shown, other) = Workspace.Settings.Cards ? (Cards, List) : (List, Cards);
        other.ItemsSource = null;
        if (shown.ItemsSource is not List<HomeRow> now || now.Count != rows.Count || !now.Zip(rows).All(p => p.First.Looks(p.Second)))
            shown.ItemsSource = rows;
        ListScroll.Visibility = Workspace.Settings.Cards ? Visibility.Collapsed : Visibility.Visible;
        CardScroll.Visibility = Workspace.Settings.Cards ? Visibility.Visible : Visibility.Collapsed;
        if (Workspace.Settings.Cards) ShowPictures((List<HomeRow>)Cards.ItemsSource);
        EmptyText.Text = _projects.Count == 0 ? "Qui troverai i progetti che crei o apri con Forge. Comincia da \"Nuovo progetto\"." : "Nessun progetto corrisponde alla ricerca.";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary = rows.Count == _projects.Count ? Ui.Count(rows.Count, "progetto", "progetti") : $"{rows.Count} di {Ui.Count(_projects.Count, "progetto", "progetti")}";
        StatusChanged?.Invoke();
    }

    // Those of the last time at once, then the new ones, one by one. Leaving the page or changing the list stops the round.
    private async void ShowPictures(List<HomeRow> rows)
    {
        var round = ++_round;
        bool Wanted() => round == _round && IsVisible && Workspace.Settings.Cards;
        foreach (var row in rows.Where(r => r.IsReady && r.Picture == null).ToList())
        {
            var last = await Task.Run(() => Thumbnails.Last(row.Folder));
            if (last != null) row.Show(last, tried: false);
        }
        foreach (var row in rows.Where(r => r.IsReady).ToList())
        {
            if (!Wanted() || Camera == null) return;
            var isNew = await Thumbnails.UpdateAsync(Camera, row.Folder, Wanted);
            if (isNew) row.Show(await Task.Run(() => Thumbnails.Last(row.Folder)), tried: true);
            else if (row.Picture == null && Wanted()) row.Show(null, tried: true);
        }
    }

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        var cards = sender == CardChoice;
        if (cards == Workspace.Settings.Cards) return;
        Workspace.Settings.Cards = cards;
        Workspace.Settings.Save();
        ShowList();
    }

    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }

    public void Browse()
    {
        var dialog = new OpenFolderDialog { Title = "Cartella del progetto" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) OpenRequested?.Invoke(dialog.FolderName);
    }

    private static HomeRow Row(object sender) => (HomeRow)((FrameworkElement)sender).DataContext;

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        if (row.IsFound) { OpenRequested?.Invoke(row.Folder); return; }
        if (MessageBox.Show(Window.GetWindow(this)!, $"Il progetto non è più in:\n{row.Folder}\n\nSe lo hai spostato, aprilo con \"Apri una cartella\". Vuoi togliere questa voce dall'elenco?",
            "ByStemo Forge", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Hide(row);
    }

    private void Hide(HomeRow row)
    {
        RecentProjects.Hide(Workspace.Settings.Recent, row.Folder, DateTime.Now);
        Workspace.Settings.Save();
        Refresh();
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => Hide(Row(sender));
    private void Folder_Click(object sender, RoutedEventArgs e) => Ui.OpenFolder(Row(sender).Folder);
    private void Search_Changed(object sender, TextChangedEventArgs e) => ShowList();
    private void New_Click(object sender, RoutedEventArgs e) => NewRequested?.Invoke();
    private void Scope_Click(object sender, RoutedEventArgs e) => ScopeRequested?.Invoke();
    private void Resume_Click(object sender, RoutedEventArgs e) => ResumeRequested?.Invoke();
    private void Browse_Click(object sender, RoutedEventArgs e) => Browse();
}
