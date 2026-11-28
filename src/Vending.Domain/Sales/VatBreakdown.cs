using Vending.Domain.Catalog;

namespace Vending.Domain.Sales;

public sealed record VatLine(VatRate Rate, decimal AmountInclVat)
{
    public decimal AmountExclVat => Rate.ExcludingVat(AmountInclVat);
    public decimal Vat => AmountInclVat - AmountExclVat;
}

/// <summary>
/// Splits a cart total per VAT rate, for the receipt and the accounting export.
/// A menu mixes products with different rates: its base price is spread over its components in proportion
/// to their normal prices ("ventilation"), and each supplement goes to the product it was paid for.
/// </summary>
public static class VatBreakdown
{
    public static IReadOnlyList<VatLine> Compute(IEnumerable<CartLine> lines) =>
        UnitShares.Of(lines)
            .GroupBy(s => s.Product.Vat.Id)
            .Select(g => new VatLine(g.First().Product.Vat, g.Sum(s => s.Amount)))
            .OrderBy(v => v.Rate.Percent)
            .ToList();
}
