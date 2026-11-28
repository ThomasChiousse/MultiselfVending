using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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
            Converters.MediaImageConverter.ImageFolder = Path.Combine(AppContext.BaseDirectory, options.Media.ImageFolder);
            var videoFolder = Path.Combine(AppContext.BaseDirectory, options.HomeScreen.VideoFolder);
            var videos = Directory.Exists(videoFolder)
                ? Directory.GetFiles(videoFolder).Where(f => f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wmv", StringComparison.OrdinalIgnoreCase)).Order().ToList()
                : [];

            _shell = new ShellViewModel(context, _host.Services.GetRequiredService<Localizer>(), new WpfDispatcher(Dispatcher), videos);
            var window = new MainWindow(_shell, fullScreen: !simulator);
            MainWindow = window;
            window.Show();

            // Home videos: own window over the kiosk, 30 s apart, a touch closes it and starts an order.
            _videos = new HomeVideoScheduler(_shell, videos);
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

    protected override async void OnExit(ExitEventArgs e)
    {
        _videos?.Dispose();
        _shell?.Dispose();
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(5));
            _host.Dispose();
        }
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
