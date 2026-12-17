using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Sales;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// Left column: categories that hold products, then the menus that can be served right now.
/// Right: the selected category's products. Bottom: the cart.
/// </summary>
public sealed partial class CatalogViewModel : ScreenViewModel, IRefreshable, IImagesChanged
{
    private readonly ShellViewModel _shell;

    public CatalogViewModel(ShellViewModel shell) : base(shell.L)
    {
        _shell = shell;
        Cart = new CartViewModel(shell, Refresh);
        Refresh();
    }

    public ObservableCollection<CategoryItemViewModel> Categories { get; } = [];
    public ObservableCollection<MenuTileViewModel> MenuEntries { get; } = [];
    public ObservableCollection<ProductTileViewModel> Products { get; } = [];
    public CartViewModel Cart { get; }

    [ObservableProperty]
    private CategoryItemViewModel? _selectedCategory;

    public bool HasMenus => MenuEntries.Count > 0;

    [RelayCommand]
    private void SelectCategory(CategoryItemViewModel category)
    {
        SelectedCategory = category;
        Refresh();
        _shell.ReloadCatalog(); // latest products / pictures from the backoffice, without a restart
    }

    /// <summary>Pictures were downloaded: rebuild the tiles so they show.</summary>
    public void ImagesArrived()
    {
        Categories.Clear();
        Refresh();
    }

    [RelayCommand]
    private void Checkout() => _shell.Checkout();

    [RelayCommand]
    private void CancelOrder() => _shell.GoHome("order cancelled by the customer");

    /// <summary>
    /// Rebuilds everything that depends on stock and cart, after any change:
    /// categories (only those with at least one product that can be bought right now), servable menus,
    /// and the selected category's products with prices and availability.
    /// </summary>
    public void Refresh()
    {
        var ctx = _shell.Context;
        var cart = _shell.Cart;
        Products.Clear();
        MenuEntries.Clear();
        if (cart is null)
        {
            Cart.Refresh();
            return;
        }

        var products = ctx.Catalog.Products.Values.Where(p => p.IsActive && ctx.IsStocked(p)).ToList();
        var orderable = products.Where(p => ctx.CanServe(cart, [p.Id]))
            .SelectMany(p => p.SecondCategoryId is { } second ? [p.CategoryId, second] : new[] { p.CategoryId }).ToHashSet();
        var visible = ctx.Catalog.Categories.Where(c => c.IsVisible && orderable.Contains(c.Id)).ToList();

        if (!Categories.Select(c => c.Id).SequenceEqual(visible.Select(c => c.Id)))
        {
            Categories.Clear();
            foreach (var c in visible) Categories.Add(new CategoryItemViewModel(c.Id, c.Name.Get(L.CatalogLanguage), c.ImagePath));
        }
        var selected = Categories.FirstOrDefault(c => c.Id == SelectedCategory?.Id) ?? Categories.FirstOrDefault();
        if (!ReferenceEquals(selected, SelectedCategory)) SelectedCategory = selected;
        foreach (var c in Categories) c.IsSelected = ReferenceEquals(c, selected);

        foreach (var m in _shell.ServableMenus()) MenuEntries.Add(new MenuTileViewModel(m, L, menu => _shell.OpenMenu(menu)));

        if (selected is not null)
        {
            var pricing = ctx.Pricing;
            foreach (var p in products.Where(p => p.IsInCategory(selected.Id)).OrderBy(p => p.Name.Get(L.CatalogLanguage), StringComparer.CurrentCulture))
                Products.Add(new ProductTileViewModel(p, pricing.PriceOf(p), ctx.CanServe(cart, [p.Id]), L, Add, _shell.ShowProductDetails, _shell.CanBuy(p)));
        }
        OnPropertyChanged(nameof(HasMenus));
        Cart.Refresh();

        // Pictures on screen that are not here yet: fetched from the media server now.
        var shown = visible.Select(c => c.ImagePath)
            .Concat(MenuEntries.Select(m => m.Menu.ImagePath))
            .Concat(selected is null ? [] : products.Where(p => p.IsInCategory(selected.Id)).SelectMany(p => p.ImagePaths));
        _shell.FetchMissingImages(shown);
    }

    private void Add(Product product) => _shell.WithAgeCheck(product, () =>
    {
        _shell.Cart?.Add(product);
        Refresh();
    });

    protected override void OnCultureChanged()
    {
        Categories.Clear(); // names are translated: rebuilt by Refresh
        Refresh();
    }
}

public sealed partial class CartLineViewModel(Guid lineId, string label, string? detail, int quantity, string total, bool canIncrement)
{
    public Guid LineId { get; } = lineId;
    public string Label { get; } = label;
    public string? Detail { get; } = detail;
    public int Quantity { get; } = quantity;
    public string Total { get; } = total;
    public bool CanIncrement { get; } = canIncrement;
}

public sealed partial class CartViewModel(ShellViewModel shell, Action changed) : ObservableObject
{
    public ObservableCollection<CartLineViewModel> Lines { get; } = [];

    [ObservableProperty] private string _totalText = "";
    [ObservableProperty] private string _itemsText = "";
    [ObservableProperty] private bool _isEmpty = true;

    public void Refresh()
    {
        Lines.Clear();
        var cart = shell.Cart;
        var l = shell.L;
        if (cart is null) return;
        foreach (var line in cart.Lines)
        {
            Lines.Add(line switch
            {
                ProductLine p => new CartLineViewModel(p.LineId, p.Product.Name.Get(l.CatalogLanguage), null, p.Quantity, l.Money(p.TotalInclVat),
                    shell.Context.CanServe(cart, [p.Product.Id])),
                MenuLine m => new CartLineViewModel(m.LineId, m.Menu.Name.Get(l.CatalogLanguage),
                    string.Join(", ", m.Choices.Select(c => c.Product.Name.Get(l.CatalogLanguage))), 1, l.Money(m.TotalInclVat), false),
                _ => throw new NotSupportedException(),
            });
        }
        TotalText = l.Money(cart.TotalInclVat);
        ItemsText = l.Format("Cart.Items", cart.RequestedUnits().Values.Sum());
        IsEmpty = cart.IsEmpty;
    }

    [RelayCommand]
    private void Increment(CartLineViewModel line)
    {
        if (shell.Cart?.Lines.FirstOrDefault(l => l.LineId == line.LineId) is ProductLine p && line.CanIncrement)
        {
            shell.Cart.Add(p.Product);
            changed();
        }
    }

    [RelayCommand]
    private void Decrement(CartLineViewModel line)
    {
        shell.Cart?.RemoveOne(line.LineId);
        changed();
    }
}
