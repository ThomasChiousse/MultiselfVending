using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Application.Configuration;
using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Hardware.Abstractions.Cash;
using Vending.Hardware.Abstractions.Payment;
using Vending.Hardware.Jofemar.JConnect;
using Vending.Hardware.Jofemar.Vision;
using Vending.Kiosk.Core.Infrastructure;
using Vending.Persistence;

namespace Vending.Kiosk.Core.Composition;

/// <summary>
/// Start-up sequence, before the first customer: database ready → unfinished sales recovered →
/// catalogue and stock loaded → devices opened and configured.
/// </summary>
public sealed partial class KioskStartup(IServiceProvider services) : IAsyncDisposable
{
    private readonly ILogger _logger = services.GetService<ILogger<KioskStartup>>() ?? (ILogger)NullLogger.Instance;
    private readonly CancellationTokenSource _stop = new();
    private Task? _visionPump;
    private TemperatureRecorder? _temperatures;

    public async Task<KioskContext> StartAsync(CancellationToken cancellationToken = default)
    {
        var options = services.GetRequiredService<KioskOptions>();
        var database = services.GetRequiredService<DatabaseOptions>();
        var clock = services.GetRequiredService<TimeProvider>();
        var contexts = services.GetRequiredService<IDbContextFactory<VendingDbContext>>();

        await using (var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            if (db.Database.IsSqlite())
            {
                await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                DatabaseGuard.CheckSqlServerTarget(database.ConnectionString);
                await DatabaseGuard.CheckSchemaOwnershipAsync(db, cancellationToken).ConfigureAwait(false);
                await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }
            if (database.SeedDemoData) DemoData.Seed(db, DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
        }

        await OpenDevicesAsync(options, cancellationToken).ConfigureAwait(false);

        var journal = services.GetRequiredService<EfSaleJournal>();
        var terminal = services.GetService<IPaymentTerminal>();
        var recovered = await new SaleRecovery(journal, journal, terminal, services.GetService<ILogger<SaleRecovery>>())
            .RecoverAsync(cancellationToken).ConfigureAwait(false);
        if (recovered.Count > 0) LogRecovered(recovered.Count);

        var catalog = await services.GetRequiredService<CatalogStore>().LoadAsync(cancellationToken).ConfigureAwait(false);
        var inventory = await services.GetRequiredService<InventoryStore>().LoadAsync(cancellationToken).ConfigureAwait(false);

        var warnings = new List<string>();
        if (terminal is Hardware.Payment.Ingenico.IngenicoTerminal
            && Hardware.Payment.Ingenico.IngenicoLicence.Problem(AppContext.BaseDirectory) is { } licence)
        {
            LogStartupWarning(licence);
            warnings.Add(licence + " Le paiement par carte ne fonctionnera pas.");
        }
        if (terminal is Hardware.Payment.Ingenico.IngenicoTerminal
            && Hardware.Payment.Ingenico.IngenicoTextSearch.Problem() is { } textSearch)
        {
            LogStartupWarning(textSearch);
            warnings.Add(textSearch + " Le paiement par carte ne fonctionnera pas.");
        }

        // Like the previous kiosk: the card terminal is initialised at start-up, not at the first payment.
        if (terminal is not null) _ = CheckTerminalAsync(terminal);

        var orchestrator = services.GetRequiredService<DispenseOrchestrator>();
        var card = terminal is null ? null : new CardSaleProcessor(terminal, orchestrator, services.GetService<ILogger<CardSaleProcessor>>());
        var changer = services.GetService<ICoinChanger>();
        var cash = changer is null ? null : new CashSaleProcessor(changer, orchestrator);

        var machines = services.GetService<Hardware.Abstractions.Machines.IMachineMonitor>();
        if (machines is not null) await machines.RefreshAsync(cancellationToken).ConfigureAwait(false);

        // Missing pictures / videos come from the media server, in the background (the kiosk opens without them).
        var media = services.GetRequiredService<Media.MediaLibrary>();
        media.Start(options.Media.SyncMinutes > 0 ? TimeSpan.FromMinutes(options.Media.SyncMinutes) : Timeout.InfiniteTimeSpan);

        var accounts = services.GetService<Application.Accounts.CustomerAccounts>();
        if (accounts is not null)
        {
            if (services.GetService<Application.Accounts.ICustomerDirectory>() is null)
            {
                LogStartupWarning("customer accounts on but no SMOCLI connection string: only accounts already on this kiosk can log in");
                warnings.Add("Comptes clients activés mais la base SMOCLI n'est pas configurée (Kiosk:Accounts:Smocli:ConnectionString) : "
                    + "seuls les comptes déjà connus de ce kiosque pourront se connecter.");
            }
            accounts.Start(TimeSpan.FromMinutes(Math.Max(1, options.Accounts.SyncMinutes)));
        }
        var scanner = services.GetService<Hardware.Abstractions.Scanning.ICodeScanner>();
        if (scanner is Hardware.Abstractions.Scanning.SerialOrKeyboardScanner serialScanner)
            serialScanner.Failed += (_, ex) => LogScannerFailed(options.QrScanner.Port ?? "", ex.Message);
        if (scanner is not null) await scanner.StartAsync(cancellationToken).ConfigureAwait(false);
        if (scanner is Hardware.Abstractions.Scanning.SerialOrKeyboardScanner started)
            LogScannerMode(started.ActiveMode, options.QrScanner.Port ?? "-");

        var context = new KioskContext(options, catalog, inventory, clock, journal, card, cash)
        {
            Accounts = accounts,
            AccountSales = accounts is null || !options.Payment.Account ? null : new AccountSaleProcessor(orchestrator),
            Scanner = scanner,
            AgeCamera = services.GetService<Hardware.Abstractions.AgeCheck.IAgeEstimator>(),
            Machines = machines,
            Media = media,
            LoadCatalog = services.GetRequiredService<CatalogStore>().LoadAsync,
            Log = services.GetService<ILoggerFactory>()?.CreateLogger("Kiosk"),
            StartupWarnings = warnings,
        };
        context.Admin = new StockAdministration(services.GetRequiredService<InventoryStore>(),
            services.GetRequiredService<Hardware.Abstractions.Dispensing.IDispenser>(), context,
            services.GetService<Hardware.Abstractions.Machines.IChannelDetector>());
        services.GetService<SimulatorDevices>()?.Channels?.SeedOnce(inventory.Channels.Select(c => c.Address));

        if (machines is not null && options.Monitoring.TemperatureLogMinutes > 0)
            _temperatures = new TemperatureRecorder(machines, contexts, clock, TimeSpan.FromMinutes(options.Monitoring.TemperatureLogMinutes),
                services.GetService<ILogger<TemperatureRecorder>>());

        context.Log?.Started(catalog.Products.Count, inventory.Channels.Count, recovered.Count);
        return context;
    }

    private async Task OpenDevicesAsync(KioskOptions options, CancellationToken ct)
    {
        if (services.GetService<JConnectLink>() is { } link)
        {
            var vision = services.GetRequiredService<VisionClient>();
            await link.StartAsync(ct).ConfigureAwait(false);
            _visionPump = vision.RunAsync(_stop.Token);
            await vision.EnableExtendedDispenseStatusAsync().ConfigureAwait(false);
            await vision.SetWaitTimingsAsync(options.Dispensing.CollectionWaitMinutes, 0, 10).ConfigureAwait(false);
            foreach (var m in options.Jsd.MachinesOrDefault)
            {
                await vision.SetLightAsync(m.Number, m.LightOn).ConfigureAwait(false);
            }
        }

        if (services.GetService<ICoinChanger>() is { } changer)
            await changer.OpenAsync(ct).ConfigureAwait(false);
    }

    private async Task CheckTerminalAsync(IPaymentTerminal terminal)
    {
        try
        {
            var status = await terminal.GetStatusAsync(_stop.Token).ConfigureAwait(false);
            LogTerminal(terminal.Name, status.IsReady, status.Detail ?? "");
        }
        catch (OperationCanceledException)
        {
        }
#pragma warning disable CA1031 // a terminal check must never stop the kiosk
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogTerminalFailed(terminal.Name, ex);
        }
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _temperatures?.Dispose();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_visionPump is not null)
        {
            try { await _visionPump.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _stop.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Card terminal {Name} at start-up: ready = {Ready} ({Detail})")]
    private partial void LogTerminal(string name, bool ready, string detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Card terminal {Name}: start-up check failed")]
    private partial void LogTerminalFailed(string name, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Start-up: {Problem}")]
    private partial void LogStartupWarning(string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "QR code reader on {Port}: {Reason}")]
    private partial void LogScannerFailed(string port, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "QR code reader: {Mode} mode (serial port {Port})")]
    private partial void LogScannerMode(string mode, string port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} unfinished sale(s) closed at start-up")]
    private partial void LogRecovered(int count);
}
