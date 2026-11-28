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
    }

    public KioskContext Context { get; }
    public Localizer L { get; }
    public IUiDispatcher Ui { get; }
    public IReadOnlyList<string> Videos { get; }

    /// <summary>The customer's cart; null on the home screen.</summary>
    public Cart? Cart { get; private set; }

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

    /// <summary>The view calls this on every touch.</summary>
    public void Touch() => _lastActivity = Context.Clock.GetUtcNow();

    private void CheckInactivity()
    {
        if (IsHome || !Current.AllowsInactivityTimeout || (Overlay is not null && !Overlay.AllowsInactivityTimeout)) return;
        var idle = Context.Clock.GetUtcNow() - _lastActivity;
        if (idle >= TimeSpan.FromSeconds(Context.Options.HomeScreen.SessionTimeoutSeconds)) GoHome();
    }

    // ---- navigation -------------------------------------------------------------------------------

    public void GoHome()
    {
        CloseOverlay();
        Cart = null;
        L.Reset();
        Current = new HomeViewModel(this);
    }

    public void StartOrder()
    {
        Touch();
        Cart = new Cart(Context.Pricing);
        Current = new CatalogViewModel(this);
    }

    public void ShowCatalog()
    {
        CloseOverlay();
        Current = new CatalogViewModel(this);
    }

    public void OpenMenu(Menu menu) => Overlay = new MenuBuilderViewModel(this, menu);

    public void ShowMessage(string title, string? text = null, Action? then = null) =>
        Overlay = new MessageViewModel(this, title, text, then);

    public void CloseOverlay()
    {
        var o = Overlay;
        Overlay = null;
        o?.Dispose();
        (Current as CatalogViewModel)?.Refresh();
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

    public IReadOnlyList<PaymentMethod> AvailablePaymentMethods =>
        [.. new[] { (Context.Card is not null, PaymentMethod.Card), (Context.Cash is not null, PaymentMethod.Cash) }
            .Where(x => x.Item1).Select(x => x.Item2)];

    public void ShowPaymentChoice()
    {
        CloseOverlay();
        var methods = AvailablePaymentMethods;
        if (methods.Count == 1) StartSale(methods[0]);
        else Current = new PaymentChoiceViewModel(this, methods);
    }

    public void StartSale(PaymentMethod method)
    {
        CloseOverlay();
        var sale = new SaleViewModel(this, method);
        Current = sale;
        sale.Start();
    }

    public void ShowThanks(decimal charged, decimal refunded, decimal owed, bool paymentProblem) =>
        Current = new ThanksViewModel(this, charged, refunded, owed, paymentProblem);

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

    public void Dispose()
    {
        _inactivityTimer.Dispose();
        Current.Dispose();
        Overlay?.Dispose();
    }
}
