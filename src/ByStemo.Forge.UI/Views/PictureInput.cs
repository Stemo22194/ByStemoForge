using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ByStemo.Forge.Core;
using Microsoft.Win32;

namespace ByStemo.Forge.UI.Views;

/// <summary>Chooses the images of a field: from a window or by dropping files on it.</summary>
public class PictureInput : Border
{
    private readonly TemplateField _field;
    private readonly StackPanel _panel = new();
    private readonly TextBlock _error = Ui.Label(string.Empty, "FieldError");
    private List<Picture> _pictures;
    private bool _busy;

    public event Action<string>? Changed;

    public PictureInput(TemplateField field, string value)
    {
        _field = field;
        _pictures = Picture.Parse(value) ?? new();
        AllowDrop = true;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        Child = _panel;
        DragOver += (_, e) => { e.Effects = Dropped(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += async (_, e) => { e.Handled = true; await AddAsync(Dropped(e)); };
        Show();
    }

    private bool Many => _field.Type == TemplateField.Images;

    private static List<string> Dropped(DragEventArgs e) => (e.Data.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>()).Where(ImageStore.Accepts).ToList();

    private void Show()
    {
        _panel.Children.Clear();
        for (var i = 0; i < _pictures.Count; i++) _panel.Children.Add(Row(i));
        var add = new Button { Content = _busy ? "Preparo le immagini..." : Many ? "Aggiungi foto" : _pictures.Count == 0 ? "Scegli immagine" : "Cambia immagine", HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !_busy, ToolTip = "Puoi anche trascinarle qui" };
        System.Windows.Automation.AutomationProperties.SetName(add, $"{add.Content}: {_field.Label}");
        add.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = _field.Label, Filter = ImageStore.Filter, Multiselect = Many };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) await AddAsync(dialog.FileNames);
        };
        _panel.Children.Add(add);
        _panel.Children.Add(_error);
    }

    private UIElement Row(int index)
    {
        var picture = _pictures[index];
        // In an opened project the image is already inside it.
        var file = Path.IsPathFullyQualified(picture.File) ? picture.File : Path.Combine(Workspace.Opened?.Folder ?? "", picture.File);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var frame = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        frame.SetResourceReference(BorderBrushProperty, "color-border");
        frame.SetResourceReference(BackgroundProperty, "color-canvas");
        if (ImageStore.Thumbnail(file) is { } thumbnail) frame.Child = new Image { Source = thumbnail, Stretch = Stretch.Uniform };
        else
        {
            var kind = Ui.Label(Path.GetExtension(file).TrimStart('.').ToUpperInvariant(), "Muted");
            (kind.HorizontalAlignment, kind.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            frame.Child = kind;
        }
        row.Children.Add(frame);

        var side = new StackPanel();
        var text = new TextBox { Text = picture.Text, MaxLength = 200 };
        Ui.SetPlaceholder(text, "Descrivi cosa si vede");
        text.ToolTip = "La leggono Google e chi non vede l'immagine";
        System.Windows.Automation.AutomationProperties.SetName(text, $"Descrizione di {_field.Label} {index + 1}");
        text.TextChanged += (_, _) => { _pictures[index] = _pictures[index] with { Text = text.Text }; Tell(); };
        side.Children.Add(text);
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        void Tool(string icon, string name, bool enabled, Action act)
        {
            var button = new Button { Style = Ui.Style("IconButton"), Width = 26, Height = 24, IsEnabled = enabled && !_busy, ToolTip = name };
            Ui.SetIcon(button, Ui.Glyph(icon));
            System.Windows.Automation.AutomationProperties.SetName(button, $"{name}: {_field.Label} {index + 1}");
            button.Click += (_, _) => { act(); Show(); Tell(); };
            tools.Children.Add(button);
        }
        if (Many)
        {
            Tool("up", "Sposta prima", index > 0, () => Swap(index, index - 1));
            Tool("down", "Sposta dopo", index < _pictures.Count - 1, () => Swap(index, index + 1));
        }
        Tool("close", "Togli", true, () => _pictures.RemoveAt(index));
        side.Children.Add(tools);
        row.Children.Add(side);
        return row;
    }

    private void Swap(int a, int b) => (_pictures[a], _pictures[b]) = (_pictures[b], _pictures[a]);
    private void Tell() => Changed?.Invoke(Picture.Write(_pictures));

    private async Task AddAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0 || _busy) return;
        _busy = true;
        _error.Text = string.Empty;
        Show();
        var problems = new List<string>();
        foreach (var file in Many ? files : files.Take(1))
            try
            {
                var copy = await Task.Run(() => ImageStore.Import(file));
                if (Many) _pictures.Add(new(copy, string.Empty));
                else _pictures = new() { new(copy, _pictures.FirstOrDefault()?.Text ?? string.Empty) };
            }
            catch (Exception ex)
            {
                Log.Write("Immagine non aggiunta", ex);
                problems.Add(ex is ForgeException ? ex.Message : $"{Path.GetFileName(file)} non è leggibile.");
            }
        _busy = false;
        Show();
        _error.Text = string.Join("\n", problems);
        // The form may have been rebuilt for another project in the meantime.
        if (IsLoaded) Tell();
    }
}
