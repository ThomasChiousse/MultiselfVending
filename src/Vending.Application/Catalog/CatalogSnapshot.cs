using Vending.Domain.Catalog;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;

namespace Vending.Application.Catalog;

/// <summary>The whole catalogue of a payment module, loaded once and replaced when the backoffice pushes changes.</summary>
public sealed record CatalogSnapshot(
    IReadOnlyList<Category> Categories,
    IReadOnlyDictionary<int, Product> Products,
    IReadOnlyList<Menu> Menus,
    IReadOnlyList<HappyHour> HappyHours,
    IReadOnlyList<int> GlobalRecommendations)
{
    public Product? FindProduct(int id) => Products.GetValueOrDefault(id);
}
