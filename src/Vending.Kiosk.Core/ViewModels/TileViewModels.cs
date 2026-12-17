using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Menus;
using Vending.Domain.Pricing;
using Vending.Kiosk.Core.Localization;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>A product as shown in the catalogue grid or the recommendations popup.</summary>
public sealed class ProductTileViewModel
{
    public ProductTileViewModel(Product product, UnitPrice price, bool isAvailable, Localizer l, Action<Product> add,
        Action<Product>? showDetails = null, bool ageProven = false)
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
        // "Cliquer pour débloquer": gone once the customer is logged in or the camera checked the age.
        AgeBadge = product.MinimumAge is { } age && !ageProven ? l.Format("Catalog.Age", age) : null;
        ImagePath = product.ImagePaths.Count > 0 ? product.ImagePaths[0] : null;
        Initials = Initial(Name);
        IsAvailable = isAvailable;
        AvailabilityText = isAvailable ? null : l["Catalog.SoldOut"];
        AddCommand = new RelayCommand(() => add(product), () => IsAvailable);
        HasDetails = showDetails is not null;
        ShowDetailsCommand = new RelayCommand(() => showDetails?.Invoke(product), () => HasDetails);
    }

    internal static string Initial(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));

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

    /// <summary>The eye / picture opens the product sheet (not in popups that are themselves overlays).</summary>
    public bool HasDetails { get; }
    public IRelayCommand ShowDetailsCommand { get; }
}

/// <summary>A menu ("formule") entry: in the category column, the menu picker, or a product sheet.</summary>
public sealed class MenuTileViewModel(Menu menu, Localizer l, Action<Menu> open)
{
    public Menu Menu { get; } = menu;
    public string Name { get; } = menu.Name.Get(l.CatalogLanguage);
    public string? Description { get; } = menu.Description?.Get(l.CatalogLanguage);
    public string PriceText { get; } = l.Format("Catalog.From", l.Money(menu.PriceInclVat));
    public string Badge { get; } = l["Catalog.MenuBadge"];
    public string? ImagePath { get; } = menu.ImagePath;
    public string Initials { get; } = ProductTileViewModel.Initial(menu.Name.Get(l.CatalogLanguage));
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(menu));
}

public sealed partial class CategoryItemViewModel(int id, string name, string? imagePath) : ObservableObject
{
    public int Id { get; } = id;
    public string Name { get; } = name;
    public string? ImagePath { get; } = imagePath;
    public string Initials { get; } = ProductTileViewModel.Initial(name);
    [ObservableProperty] private bool _isSelected;
}

/// <summary>A line of the payment recap: picture, name, menu choices, quantity × unit price, total.</summary>
public sealed record RecapLineViewModel(string Label, string? Detail, string QuantityText, string TotalText, string? ImagePath, bool IsMenu);
