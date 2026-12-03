using System.Text;
using System.Windows;
using TransubPlayer.Localization;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class App : System.Windows.Application
{
    private static int _unhandledDialogOpen;

    protected override void OnStartup(StartupEventArgs e)
    {
        // GBK / GB18030 sidecars are common next to Chinese media.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            // MessageBox pumps the dispatcher; a recurring XAML fault would otherwise
            // open unbounded error dialogs.
            if (Interlocked.CompareExchange(ref _unhandledDialogOpen, 1, 0) != 0)
                return;
            try
            {
                PlayerLog.Write("UI 未处理异常：" + args.Exception);
                var msg = args.Exception.Message;
                if (args.Exception.InnerException is { } inner
                    && !string.IsNullOrWhiteSpace(inner.Message)
                    && !msg.Contains(inner.Message, StringComparison.Ordinal))
                    msg = msg + "\n\n" + inner.Message;
                MessageBox.Show(msg, "Transub Player", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Interlocked.Exchange(ref _unhandledDialogOpen, 0);
            }
        };
        // Logoff/shutdown: ask MainWindow to close orderly (ShutdownAsync). Do not KillRemaining
        // here — that races Whisper GPU release / mpv quit. OnExit + ProcessExit remain backstops.
        SessionEnding += (_, _) =>
        {
            try
            {
                if (MainWindow is { } w)
                    w.Dispatcher.BeginInvoke(() => { try { w.Close(); } catch { /* ignore */ } });
            }
            catch { /* OnExit / ProcessExit backstop */ }
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ChildProcessLifetime.KillRemaining();

        // Zip extracts keep Zone.Identifier; Windows Defender / SmartScreen may block exe + mpv + python.
        try
        {
            var root = AppContext.BaseDirectory;
            var cleared = MarkOfTheWeb.ClearLaunchCritical(root);
            if (cleared > 0)
                PlayerLog.Write($"Startup: cleared Internet mark on {cleared} launch file(s)");
            MarkOfTheWeb.ClearInstallDirectoryBackground(root);
        }
        catch
        {
            // ignore — must not block launch
        }

        // Before MainWindow loads so first paint uses the right pack.
        var bootSettings = AppSettings.Load();
        Loc.Apply(bootSettings.UiLanguage);
        // Pin Whisper runtime order before any WhisperFactory can load a sticky native lib.
        AsrRuntime.Apply(bootSettings);

        if (!SingleInstanceHost.TryBecomePrimary(out var startupArgs))
        {
            Shutdown();
            return;
        }

        var main = new MainWindow();
        MainWindow = main;
        // Listen before Show so a rapid second launch can forward paths.
        SingleInstanceHost.StartListening(main.HandleExternalOpen);
        main.Show();
        if (startupArgs.Length > 0)
            main.HandleExternalOpen(startupArgs);

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SingleInstanceHost.StopListening();
        ChildProcessLifetime.KillRemaining();
        base.OnExit(e);
    }
}
