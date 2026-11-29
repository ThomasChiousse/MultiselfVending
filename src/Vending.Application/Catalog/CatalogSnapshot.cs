using Vending.Domain.Catalog;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;

namespace Vending.Application.Catalog;

/// <summary>The whole catalogue of a payment module, replaced when the database changes (see <see cref="Version"/>).</summary>
public sealed record CatalogSnapshot(
    IReadOnlyList<Category> Categories,
    IReadOnlyDictionary<int, Product> Products,
    IReadOnlyList<Menu> Menus,
    IReadOnlyList<HappyHour> HappyHours,
    IReadOnlyList<int> GlobalRecommendations)
{
    public Product? FindProduct(int id) => Products.GetValueOrDefault(id);

    /// <summary>Fingerprint of the catalogue tables when loaded: same value = nothing changed.</summary>
    public string Version { get; init; } = "";
}
