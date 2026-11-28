using System.Windows;
using GrammarFixer.Core;
using GrammarFixer.Services;
using GrammarFixer.UI;
using Hardcodet.Wpf.TaskbarNotification;

namespace GrammarFixer;

public partial class App : WpfApp
{
    private AppController?    _controller;
    private TrayIconManager?  _trayIcon;
    private AiClient?            _aiClient;

    protected override void OnStartup(StartupEventArgs e)
    {
        HookTerminalCrashLogging();
        base.OnStartup(e);
        var settings = SettingsService.Load();

        _aiClient  = new AiClient(settings, CredentialService.LoadApiKey);

        _controller = new AppController(settings, _aiClient);
        _trayIcon   = new TrayIconManager(_controller);
        _trayIcon.Initialize();
        _controller.AttachTrayIcon(_trayIcon);
        _controller.Start();

        AutostartHelper.EnsureAutostart();
    }

    /// <summary>
    /// Mirrors unhandled exceptions to stderr when launched via <c>dotnet run</c> or a terminal.
    /// File logs remain the primary trail in %LOCALAPPDATA%\GrammarFixer\logs\.
    /// </summary>
    private void HookTerminalCrashLogging()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            var msg = $"[UI CRASH] {args.Exception}";
            Console.Error.WriteLine(msg);
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, msg);
            args.Handled = false;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var msg = $"[FATAL] {args.ExceptionObject}";
            Console.Error.WriteLine(msg);
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, msg);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            var msg = $"[TASK CRASH] {args.Exception}";
            Console.Error.WriteLine(msg);
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, msg);
            args.SetObserved();
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Stop();
        _trayIcon?.Dispose();
        base.OnExit(e);
    }
}
