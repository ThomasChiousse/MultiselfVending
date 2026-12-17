using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vending.Kiosk.Core.Composition;
using Vending.Kiosk.Core.Infrastructure;
using Vending.Kiosk.Core.Localization;
using Vending.Kiosk.Core.Logging;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk;

/// <summary>
/// Start-up: configuration (appsettings.json, plus appsettings.Simulator.json with --simulator),
/// services, start-up sequence, then the main window. Simulator mode also opens the developer panel.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Disposed in OnExit, the WPF application lifetime.")]
public partial class App : System.Windows.Application
{
    private IHost? _host;
    private ShellViewModel? _shell;
    private HomeVideoScheduler? _videos;
    private SingleInstance? _instance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = SingleInstance.TryStart();
        if (_instance is null)
        {
            Shutdown(0); // already running: the other kiosk comes to the front
            return;
        }
        _instance.OnSecondStart(() => Dispatcher.BeginInvoke(() =>
        {
            if (MainWindow is not { } main) return;
            if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Maximized;
            main.Activate();
        }));
        // CB.dll (Ingenico) reads its licence "bleutec.txt" relative to the current directory:
        // it must be the exe folder, whatever shortcut or scheduled task started the kiosk.
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        // Last safety net: an error nobody caught is logged and the kiosk keeps running instead of closing.
        DispatcherUnhandledException += (_, args) =>
        {
            LogUnexpected("Unhandled error on the UI thread (kiosk kept running)", args.Exception);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogUnexpected("Unobserved background task error", args.Exception);
            args.SetObserved();
        };
        var simulator = e.Args.Contains("--simulator", StringComparer.OrdinalIgnoreCase);
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
            if (simulator) builder.Configuration.AddJsonFile("appsettings.Simulator.json", optional: false);
            builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
            // Monthly text logs: logs\2026\11_november.txt (folder configurable with "Logging:File:Folder").
            builder.Logging.AddMonthlyFiles(Path.Combine(AppContext.BaseDirectory, builder.Configuration["Logging:File:Folder"] ?? "logs"));
            builder.Services.AddKiosk(builder.Configuration);
            _host = builder.Build();

            var context = await _host.Services.GetRequiredService<KioskStartup>().StartAsync();
            var options = context.Options;
            Converters.MediaImageConverter.ImageFolder = context.Media?.ImageFolder ?? Path.Combine(AppContext.BaseDirectory, options.Media.ImageFolder);

            _shell = new ShellViewModel(context, _host.Services.GetRequiredService<Localizer>(), new WpfDispatcher(Dispatcher));
            var window = new MainWindow(_shell, fullScreen: !simulator);
            MainWindow = window;
            window.Show();

            // Home videos: own window over the kiosk, 30 s apart, a touch closes it and shows the home screen.
            // The list (backoffice, dates, downloads) is read again before each video.
            _videos = new HomeVideoScheduler(_shell, context.HomeVideosToday);
            VideoWindow? playing = null;
            _videos.PlayRequested += (_, path) =>
            {
                playing = new VideoWindow(window, path);
                playing.Finished += (_, tapped) =>
                {
                    playing = null;
                    if (tapped) _videos.VideoTapped();
                    else _videos.VideoEnded();
                };
                playing.Show();
            };
            _videos.StopRequested += (_, _) => { playing?.Stop(); playing = null; };

            // Set-up problems that leave the kiosk usable (e.g. bleutec.txt missing): shown once, then it runs.
            if (context.StartupWarnings.Count > 0)
                MessageBox.Show(window, string.Join(Environment.NewLine + Environment.NewLine, context.StartupWarnings),
                    "Problème de configuration", MessageBoxButton.OK, MessageBoxImage.Warning);

            // QR reader in keyboard mode: everything typed in the kiosk's windows goes to it (it ignores it while a
            // serial reader is in use). Handled events too, so a focused button cannot swallow the code.
            if (_host.Services.GetService<Hardware.Abstractions.Scanning.KeyboardCodeScanner>() is { } keyboardReader)
                EventManager.RegisterClassHandler(typeof(Window), TextCompositionManager.TextInputEvent,
                    new TextCompositionEventHandler((_, e) => keyboardReader.Feed(e.Text)), true);

            var sims = _host.Services.GetRequiredService<SimulatorDevices>();
            if (sims.Any) new SimulatorPanel(sims, context) { Owner = window }.Show();
        }
#pragma warning disable CA1031 // Any start-up failure must be shown, not crash silently.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            using (var fallback = new MonthlyFileLoggerProvider(Path.Combine(AppContext.BaseDirectory, "logs")))
                fallback.CreateLogger("Startup").Log(Microsoft.Extensions.Logging.LogLevel.Critical, 0, "Start-up failed", ex, (m, _) => m);
            MessageBox.Show(ex.ToString(), "Démarrage impossible", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void LogUnexpected(string what, Exception ex)
    {
        var logger = _host?.Services.GetService<ILoggerFactory>()?.CreateLogger("Kiosk");
        if (logger is not null)
        {
            logger.Log(Microsoft.Extensions.Logging.LogLevel.Error, 0, what, ex, (m, _) => m);
            return;
        }
        using var fallback = new MonthlyFileLoggerProvider(Path.Combine(AppContext.BaseDirectory, "logs"));
        fallback.CreateLogger("Kiosk").Log(Microsoft.Extensions.Logging.LogLevel.Error, 0, what, ex, (m, _) => m);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _videos?.Dispose();
        _shell?.Dispose();
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(5));
            _host.Dispose();
        }
        _instance?.Dispose();
        base.OnExit(e);
    }

    private sealed class WpfDispatcher(Dispatcher dispatcher) : IUiDispatcher
    {
        public void Post(Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.BeginInvoke(action);
        }
    }
}
