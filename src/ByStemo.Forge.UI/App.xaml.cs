using System.Windows;

namespace ByStemo.Forge.UI;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write("Errore non gestito", args.Exception);
            MessageBox.Show("Si è verificato un errore imprevisto. Il lavoro in corso resta aperto.\n\n" + args.Exception.Message,
                "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        try
        {
            var settings = Settings.Load();
            Skin.Apply(settings.Palette, settings.Dark);
            Workspace.Start(settings);
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            // Another program of the suite may ask for a project.
            if (e.Args.FirstOrDefault() is { } project && System.IO.Directory.Exists(project)) window.OpenProject(project);
            _ = Task.Run(Preview.PreviewHost.CleanUp);
        }
        catch (Exception ex)
        {
            Log.Write("Avvio non riuscito", ex);
            MessageBox.Show("Forge non riesce ad avviarsi.\n\n" + ex.Message, "ByStemo Forge", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
