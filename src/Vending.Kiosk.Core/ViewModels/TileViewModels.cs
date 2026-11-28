using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;
using Vending.Kiosk.Core.Localization;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>A product as shown in the catalogue grid or the recommendations popup.</summary>
public sealed class ProductTileViewModel
{
    public ProductTileViewModel(Product product, UnitPrice price, bool isAvailable, Localizer l, Action<Product> add)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(price);
        ArgumentNullException.ThrowIfNull(l);
        Product = product;
        Name = product.Name.Get(l.CatalogLanguage);
        Description = product.Description?.Get(l.CatalogLanguage);
        PriceText = l.Money(price.Final);
        RegularPriceText = price.IsReduced ? l.Money(price.Regular) : null;
        Badge = price.Reason switch
        {
            PriceReason.HappyHour => l["Catalog.HappyHour"],
            PriceReason.ProductDiscount => l["Catalog.Promo"],
            _ => null,
        };
        AgeBadge = product.MinimumAge is { } age ? l.Format("Catalog.Age", age) : null;
        ImagePath = product.ImagePaths.Count > 0 ? product.ImagePaths[0] : null;
        Initials = string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        IsAvailable = isAvailable;
        AvailabilityText = isAvailable ? null : l["Catalog.SoldOut"];
        AddCommand = new RelayCommand(() => add(product), () => IsAvailable);
    }

    public Product Product { get; }
    public string Name { get; }
    public string? Description { get; }
    public string PriceText { get; }
    public string? RegularPriceText { get; }
    public string? Badge { get; }
    public string? AgeBadge { get; }
    public string? ImagePath { get; }
    public string Initials { get; }
    public bool IsAvailable { get; }
    public string? AvailabilityText { get; }
    public IRelayCommand AddCommand { get; }
}

public sealed class MenuTileViewModel(Menu menu, bool isAvailable, Localizer l, Action<Menu> open)
{
    public Menu Menu { get; } = menu;
    public string Name { get; } = menu.Name.Get(l.CatalogLanguage);
    public string? Description { get; } = menu.Description?.Get(l.CatalogLanguage);
    public string PriceText { get; } = l.Format("Catalog.From", l.Money(menu.PriceInclVat));
    public string? ImagePath { get; } = menu.ImagePath;
    public bool IsAvailable { get; } = isAvailable;
    public string? AvailabilityText { get; } = isAvailable ? null : l["Catalog.SoldOut"];
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(menu), () => isAvailable);
}

public sealed class CategoryItemViewModel(int? id, string name, string? imagePath)
{
    /// <summary>Null = the "Formules" pseudo-category.</summary>
    public int? Id { get; } = id;
    public string Name { get; } = name;
    public string? ImagePath { get; } = imagePath;
    public bool IsMenus => Id is null;
}
