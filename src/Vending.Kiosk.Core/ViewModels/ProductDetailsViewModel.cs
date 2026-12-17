using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Pricing;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// Product sheet (the old FicheAccessoire): big picture, price, description, quantity, add to cart,
/// and "available in a menu" when the product is part of a menu that can be served.
/// </summary>
public sealed partial class ProductDetailsViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public ProductDetailsViewModel(ShellViewModel shell, Product product) : base(shell.L)
    {
        _shell = shell;
        Product = product;
        foreach (var m in shell.MenusContaining(product)) Menus.Add(new MenuTileViewModel(m, L, menu => shell.OpenMenu(menu, product.Id)));
        Update();
    }

    public Product Product { get; }
    public string Name => Product.Name.Get(L.CatalogLanguage);
    public string? Description => Product.Description?.Get(L.CatalogLanguage);
    public string? ImagePath => Product.ImagePaths.Count > 0 ? Product.ImagePaths[0] : null;
    public string Initials => ProductTileViewModel.Initial(Name);
    public string? AgeBadge => Product.MinimumAge is { } age && !_shell.CanBuy(Product) ? L.Format("Catalog.Age", age) : null;
    public ObservableCollection<MenuTileViewModel> Menus { get; } = [];
    public bool IsInMenus => Menus.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DecrementCommand))]
    private int _quantity = 1;

    [ObservableProperty] private string _priceText = "";
    [ObservableProperty] private string? _regularPriceText;
    [ObservableProperty] private string? _badge;
    [ObservableProperty] private string _totalText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private bool _isAvailable;

    private bool CanServe(int count) =>
        _shell.Cart is { } cart && _shell.Context.CanServe(cart, Enumerable.Repeat(Product.Id, count));

    private void Update()
    {
        var price = _shell.Context.Pricing.PriceOf(Product);
        PriceText = L.Money(price.Final);
        RegularPriceText = price.IsReduced ? L.Money(price.Regular) : null;
        Badge = price.Reason switch
        {
            PriceReason.HappyHour => L["Catalog.HappyHour"],
            PriceReason.ProductDiscount => L["Catalog.Promo"],
            _ => null,
        };
        TotalText = L.Money(price.Final * Quantity);
        IsAvailable = CanServe(Quantity);
        IncrementCommand.NotifyCanExecuteChanged();
    }

    private bool CanIncrement() => CanServe(Quantity + 1);
    private bool CanDecrement() => Quantity > 1;

    [RelayCommand(CanExecute = nameof(CanIncrement))]
    private void Increment()
    {
        Quantity++;
        Update();
    }

    [RelayCommand(CanExecute = nameof(CanDecrement))]
    private void Decrement()
    {
        Quantity--;
        Update();
    }

    [RelayCommand(CanExecute = nameof(IsAvailable))]
    private void Add()
    {
        _shell.Cart?.Add(Product, Quantity);
        _shell.CloseOverlay();
    }

    [RelayCommand]
    private void ShowMenus() => _shell.ShowMenusFor(Product);

    [RelayCommand]
    private void Close() => _shell.CloseOverlay();

    protected override void OnCultureChanged()
    {
        Menus.Clear();
        foreach (var m in _shell.MenusContaining(Product)) Menus.Add(new MenuTileViewModel(m, L, menu => _shell.OpenMenu(menu, Product.Id)));
        Update();
    }
}

/// <summary>Several menus contain the product: the customer picks one, which opens with the product already chosen.</summary>
public sealed partial class MenuPickerViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public MenuPickerViewModel(ShellViewModel shell, Product product, IEnumerable<Domain.Menus.Menu> menus) : base(shell.L)
    {
        _shell = shell;
        Product = product;
        foreach (var m in menus) Items.Add(new MenuTileViewModel(m, L, menu => shell.OpenMenu(menu, product.Id)));
    }

    public Product Product { get; }
    public string ProductName => Product.Name.Get(L.CatalogLanguage);
    public ObservableCollection<MenuTileViewModel> Items { get; } = [];

    [RelayCommand]
    private void Back() => _shell.ShowProductDetails(Product);
}
