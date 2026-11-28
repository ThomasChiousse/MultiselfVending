using Vending.Domain.Catalog;
using Vending.Domain.Common;
using Vending.Domain.Pricing;

namespace Vending.Domain.Tests;

internal static class TestCatalog
{
    public static readonly VatRate Reduced = new(1, "REDUIT", 5.5m);
    public static readonly VatRate Intermediate = new(2, "INTER", 10m);
    public static readonly VatRate Normal = new(3, "NORMAL", 20m);

    public static Product Product(int id, decimal price, VatRate? vat = null, Discount? discount = null,
        decimal recredit = 0m, int[]? associated = null, bool heavy = false, int? minAge = null) => new()
    {
        Id = id,
        Name = LocalizedText.French($"Produit {id}"),
        CategoryId = 1,
        SalePriceInclVat = price,
        Vat = vat ?? Reduced,
        Discount = discount,
        RecreditAmount = recredit,
        AssociatedProductIds = associated ?? [],
        IsHeavyOrFragile = heavy,
        MinimumAge = minAge,
    };
}

/// <summary>Fixed clock in Europe/Paris-like local time (offset irrelevant for the tests).</summary>
internal sealed class FixedClock(DateTime local) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(local, TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
