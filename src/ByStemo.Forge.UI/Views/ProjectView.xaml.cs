using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Views;

/// <summary>A line of the structure: a module, or a fixed part of the base.</summary>
public class StructureRow : INotifyPropertyChanged
{
    public string? Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool IsModule => Id != null;
    public bool CanUp { get; init; }
    public bool CanDown { get; init; }

    private bool _isEdited;
    public bool IsEdited
    {
        get => _isEdited;
        set { if (_isEdited != value) { _isEdited = value; PropertyChanged?.Invoke(this, new(nameof(IsEdited))); } }
    }

    private Thickness _mark;
    /// <summary>Shows where a dragged module would land.</summary>
    public Thickness Mark
    {
        get => _mark;
        set { if (_mark != value) { _mark = value; PropertyChanged?.Invoke(this, new(nameof(Mark))); } }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class ProjectView : UserControl
{
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<string, (TemplateField Field, FrameworkElement Input, TextBlock Error)> _inputs = new();
    private string _shape = string.Empty;
    private double _pageWidth = 1280;
    private bool _loading, _tried;
    private string? _selected;

    // Dragging from the lists
    private string? _pressed, _dragged;
    private Point _pressedAt;

    public ProjectView()
    {
        InitializeComponent();
        _typing.Tick += (_, _) => { _typing.Stop(); Workspace.Draft.Save(); Refresh(); };
        Loaded += (_, _) => Show();
        Workspace.Changed += Show;
        Preview.FieldClicked += key => FocusField(key);
        Preview.ModuleSelected += id => SelectModule(id, fromPage: true);
        Preview.ModuleDropped += Place;
        Workspace.CodeChanged += () => { MarkEdited(); Refresh(); };
        Code.CloseRequested += () => ShowCode(false);
        Code.BlockChosen += id => SelectModule(Workspace.Draft.Modules.Contains(id) ? id : null, fromCode: true);
    }

    // ---- Structure

    private void Show()
    {
        if (!IsLoaded) return;
        _loading = true;
        var opened = Workspace.Opened;
        OpenedPanel.Visibility = opened != null ? Visibility.Visible : Visibility.Collapsed;
        BasePanel.Visibility = opened == null ? Visibility.Visible : Visibility.Collapsed;
        if (opened != null)
        {
            OpenedName.Text = opened.Base.Name;
            OpenedInfo.Text = $"Creato il {opened.Record.Created:dd/MM/yyyy}" + (opened.Record.Updated is { } on ? $", aggiornato il {on:dd/MM/yyyy}" : "");
            OpenedInfo.ToolTip = opened.Folder;
        }
        var bases = Workspace.Library.Templates.Where(t => t.IsBase).ToList();
        BaseBox.ItemsSource = bases;
        BaseBox.SelectedItem = Workspace.Base;

        var modules = Workspace.Modules;
        if (_selected != null && modules.All(m => m.Id != _selected)) _selected = null;
        var rows = modules.Select((m, i) => new StructureRow { Id = m.Id, Name = m.Name, CanUp = i > 0, CanDown = i < modules.Count - 1 }).ToList();
        rows.Insert(0, new() { Name = opened == null ? "Inizio della base" : "Pagina attuale" });
        // The modules already in the page are part of it: they can be seen, not moved.
        if (opened != null) rows.InsertRange(1, opened.Record.Modules.Select(m => new StructureRow { Name = Workspace.Find(m.Id)?.Name ?? m.Id }));
        rows.Add(new() { Name = opened == null ? "Fine della base" : "Fine della pagina" });
        Tree.ItemsSource = rows;
        Tree.SelectedItem = rows.FirstOrDefault(r => r.Id != null && r.Id == _selected);
        _loading = false;
        MarkEdited();

        ShowModules();
        // Rebuilding the form would take the focus away from the field being written.
        var shape = opened?.Folder + (modules.Count > 0) + string.Join("|", Workspace.Fields.Select(f => $"{f.Key}:{f.Type}:{f.Required}:{f.Label}"));
        if (shape != _shape) { _shape = shape; ShowForm(); }
        ShowSteps();
        if (CodeToggle.IsChecked == true) OpenCode();
        Refresh();
    }

    private void ShowModules()
    {
        var available = Workspace.Available;
        var found = available.Where(t => $"{t.Name} {t.Description}".Contains(ModuleSearch.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        ModuleList.Children.Clear();
        foreach (var template in found)
        {
            var row = new Button { Style = Ui.Style("RowButton"), Content = template.Name, Tag = template.Id, ToolTip = template.Description };
            row.PreviewMouseLeftButtonDown += Row_MouseDown;
            row.Click += (_, _) => { Workspace.Place(template.Id, Workspace.Draft.Modules.Count); SelectModule(template.Id); };
            ModuleList.Children.Add(row);
        }
        ModuleHint.Text = found.Count > 0 ? "Trascinali sulla pagina o nella struttura. Con un clic vanno in fondo."
            : available.Count > 0 ? "Nessun modulo con questo nome."
            : Workspace.Draft.Modules.Count > 0 ? "I moduli compatibili sono già tutti nella pagina." : "Nessun modulo compatibile con questa base.";
    }

    private void ModuleSearch_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) ShowModules(); }
    private void Base_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading && BaseBox.SelectedItem is Template t) Workspace.SetBase(t.Id); }

    private void Tree_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && Tree.SelectedItem is StructureRow { Id: { } id }) SelectModule(id);
    }

    public void SelectModule(string? id, bool fromPage = false, bool fromCode = false)
    {
        if (id != null && !Workspace.Draft.Modules.Contains(id)) return;
        _selected = id;
        _loading = true;
        Tree.SelectedItem = Tree.Items.OfType<StructureRow>().FirstOrDefault(r => id != null && r.Id == id);
        _loading = false;
        Preview.Select(id, show: !fromPage);
        if (id != null && !fromCode && CodeToggle.IsChecked == true) OpenCode();
    }

    // ---- Code

    private void MarkEdited()
    {
        foreach (var row in Tree.Items.OfType<StructureRow>())
            row.IsEdited = Workspace.Draft.Edits.ContainsKey(row.Id ?? (ReferenceEquals(row, Tree.Items[0]) ? Workspace.Draft.Base ?? "" : ""));
    }

    // The files of an opened project are edited with one's own tools: here only what is being added.
    private void OpenCode() => Code.OpenProject(Workspace.Opened == null ? Workspace.Chosen : Workspace.Modules, _selected);

    private void CodeToggle_Click(object sender, RoutedEventArgs e) => ShowCode(CodeToggle.IsChecked == true);

    public void ShowCode(bool visible)
    {
        CodeToggle.IsChecked = visible;
        Code.Visibility = CodeSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        CodeRow.MinHeight = visible ? 140 : 0;
        CodeRow.Height = visible ? new GridLength(Math.Max(220, Stage.ActualHeight * .5)) : new GridLength(0);
        if (visible) OpenCode(); else Code.Commit();
    }

    /// <summary>What is being written in the editor reaches the project now.</summary>
    public void CommitCode() => Code.Commit();

    private void Place(string id, int position)
    {
        if (!Workspace.Draft.Modules.Contains(id) && Workspace.Available.All(t => t.Id != id)) return;
        Workspace.Place(id, position);
        SelectModule(id, fromPage: true);
    }

    private void Move(string id, int step)
    {
        var now = Workspace.Draft.Modules.IndexOf(id);
        if (now < 0 || now + step < 0 || now + step >= Workspace.Draft.Modules.Count) return;
        Workspace.Place(id, step > 0 ? now + 2 : now - 1);
        SelectModule(id);
        FocusRow(id);
    }

    private void Remove(string id)
    {
        Workspace.Remove(id);
        ModuleSearch.Focus();
    }

    private void FocusRow(string id) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        (Tree.ItemContainerGenerator.ContainerFromItem(Tree.Items.OfType<StructureRow>().FirstOrDefault(r => r.Id == id)) as ListBoxItem)?.Focus());

    private void RowAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: StructureRow { Id: { } id }, Tag: string action }) return;
        if (action == "remove") Remove(id); else Move(id, action == "up" ? -1 : 1);
    }

    private void Tree_KeyDown(object sender, KeyEventArgs e)
    {
        if (Tree.SelectedItem is not StructureRow { Id: { } id }) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Delete) Remove(id);
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down) Move(id, key == Key.Up ? -1 : 1);
        else return;
        e.Handled = true;
    }

    // ---- Dragging from the lists to the page or to the structure

    private void Row_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var inTree = ReferenceEquals(sender, Tree);
        if (inTree && Ui.Above<Button>(e.OriginalSource) != null) return;
        _pressed = inTree ? (Ui.Above<ListBoxItem>(e.OriginalSource)?.DataContext as StructureRow)?.Id : (sender as FrameworkElement)?.Tag as string;
        _pressedAt = e.GetPosition(this);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_pressed == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        DragTo(e.GetPosition(this));
        e.Handled = _dragged != null;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_dragged != null)
        {
            DropAt(e.GetPosition(this));
            e.Handled = true;
        }
        _pressed = null;
    }

    private void DragTo(Point point)
    {
        if (_dragged == null)
        {
            if ((point - _pressedAt).Length < 6) return;
            _dragged = _pressed;
            GhostText.Text = Workspace.Find(_dragged)?.Name ?? string.Empty;
            // From here on the mouse belongs to this view, even above the browser.
            Mouse.Capture(this, CaptureMode.Element);
            if (_dragged == null)
            {
                // Released in the very moment of the capture.
                Mouse.Capture(null);
                return;
            }
            Cursor = Cursors.SizeAll;
            Ghost.IsOpen = true;
            Focus();
        }
        var screen = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice.Transform(PointToScreen(point));
        (Ghost.HorizontalOffset, Ghost.VerticalOffset) = (screen.X + 14, screen.Y + 12);

        ClearMarks();
        var onPage = TranslatePoint(point, Preview);
        if (Preview.Contains(onPage)) Preview.DragModuleOver(onPage, GhostText.Text);
        else
        {
            Preview.DragModuleAway();
            if (TreePosition(point) is { } spot) spot.Row.Mark = new Thickness(0, 2, 0, 0);
        }
    }

    private void DropAt(Point point)
    {
        if (_dragged is not { } id) return;
        var onPage = TranslatePoint(point, Preview);
        var spot = TreePosition(point);
        EndDrag();
        if (Preview.Contains(onPage)) Preview.DropModule(onPage, id);
        else if (spot != null) Place(id, spot.Position);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && _dragged != null) { EndDrag(); e.Handled = true; }
        if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control) { ShowCode(CodeToggle.IsChecked != true); e.Handled = true; }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragged != null && !ReferenceEquals(Mouse.Captured, this)) EndDrag();
    }

    private void EndDrag()
    {
        if (_dragged != null) Preview.DragModuleAway();
        _pressed = _dragged = null;
        Ghost.IsOpen = false;
        Cursor = null;
        ClearMarks();
        if (ReferenceEquals(Mouse.Captured, this)) Mouse.Capture(null);
    }

    private void ClearMarks()
    {
        foreach (var row in Tree.Items.OfType<StructureRow>()) row.Mark = default;
    }

    private record Spot(int Position, StructureRow Row);

    // The first line stays above every module and the last one below.
    private Spot? TreePosition(Point point)
    {
        var inside = TranslatePoint(point, Tree);
        if (inside.X < 0 || inside.Y < 0 || inside.X > Tree.ActualWidth || inside.Y > Tree.ActualHeight) return null;
        var rows = Tree.Items.OfType<StructureRow>().ToList();
        var top = rows.TakeWhile(r => !r.IsModule).Count();
        // Without modules every line is fixed, and the last one still marks the place.
        if (top == rows.Count) top--;
        for (var i = top; i < rows.Count; i++)
            if (Tree.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem item && TranslatePoint(point, item).Y < item.ActualHeight / 2)
                return new(i - top, rows[i]);
        return new(rows.Count - 1 - top, rows[^1]);
    }

    // ---- Data

    private void ShowForm()
    {
        _inputs.Clear();
        DataPanel.Children.Clear();
        static string GroupOf(TemplateField f) => f.Type == TemplateField.Color ? "Colori" : f.IsPicture ? "Immagini"
            : f.Type is TemplateField.Phone or TemplateField.Email or TemplateField.Url || f.Key is "INDIRIZZO" or "ORARI" ? "Contatti" : "Testi";
        foreach (var group in Workspace.Fields.GroupBy(GroupOf).OrderBy(g => g.Key switch { "Testi" => 0, "Contatti" => 1, "Immagini" => 2, _ => 3 }))
        {
            var panel = new StackPanel { Margin = new Thickness(16, 14, 16, 2) };
            panel.Children.Add(Ui.Label(group.Key, "Strong", new Thickness(0, 0, 0, 10)));
            foreach (var field in group) panel.Children.Add(Row(field));
            var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = panel };
            border.SetResourceReference(Border.BorderBrushProperty, "color-border");
            DataPanel.Children.Add(border);
        }
        var modules = Workspace.Modules.Count > 0;
        if (Workspace.Opened != null)
            DataPanel.Children.Add(Ui.Label(_inputs.Count == 0 ? modules ? "I moduli che aggiungi non richiedono dati." : "Aggiungi un modulo: qui compariranno i dati che gli servono."
                : "Questi dati valgono per i moduli che aggiungi. Ciò che è già nella pagina non cambia.", "Muted", new Thickness(16, 14, 16, 0)));
        else if (_inputs.Count == 0) DataPanel.Children.Add(Ui.Label("Questa base non richiede dati.", "Muted", new Thickness(16, 14, 16, 0)));
        ShowErrors();
    }

    private UIElement Row(TemplateField field)
    {
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        if (field.Required)
        {
            var mark = Ui.Label("obbligatorio", "Muted");
            DockPanel.SetDock(mark, Dock.Right);
            head.Children.Add(mark);
        }
        head.Children.Add(Ui.Label(field.Label, "Muted"));
        row.Children.Add(head);

        var value = Workspace.Draft.Values.GetValueOrDefault(field.Key) ?? string.Empty;
        FrameworkElement input;
        void Changed(string text)
        {
            Workspace.SetValue(field.Key, text);
            ShowErrors();
            _typing.Stop();
            _typing.Start();
        }
        if (field.Type == TemplateField.Choice)
        {
            var box = new ComboBox { ItemsSource = field.Options, SelectedItem = field.Resolve(value) };
            box.SelectionChanged += (_, _) => Changed(box.SelectedItem as string ?? string.Empty);
            input = box;
            row.Children.Add(box);
        }
        else if (field.IsPicture)
        {
            var box = new PictureInput(field, value);
            // The images still to choose are among the things to do.
            box.Changed += text => { Changed(text); ShowSteps(); };
            input = box;
            row.Children.Add(box);
        }
        else
        {
            var box = new TextBox { Text = value, MaxLength = 2000 };
            if (field.Type == TemplateField.LongText) { box.Style = Ui.Style("Note"); }
            Ui.SetPlaceholder(box, field.Example);
            input = box;
            if (field.Type == TemplateField.Color)
            {
                var swatch = new Button { Width = 40, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Scegli il colore" };
                System.Windows.Automation.AutomationProperties.SetName(swatch, "Scegli " + field.Label.ToLowerInvariant());
                void Paint()
                {
                    var hex = field.Problem(box.Text) == null ? field.Resolve(box.Text) : field.Example;
                    swatch.Content = new Border { Width = 26, Height = 18, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Skin.Parse(hex)), Margin = new Thickness(-13, 0, -13, 0) };
                }
                swatch.Click += (_, _) =>
                {
                    var now = field.Problem(box.Text) == null ? field.Resolve(box.Text) : field.Example;
                    if (Ui.PickColor(Window.GetWindow(this)!, now) is { } picked) box.Text = picked;
                };
                box.TextChanged += (_, _) => Paint();
                Paint();
                var line = new DockPanel();
                line.Children.Add(swatch);
                line.Children.Add(box);
                row.Children.Add(line);
            }
            else row.Children.Add(box);
            box.TextChanged += (_, _) => Changed(box.Text);
        }
        System.Windows.Automation.AutomationProperties.SetName(input, field.Label);
        var error = Ui.Label(string.Empty, "FieldError");
        row.Children.Add(error);
        _inputs[field.Key] = (field, input, error);
        return row;
    }

    // An empty field is pointed out only after trying to create the project; a wrong one at once.
    private void ShowErrors()
    {
        foreach (var (key, (field, _, error)) in _inputs)
        {
            var value = Workspace.Draft.Values.GetValueOrDefault(key);
            error.Text = _tried || !string.IsNullOrWhiteSpace(value) ? field.Problem(value) ?? string.Empty : string.Empty;
        }
    }

    private void FocusField(string key)
    {
        if (!_inputs.TryGetValue(key, out var found)) return;
        DataTab.IsChecked = true;
        ShowPanel();
        // The browser keeps the keyboard until the window takes it back.
        Window.GetWindow(this)?.Activate();
        found.Input.BringIntoView();
        if (found.Input is PictureInput) found.Input.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        else Keyboard.Focus(found.Input);
        (found.Input as TextBox)?.SelectAll();
    }

    public void ShowFirstMissing()
    {
        _tried = true;
        ShowErrors();
        if (Workspace.Missing.FirstOrDefault() is { } field) FocusField(_inputs.Keys.FirstOrDefault(k => Workspace.Missing.Any(f => f.Key == k)) ?? field.Key);
    }

    /// <summary>Empty form for the next client.</summary>
    public void StartAgain()
    {
        _tried = false;
        _shape = string.Empty;
        Code.Leave();
        Workspace.ClearData();
    }

    // ---- Created projects and consultations

    /// <summary>Asks before losing what was being added to an opened project. False means stay.</summary>
    public bool CanLeave()
    {
        Code.Commit();
        return !Workspace.HasChanges || MessageBox.Show(Window.GetWindow(this)!, $"Le aggiunte a \"{Workspace.Opened!.Base.Name}\" non sono ancora nel progetto. Abbandonarle?",
            "ByStemo Forge", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private void Switch(Action change)
    {
        Code.Leave();
        (_tried, _shape, _selected) = (false, string.Empty, null);
        change();
    }

    public void OpenProject()
    {
        var window = new Windows.ProjectsWindow { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true) OpenProject(window.Folder!);
    }

    /// <returns>False when it stays closed: the user changed their mind, or it cannot be read.</returns>
    public bool OpenProject(string folder)
    {
        if (!CanLeave()) return false;
        try
        {
            Switch(() => Workspace.OpenProject(folder));
            return true;
        }
        catch (ForgeException ex)
        {
            Log.Write("Progetto non aperto", ex);
            Show();
            MessageBox.Show(Window.GetWindow(this)!, ex.Message, "Apri progetto", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
    }

    public void CloseProject() => Switch(Workspace.CloseProject);
    public void StartNew() => Switch(Workspace.StartNew);

    private void OpenProject_Click(object sender, RoutedEventArgs e) => OpenProject();
    private void OpenedFolder_Click(object sender, RoutedEventArgs e) { if (Workspace.Opened is { } p) Ui.OpenFolder(p.Folder); }
    private void CloseProject_Click(object sender, RoutedEventArgs e) { if (CanLeave()) CloseProject(); }

    private void FromScope_Click(object sender, RoutedEventArgs e) => FromScope();

    public bool FromScope()
    {
        var window = new Windows.ScopeWindow { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() != true || !CanLeave()) return false;
        Switch(() => Workspace.StartFrom(window.Chosen!, window.Base!, window.Modules));
        return true;
    }

    private void Panel_Click(object sender, RoutedEventArgs e) => ShowPanel();

    private void ShowPanel()
    {
        DataScroll.Visibility = DataTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        StepsScroll.Visibility = DataTab.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowSteps()
    {
        StepsPanel.Children.Clear();
        var steps = Workspace.Steps;
        void Count() => StepsTab.Content = $"Da fare ({steps.Count(s => !Workspace.Draft.Done.Contains(s.Text))})";
        foreach (var step in steps)
        {
            var text = new StackPanel();
            text.Children.Add(Ui.Label(step.Text));
            text.Children.Add(Ui.Label(step.Template, "Muted"));
            var box = new CheckBox { Content = text, IsChecked = Workspace.Draft.Done.Contains(step.Text), Margin = new Thickness(0, 0, 0, 14) };
            System.Windows.Automation.AutomationProperties.SetName(box, step.Text);
            box.Click += (_, _) => { Workspace.SetDone(step.Text, box.IsChecked == true); Count(); };
            StepsPanel.Children.Add(box);
        }
        StepsPanel.Children.Add(Ui.Label(steps.Count == 0 ? "Niente da completare a mano." : Workspace.Opened != null ? "Le spunte arrivano in DA-FARE.md quando aggiorni il progetto." : "L'elenco viene copiato anche nel progetto, nel file DA-FARE.md.", "Muted"));
        Count();
    }

    // ---- Page

    private int _refresh;

    private async void Refresh()
    {
        var turn = ++_refresh;
        if (Workspace.Base is not { } template)
        {
            Preview.ShowMessage("Nella libreria non c'è ancora una base. Creane una in \"Nuovo modello\".");
            return;
        }
        try
        {
            var modules = Workspace.Modules;
            var data = new Dictionary<string, string>(Workspace.Draft.Values);
            var edits = Workspace.Draft.Edits.Copy();
            var composition = await Task.Run(() => Composer.Compose(template, modules, data, preview: true, edits));
            if (turn != _refresh) return;
            await Preview.ShowAsync(composition, modules.Prepend(template));
        }
        catch (Exception ex)
        {
            if (turn != _refresh) return;
            Log.Write("Anteprima non aggiornata", ex);
            Preview.ShowMessage(ex is ForgeException ? ex.Message : "L'anteprima non è disponibile per questo modello.");
        }
    }

    private void Width_Click(object sender, RoutedEventArgs e)
    {
        _pageWidth = double.Parse((string)((RadioButton)sender).Tag);
        FitPage();
    }

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs e) => FitPage();

    private void FitPage()
    {
        var room = Math.Max(200, Stage.ActualWidth - 32);
        Frame.Width = Math.Min(room, _pageWidth);
        Preview.LayoutWidth = _pageWidth;
    }
}
