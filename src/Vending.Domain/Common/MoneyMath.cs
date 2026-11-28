namespace Vending.Domain.Common;

/// <summary>All amounts are euros as <see cref="decimal"/>, rounded to the cent half away from zero.</summary>
public static class MoneyMath
{
    public static decimal RoundCents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
