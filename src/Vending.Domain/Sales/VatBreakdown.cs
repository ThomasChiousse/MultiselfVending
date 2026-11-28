using Vending.Domain.Catalog;
using Vending.Domain.Common;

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
    public static IReadOnlyList<VatLine> Compute(IEnumerable<CartLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var shares = new List<(VatRate Rate, decimal Amount)>();

        foreach (var line in lines)
        {
            switch (line)
            {
                case ProductLine p:
                    shares.Add((p.Product.Vat, p.TotalInclVat));
                    break;
                case MenuLine m:
                    shares.AddRange(SplitMenu(m));
                    break;
            }
        }

        return shares.GroupBy(s => s.Rate.Id)
            .Select(g => new VatLine(g.First().Rate, g.Sum(s => s.Amount)))
            .OrderBy(v => v.Rate.Percent)
            .ToList();
    }

    private static IEnumerable<(VatRate, decimal)> SplitMenu(MenuLine menu)
    {
        var supplements = menu.Choices.Select(c =>
            menu.Menu.Steps.First(s => s.Id == c.Choice.StepId).Options.First(o => o.ProductId == c.Product.Id).Supplement).ToList();
        var basePrice = menu.Price - supplements.Sum();
        var weights = menu.Choices.Select(c => c.Product.SalePriceInclVat).ToList();
        var totalWeight = weights.Sum();

        var allocated = 0m;
        for (var i = 0; i < menu.Choices.Count; i++)
        {
            var isLast = i == menu.Choices.Count - 1;
            var part = isLast
                ? basePrice - allocated
                : MoneyMath.RoundCents(totalWeight == 0 ? basePrice / menu.Choices.Count : basePrice * weights[i] / totalWeight);
            allocated += part;
            yield return (menu.Choices[i].Product.Vat, part + supplements[i]);
        }
    }
}
