using Vending.Domain.Common;

namespace Vending.Domain.Catalog;

/// <summary>A VAT rate, e.g. 5.5 % → <c>Percent = 5.5</c>. Stored as a reference table so rate changes are dated.</summary>
public sealed record VatRate(int Id, string Code, decimal Percent)
{
    public decimal ExcludingVat(decimal amountInclVat) => MoneyMath.RoundCents(amountInclVat / (1 + Percent / 100m));

    public decimal VatPart(decimal amountInclVat) => amountInclVat - ExcludingVat(amountInclVat);
}
