using Microsoft.EntityFrameworkCore;
using Vending.Application.Catalog;
using Vending.Domain.Catalog;
using Vending.Domain.Common;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;
using Vending.Persistence.Entities;

namespace Vending.Persistence;

/// <summary>Reads the catalogue tables into domain objects.</summary>
public sealed class CatalogStore(IDbContextFactory<VendingDbContext> contexts)
{
    public async Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var vat = await db.VatRates.AsNoTracking().ToDictionaryAsync(v => v.Id, v => new VatRate(v.Id, v.Code, v.Percent), cancellationToken).ConfigureAwait(false);
        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().Include(p => p.Associations).OrderBy(p => p.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var menus = await db.Menus.AsNoTracking().Include(m => m.Steps).ThenInclude(s => s.Options).OrderBy(m => m.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var happyHours = await db.HappyHours.AsNoTracking().Include(h => h.Products).OrderBy(h => h.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var global = await db.GlobalRecommendations.AsNoTracking().OrderBy(g => g.SortOrder).Select(g => g.ProductId).ToListAsync(cancellationToken).ConfigureAwait(false);

        var version = Fingerprint(vat.Values, categories, products, menus, happyHours, global);
        return new CatalogSnapshot(
            categories.Select(ToDomain).ToList(),
            products.Select(p => ToDomain(p, vat)).ToDictionary(p => p.Id),
            menus.Select(ToDomain).ToList(),
            happyHours.Select(ToDomain).ToList(),
            global)
        { Version = version };
    }

    private static readonly System.Text.Json.JsonSerializerOptions FingerprintJson = new()
    {
        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
    };

    /// <summary>Hash of everything read, so the kiosk can tell cheaply whether the catalogue changed.</summary>
    private static string Fingerprint(params object[] parts)
    {
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(parts, FingerprintJson);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    internal static LocalizedText Text(Translations t) => new(t);

    private static Category ToDomain(CategoryEntity c) => new()
    {
        Id = c.Id, Name = Text(c.Name), ParentId = c.ParentId, SortOrder = c.SortOrder, ImagePath = c.ImagePath, IsVisible = c.IsVisible,
    };

    private static Product ToDomain(ProductEntity p, Dictionary<int, VatRate> vat) => new()
    {
        Id = p.Id,
        Name = Text(p.Name),
        Description = p.Description is null ? null : Text(p.Description),
        CategoryId = p.CategoryId,
        SecondCategoryId = p.SecondCategoryId,
        Barcode = p.Barcode,
        ImagePaths = p.ImagePaths,
        PurchasePriceExclVat = p.PurchasePriceExclVat,
        SalePriceInclVat = p.SalePriceInclVat,
        Vat = vat[p.VatRateId],
        Discount = p.DiscountKind switch
        {
            DiscountKindEntity.Flat => Discount.Flat(p.DiscountValue),
            DiscountKindEntity.Percent => Discount.Percent(p.DiscountValue),
            _ => null,
        },
        RecreditAmount = p.RecreditAmount,
        MinimumAge = p.MinimumAge,
        IsPerishable = p.IsPerishable,
        MicrowaveDuration = p.MicrowaveSeconds is { } s ? TimeSpan.FromSeconds(s) : null,
        IsHeavyOrFragile = p.IsHeavyOrFragile,
        DispenseOverride = p.DispenseSpeed is { } speed ? new DispenseSettings(speed, p.PostDispenseTenths ?? 1) : null,
        IsActive = p.IsActive,
        AssociatedProductIds = p.Associations.OrderBy(a => a.SortOrder).Select(a => a.AssociatedProductId).ToList(),
    };

    private static Menu ToDomain(MenuEntity m) => new()
    {
        Id = m.Id,
        Name = Text(m.Name),
        Description = m.Description is null ? null : Text(m.Description),
        PriceInclVat = m.PriceInclVat,
        ImagePath = m.ImagePath,
        IsActive = m.IsActive,
        Steps = m.Steps.OrderBy(s => s.SortOrder).Select(s => new MenuStep
        {
            Id = s.Id, Name = Text(s.Name), SortOrder = s.SortOrder, MinChoices = s.MinChoices, MaxChoices = s.MaxChoices,
            Options = s.Options.Select(o => new MenuOption(o.ProductId, o.Supplement)).ToList(),
        }).ToList(),
    };

    internal static int DaysToMask(IEnumerable<DayOfWeek> days) => days.Aggregate(0, (m, d) => m | (1 << (int)d));

    private static HappyHour ToDomain(HappyHourEntity h) => new()
    {
        Id = h.Id,
        Name = h.Name,
        Percent = h.Percent,
        Days = Enum.GetValues<DayOfWeek>().Where(d => (h.DaysMask & (1 << (int)d)) != 0).ToHashSet(),
        Start = h.Start,
        End = h.End,
        ValidFrom = h.ValidFrom,
        ValidUntil = h.ValidUntil,
        IsEnabled = h.IsEnabled,
        ProductIds = h.Products.Select(p => p.ProductId).ToHashSet(),
    };
}
