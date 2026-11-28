using Vending.Domain.Catalog;

namespace Vending.Domain.Pricing;

public enum PriceReason { Regular, ProductDiscount, HappyHour }

public sealed record UnitPrice(decimal Regular, decimal Final, PriceReason Reason, int? HappyHourId = null)
{
    public bool IsReduced => Final < Regular;
}

/// <summary>
/// Computes what a customer pays for one unit right now.
/// Policy (to confirm with operators): the product discount and a happy hour do NOT stack — the customer gets the lower price.
/// </summary>
public sealed class PriceCalculator(IEnumerable<HappyHour> happyHours, TimeProvider clock)
{
    private readonly IReadOnlyList<HappyHour> _happyHours = happyHours.ToList();

    public UnitPrice PriceOf(Product product)
    {
        ArgumentNullException.ThrowIfNull(product);
        var now = clock.GetLocalNow().DateTime;
        var regular = product.SalePriceInclVat;
        var best = new UnitPrice(regular, regular, PriceReason.Regular);

        if (product.Discount is { } discount)
        {
            var discounted = discount.ApplyTo(regular);
            if (discounted < best.Final) best = best with { Final = discounted, Reason = PriceReason.ProductDiscount };
        }

        foreach (var hh in _happyHours.Where(h => h.AppliesTo(product.Id, now)))
        {
            var hhPrice = Discount.Percent(hh.Percent).ApplyTo(regular);
            if (hhPrice < best.Final) best = new UnitPrice(regular, hhPrice, PriceReason.HappyHour, hh.Id);
        }
        return best;
    }
}
