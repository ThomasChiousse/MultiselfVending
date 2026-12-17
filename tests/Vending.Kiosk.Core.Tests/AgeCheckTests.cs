using Microsoft.Extensions.DependencyInjection;
using Vending.Application.Accounts;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Core.Tests;

/// <summary>Restricted products (beer, 18+): logged-in customer, or age estimated by the ICU camera (≥ 20 for 18+).</summary>
public class AgeCheckTests
{
    private const string Beer = "Bière blonde 33 cl";

    private sealed class Directory : ICustomerDirectory
    {
        public Task<RemoteCustomer?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(cardNumber == "QR42" ? new RemoteCustomer(42, "QR42", null, "Marie", "Durand", null, null, 5m) : null);

        public Task SetBalanceAsync(int remoteId, decimal balance, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static async Task<Kiosk> StartAsync(int? ageInFrontOfCamera = null, bool camera = true, bool mobileApp = true)
    {
        var overrides = new Dictionary<string, string?>
        {
            ["Kiosk:Features:CustomerAccounts"] = "true",
            ["Kiosk:Features:MobileApp"] = mobileApp ? "true" : "false",
            ["Kiosk:QrScanner:Mode"] = "Simulator",
        };
        if (camera)
        {
            overrides["Kiosk:AgeCheck:IcuLite"] = "true";
            overrides["Kiosk:AgeCheck:IcuAddress"] = "Simulator";
        }
        var k = await Kiosk.StartAsync(overrides: overrides, configure: s => s.AddSingleton<ICustomerDirectory>(new Directory()));
        if (k.Sim.AgeCamera is { } cam)
        {
            cam.Delay = TimeSpan.Zero;
            cam.NextAge = ageInFrontOfCamera;
        }
        return k;
    }


    private static async Task<AgeCheckViewModel> TryToAddBeer(Kiosk k)
    {
        k.Select("Boissons");
        k.Tile(Beer).AddCommand.Execute(null);
        return Assert.IsType<AgeCheckViewModel>(k.Shell.Overlay);
    }

    [Fact]
    public async Task Silent_scan_at_order_start_unlocks_restricted_products()
    {
        await using var k = await StartAsync(ageInFrontOfCamera: 30);
        k.Shell.StartOrder();
        await Kiosk.Until(() => k.Shell.EstimatedAge == 30);

        k.Select("Boissons");
        Assert.Null(k.Tile(Beer).AgeBadge); // "cliquer pour débloquer" gone
        k.Tile(Beer).AddCommand.Execute(null);
        Assert.Null(k.Shell.Overlay);
        Assert.False(k.Shell.Cart!.IsEmpty);
    }

    [Fact]
    public async Task Popup_scan_passes_and_the_product_goes_to_the_cart()
    {
        await using var k = await StartAsync();
        k.Shell.StartOrder();
        await Kiosk.Until(() => k.Sim.AgeCamera!.Scans == 1);

        k.Select("Boissons");
        Assert.NotNull(k.Tile(Beer).AgeBadge);
        var popup = await TryToAddBeer(k);
        Assert.True(k.Shell.Cart!.IsEmpty);
        Assert.True(popup.CanScan);
        Assert.True(popup.CanLogin);
        Assert.True(popup.ShowsTutorial);

        k.Sim.AgeCamera!.NextAge = 25;
        await popup.ScanCommand.ExecuteAsync(null);
        Assert.Null(k.Shell.Overlay);
        Assert.False(k.Shell.Cart.IsEmpty);
    }

    [Fact]
    public async Task Estimate_under_the_margin_is_refused_and_attempts_run_out()
    {
        await using var k = await StartAsync();
        k.Shell.StartOrder();
        await Kiosk.Until(() => k.Sim.AgeCamera!.Scans == 1);
        var popup = await TryToAddBeer(k);

        k.Sim.AgeCamera!.NextAge = 19; // 18+ needs an estimate of 20
        for (var i = 0; i < 3; i++) await popup.ScanCommand.ExecuteAsync(null);
        Assert.Same(popup, k.Shell.Overlay);
        Assert.NotNull(popup.ErrorText);
        Assert.False(popup.CanScan);
        Assert.True(k.Shell.Cart!.IsEmpty);

        popup.BackCommand.Execute(null);
        Assert.Null(k.Shell.Overlay);
    }

    [Fact]
    public async Task Qr_code_shown_while_the_popup_is_open_logs_in_and_opens_the_product_sheet()
    {
        await using var k = await StartAsync();
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile(Beer).ShowDetailsCommand.Execute(null);
        Assert.IsType<AgeCheckViewModel>(k.Shell.Overlay);

        k.Sim.Scanner!.Scan("QR42");
        await Kiosk.Until(() => k.Shell.Overlay is ProductDetailsViewModel);
        Assert.True(k.Shell.IsLoggedIn);
    }

    [Fact]
    public async Task Login_button_goes_through_the_login_screen_then_adds_the_product()
    {
        await using var k = await StartAsync(camera: false);
        k.Shell.StartOrder();
        var popup = await TryToAddBeer(k);
        Assert.False(popup.CanScan);

        popup.LoginCommand.Execute(null);
        var login = Assert.IsType<LoginViewModel>(k.Shell.Current);
        foreach (var c in "QR42") login.KeyCommand.Execute(c.ToString());
        login.ValidateCommand.Execute(null);

        await Kiosk.Until(() => k.Shell.Current is CatalogViewModel);
        Assert.False(k.Shell.Cart!.IsEmpty);
    }

    [Fact]
    public async Task Without_the_mobile_app_the_popup_says_the_manager_creates_accounts()
    {
        await using var k = await StartAsync(camera: false, mobileApp: false);
        k.Shell.StartOrder();
        var popup = await TryToAddBeer(k);
        Assert.False(popup.ShowsTutorial);
        Assert.NotNull(popup.ManagerCreatesAccountsText);
    }

    [Fact]
    public async Task Proof_of_age_is_forgotten_at_the_end_of_the_visit()
    {
        await using var k = await StartAsync(ageInFrontOfCamera: 30);
        k.Shell.StartOrder();
        await Kiosk.Until(() => k.Shell.EstimatedAge == 30);
        k.Shell.GoHome("test");
        Assert.Null(k.Shell.EstimatedAge);
    }
}
