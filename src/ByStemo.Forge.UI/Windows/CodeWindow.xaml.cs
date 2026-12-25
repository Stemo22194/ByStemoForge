using System.ComponentModel;
using System.Windows;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.UI.Windows;

/// <summary>Edits a template of the library.</summary>
public partial class CodeWindow : Window
{
    public CodeWindow(Core.Template template)
    {
        InitializeComponent();
        Ui.TintCaption(this);
        Title = template.Name + ", codice del modello";
        Code.OpenLibrary(template);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && !Code.CanLeave()) e.Cancel = true;
        if (!e.Cancel) Code.Release();
    }
}
