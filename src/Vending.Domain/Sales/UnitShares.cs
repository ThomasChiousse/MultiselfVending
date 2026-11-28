using Vending.Domain.Catalog;
using Vending.Domain.Common;

namespace Vending.Domain.Sales;

/// <summary>What one physical unit of the cart is worth (incl. VAT).</summary>
public sealed record UnitShare(Guid LineId, Product Product, decimal Amount);

/// <summary>
/// Splits the cart total into one amount per physical unit. Used for the VAT breakdown and to refund
/// exactly the units that were not dispensed.
/// A menu's base price is spread over its components in proportion to their normal prices; each
/// supplement goes to the product it was paid for. Shares always add up to the cart total.
/// </summary>
public static class UnitShares
{
    public static IReadOnlyList<UnitShare> Of(IEnumerable<CartLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<UnitShare>();
        foreach (var line in lines)
        {
            switch (line)
            {
                case ProductLine p:
                    for (var i = 0; i < p.Quantity; i++) result.Add(new UnitShare(p.LineId, p.Product, p.Price.Final));
                    break;
                case MenuLine m:
                    result.AddRange(SplitMenu(m));
                    break;
            }
        }
        return result;
    }

    /// <summary>
    /// Value to give back when some units were not delivered: for each product, the most expensive shares
    /// of that product are refunded first (in the customer's favour when the same product is both in a menu and alone).
    /// </summary>
    public static decimal RefundFor(IEnumerable<CartLine> lines, IReadOnlyDictionary<int, int> notDelivered) =>
        RefundFor(Of(lines).Select(s => (s.Product.Id, s.Amount)), notDelivered);

    /// <summary>Same rule on stored shares (product id, amount), e.g. when recovering a sale after a crash.</summary>
    public static decimal RefundFor(IEnumerable<(int ProductId, decimal Amount)> shares, IReadOnlyDictionary<int, int> notDelivered)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(notDelivered);
        return shares
            .GroupBy(s => s.ProductId)
            .Sum(g => g.OrderByDescending(s => s.Amount).Take(notDelivered.GetValueOrDefault(g.Key)).Sum(s => s.Amount));
    }

    private static IEnumerable<UnitShare> SplitMenu(MenuLine menu)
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
            yield return new UnitShare(menu.LineId, menu.Choices[i].Product, part + supplements[i]);
        }
    }
}
