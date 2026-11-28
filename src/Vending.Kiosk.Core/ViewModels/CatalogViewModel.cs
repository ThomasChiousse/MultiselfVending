using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Sales;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>Categories on the left, tiles on the right, cart at the bottom.</summary>
public sealed partial class CatalogViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public CatalogViewModel(ShellViewModel shell) : base(shell.L)
    {
        _shell = shell;
        Cart = new CartViewModel(shell, Refresh);
        BuildCategories();
        SelectedCategory = Categories.FirstOrDefault();
        if (SelectedCategory is null) Refresh();
    }

    public ObservableCollection<CategoryItemViewModel> Categories { get; } = [];
    public ObservableCollection<ProductTileViewModel> Products { get; } = [];
    public ObservableCollection<MenuTileViewModel> Menus { get; } = [];
    public CartViewModel Cart { get; }

    [ObservableProperty]
    private CategoryItemViewModel? _selectedCategory;

    public bool ShowsMenus => SelectedCategory?.IsMenus == true;

    partial void OnSelectedCategoryChanged(CategoryItemViewModel? value)
    {
        OnPropertyChanged(nameof(ShowsMenus));
        Refresh();
    }

    [RelayCommand]
    private void SelectCategory(CategoryItemViewModel category) => SelectedCategory = category;

    [RelayCommand]
    private void Checkout() => _shell.Checkout();

    [RelayCommand]
    private void CancelOrder() => _shell.GoHome();

    private void BuildCategories()
    {
        var ctx = _shell.Context;
        Categories.Clear();
        if (ctx.Options.Features.Menus && ctx.Catalog.Menus.Any(m => m.IsActive))
            Categories.Add(new CategoryItemViewModel(null, L["Catalog.Menus"], null));

        var stockedCategoryIds = ctx.Catalog.Products.Values.Where(p => p.IsActive && ctx.IsStocked(p)).Select(p => p.CategoryId).ToHashSet();
        foreach (var c in ctx.Catalog.Categories.Where(c => c.IsVisible && stockedCategoryIds.Contains(c.Id)))
            Categories.Add(new CategoryItemViewModel(c.Id, c.Name.Get(L.CatalogLanguage), c.ImagePath));
    }

    /// <summary>Rebuilds tiles: prices (happy hour may have started) and availability given what is already in the cart.</summary>
    public void Refresh()
    {
        var ctx = _shell.Context;
        var cart = _shell.Cart;
        Products.Clear();
        Menus.Clear();
        if (cart is null || SelectedCategory is null) { Cart.Refresh(); return; }

        if (SelectedCategory.IsMenus)
        {
            foreach (var m in ctx.Catalog.Menus.Where(m => m.IsActive))
                Menus.Add(new MenuTileViewModel(m, MenuIsServable(m, cart), L, _shell.OpenMenu));
        }
        else
        {
            var pricing = ctx.Pricing;
            foreach (var p in ctx.Catalog.Products.Values.Where(p => p.IsActive && p.CategoryId == SelectedCategory.Id && ctx.IsStocked(p))
                         .OrderBy(p => p.Name.Get(L.CatalogLanguage), StringComparer.CurrentCulture))
                Products.Add(new ProductTileViewModel(p, pricing.PriceOf(p), ctx.CanServe(cart, [p.Id]), L, Add));
        }
        Cart.Refresh();
    }

    private bool MenuIsServable(Domain.Menus.Menu menu, Cart cart) =>
        menu.Steps.Where(s => s.MinChoices > 0).All(s => s.Options.Any(o => _shell.Context.CanServe(cart, [o.ProductId])));

    private void Add(Product product)
    {
        _shell.Cart?.Add(product);
        Refresh();
    }

    protected override void OnCultureChanged()
    {
        var selectedId = SelectedCategory?.Id;
        var wasMenus = SelectedCategory?.IsMenus == true;
        BuildCategories();
        var again = Categories.FirstOrDefault(c => wasMenus ? c.IsMenus : c.Id == selectedId) ?? Categories.FirstOrDefault();
        if (ReferenceEquals(again, SelectedCategory)) Refresh();
        else SelectedCategory = again;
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
        var count = cart.RequestedUnits().Values.Sum();
        ItemsText = l.Format("Cart.Items", count);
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
