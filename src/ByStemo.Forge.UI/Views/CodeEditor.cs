using System.IO;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace ByStemo.Forge.UI.Views;

/// <summary>The code editor, the same wherever a source is written.</summary>
public class CodeEditor : TextEditor
{
    public CodeEditor()
    {
        FontFamily = (FontFamily)Application.Current.FindResource("font-code");
        FontSize = 13;
        ShowLineNumbers = WordWrap = true;
        Padding = new Thickness(4, 6, 0, 0);
        HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto;
        SetResourceReference(BackgroundProperty, "color-surface");
        SetResourceReference(ForegroundProperty, "color-text");
        SetResourceReference(LineNumbersForegroundProperty, "color-text-muted");
        System.Windows.Automation.AutomationProperties.SetName(this, "Codice sorgente");
        Options.EnableHyperlinks = Options.EnableEmailHyperlinks = false;
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 2;
        TextArea.SelectionCornerRadius = 0;
        TextArea.SelectionBorder = null;
        TextArea.SelectionForeground = null;
        TextArea.SetResourceReference(ICSharpCode.AvalonEdit.Editing.TextArea.SelectionBrushProperty, "color-selected");
        TextArea.TextView.LineTransformers.Add(new MarkerColorizer());
        SearchPanel.Install(this);
        // The palette outlives the window this editor is in.
        Loaded += (_, _) => { Skin.Changed -= Redraw; Skin.Changed += Redraw; };
        Unloaded += (_, _) => Skin.Changed -= Redraw;
    }

    private void Redraw() => TextArea.TextView.Redraw();

    /// <summary>Colours the code by the kind of file.</summary>
    public void ColorAs(string? file) => SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(file ?? string.Empty) switch
    {
        ".svg" or ".xaml" => ".xml", ".astro" or ".vue" => ".html", ".mjs" or ".ts" or ".tsx" or ".jsx" => ".js", var other => other
    });

    /// <summary>Shows the variable parts, and keeps the language colours readable on dark backgrounds.</summary>
    private class MarkerColorizer : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (Skin.Dark)
                ChangeLinePart(line.Offset, line.EndOffset, element =>
                {
                    if (element.TextRunProperties.ForegroundBrush is not SolidColorBrush { Color: var c }) return;
                    if (c.R * .299 + c.G * .587 + c.B * .114 >= 140) return;
                    byte Lift(byte x) => (byte)(x + (255 - x) * .58);
                    var brush = new SolidColorBrush(Color.FromRgb(Lift(c.R), Lift(c.G), Lift(c.B)));
                    brush.Freeze();
                    element.TextRunProperties.SetForegroundBrush(brush);
                });
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(CurrentContext.Document.GetText(line), "__[A-Z][A-Z0-9_]*?(?::[a-z]+)?__"))
                ChangeLinePart(line.Offset + match.Index, line.Offset + match.Index + match.Length, element =>
                {
                    element.TextRunProperties.SetForegroundBrush((Brush)Application.Current.Resources["color-link"]);
                    element.TextRunProperties.SetBackgroundBrush((Brush)Application.Current.Resources["color-selected"]);
                });
        }
    }
}
