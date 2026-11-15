using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Cadence.Windows;

public partial class App : Application
{
    private Mutex? _singleInstance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.Contains("--verify-ui");
        bool demo = test || e.Args.Contains("--verify-drag") || e.Args.Contains("--demo");
        if (!demo && !e.Args.Contains("--probe"))
        {
            _singleInstance = new Mutex(true, "Local\\Cadence.DesktopWidget.v1", out bool first);
            if (!first) { MessageBox.Show("Cadence is already running. Restore it from its tray icon; the active shortcut is shown in the tray tooltip.", "Cadence"); Shutdown(); return; }
        }
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                string folder = Path.Combine(AppContext.BaseDirectory, "data");
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "errors.log"), DateTimeOffset.UtcNow + " " + args.Exception.GetType().Name + ": " + args.Exception.Message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // Unexpected UI failures must be visible, rather than silently corrupting state.
            args.Handled = true;
            if (test || e.Args.Contains("--verify-drag") || e.Args.Contains("--probe")) { Shutdown(1); return; }
            MessageBox.Show("Cadence hit an unexpected error. Restart it from the launcher. Details are in data/errors.log.", "Cadence");
            Shutdown(1);
        };
        var window = new WidgetWindow(demo, test, e.Args);
        MainWindow = window;
        window.Show();
    }
    protected override void OnExit(ExitEventArgs e) { _singleInstance?.Dispose(); base.OnExit(e); }
}
