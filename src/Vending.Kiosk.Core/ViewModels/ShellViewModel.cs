using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Application.Sales;
using Vending.Domain.Catalog;
using Vending.Domain.Menus;
using Vending.Domain.Sales;
using Vending.Kiosk.Core.Infrastructure;
using Vending.Kiosk.Core.Localization;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// The single window: one current screen plus an optional overlay (menu builder, recommendations, messages).
/// Owns the customer's cart and the inactivity timeout. All methods must be called on the UI thread.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly ITimer _inactivityTimer;
    private DateTimeOffset _lastActivity;

    public ShellViewModel(KioskContext context, Localizer localizer, IUiDispatcher ui, IReadOnlyList<string>? videos = null)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        L = localizer ?? throw new ArgumentNullException(nameof(localizer));
        Ui = ui ?? throw new ArgumentNullException(nameof(ui));
        Videos = videos ?? [];
        _current = new HomeViewModel(this);
        _lastActivity = context.Clock.GetUtcNow();
        _inactivityTimer = context.Clock.CreateTimer(_ => Ui.Post(CheckInactivity), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        if (context.Machines is { } machines)
        {
            foreach (var m in machines.Machines) _doorOpen[m.Machine] = m.IsDoorOpen;
            machines.StateChanged += OnMachineState;
        }
        if (context.Scanner is { } scanner) scanner.CodeScanned += OnCodeScanned;
    }

    public KioskContext Context { get; }
    public Localizer L { get; }
    public IUiDispatcher Ui { get; }
    public IReadOnlyList<string> Videos { get; }

    /// <summary>The customer's cart; null on the home screen.</summary>
    public Cart? Cart { get; private set; }

    /// <summary>Customer's answer to "would you like a ticket?" for the current order.</summary>
    [ObservableProperty]
    private bool _wantsReceipt;

    [ObservableProperty]
    private ScreenViewModel _current;

    [ObservableProperty]
    private ScreenViewModel? _overlay;

    public bool IsHome => Current is HomeViewModel;

    partial void OnCurrentChanged(ScreenViewModel? oldValue, ScreenViewModel newValue)
    {
        if (!ReferenceEquals(oldValue, Overlay)) oldValue?.Dispose();
        OnPropertyChanged(nameof(IsHome));
    }

    [RelayCommand]
    private void SetLanguage(string culture) => L.SetCulture(culture);

    /// <summary>Keyboard shortcut (Ctrl+Shift+M): the manager screen on the first machine, from the home screen only.</summary>
    [RelayCommand]
    private void OpenManagerShortcut()
    {
        if (IsHome) OpenManager(Context.Options.Jsd.MachinesOrDefault[0].Number);
    }

    /// <summary>The view calls this on every touch.</summary>
    public void Touch() => _lastActivity = Context.Clock.GetUtcNow();

    private StillThereViewModel? _stillThere;
    private ScreenViewModel? _overlayBeforeStillThere;

    /// <summary>
    /// Every second: after <c>InactivitySeconds</c> without a touch, ask "are you still there?" on top of
    /// whatever is open; the popup counts down and answers "no" by itself. Screens where money is in play
    /// (card being read, dispensing, coins inserted) never time out.
    /// </summary>
    private void CheckInactivity()
    {
        if (Current is ManagerViewModel)
        {
            // A forgotten manager screen let customers dispense for free: it closes itself.
            if (Context.Clock.GetUtcNow() - _lastActivity >= TimeSpan.FromSeconds(Context.Options.HomeScreen.ManagerInactivitySeconds))
            {
                Context.Log?.ManagerTimedOut(Context.Options.HomeScreen.ManagerInactivitySeconds);
                GoHome("manager screen timed out");
            }
            return;
        }
        if (_stillThere is not null)
        {
            _stillThere.Tick();
            return;
        }
        if (IsHome || !Current.AllowsInactivityTimeout || (Overlay is not null && !Overlay.AllowsInactivityTimeout)) return;
        var idle = Context.Clock.GetUtcNow() - _lastActivity;
        if (idle < TimeSpan.FromSeconds(Context.Options.HomeScreen.InactivitySeconds)) return;

        _overlayBeforeStillThere = Overlay;
        _stillThere = new StillThereViewModel(this, Context.Options.HomeScreen.StillThereSeconds);
        Overlay = _stillThere;
    }

    /// <summary>"Yes, I'm here": back exactly where the customer was.</summary>
    public void StillThere()
    {
        if (_stillThere is null) return;
        var popup = _stillThere;
        _stillThere = null;
        Overlay = _overlayBeforeStillThere;
        _overlayBeforeStillThere = null;
        popup.Dispose();
        Touch();
    }

    /// <summary>"No" or countdown elapsed: abandon the order.</summary>
    public void NotThereAnymore()
    {
        if (_stillThere is null) return;
        _stillThere = null;
        _overlayBeforeStillThere?.Dispose();
        _overlayBeforeStillThere = null;
        GoHome("customer gone (no answer to \"still there?\")");
    }

    // ---- navigation -------------------------------------------------------------------------------

    public void GoHome(string reason = "end of order")
    {
        if (!IsHome) Context.Log?.BackHome(reason);
        if (_stillThere is not null)
        {
            _overlayBeforeStillThere?.Dispose();
            _overlayBeforeStillThere = null;
            _stillThere = null;
        }
        CloseOverlay();
        Cart = null;
        EndCustomerSession();
        EndAgeSession();
        L.Reset();
        Current = new HomeViewModel(this);

        // A door opened while a customer was paying: the manager screen opens now, if the door is still open.
        if (_pendingManagerMachine is { } waiting)
        {
            _pendingManagerMachine = null;
            if (_doorOpen.GetValueOrDefault(waiting)) OpenManager(waiting);
        }
    }

    // ---- manager --------------------------------------------------------------------------------------------

    private readonly Dictionary<int, bool> _doorOpen = [];
    private int? _pendingManagerMachine;

    /// <summary>Stock management for <paramref name="machine"/>. Any order in progress is abandoned.</summary>
    public void OpenManager(int machine)
    {
        CloseOverlay();
        Cart = null;
        EndCustomerSession();
        EndAgeSession();
        Touch();
        Context.Log?.ManagerOpened(machine);
        Current = new ManagerViewModel(this, machine);
        ReloadCatalog(); // products created in the backoffice can be loaded in a channel straight away
    }

    private int _reloadingCatalog;

    /// <summary>
    /// Reads the catalogue again in the background (no restart needed after a backoffice change). If anything
    /// changed, it replaces the current one on the UI thread and the screen shown is refreshed.
    /// </summary>
    public void ReloadCatalog()
    {
        if (Context.LoadCatalog is not { } load || Interlocked.Exchange(ref _reloadingCatalog, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var fresh = await load(CancellationToken.None).ConfigureAwait(false);
                if (fresh.Version == Context.Catalog.Version) return;
                Ui.Post(() =>
                {
                    Context.Catalog = fresh;
                    Context.Log?.CatalogReloaded(fresh.Products.Count, fresh.Categories.Count, fresh.Menus.Count);
                    (Current as IRefreshable)?.Refresh();
                });
            }
#pragma warning disable CA1031 // the kiosk keeps the catalogue it has
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Context.Log?.CatalogReloadFailed(ex.Message);
            }
            finally
            {
                Volatile.Write(ref _reloadingCatalog, 0);
            }
        });
    }

    /// <summary>Asks the media server for the pictures that are not here yet; the screen is redrawn when they arrive.</summary>
    public void FetchMissingImages(IEnumerable<string?> names)
    {
        if (Context.Media is not { } media) return;
        var list = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return;
        _ = Task.Run(async () =>
        {
            if (await media.EnsureImagesAsync(list).ConfigureAwait(false) > 0)
                Ui.Post(() => (Current as IImagesChanged)?.ImagesArrived());
        });
    }

    private void OnMachineState(object? sender, Hardware.Abstractions.Machines.MachineState state) => Ui.Post(() =>
    {
        var wasOpen = _doorOpen.GetValueOrDefault(state.Machine);
        _doorOpen[state.Machine] = state.IsDoorOpen;
        if (wasOpen != state.IsDoorOpen) Context.Log?.Door(state.Machine, state.IsDoorOpen ? "opened" : "closed");
        if (state.IsDoorOpen && !wasOpen) OnDoorOpened(state.Machine);
    });

    /// <summary>
    /// Opening a machine door is how the manager gets in, landing on that machine. Never in the middle of a payment
    /// or dispensing: then it opens as soon as the sale is over.
    /// </summary>
    private void OnDoorOpened(int machine)
    {
        if (Current is ManagerViewModel manager)
        {
            manager.SelectMachine(machine);
            return;
        }
        var interruptible = IsHome || (Current.AllowsInactivityTimeout && Overlay?.AllowsInactivityTimeout != false);
        if (interruptible) OpenManager(machine);
        else _pendingManagerMachine = machine;
    }

    public void StartOrder()
    {
        Touch();
        Cart = new Cart(Context.Pricing);
        Cart.Changed += LogCartChange;
        WantsReceipt = Context.Options.Receipt.PrintByDefault;
        Context.Log?.OrderStarted();
        Current = new CatalogViewModel(this);
        ReloadCatalog();
        StartBackgroundAgeScan();
    }

    public void ShowCatalog()
    {
        _afterLoginForAge = null; // left the login screen without logging in
        CloseOverlay();
        Current = new CatalogViewModel(this);
    }

    /// <summary>Opens the menu builder, optionally with a product already chosen (coming from its product sheet).</summary>
    public void OpenMenu(Menu menu, int? preselectedProductId = null) =>
        Overlay = new MenuBuilderViewModel(this, menu, preselectedProductId);

    public void ShowProductDetails(Product product) => WithAgeCheck(product, () => Overlay = new ProductDetailsViewModel(this, product));

    /// <summary>"Available in a menu": straight into the menu when there is one, a choice when there are several.</summary>
    public void ShowMenusFor(Product product)
    {
        ArgumentNullException.ThrowIfNull(product);
        var menus = MenusContaining(product);
        if (menus.Count == 1) OpenMenu(menus[0], product.Id);
        else if (menus.Count > 1) Overlay = new MenuPickerViewModel(this, product, menus);
    }

    /// <summary>
    /// Menus a customer can order now: active, and every required step has enough options that can be dispensed
    /// on top of what is already in the cart. Others are not shown at all.
    /// </summary>
    public IReadOnlyList<Menu> ServableMenus()
    {
        if (Cart is null || !Context.Options.Features.Menus) return [];
        return Context.Catalog.Menus.Where(m => m.IsActive && m.Steps.All(s =>
            s.Options.Count(o => Product(o.ProductId) is { IsActive: true } && Context.CanServe(Cart, [o.ProductId])) >= s.MinChoices)).ToList();
    }

    public IReadOnlyList<Menu> MenusContaining(Product product) =>
        ServableMenus().Where(m => m.Steps.Any(s => s.Options.Any(o => o.ProductId == product.Id))).ToList();

    public void ShowMessage(string title, string? text = null, Action? then = null) =>
        Overlay = new MessageViewModel(this, title, text, then);

    public void CloseOverlay()
    {
        var o = Overlay;
        Overlay = null;
        o?.Dispose();
        (Current as IRefreshable)?.Refresh();
    }

    /// <summary>Pay button: recommendations first (only if there is something to suggest), then the payment choice.</summary>
    public void Checkout()
    {
        if (Cart is null || Cart.IsEmpty) return;
        if (Context.Options.Features.Recommendations)
        {
            var suggestions = Recommendations.For(Cart, Context.Catalog.GlobalRecommendations, Context.Catalog.FindProduct,
                p => Context.CanServe(Cart, [p.Id]));
            if (suggestions.Count > 0)
            {
                Overlay = new RecommendationsViewModel(this, suggestions);
                return;
            }
        }
        ShowPaymentChoice();
    }

    /// <summary>Card / cash means of this kiosk (the balance is offered on top, on the payment screen).</summary>
    public IReadOnlyList<PaymentMethod> AvailablePaymentMethods =>
        [.. new[] { (Context.Card is not null, PaymentMethod.Card), (Context.Cash is not null, PaymentMethod.Cash) }
            .Where(x => x.Item1).Select(x => x.Item2)];

    public void ShowPaymentChoice()
    {
        CloseOverlay();
        BalancePart = 0;
        // Always shown, even with a single payment means: it holds the recap and the ticket question.
        Current = new PaymentChoiceViewModel(this, AvailablePaymentMethods);
    }

    public void StartSale(PaymentMethod method)
    {
        if (Cart is { } cart)
        {
            var units = cart.RequestedUnits().Values.Sum();
            Context.Log?.PaymentChosen(method, cart.TotalInclVat, units, WantsReceipt);
        }
        CloseOverlay();
        var sale = new SaleViewModel(this, method);
        Current = sale;
        sale.Start();
    }

    public void ShowThanks(decimal charged, decimal refunded, decimal owed, bool paymentProblem, string? collectFrom = null,
        decimal balanceCharged = 0, decimal creditedToBalance = 0) =>
        Current = new ThanksViewModel(this, charged, refunded, owed, paymentProblem, collectFrom, balanceCharged, creditedToBalance);

    /// <summary>Removes what can no longer be served and tells the customer.</summary>
    public void CartNoLongerAvailable(IReadOnlyDictionary<int, int> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        if (Cart is null) return;
        foreach (var (productId, count) in missing)
        {
            for (var i = 0; i < count; i++)
            {
                var line = Cart.Lines.LastOrDefault(l => l is ProductLine p && p.Product.Id == productId)
                    ?? Cart.Lines.LastOrDefault(l => l is MenuLine m && m.Choices.Any(c => c.Product.Id == productId));
                if (line is null) break;
                Cart.RemoveOne(line.LineId); // a menu line goes as a whole
            }
        }
        ShowCatalog();
        ShowMessage(L["Sale.NotAvailable"]);
    }

    public Product? Product(int id) => Context.Catalog.FindProduct(id);

    private void LogCartChange(CartChange change)
    {
        if (Context.Log is not { } log || Cart is null) return;
        var delta = change.Delta.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture);
        var total = Cart.TotalInclVat;
        switch (change.Line)
        {
            case ProductLine p:
                var name = p.Product.Name.ToString();
                log.CartProduct(delta, name, p.Product.Id, change.QuantityNow, p.Price.Final, total);
                break;
            case MenuLine m:
                var choices = string.Join(", ", m.Choices.Select(c => c.Product.Name.ToString()));
                var menu = m.Menu.Name.ToString();
                log.CartMenu(delta, menu, m.Menu.Id, choices, m.Price, total);
                break;
        }
    }

    public void Dispose()
    {
        _inactivityTimer.Dispose();
        if (Context.Machines is { } machines) machines.StateChanged -= OnMachineState;
        if (Context.Scanner is { } scanner) scanner.CodeScanned -= OnCodeScanned;
        Current.Dispose();
        Overlay?.Dispose();
    }
}
