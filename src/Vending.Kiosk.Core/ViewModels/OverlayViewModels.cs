using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Menus;

namespace Vending.Kiosk.Core.ViewModels;

public sealed partial class MessageViewModel(ShellViewModel shell, string title, string? text, Action? then) : ScreenViewModel(shell.L)
{
    public string Title { get; } = title;
    public string? Text { get; } = text;

    [RelayCommand]
    private void Ok()
    {
        shell.CloseOverlay();
        then?.Invoke();
    }
}

/// <summary>"Are you still there?" with a visible countdown; defaults to "no".</summary>
public sealed partial class StillThereViewModel(ShellViewModel shell, int seconds) : ScreenViewModel(shell.L)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountdownText))]
    private int _secondsLeft = seconds;

    public string CountdownText => L.Format("StillThere.Countdown", SecondsLeft);

    /// <summary>The popup's own question must not trigger another one.</summary>
    public override bool AllowsInactivityTimeout => false;

    public void Tick()
    {
        SecondsLeft = Math.Max(0, SecondsLeft - 1);
        if (SecondsLeft == 0) shell.NotThereAnymore();
    }

    [RelayCommand] private void Yes() => shell.StillThere();
    [RelayCommand] private void No() => shell.NotThereAnymore();
}

public sealed partial class RecommendationsViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public RecommendationsViewModel(ShellViewModel shell, IReadOnlyList<Product> products) : base(shell.L)
    {
        _shell = shell;
        foreach (var p in products) Items.Add(Tile(p));
    }

    public ObservableCollection<ProductTileViewModel> Items { get; } = [];

    // No product sheet from here: this popup is itself an overlay.
    private ProductTileViewModel Tile(Product p) =>
        new(p, _shell.Context.Pricing.PriceOf(p), _shell.Cart is { } c && _shell.Context.CanServe(c, [p.Id]), L, Add);

    private void Add(Product product) => _shell.WithAgeCheck(product, () =>
    {
        _shell.Cart?.Add(product);
        var tile = Items.FirstOrDefault(t => t.Product.Id == product.Id);
        if (tile is not null) Items.Remove(tile);
        if (Items.Count == 0) _shell.ShowPaymentChoice();
    });

    [RelayCommand]
    private void Continue() => _shell.ShowPaymentChoice();

    [RelayCommand]
    private void Back() => _shell.CloseOverlay();
}

public sealed partial class MenuOptionViewModel(MenuOption option, string name, string? supplementText) : ObservableObject
{
    public MenuOption Option { get; } = option;
    public string Name { get; } = name;
    public string? SupplementText { get; } = supplementText;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isAvailable = true;
}

public sealed partial class MenuStepViewModel(MenuStep step, string name, string hint) : ObservableObject
{
    public MenuStep Step { get; } = step;
    public string Name { get; } = name;
    public string Hint { get; } = hint;
    public ObservableCollection<MenuOptionViewModel> Options { get; } = [];
    public int SelectedCount => Options.Count(o => o.IsSelected);
    public bool IsSatisfied => SelectedCount >= Step.MinChoices && SelectedCount <= Step.MaxChoices;

    public void Changed()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(IsSatisfied));
    }
}

/// <summary>Step-by-step menu composition, with supplements and live availability of each option.</summary>
public sealed partial class MenuBuilderViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public MenuBuilderViewModel(ShellViewModel shell, Menu menu, int? preselectedProductId = null) : base(shell.L)
    {
        _shell = shell;
        Menu = menu;
        Build();
        if (preselectedProductId is { } id
            && Steps.SelectMany(s => s.Options).FirstOrDefault(o => o.Option.ProductId == id && o.IsAvailable) is { } option)
            Toggle(option);
    }

    public Menu Menu { get; }
    public string Name => Menu.Name.Get(L.CatalogLanguage);
    public ObservableCollection<MenuStepViewModel> Steps { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _canConfirm;

    [ObservableProperty] private string _totalText = "";

    private void Build()
    {
        var previous = Steps.SelectMany(s => s.Options.Where(o => o.IsSelected).Select(o => (s.Step.Id, o.Option.ProductId))).ToHashSet();
        Steps.Clear();
        foreach (var step in Menu.Steps.OrderBy(s => s.SortOrder))
        {
            var vm = new MenuStepViewModel(step, step.Name.Get(L.CatalogLanguage), Hint(step));
            foreach (var option in step.Options)
            {
                var product = _shell.Product(option.ProductId);
                if (product is null || !product.IsActive) continue;
                vm.Options.Add(new MenuOptionViewModel(option, product.Name.Get(L.CatalogLanguage),
                    option.Supplement > 0 ? "+ " + L.Money(option.Supplement) : null)
                { IsSelected = previous.Contains((step.Id, option.ProductId)) });
            }
            Steps.Add(vm);
        }
        Update();
    }

    private string Hint(MenuStep s) => (s.MinChoices, s.MaxChoices) switch
    {
        (1, 1) => L["Menu.ChooseOne"],
        var (min, max) when min == max => L.Format("Menu.ChooseExactly", min),
        var (min, max) => L.Format("Menu.ChooseBetween", min, max),
    };

    [RelayCommand]
    private void Toggle(MenuOptionViewModel option)
    {
        // Choosing a restricted product in a menu needs the same proof of age as adding it alone.
        if (!option.IsSelected && option.IsAvailable && _shell.Product(option.Option.ProductId) is { } product && !_shell.CanBuy(product))
        {
            _shell.WithAgeCheck(product, () => Toggle(option));
            return;
        }
        var step = Steps.First(s => s.Options.Contains(option));
        if (option.IsSelected) option.IsSelected = false;
        else if (!option.IsAvailable) return;
        else if (step.Step.MaxChoices == 1)
        {
            foreach (var o in step.Options) o.IsSelected = false;
            option.IsSelected = true;
        }
        else if (step.SelectedCount < step.Step.MaxChoices) option.IsSelected = true;
        Update();
    }

    private IEnumerable<int> SelectedProducts => Steps.SelectMany(s => s.Options.Where(o => o.IsSelected)).Select(o => o.Option.ProductId);

    private void Update()
    {
        var cart = _shell.Cart!;
        var selected = SelectedProducts.ToList();
        foreach (var step in Steps)
        {
            foreach (var o in step.Options)
                o.IsAvailable = o.IsSelected || _shell.Context.CanServe(cart, [.. selected, o.Option.ProductId]);
            step.Changed();
        }
        var total = Menu.PriceInclVat + Steps.SelectMany(s => s.Options.Where(o => o.IsSelected)).Sum(o => o.Option.Supplement);
        TotalText = L.Money(total);
        CanConfirm = Steps.All(s => s.IsSatisfied);
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        var choices = Steps.SelectMany(s => s.Options.Where(o => o.IsSelected).Select(o => new MenuChoice(s.Step.Id, o.Option.ProductId))).ToList();
        _shell.Cart!.AddMenu(Menu, choices, id => _shell.Product(id)!);
        _shell.CloseOverlay();
    }

    [RelayCommand]
    private void Cancel() => _shell.CloseOverlay();

    protected override void OnCultureChanged() => Build();
}
