using Vending.Domain.Catalog;

namespace Vending.Domain.Sales;

/// <summary>
/// Products to suggest before payment: those associated with what is in the cart, then the global ones.
/// Never suggests something already in the cart, inactive or out of stock. An empty result means no popup.
/// </summary>
public static class Recommendations
{
    public static IReadOnlyList<Product> For(
        Cart cart,
        IReadOnlyList<int> globalProductIds,
        Func<int, Product?> productLookup,
        Func<Product, bool> isAvailable,
        int max = 6)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(globalProductIds);
        ArgumentNullException.ThrowIfNull(productLookup);
        ArgumentNullException.ThrowIfNull(isAvailable);

        var inCart = cart.AllProducts().Select(p => p.Id).ToHashSet();
        var associated = cart.Lines.OfType<ProductLine>().SelectMany(l => l.Product.AssociatedProductIds);

        return associated.Concat(globalProductIds)
            .Distinct()
            .Where(id => !inCart.Contains(id))
            .Select(productLookup)
            .OfType<Product>()
            .Where(p => p.IsActive && isAvailable(p))
            .Take(max)
            .ToList();
    }
}
