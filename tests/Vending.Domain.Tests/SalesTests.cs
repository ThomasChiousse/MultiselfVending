using Vending.Domain.Common;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;
using Vending.Domain.Sales;
using static Vending.Domain.Tests.TestCatalog;

namespace Vending.Domain.Tests;

public class SalesTests
{
    private static readonly PriceCalculator NoPromo = new([], new FixedClock(new DateTime(2026, 11, 30, 12, 0, 0)));

    private static readonly Catalog.Product Sandwich = Product(10, 4.00m, Intermediate);
    private static readonly Catalog.Product Salad = Product(11, 4.50m, Intermediate);
    private static readonly Catalog.Product Water = Product(20, 1.00m, Reduced);
    private static readonly Catalog.Product RedBull = Product(21, 2.50m, Normal);
    private static readonly Catalog.Product Cookie = Product(30, 1.50m, Reduced);

    private static readonly Menu Lunch = new()
    {
        Id = 1, Name = LocalizedText.French("Formule midi"), PriceInclVat = 7.00m,
        Steps =
        [
            new MenuStep { Id = 1, Name = LocalizedText.French("Plat"), Options = [new(10), new(11)] },
            new MenuStep { Id = 2, Name = LocalizedText.French("Boisson"), Options = [new(20), new(21, 0.50m)] },
            new MenuStep { Id = 3, Name = LocalizedText.French("Dessert"), Options = [new(30)] },
        ],
    };

    private static Catalog.Product Lookup(int id) =>
        new[] { Sandwich, Salad, Water, RedBull, Cookie }.First(p => p.Id == id);

    [Fact]
    public void Menu_price_includes_supplements()
    {
        Assert.Equal(7.50m, MenuRules.Validate(Lunch, [new(1, 10), new(2, 21), new(3, 30)]));
        Assert.Equal(7.00m, MenuRules.Validate(Lunch, [new(1, 11), new(2, 20), new(3, 30)]));
    }

    [Fact]
    public void Every_step_is_required_even_if_configured_with_zero()
    {
        var step = new MenuStep { Id = 1, Name = LocalizedText.French("x"), MinChoices = 0, Options = [new(30)] };
        Assert.Equal(1, step.MinChoices);
        Assert.Throws<MenuSelectionException>(() => MenuRules.Validate(Lunch, [new(1, 10), new(2, 21)])); // no dessert
    }

    [Theory]
    [InlineData(new[] { 1, 10 })]                    // drink missing
    [InlineData(new[] { 1, 10, 1, 11, 2, 20 })]      // two mains
    [InlineData(new[] { 1, 30, 2, 20 })]             // cookie is not a main
    [InlineData(new[] { 1, 10, 2, 20, 9, 30 })]      // unknown step
    public void Invalid_menu_choices_are_rejected(int[] flat)
    {
        var choices = flat.Chunk(2).Select(c => new MenuChoice(c[0], c[1])).ToList();
        Assert.Throws<MenuSelectionException>(() => MenuRules.Validate(Lunch, choices));
    }

    [Fact]
    public void Cart_totals_units_and_recredit()
    {
        var cart = new Cart(NoPromo);
        cart.Add(Product(40, 2.00m, recredit: 0.20m), 2);
        cart.Add(Water);
        cart.AddMenu(Lunch, [new(1, 10), new(2, 20), new(3, 30)], Lookup);

        Assert.Equal(12.00m, cart.TotalInclVat);
        Assert.Equal(0.40m, cart.RecreditTotal);
        Assert.Equal(2, cart.RequestedUnits()[20]); // one water alone + one in the menu
        Assert.Equal(2, cart.RequestedUnits()[40]);
    }

    [Fact]
    public void Removing_decrements_then_removes_the_line()
    {
        var cart = new Cart(NoPromo);
        var line = cart.Add(Water, 2);
        cart.RemoveOne(line.LineId);
        Assert.Equal(1, ((ProductLine)cart.Lines.Single()).Quantity);
        cart.RemoveOne(line.LineId);
        Assert.True(cart.IsEmpty);
    }

    [Fact]
    public void Menu_vat_is_spread_by_component_price_and_supplement_goes_to_its_product()
    {
        var cart = new Cart(NoPromo);
        cart.AddMenu(Lunch, [new(1, 10), new(2, 21), new(3, 30)], Lookup); // 7.00 + 0.50 Red Bull
        var vat = VatBreakdown.Compute(cart.Lines);

        // Base 7.00 split 4.00 : 2.50 : 1.50 → 3.50 (10 %), 2.19 (20 %), 1.31 (5.5 %); +0.50 on the Red Bull.
        Assert.Equal(7.50m, vat.Sum(v => v.AmountInclVat));
        Assert.Equal(3.50m, vat.Single(v => v.Rate == Intermediate).AmountInclVat);
        Assert.Equal(2.69m, vat.Single(v => v.Rate == Normal).AmountInclVat);
        Assert.Equal(1.31m, vat.Single(v => v.Rate == Reduced).AmountInclVat);
    }

    [Fact]
    public void Recommendations_combine_associated_and_global_and_can_be_empty()
    {
        var withAssoc = Product(50, 3m, associated: [20, 30, 21]);
        var cart = new Cart(NoPromo);
        cart.Add(withAssoc);
        cart.Add(Water);

        var available = new HashSet<int> { 20, 30, 11 };
        var result = Recommendations.For(cart, [30, 11], id => id == 50 ? withAssoc : Lookup(id), p => available.Contains(p.Id));
        Assert.Equal([30, 11], result.Select(p => p.Id)); // water already in cart, Red Bull out of stock, 30 not duplicated

        var empty = Recommendations.For(new Cart(NoPromo), [], Lookup, _ => true);
        Assert.Empty(empty);
    }

    [Fact]
    public void Product_cannot_have_more_than_three_associated_products() =>
        Assert.Throws<ArgumentException>(() => Product(1, 1m, associated: [2, 3, 4, 5]));

    [Fact]
    public void Localized_text_falls_back_to_neutral_culture_then_french()
    {
        var text = new LocalizedText(new Dictionary<string, string> { ["fr"] = "Eau", ["en"] = "Water" });
        Assert.Equal("Water", text.Get("en-GB"));
        Assert.Equal("Eau", text.Get("de"));
    }
}

public class UnitSharesTests
{
    private static readonly PriceCalculator NoPromo = new([], new FixedClock(new DateTime(2026, 11, 30, 12, 0, 0)));

    [Fact]
    public void Shares_add_up_to_the_cart_total_and_refund_the_most_expensive_first()
    {
        var water = Product(20, 1.00m, Reduced);
        var sandwich = Product(10, 4.00m, Intermediate);
        var menu = new Menu
        {
            Id = 1, Name = LocalizedText.French("M"), PriceInclVat = 4.50m,
            Steps = [new MenuStep { Id = 1, Name = LocalizedText.French("P"), Options = [new(10)] },
                     new MenuStep { Id = 2, Name = LocalizedText.French("B"), Options = [new(20)] }],
        };
        var cart = new Cart(NoPromo);
        cart.Add(water);
        cart.AddMenu(menu, [new(1, 10), new(2, 20)], id => id == 10 ? sandwich : water);

        var shares = UnitShares.Of(cart.Lines);
        Assert.Equal(cart.TotalInclVat, shares.Sum(s => s.Amount));
        Assert.Equal(3, shares.Count);

        // Water in the menu is worth 0.90 (4.50 × 1/5), alone 1.00: one missing water refunds 1.00.
        Assert.Equal(1.00m, UnitShares.RefundFor(cart.Lines, new Dictionary<int, int> { [20] = 1 }));
        Assert.Equal(1.90m, UnitShares.RefundFor(cart.Lines, new Dictionary<int, int> { [20] = 2 }));
        Assert.Equal(0m, UnitShares.RefundFor(cart.Lines, new Dictionary<int, int>()));
    }
}
