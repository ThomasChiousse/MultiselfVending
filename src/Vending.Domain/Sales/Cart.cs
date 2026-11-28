using Vending.Domain.Catalog;
using Vending.Domain.Common;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;

namespace Vending.Domain.Sales;

public abstract record CartLine(Guid LineId)
{
    public abstract decimal TotalInclVat { get; }
    /// <summary>Physical units to dispense, product id → quantity.</summary>
    public abstract IEnumerable<(Product Product, int Quantity)> Units { get; }
}

public sealed record ProductLine(Guid LineId, Product Product, int Quantity, UnitPrice Price) : CartLine(LineId)
{
    public override decimal TotalInclVat => MoneyMath.RoundCents(Price.Final * Quantity);
    public override IEnumerable<(Product, int)> Units => [(Product, Quantity)];
}

public sealed record MenuLine(Guid LineId, Menu Menu, IReadOnlyList<(MenuChoice Choice, Product Product)> Choices, decimal Price)
    : CartLine(LineId)
{
    public override decimal TotalInclVat => Price;
    public override IEnumerable<(Product, int)> Units => Choices.Select(c => (c.Product, 1));
}

/// <summary>
/// The customer's order before payment. Unit prices are fixed when an item is added,
/// so a happy hour ending mid-order does not change what the customer was shown.
/// </summary>
public sealed class Cart(PriceCalculator pricing)
{
    private readonly List<CartLine> _lines = [];

    public IReadOnlyList<CartLine> Lines => _lines;
    public bool IsEmpty => _lines.Count == 0;
    public decimal TotalInclVat => _lines.Sum(l => l.TotalInclVat);

    public ProductLine Add(Product product, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var index = _lines.FindIndex(l => l is ProductLine p && p.Product.Id == product.Id);
        if (index >= 0)
        {
            var existing = (ProductLine)_lines[index];
            var updated = existing with { Quantity = existing.Quantity + quantity };
            _lines[index] = updated;
            return updated;
        }
        var line = new ProductLine(Guid.NewGuid(), product, quantity, pricing.PriceOf(product));
        _lines.Add(line);
        return line;
    }

    public MenuLine AddMenu(Menu menu, IReadOnlyList<MenuChoice> choices, Func<int, Product> productLookup)
    {
        ArgumentNullException.ThrowIfNull(productLookup);
        var price = MenuRules.Validate(menu, choices);
        var line = new MenuLine(Guid.NewGuid(), menu, choices.Select(c => (c, productLookup(c.ProductId))).ToList(), price);
        _lines.Add(line);
        return line;
    }

    /// <summary>Removes one unit of a product line, or a whole menu line.</summary>
    public void RemoveOne(Guid lineId)
    {
        var index = _lines.FindIndex(l => l.LineId == lineId);
        if (index < 0) return;
        if (_lines[index] is ProductLine { Quantity: > 1 } p) _lines[index] = p with { Quantity = p.Quantity - 1 };
        else _lines.RemoveAt(index);
    }

    public void Clear() => _lines.Clear();

    public IReadOnlyDictionary<int, int> RequestedUnits() =>
        _lines.SelectMany(l => l.Units)
              .GroupBy(u => u.Product.Id)
              .ToDictionary(g => g.Key, g => g.Sum(u => u.Quantity));

    public IEnumerable<Product> AllProducts() => _lines.SelectMany(l => l.Units).Select(u => u.Product).DistinctBy(p => p.Id);

    /// <summary>Highest age requirement of anything in the cart, or null.</summary>
    public int? RequiredAge => AllProducts().Max(p => p.MinimumAge);

    /// <summary>
    /// Amount credited to the customer's account if logged in. Only products bought on their own earn recredit;
    /// menu components do not (to confirm with operators).
    /// </summary>
    public decimal RecreditTotal => MoneyMath.RoundCents(
        _lines.OfType<ProductLine>().Sum(l => l.Product.RecreditAmount * l.Quantity));
}
