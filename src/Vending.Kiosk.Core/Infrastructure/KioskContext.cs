using Vending.Application.Catalog;
using Vending.Application.Configuration;
using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Domain.Catalog;
using Vending.Domain.Pricing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;

namespace Vending.Kiosk.Core.Infrastructure;

/// <summary>
/// What the screens work with: the current catalogue and stock, and the sale processors for the enabled
/// payment means. Built at start-up (<see cref="KioskStartup"/>); the catalogue is swapped when the backoffice pushes one.
/// </summary>
public sealed class KioskContext
{
    public KioskContext(KioskOptions options, CatalogSnapshot catalog, Inventory inventory, TimeProvider clock,
        ISaleJournal journal, CardSaleProcessor? card, CashSaleProcessor? cash)
    {
        Options = options;
        Catalog = catalog;
        Inventory = inventory;
        Clock = clock;
        Journal = journal;
        Card = card;
        Cash = cash;
    }

    public KioskOptions Options { get; }
    public CatalogSnapshot Catalog { get; set; }
    public Inventory Inventory { get; set; }
    public TimeProvider Clock { get; }
    public ISaleJournal Journal { get; }
    public CardSaleProcessor? Card { get; }
    public CashSaleProcessor? Cash { get; }

    /// <summary>Customer accounts (login with the QR code, balance). Null when the feature is off.</summary>
    public Application.Accounts.CustomerAccounts? Accounts { get; init; }

    /// <summary>Sales paid entirely with the customer's balance. Null when accounts are off.</summary>
    public AccountSaleProcessor? AccountSales { get; init; }

    /// <summary>Age-estimation camera (ICU). Null when the kiosk has none.</summary>
    public Hardware.Abstractions.AgeCheck.IAgeEstimator? AgeCamera { get; init; }

    /// <summary>QR code reader (customer login). Null when none is configured.</summary>
    public Hardware.Abstractions.Scanning.ICodeScanner? Scanner { get; init; }

    /// <summary>Doors and temperatures (manager screen, door-triggered access).</summary>
    public Hardware.Abstractions.Machines.IMachineMonitor? Machines { get; init; }

    public string MachineLabel(int machine) => Options.Jsd.LabelOf(machine);

    /// <summary>Journal of notable kiosk events (orders, manager actions, doors...). Null in some tests.</summary>
    public Microsoft.Extensions.Logging.ILogger? Log { get; init; }

    /// <summary>Set-up problems found at start-up that do not stop the kiosk (shown once to the operator).</summary>
    public IReadOnlyList<string> StartupWarnings { get; init; } = [];

    /// <summary>Reads the catalogue from the database again (new or changed products, categories, menus…).</summary>
    public Func<CancellationToken, Task<CatalogSnapshot>>? LoadCatalog { get; init; }

    /// <summary>Local pictures / videos, completed from the media server (FTP).</summary>
    public Media.MediaLibrary? Media { get; init; }

    /// <summary>Home videos to play today (empty when the feature is off).</summary>
    public IReadOnlyList<string> HomeVideosToday() =>
        Options.Features.HomeVideos && Media is { } m ? m.VideosToPlay(Today) : [];

    /// <summary>Stock changes from the manager screen (set at start-up).</summary>
    public StockAdministration? Admin { get; set; }

    public DateOnly Today => DateOnly.FromDateTime(Clock.GetLocalNow().DateTime);

    public PriceCalculator Pricing => new(Options.Features.HappyHours ? Catalog.HappyHours : [], Clock);

    public ProductDispenseInfo DispenseInfo(int productId) =>
        Catalog.FindProduct(productId) is { } p ? new ProductDispenseInfo(p.IsHeavyOrFragile, p.DispenseOverride, p.Name.ToString()) : new ProductDispenseInfo(false);

    /// <summary>True when the cart's units plus <paramref name="extra"/> can all be dispensed right now.</summary>
    public bool CanServe(Cart cart, IEnumerable<int> extra)
    {
        ArgumentNullException.ThrowIfNull(cart);
        var wanted = cart.RequestedUnits().ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var id in extra) wanted[id] = wanted.GetValueOrDefault(id) + 1;
        return DispensePlanner.Plan(Inventory, wanted, Today, id => DispenseInfo(id).HeavyOrFragile).IsComplete;
    }

    /// <summary>Products physically loaded in the machine (reachable or behind others).</summary>
    public bool IsStocked(Product product) =>
        Inventory.Channels.Any(c => c.Batches.Any(b => b.ProductId == product.Id && !b.IsExpired(Today)));
}
