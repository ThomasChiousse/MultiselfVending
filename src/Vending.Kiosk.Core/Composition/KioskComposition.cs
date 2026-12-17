using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vending.Application.Accounts;
using Vending.Application.Configuration;
using Vending.Application.Dispensing;
using Vending.Hardware.Abstractions.Cash;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;
using Vending.Hardware.Abstractions.Scanning;
using Vending.Hardware.Abstractions.Transport;
using Vending.Hardware.CoinChanger.Cf7000;
using Vending.Hardware.Jofemar.JConnect;
using Vending.Hardware.Jofemar.Vision;
using Vending.Hardware.Payment.Ingenico;
using Vending.Hardware.Payment.Pax;
using Vending.Hardware.Simulators;
using Vending.Integration.Smocli;
using Vending.Kiosk.Core.Localization;
using Vending.Persistence;

namespace Vending.Kiosk.Core.Composition;

/// <summary>Simulated devices in use, for the developer panel. Empty in production.</summary>
public sealed class SimulatorDevices
{
    public SimulatedDispenser? Dispenser { get; init; }
    public SimulatedPaymentTerminal? Terminal { get; init; }
    public SimulatedCoinChanger? CoinChanger { get; init; }
    public SimulatedMachines? Machines { get; init; }
    public SimulatedChannelLayout? Channels { get; init; }
    public SimulatedCodeScanner? Scanner { get; init; }
    public SimulatedAgeEstimator? AgeCamera { get; init; }
    public bool Any => Dispenser is not null || Terminal is not null || CoinChanger is not null || Scanner is not null || AgeCamera is not null;
}

/// <summary>"Simulators" section: timings of the simulated devices (defaults feel like the real machine).</summary>
public sealed class SimulatorOptions
{
    public const string Section = "Simulators";
    public int FallMilliseconds { get; init; } = 1500;
    /// <summary>0 = wait for "Collect" in the panel.</summary>
    public int AutoCollectMilliseconds { get; init; } = 4000;
    public int CardCustomerMilliseconds { get; init; } = 2000;

    /// <summary>Where simulated machines keep their setpoints between runs (relative to the kiosk folder). Empty = not kept.</summary>
    public string MachineStateFile { get; init; } = "simulated-machines.json";
}

public static class KioskComposition
{
    public const string Simulator = "Simulator";

    /// <summary>
    /// Registers everything the kiosk needs. Each device is real or simulated depending on configuration
    /// ("Simulator" as JSD port / terminal / coin changer); disabled payment means are not registered at all.
    /// </summary>
    public static IServiceCollection AddKiosk(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = configuration.GetSection(KioskOptions.Section).Get<KioskOptions>() ?? new KioskOptions();
        var database = configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var sim = configuration.GetSection(SimulatorOptions.Section).Get<SimulatorOptions>() ?? new SimulatorOptions();
        // Called from the app's start-up on the UI thread: vendor DLLs that need it are used from there.
        var uiThread = SynchronizationContext.Current;

        services.AddSingleton(options);
        services.AddSingleton(database);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new Localizer(options.Localization.Available, options.Localization.DefaultCulture));

        services.AddDbContextFactory<VendingDbContext>(db =>
        {
            if (database.Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase)) db.UseSqlite(database.ConnectionString);
            else db.UseSqlServer(database.ConnectionString, sql => sql.EnableRetryOnFailure());
        });
        services.AddSingleton<CatalogStore>();
        services.AddSingleton<InventoryStore>();
        services.AddSingleton<EfSaleJournal>();

        // --- dispensing --------------------------------------------------------------------------------
        SimulatedDispenser? simDispenser = null;
        SimulatedMachines? simMachines = null;
        SimulatedChannelLayout? simChannels = null;
        var machineNumbers = options.Jsd.MachinesOrDefault.Select(m => m.Number).ToList();
        if (options.Jsd.Port.Equals(Simulator, StringComparison.OrdinalIgnoreCase))
        {
            simMachines = new SimulatedMachines(machineNumbers,
                string.IsNullOrWhiteSpace(sim.MachineStateFile) ? null : Path.Combine(AppContext.BaseDirectory, sim.MachineStateFile));
            services.AddSingleton<Hardware.Abstractions.Machines.IMachineMonitor>(simMachines);
            simChannels = new SimulatedChannelLayout();
            services.AddSingleton<Hardware.Abstractions.Machines.IChannelDetector>(simChannels);
            simDispenser = new SimulatedDispenser(new SimulatedDispenserOptions
            {
                FallDuration = TimeSpan.FromMilliseconds(sim.FallMilliseconds),
                AutoCollectAfter = sim.AutoCollectMilliseconds > 0 ? TimeSpan.FromMilliseconds(sim.AutoCollectMilliseconds) : null,
            });
            services.AddSingleton<IDispenser>(simDispenser);
        }
        else
        {
            services.AddSingleton<IByteTransport>(_ => new SerialPortTransport(options.Jsd.Port, 9600));
            services.AddSingleton(sp => new JConnectLink(sp.GetRequiredService<IByteTransport>(), null, sp.GetService<ILogger<JConnectLink>>()));
            services.AddSingleton(sp => new VisionClient(sp.GetRequiredService<JConnectLink>()));
            services.AddSingleton(_ => new DispenseTokens());
            services.AddSingleton<Hardware.Abstractions.Machines.IMachineMonitor>(sp =>
                new JofemarMachineMonitor(sp.GetRequiredService<VisionClient>(), machineNumbers));
            services.AddSingleton<Hardware.Abstractions.Machines.IChannelDetector>(sp => new JofemarChannelDetector(sp.GetRequiredService<VisionClient>()));
            services.AddSingleton<IDispenser>(sp => new JofemarDispenser(
                sp.GetRequiredService<VisionClient>(), sp.GetRequiredService<DispenseTokens>(),
                new JofemarDispenserOptions
                {
                    DefaultSpeed = options.Dispensing.DefaultSpeed,
                    DefaultPostDispenseTenths = options.Dispensing.DefaultPostDispenseTenths,
                    Elevator = new ElevatorSettings(options.Dispensing.ElevatorUpper, options.Dispensing.ElevatorAdjustMilliseconds),
                    MaxDispenseDuration = TimeSpan.FromMinutes(options.Dispensing.CollectionWaitMinutes + 5),
                },
                sp.GetService<ILogger<JofemarDispenser>>()));
        }
        services.AddSingleton(sp => new DispenseOrchestrator(sp.GetRequiredService<IDispenser>(),
            new DispenseOrchestratorOptions
            {
                MaxConcurrentDispenses = options.Dispensing.MaxConcurrentDispenses,
                BlockChannelAfterFailure = options.Dispensing.BlockChannelAfterFailure,
            },
            sp.GetService<ILogger<DispenseOrchestrator>>()));

        // --- card ----------------------------------------------------------------------------------------
        SimulatedPaymentTerminal? simTerminal = null;
        if (options.Payment.Card)
        {
            switch (options.Payment.Terminal)
            {
                case var t when t.Equals(Simulator, StringComparison.OrdinalIgnoreCase):
                    simTerminal = new SimulatedPaymentTerminal { CustomerDelay = TimeSpan.FromMilliseconds(sim.CardCustomerMilliseconds) };
                    services.AddSingleton<IPaymentTerminal>(simTerminal);
                    break;
                case var t when t.Equals("PaxMpa", StringComparison.OrdinalIgnoreCase):
                    services.AddSingleton<IPaymentTerminal>(sp => new MpaBridgeTerminal(new MpaBridgeOptions
                    {
                        Host = options.Payment.PaxHost,
                        Port = options.Payment.PaxPort,
                        CollectInstanceName = options.Payment.PaxCollectInstanceName,
                        Token = Environment.GetEnvironmentVariable("VENDING_PAX_TOKEN")
                            ?? throw new InvalidOperationException("Set VENDING_PAX_TOKEN (MPA bridge secret)."),
                    }, sp.GetService<ILogger<MpaBridgeTerminal>>()));
                    break;
                default:
                    services.AddSingleton<IPaymentTerminal>(sp => new IngenicoTerminal(
                        IngenicoDriverFactory.TryCreate(uiThread, string.IsNullOrWhiteSpace(options.Payment.IngenicoDllLog)
                            ? null : Path.Combine(AppContext.BaseDirectory, options.Payment.IngenicoDllLog))
                        ?? throw new InvalidOperationException(
                            "Ingenico selected but this build has no Ingenico DLL: put CB.dll in lib/ (repository root) and rebuild."),
                        new IngenicoOptions { PortName = options.Payment.IngenicoPort },
                        sp.GetService<ILogger<IngenicoTerminal>>()));
                    break;
            }
        }

        // --- cash ----------------------------------------------------------------------------------------
        SimulatedCoinChanger? simChanger = null;
        if (options.Payment.Cash)
        {
            if (options.Payment.CoinChanger.Equals(Simulator, StringComparison.OrdinalIgnoreCase))
            {
                simChanger = new SimulatedCoinChanger();
                services.AddSingleton<ICoinChanger>(simChanger);
            }
            else
            {
                services.AddSingleton<ICoinChanger>(_ => Cf7000Factory.TryCreate(options.Payment.CashChangeStep)
                    ?? throw new InvalidOperationException("CF7000 selected but this build has no \"CF7000 API.dll\" (put it in lib/ and rebuild)."));
            }
        }

        // --- customer accounts -----------------------------------------------------------------------------
        SimulatedCodeScanner? simScanner = null;
        if (options.Features.CustomerAccounts)
        {
            var smocli = options.Accounts.Smocli;
            services.AddSingleton<EfCustomerStore>();
            if (!string.IsNullOrWhiteSpace(smocli.ConnectionString))
            {
                services.AddSingleton(sp => new SmocliApi(new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, smocli, sp.GetService<TimeProvider>()));
                services.AddSingleton<ICustomerDirectory>(sp => new SmocliDirectory(smocli,
                    string.IsNullOrWhiteSpace(smocli.StoreId) ? sp.GetRequiredService<SmocliApi>() : null));
            }
            services.AddSingleton(sp => new CustomerAccounts(sp.GetRequiredService<EfCustomerStore>(), sp.GetService<ICustomerDirectory>(),
                sp.GetService<ILogger<CustomerAccounts>>()));

            var qr = options.QrScanner;
            if (qr.Mode.Equals(Simulator, StringComparison.OrdinalIgnoreCase))
            {
                simScanner = new SimulatedCodeScanner();
                services.AddSingleton<ICodeScanner>(simScanner);
            }
            else if (qr.Mode.Equals("Serial", StringComparison.OrdinalIgnoreCase) || qr.Mode.Equals("Keyboard", StringComparison.OrdinalIgnoreCase))
            {
                // Keyboard mode: the WPF window feeds what is typed to this reader. Serial first when a port is set.
                services.AddSingleton(sp => new KeyboardCodeScanner(qr.ScannerIsQwerty, sp.GetService<TimeProvider>()));
                var serial = qr.Mode.Equals("Serial", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(qr.Port);
                services.AddSingleton<ICodeScanner>(sp => new SerialOrKeyboardScanner(
                    serial ? new LineCodeScanner(() => new SerialPortTransport(qr.Port!, qr.BaudRate), giveUpIfFirstOpenFails: true) : null,
                    sp.GetRequiredService<KeyboardCodeScanner>()));
            }
        }

        // --- age camera (ICU) -------------------------------------------------------------------------------
        SimulatedAgeEstimator? simAge = null;
        var age = options.AgeCheck;
        if (age.IcuLite && !string.IsNullOrWhiteSpace(age.IcuAddress))
        {
            if (age.IcuAddress.Equals(Simulator, StringComparison.OrdinalIgnoreCase))
            {
                simAge = new SimulatedAgeEstimator();
                services.AddSingleton<Hardware.Abstractions.AgeCheck.IAgeEstimator>(simAge);
            }
            else
            {
                services.AddSingleton<Hardware.Abstractions.AgeCheck.IAgeEstimator>(sp => new Hardware.AgeCheck.IcuAgeEstimator(
                    new Hardware.AgeCheck.IcuOptions
                    {
                        Host = age.IcuAddress, UseHttps = age.IcuUseHttps, User = age.IcuUser, Password = age.IcuPassword,
                    },
                    clock: sp.GetService<TimeProvider>(), logger: sp.GetService<ILogger<Hardware.AgeCheck.IcuAgeEstimator>>()));
            }
        }

        services.AddSingleton(new SimulatorDevices
        {
            AgeCamera = simAge,
            Dispenser = simDispenser, Terminal = simTerminal, CoinChanger = simChanger, Machines = simMachines, Channels = simChannels,
            Scanner = simScanner,
        });
        services.AddSingleton<Media.IMediaRemote, Media.FtpMediaRemote>();
        services.AddSingleton(sp => new Media.MediaLibrary(sp.GetRequiredService<IDbContextFactory<VendingDbContext>>(),
            sp.GetService<Media.IMediaRemote>(),
            Path.Combine(AppContext.BaseDirectory, options.Media.ImageFolder),
            Path.Combine(AppContext.BaseDirectory, options.HomeScreen.VideoFolder),
            sp.GetService<TimeProvider>(), sp.GetService<ILogger<Media.MediaLibrary>>()));
        services.AddSingleton<KioskStartup>();
        return services;
    }
}
