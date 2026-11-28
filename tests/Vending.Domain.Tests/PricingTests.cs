using Vending.Domain.Pricing;
using static Vending.Domain.Tests.TestCatalog;

namespace Vending.Domain.Tests;

public class PricingTests
{
    // 2026-11-30 is a Monday.
    private static readonly DateTime MondayNoon = new(2026, 11, 30, 12, 0, 0);

    private static HappyHour Lunch(decimal percent = 20m, params int[] products) => new()
    {
        Id = 1, Name = "Midi", Percent = percent,
        Days = new HashSet<DayOfWeek> { DayOfWeek.Monday },
        Start = new TimeOnly(11, 30), End = new TimeOnly(14, 0),
        ProductIds = products.ToHashSet(),
    };

    [Theory]
    [InlineData(DiscountKind.Flat, 0.5, 2.50, 2.00)]
    [InlineData(DiscountKind.Percent, 10, 2.55, 2.30)]   // 2.295 rounds half away from zero
    [InlineData(DiscountKind.Flat, 5, 2.50, 0.00)]       // never negative
    public void Discount_is_applied_and_rounded_to_the_cent(DiscountKind kind, decimal value, decimal price, decimal expected) =>
        Assert.Equal(expected, new Discount(kind, value).ApplyTo(price));

    [Fact]
    public void Happy_hour_applies_only_to_its_products_days_and_slot()
    {
        var hh = Lunch(20m, 7);
        Assert.True(hh.AppliesTo(7, MondayNoon));
        Assert.False(hh.AppliesTo(8, MondayNoon));
        Assert.False(hh.AppliesTo(7, MondayNoon.AddDays(1)));          // Tuesday
        Assert.False(hh.AppliesTo(7, MondayNoon.Date.AddHours(14)));   // end is exclusive
        Assert.True(hh.AppliesTo(7, MondayNoon.Date.AddHours(11.5)));  // start is inclusive
    }

    [Fact]
    public void Overnight_happy_hour_belongs_to_the_day_it_starts()
    {
        var hh = new HappyHour
        {
            Id = 2, Name = "Nuit", Percent = 30m,
            Days = new HashSet<DayOfWeek> { DayOfWeek.Friday },
            Start = new TimeOnly(22, 0), End = new TimeOnly(2, 0),
            ProductIds = new HashSet<int> { 1 },
        };
        var friday = new DateTime(2026, 11, 27);
        Assert.True(hh.IsActiveAt(friday.AddHours(23)));
        Assert.True(hh.IsActiveAt(friday.AddDays(1).AddHours(1)));   // Saturday 01:00
        Assert.False(hh.IsActiveAt(friday.AddHours(1)));             // Friday 01:00 belongs to Thursday
        Assert.False(hh.IsActiveAt(friday.AddDays(1).AddHours(23))); // Saturday night
    }

    [Fact]
    public void Customer_gets_the_best_of_discount_and_happy_hour_without_stacking()
    {
        var product = Product(7, 3.00m, discount: Discount.Percent(10));
        var calc = new PriceCalculator([Lunch(20m, 7)], new FixedClock(MondayNoon));
        var price = calc.PriceOf(product);
        Assert.Equal(2.40m, price.Final);
        Assert.Equal(PriceReason.HappyHour, price.Reason);

        var outsideHh = new PriceCalculator([Lunch(20m, 7)], new FixedClock(MondayNoon.AddHours(5))).PriceOf(product);
        Assert.Equal(2.70m, outsideHh.Final);
        Assert.Equal(PriceReason.ProductDiscount, outsideHh.Reason);
    }

    [Fact]
    public void Vat_is_extracted_from_price_including_vat()
    {
        Assert.Equal(1.90m, Reduced.ExcludingVat(2.00m));  // 2 / 1.055 = 1.8957
        Assert.Equal(0.10m, Reduced.VatPart(2.00m));
        Assert.Equal(2.50m, Normal.ExcludingVat(3.00m));
    }
}
