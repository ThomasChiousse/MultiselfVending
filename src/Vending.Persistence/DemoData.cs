using Microsoft.EntityFrameworkCore;
using Vending.Persistence.Entities;

namespace Vending.Persistence;

/// <summary>
/// Demo catalogue for simulator mode and screenshots: four categories, a lunch menu with supplements,
/// an afternoon happy hour, a mixed channel (snacks behind crisps) and an expired front unit to eject.
/// </summary>
public static class DemoData
{
    public static void Seed(VendingDbContext db, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(db);
        SeedCustomer(db);
        if (db.Products.Any()) return;

        // The demo keeps fixed ids (screens and tests refer to them): SQL Server needs IDENTITY_INSERT for that,
        // one table at a time, on one connection.
        db.Database.OpenConnection();
        try
        {
            SeedTables(db, today);
        }
        finally
        {
            db.Database.CloseConnection();
        }
    }

    /// <summary>Demo customer account (QR code "DEMO1", code 1234, 10 € in this shop), only known to this kiosk.</summary>
    private static void SeedCustomer(VendingDbContext db)
    {
        if (db.Customers.Any()) return;
        var now = DateTimeOffset.UtcNow;
        db.Customers.Add(new Entities.CustomerEntity
        {
            CardNumber = "DEMO1", PinHash = EfCustomerStore.Hash("DEMO1", "1234"), FirstName = "Client", LastName = "Démo",
            Balance = 10m, CreatedAt = now, LastVisitAt = now,
        });
        db.SaveChanges();
    }

    private static void Save(VendingDbContext db, string? identityTable = null)
    {
        var sqlServer = identityTable is not null && db.Database.IsSqlServer();
        if (sqlServer) db.Database.ExecuteSqlRaw(IdentityInsert(identityTable!, on: true));
        try
        {
            db.SaveChanges();
        }
        finally
        {
            if (sqlServer) db.Database.ExecuteSqlRaw(IdentityInsert(identityTable!, on: false));
        }
    }

    private static string IdentityInsert(string table, bool on) => table switch
    {
        "VatRates" or "Categories" or "Products" or "HappyHours" or "Menus" or "MenuSteps"
            => "SET IDENTITY_INSERT [" + table + "] " + (on ? "ON" : "OFF"),
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    private static void SeedTables(VendingDbContext db, DateOnly today)
    {

        db.VatRates.AddRange(
            new VatRateEntity { Id = 1, Code = "REDUIT", Percent = 5.5m },
            new VatRateEntity { Id = 2, Code = "INTERMEDIAIRE", Percent = 10m },
            new VatRateEntity { Id = 3, Code = "NORMAL", Percent = 20m });
        Save(db, "VatRates");

        db.Categories.AddRange(
            Cat(1, "Boissons", "Drinks", 1, "cannette.png"), Cat(2, "Snacks", "Snacks", 2, "chips.png"), Cat(3, "Plats", "Meals", 3), Cat(4, "Desserts", "Desserts", 4));
        Save(db, "Categories");

        db.Products.AddRange(
            P(10, 1, "Eau minérale 50 cl", "Still water 50 cl", 1.00m, 1, 0.35m),
            P(11, 1, "Cola 33 cl", "Cola 33 cl", 1.80m, 1, 0.60m, image: "cannette.png"),
            P(12, 1, "Boisson énergisante 25 cl", "Energy drink 25 cl", 2.50m, 1, 1.10m, image: "cannette.png"),
            P(13, 1, "Bière blonde 33 cl", "Lager 33 cl", 2.20m, 3, 0.80m, minAge: 18),
            P(20, 2, "Chips nature", "Salted crisps", 1.20m, 1, 0.40m, image: "chips.png"),
            P(21, 2, "Barre chocolatée", "Chocolate bar", 1.10m, 1, 0.45m, flat: 0.20m, image: "snickers.png"),
            P(22, 2, "Tablette de chocolat", "Chocolate tablet", 1.50m, 1, 0.55m, recredit: 0.10m, image: "choco.png", second: 4),
            P(30, 3, "Sandwich jambon-beurre", "Ham & butter sandwich", 4.20m, 2, 1.90m, perishable: true, associated: [10, 22]),
            P(31, 3, "Salade César", "Caesar salad", 5.50m, 2, 2.40m, perishable: true, associated: [10]),
            P(32, 3, "Wrap poulet", "Chicken wrap", 4.80m, 2, 2.10m, perishable: true),
            P(33, 3, "Lasagnes à réchauffer", "Lasagne (to heat up)", 6.90m, 2, 3.20m, perishable: true, heavy: true, microwave: 120),
            P(40, 4, "Yaourt aux fruits", "Fruit yoghurt", 1.30m, 1, 0.50m, perishable: true),
            P(41, 4, "Tarte au citron", "Lemon tart", 2.80m, 1, 1.20m, perishable: true));
        Save(db, "Products");

        db.GlobalRecommendations.Add(new GlobalRecommendationEntity { ProductId = 22, SortOrder = 0 });
        db.HappyHours.Add(new HappyHourEntity
        {
            Id = 1, Name = "Goûter", Percent = 20, DaysMask = 0b111_1111, Start = new TimeOnly(15, 0), End = new TimeOnly(17, 0),
            Products = [new() { ProductId = 21 }, new() { ProductId = 22 }, new() { ProductId = 41 }],
        });
        Save(db, "HappyHours");
        db.Menus.Add(new MenuEntity
        {
            Id = 1, Name = T("Formule midi", "Lunch deal"), Description = T("Plat + boisson + dessert", "Main + drink + dessert"),
            PriceInclVat = 8.50m,
        });
        Save(db, "Menus");
        db.Set<MenuStepEntity>().AddRange(
            new MenuStepEntity { Id = 1, MenuId = 1, Name = T("Plat", "Main"), SortOrder = 0, Options = [Opt(30), Opt(31, 0.50m), Opt(32)] },
            new MenuStepEntity { Id = 2, MenuId = 1, Name = T("Boisson", "Drink"), SortOrder = 1, Options = [Opt(10), Opt(11), Opt(12, 0.50m)] },
            new MenuStepEntity { Id = 3, MenuId = 1, Name = T("Dessert", "Dessert"), SortOrder = 2, Options = [Opt(40), Opt(41, 0.30m)] });
        Save(db, "MenuSteps");

        // Machine 0: trays 11 (bottom) to 15, a few channels each.
        db.Channels.AddRange(
            Ch(11, 0, (10, 8, null)), Ch(11, 1, (11, 8, null)), Ch(11, 2, (12, 6, null)), Ch(11, 3, (13, 6, null)),
            Ch(12, 0, (20, 2, null), (21, 6, null)),                              // crisps in front of chocolate bars
            Ch(12, 1, (22, 8, null)),
            Ch(13, 0, (30, 4, today.AddDays(2))), Ch(13, 1, (31, 3, today.AddDays(1))), Ch(13, 2, (32, 4, today.AddDays(2))),
            Ch(14, 0, (33, 3, today.AddDays(4))),
            Ch(15, 0, (40, 1, today.AddDays(-1)), (40, 6, today.AddDays(10))),    // expired front: needs ejection
            Ch(15, 1, (41, 4, today.AddDays(2))));
        db.SaveChanges();
    }

    private static Translations T(string fr, string en) => new() { ["fr"] = fr, ["en"] = en };

    private static CategoryEntity Cat(int id, string fr, string en, int order, string? image = null) =>
        new() { Id = id, Name = T(fr, en), SortOrder = order, ImagePath = image };

    private static MenuOptionEntity Opt(int productId, decimal supplement = 0) => new() { ProductId = productId, Supplement = supplement };

    private static ProductEntity P(int id, int category, string fr, string en, decimal price, int vat, decimal cost,
        decimal flat = 0, decimal recredit = 0, int? minAge = null, bool perishable = false, bool heavy = false,
        int? microwave = null, int[]? associated = null, string? image = null, int? second = null) => new()
    {
        ImagePaths = image is null ? [] : [image],
        Id = id, CategoryId = category, SecondCategoryId = second, Name = T(fr, en), SalePriceInclVat = price, VatRateId = vat, PurchasePriceExclVat = cost,
        DiscountKind = flat > 0 ? DiscountKindEntity.Flat : DiscountKindEntity.None, DiscountValue = flat,
        RecreditAmount = recredit, MinimumAge = minAge, IsPerishable = perishable, IsHeavyOrFragile = heavy, MicrowaveSeconds = microwave,
        Associations = (associated ?? []).Select((a, i) => new ProductAssociationEntity { AssociatedProductId = a, SortOrder = i }).ToList(),
    };

    private static ChannelEntity Ch(int tray, int channel, params (int Product, int Qty, DateOnly? Expires)[] batches) => new()
    {
        Machine = 0, Tray = tray, Channel = channel,
        Batches = batches.Select((b, i) => new StockBatchEntity { Position = i, ProductId = b.Product, Quantity = b.Qty, ExpiresOn = b.Expires }).ToList(),
    };
}
