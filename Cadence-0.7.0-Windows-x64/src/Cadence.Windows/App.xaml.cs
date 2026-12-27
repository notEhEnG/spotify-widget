using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Cadence.Windows;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private bool _ownsInstance;
    private EventWaitHandle? _restartSignal;
    private RegisteredWaitHandle? _restartWait;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.Contains("--verify-ui");
        bool verification = test || e.Args.Contains("--verify-drag") || e.Args.Contains("--verify-dock");
        bool demo = verification || e.Args.Contains("--demo");
        bool probe = e.Args.Contains("--probe");
        if (!verification && !probe &&
            !ClaimInstance(demo ? "Local\\Cadence.DemoWidget.v1" : "Local\\Cadence.DesktopWidget.v1",
                e.Args.Contains("--replace"))) return;
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                string folder = Path.Combine(AppContext.BaseDirectory, "data");
                Directory.CreateDirectory(folder);
                // Exception messages can contain a URL, OAuth response or private track metadata.
                if (!verification && !demo && !probe)
                    File.AppendAllText(Path.Combine(folder, "errors.log"), DateTimeOffset.UtcNow + " " + args.Exception.GetType().Name + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // Unexpected UI failures must be visible, rather than silently corrupting state.
            args.Handled = true;
            if (verification || probe) { Shutdown(1); return; }
            MessageBox.Show("Cadence hit an unexpected error. Restart it from the launcher. Details are in data/errors.log.", "Cadence");
            Shutdown(1);
        };
        var window = new WidgetWindow(demo, test, e.Args);
        MainWindow = window;
        window.Show();
    }
    private bool ClaimInstance(string name, bool replace)
    {
        using var launch = new Mutex(false, name + ".Launch");
        if (!Acquire(launch, TimeSpan.Zero))
        {
            // A launch already waiting for the incumbent handles simultaneous clicks.
            Shutdown();
            return false;
        }
        try
        {
            _singleInstance = new Mutex(false, name);
            _ownsInstance = Acquire(_singleInstance, TimeSpan.Zero);
            if (!_ownsInstance && !replace)
                return RejectLaunch("Cadence is already running. Choose Restart Cadence from its tray menu.");

            if (!_ownsInstance && EventWaitHandle.TryOpenExisting(name + ".Replace", out var activeSignal))
            {
                using (activeSignal) activeSignal.Set();
                _ownsInstance = Acquire(_singleInstance, TimeSpan.FromSeconds(15));
                if (!_ownsInstance)
                    return RejectLaunch("Cadence is still closing. Try Start Cadence again after its tray icon disappears.");
            }
            else if (!_ownsInstance)
            {
                // Older builds have no restart listener. Check for a graceful exit already in progress.
                _ownsInstance = Acquire(_singleInstance, TimeSpan.FromMilliseconds(500));
                if (!_ownsInstance)
                    return RejectLaunch("An older version of Cadence is running. Choose Quit in its tray menu once, then open Start Cadence again.");
            }

            _restartSignal = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Replace");
            _restartWait = ThreadPool.RegisterWaitForSingleObject(_restartSignal, (_, _) =>
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    if (MainWindow is WidgetWindow widget) await widget.QuitAsync();
                })), null, Timeout.Infinite, executeOnlyOnce: true);
            return true;
        }
        finally { launch.ReleaseMutex(); }
    }

    private bool RejectLaunch(string message)
    {
        MessageBox.Show(message, "Cadence");
        Shutdown(1);
        return false;
    }

    private static bool Acquire(Mutex mutex, TimeSpan timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _restartWait?.Unregister(null);
        _restartSignal?.Dispose();
        if (_ownsInstance) _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
