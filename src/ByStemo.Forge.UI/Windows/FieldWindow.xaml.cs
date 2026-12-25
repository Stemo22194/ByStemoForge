using System.Windows;
using System.Windows.Controls;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

public record FieldType(string Id, string Label)
{
    public static readonly FieldType[] All =
    {
        new(TemplateField.Text, "Testo"), new(TemplateField.LongText, "Testo lungo"), new(TemplateField.Phone, "Telefono"), new(TemplateField.Email, "Email"),
        new(TemplateField.Url, "Indirizzo web"), new(TemplateField.Color, "Colore"), new(TemplateField.Choice, "Scelta da un elenco"),
        new(TemplateField.Image, "Immagine"), new(TemplateField.Images, "Più immagini")
    };
    public static string NameOf(string id) => All.FirstOrDefault(t => t.Id == id)?.Label ?? id;
}

/// <summary>A variable part of a template: how it is called, what it accepts, what stands for it in the preview.</summary>
public partial class FieldWindow : Window
{
    private readonly TemplateEditor _editor;
    private readonly TemplateField? _field;
    private readonly string? _key;

    public string Key => _field?.Key ?? _key ?? Extractor.KeyFrom(LabelBox.Text.Trim());

    /// <param name="field">The part to change, or null for a new one.</param>
    /// <param name="key">For a new one, the name already written in the code.</param>
    public FieldWindow(TemplateEditor editor, TemplateField? field = null, string? key = null)
    {
        InitializeComponent();
        Ui.TintCaption(this);
        (_editor, _field, _key) = (editor, field, key);
        Title = HeadText.Text = field == null ? "Nuova parte variabile" : "Modifica la parte variabile";
        ConfirmButton.Content = field == null ? "Aggiungi" : "Salva";
        var images = editor.Files().Where(f => f != Core.Template.FileName && !editor.IsPart(f)).Select(TemplateEditor.InProject).Where(Picture.IsPicture).ToList();
        foreach (var image in images)
            Pictures.Children.Add(new CheckBox { Content = new TextBlock { Text = image, TextWrapping = TextWrapping.Wrap }, Tag = image, Margin = new Thickness(0, 0, 0, 8), IsChecked = field?.ExampleFiles.Contains(image, StringComparer.OrdinalIgnoreCase) == true });
        if (images.Count == 0) Pictures.Children.Add(Ui.Label("Il modello non contiene immagini. Puoi importarne una e indicarla dopo.", "Muted"));
        LabelBox.Text = field?.Label ?? (key == null ? string.Empty : char.ToUpper(key[0]) + key[1..].ToLowerInvariant().Replace('_', ' '));
        TypeBox.ItemsSource = FieldType.All;
        TypeBox.SelectedItem = FieldType.All.First(t => t.Id == (field?.Type ?? (key == null ? TemplateField.Text : Guess(key))));
        ExampleBox.Text = field is { IsPicture: false } ? field.Example : ExampleBox.Text;
        OptionsBox.Text = string.Join("\r\n", field?.Options ?? new());
        RequiredBox.IsChecked = field?.Required;
        ShowKey();
        Loaded += (_, _) => { LabelBox.Focus(); LabelBox.SelectAll(); };
    }

    private static string Guess(string key) => key.StartsWith("COLORE") ? TemplateField.Color : key.StartsWith("TELEFONO") ? TemplateField.Phone : key.StartsWith("EMAIL") ? TemplateField.Email
        : key.StartsWith("FOTO") ? TemplateField.Images : key.StartsWith("LOGO") || key.StartsWith("IMMAGINE") ? TemplateField.Image : TemplateField.Text;

    private string Type => (TypeBox.SelectedItem as FieldType)?.Id ?? TemplateField.Text;

    private void Label_Changed(object sender, TextChangedEventArgs e) => ShowKey();

    private void ShowKey() => KeyText.Text = LabelBox.Text.Trim().Length == 0 && _field == null && _key == null ? "È il nome che vedrai compilando un progetto." : $"Nel codice: __{Key}__";

    private void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        var picture = Type is TemplateField.Image or TemplateField.Images;
        Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        OptionsPanel.Visibility = If(Type == TemplateField.Choice);
        ExamplePanel.Visibility = If(!picture);
        PicturePanel.Visibility = If(picture);
        ExampleTitle.Text = Type switch { TemplateField.Color => "Colore iniziale", TemplateField.Choice => "Opzione iniziale", _ => "Esempio, per l'anteprima" };
        // An example that no longer suits the type gives way to one that does.
        var probe = new TemplateField { Type = Type, Options = OptionList() };
        var ready = Type switch { TemplateField.Color => "#24507A", TemplateField.Phone => "+39 02 0000000", TemplateField.Email => "info@example.com", TemplateField.Url => "https://www.example.com", _ => "" };
        if (ExampleBox.Text.Length == 0 || probe.Problem(ExampleBox.Text) != null || IsReady(ExampleBox.Text)) ExampleBox.Text = ready;
    }

    private static bool IsReady(string text) => text is "#24507A" or "+39 02 0000000" or "info@example.com" or "https://www.example.com";

    private List<string> OptionList() => OptionsBox.Text.Split('\n').Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToList();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var field = new TemplateField { Key = Key, Label = LabelBox.Text.Trim(), Type = Type, Required = RequiredBox.IsChecked == true };
        if (field.Type == TemplateField.Choice) field.Options = OptionList();
        field.Example = field.IsPicture ? string.Join(", ", Pictures.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (string)b.Tag)) : ExampleBox.Text.Trim();
        if (field.Type == TemplateField.Choice && field.Example.Length == 0) field.Example = field.Options!.FirstOrDefault() ?? string.Empty;

        ErrorText.Text = field.Label.Length == 0 ? "Scrivi un nome."
            : !Placeholders.IsKey(field.Key) ? "Usa un nome che inizi con una lettera."
            : _field == null && _editor.Template.Fields.Any(f => f.Key == field.Key) ? "C'è già una parte con questo nome."
            : field.Type == TemplateField.Choice && field.Options!.Count < 2 ? "Scrivi almeno due opzioni."
            : field.Type == TemplateField.Image && field.ExampleFiles.Count > 1 ? "Scegli una sola immagine provvisoria."
            : field.Type == TemplateField.Color && field.Example.Length == 0 ? "Scrivi il colore iniziale, come #1E5A4A."
            : field.IsPicture ? string.Empty : field.Problem(field.Example) is { } wrong && field.Example.Length > 0 ? "Esempio: " + char.ToLower(wrong[0]) + wrong[1..] : string.Empty;
        if (ErrorText.Text.Length > 0) return;
        try
        {
            _editor.Change(card =>
            {
                var at = _field == null ? -1 : card.Fields.FindIndex(f => f.Key == _field.Key);
                if (at < 0) card.Fields.Add(field); else card.Fields[at] = field;
            });
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ForgeException or System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Write("Parte variabile non salvata", ex);
            ErrorText.Text = ex is ForgeException ? ex.Message : "La scheda del modello non è scrivibile.";
        }
    }
}
