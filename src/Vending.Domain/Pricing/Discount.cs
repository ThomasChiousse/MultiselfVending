using Vending.Domain.Common;

namespace Vending.Domain.Pricing;

public enum DiscountKind { Flat, Percent }

/// <summary>A reduction applied to a price including VAT. Never makes a price negative.</summary>
public sealed record Discount(DiscountKind Kind, decimal Value)
{
    public static Discount Flat(decimal euros) => new(DiscountKind.Flat, euros);
    public static Discount Percent(decimal percent) => new(DiscountKind.Percent, percent);

    public decimal ApplyTo(decimal priceInclVat)
    {
        var reduced = Kind switch
        {
            DiscountKind.Flat => priceInclVat - Value,
            DiscountKind.Percent => priceInclVat * (1 - Value / 100m),
            _ => priceInclVat,
        };
        return Math.Max(0m, MoneyMath.RoundCents(reduced));
    }
}
