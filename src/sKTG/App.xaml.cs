using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using sKTG.Localization;

namespace sKTG;

public partial class App : Application
{
    private const string MutexName = "sKTG_SimpleKeyboardToGamepad_Mutex";
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Invoked by the ms-gamingoverlay / ms-gamebar protocol fallback we register (see SystemIntegration).
        // Exit before the single-instance check so no dialog or window flashes.
        if (e.Args.Any(a =>
                string.Equals(a, "--ms-gamingoverlay", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "--ms-gamebar", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(0);
            return;
        }

        // Invoked by the uninstaller: remove per-user integration without starting the UI.
        if (e.Args.Any(a => string.Equals(a, "--cleanup", StringComparison.OrdinalIgnoreCase)))
        {
            try { sKTG.Services.SystemIntegration.CleanupUserIntegration(); } catch { /* ignored */ }
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                Loc.Instance.Get("app.alreadyRunning"),
                Loc.Instance.Get("app.alreadyRunningTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown(0);
            return;
        }

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            string logPath = WriteErrorLog(ex);
            MessageBox.Show(
                Loc.Instance.Format("app.fatalBody", logPath),
                Loc.Instance.Get("app.fatalTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _instanceMutex?.ReleaseMutex(); } catch { /* not owned */ }
        try { _instanceMutex?.Dispose(); } catch { /* ignored */ }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string logPath = WriteErrorLog(e.Exception);
        try
        {
            MessageBox.Show(
                Loc.Instance.Format("app.fatalBody", logPath),
                Loc.Instance.Get("app.fatalTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { /* ignored */ }
        e.Handled = true;
    }

    private static string WriteErrorLog(Exception ex)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "sKTG", "logs");
        string path = Path.Combine(dir, "error.log");
        try
        {
            Directory.CreateDirectory(dir);
            File.AppendAllText(path, $"[{DateTime.Now:O}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // logging must never throw
        }
        return path;
    }
}
