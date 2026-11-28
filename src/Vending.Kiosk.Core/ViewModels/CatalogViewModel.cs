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
public sealed partial class CatalogViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public CatalogViewModel(ShellViewModel shell) : base(shell.L)
    {
        _shell = shell;
        Cart = new CartViewModel(shell, Refresh);
        BuildCategories();
        Select(Categories.FirstOrDefault());
    }

    public ObservableCollection<CategoryItemViewModel> Categories { get; } = [];
    public ObservableCollection<MenuTileViewModel> MenuEntries { get; } = [];
    public ObservableCollection<ProductTileViewModel> Products { get; } = [];
    public CartViewModel Cart { get; }

    [ObservableProperty]
    private CategoryItemViewModel? _selectedCategory;

    public bool HasMenus => MenuEntries.Count > 0;

    [RelayCommand]
    private void SelectCategory(CategoryItemViewModel category) => Select(category);

    [RelayCommand]
    private void Checkout() => _shell.Checkout();

    [RelayCommand]
    private void CancelOrder() => _shell.GoHome();

    private void Select(CategoryItemViewModel? category)
    {
        foreach (var c in Categories) c.IsSelected = ReferenceEquals(c, category);
        SelectedCategory = category;
        Refresh();
    }

    /// <summary>Only categories with at least one product loaded in the machine (expired units do not count).</summary>
    private void BuildCategories()
    {
        var ctx = _shell.Context;
        Categories.Clear();
        var stocked = ctx.Catalog.Products.Values.Where(p => p.IsActive && ctx.IsStocked(p)).Select(p => p.CategoryId).ToHashSet();
        foreach (var c in ctx.Catalog.Categories.Where(c => c.IsVisible && stocked.Contains(c.Id)))
            Categories.Add(new CategoryItemViewModel(c.Id, c.Name.Get(L.CatalogLanguage), c.ImagePath));
    }

    /// <summary>Rebuilds tiles (prices, availability given the cart) and the list of menus that can still be served.</summary>
    public void Refresh()
    {
        var ctx = _shell.Context;
        var cart = _shell.Cart;
        Products.Clear();
        MenuEntries.Clear();
        if (cart is not null)
        {
            foreach (var m in _shell.ServableMenus()) MenuEntries.Add(new MenuTileViewModel(m, L, menu => _shell.OpenMenu(menu)));
            if (SelectedCategory is not null)
            {
                var pricing = ctx.Pricing;
                foreach (var p in ctx.Catalog.Products.Values
                             .Where(p => p.IsActive && p.CategoryId == SelectedCategory.Id && ctx.IsStocked(p))
                             .OrderBy(p => p.Name.Get(L.CatalogLanguage), StringComparer.CurrentCulture))
                    Products.Add(new ProductTileViewModel(p, pricing.PriceOf(p), ctx.CanServe(cart, [p.Id]), L, Add, _shell.ShowProductDetails));
            }
        }
        OnPropertyChanged(nameof(HasMenus));
        Cart.Refresh();
    }

    private void Add(Product product)
    {
        _shell.Cart?.Add(product);
        Refresh();
    }

    protected override void OnCultureChanged()
    {
        var selectedId = SelectedCategory?.Id;
        BuildCategories();
        Select(Categories.FirstOrDefault(c => c.Id == selectedId) ?? Categories.FirstOrDefault());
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
