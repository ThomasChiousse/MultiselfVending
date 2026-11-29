using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vending.Kiosk.Core.Composition;
using Vending.Kiosk.Core.Infrastructure;
using Vending.Kiosk.Core.Localization;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Core.Tests;

/// <summary>The whole kiosk, headless: demo SQLite file, every device simulated, fast timings.</summary>
internal sealed class Kiosk : IAsyncDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"vending-test-{Guid.NewGuid():N}.db");
    private ServiceProvider _services = null!;

    public ShellViewModel Shell { get; private set; } = null!;
    public SimulatorDevices Sim { get; private set; } = null!;
    public KioskContext Context { get; private set; } = null!;
    public IServiceProvider Services => _services;

    public static async Task<Kiosk> StartAsync(TimeProvider? clock = null, Dictionary<string, string?>? overrides = null,
        Microsoft.Extensions.Logging.ILoggerProvider? logs = null, Action<IServiceCollection>? configure = null)
    {
        var k = new Kiosk();
        var settings = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite",
            ["Database:ConnectionString"] = $"Data Source={k._dbPath};Pooling=False",
            ["Database:SeedDemoData"] = "true",
            ["Kiosk:Shop:Name"] = "Test",
            ["Kiosk:Jsd:Port"] = "Simulator",
            ["Kiosk:Payment:Card"] = "true",
            ["Kiosk:Payment:Terminal"] = "Simulator",
            ["Kiosk:Payment:Cash"] = "true",
            ["Kiosk:Payment:CoinChanger"] = "Simulator",
            ["Simulators:FallMilliseconds"] = "5",
            ["Simulators:AutoCollectMilliseconds"] = "10",
            ["Simulators:CardCustomerMilliseconds"] = "5",
            ["Simulators:MachineStateFile"] = "",
        };
        foreach (var (key, value) in overrides ?? []) settings[key] = value;
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var services = new ServiceCollection().AddLogging(b =>
        {
            if (logs is not null) b.AddProvider(logs);
        }).AddKiosk(config);
        if (clock is not null) services.AddSingleton(clock);
        configure?.Invoke(services);
        k._services = services.BuildServiceProvider();
        k.Sim = k._services.GetRequiredService<SimulatorDevices>();
        k.Context = await k._services.GetRequiredService<KioskStartup>().StartAsync();
        k.Shell = new ShellViewModel(k.Context, k._services.GetRequiredService<Localizer>(), new ImmediateDispatcher());
        return k;
    }

    /// <summary>
    /// Advances a fake clock one second at a time: FakeTimeProvider fires a periodic timer only once per Advance,
    /// whereas the real kiosk ticks every second.
    /// </summary>
    public static void Tick(Microsoft.Extensions.Time.Testing.FakeTimeProvider clock, int seconds)
    {
        for (var i = 0; i < seconds; i++) clock.Advance(TimeSpan.FromSeconds(1));
    }

    /// <summary>Waits for something produced by background work (dispensing...).</summary>
    public static async Task Until(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not reached.");
            await Task.Delay(10);
        }
    }

    public CatalogViewModel Catalog => Assert.IsType<CatalogViewModel>(Shell.Current);

    public void Select(string categoryName) =>
        Catalog.SelectCategoryCommand.Execute(Catalog.Categories.Single(c => c.Name == categoryName));

    public ProductTileViewModel Tile(string name) => Catalog.Products.Single(p => p.Name == name);

    public async ValueTask DisposeAsync()
    {
        Shell.Dispose();
        await _services.DisposeAsync();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}
