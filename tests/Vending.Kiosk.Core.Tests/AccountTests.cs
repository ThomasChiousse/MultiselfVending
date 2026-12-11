using Microsoft.Extensions.DependencyInjection;
using Vending.Application.Accounts;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Core.Tests;

public class AccountTests
{
    private sealed class Directory : ICustomerDirectory
    {
        public Dictionary<string, RemoteCustomer> Accounts { get; } = [];
        public Dictionary<int, decimal> Balances { get; } = [];

        public Task<RemoteCustomer?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(Accounts.GetValueOrDefault(cardNumber));

        public Task SetBalanceAsync(int remoteId, decimal balance, CancellationToken cancellationToken = default)
        {
            lock (Balances) Balances[remoteId] = balance;
            return Task.CompletedTask;
        }

        public decimal? MirroredBalance(int remoteId)
        {
            lock (Balances) return Balances.TryGetValue(remoteId, out var b) ? b : null;
        }
    }

    private static async Task<(Kiosk, Directory)> StartAsync(decimal balance, string? pin = "1234")
    {
        var directory = new Directory();
        directory.Accounts["QR42"] = new RemoteCustomer(42, "QR42", pin, "Marie", "Durand", null, null, balance);
        var k = await Kiosk.StartAsync(overrides: new()
        {
            ["Kiosk:Features:CustomerAccounts"] = "true",
            ["Kiosk:QrScanner:Mode"] = "Simulator",
        }, configure: s => s.AddSingleton<ICustomerDirectory>(directory));
        return (k, directory);
    }

    private static void AddWater(Kiosk k)
    {
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null); // 1.00
    }

    [Fact]
    public async Task Showing_the_qr_code_on_the_home_screen_logs_in_and_starts_the_order()
    {
        var (k, _) = await StartAsync(5m);
        await using var _k = k;
        Assert.True(((HomeViewModel)k.Shell.Current).AccountsEnabled);

        k.Sim.Scanner!.Scan("qr42");
        await Kiosk.Until(() => k.Shell.Current is CatalogViewModel);
        Assert.True(k.Shell.IsLoggedIn);
        Assert.Equal("Marie", k.Shell.CustomerName);
        Assert.Contains("5,00", k.Shell.BalanceText, StringComparison.Ordinal);

        k.Shell.LogOutCommand.Execute(null);
        Assert.True(k.Shell.IsHome);
        Assert.False(k.Shell.IsLoggedIn);
    }

    [Fact]
    public async Task Unknown_code_typed_on_the_login_screen_is_refused()
    {
        var (k, _) = await StartAsync(5m);
        await using var _k = k;
        ((HomeViewModel)k.Shell.Current).LoginCommand.Execute(null);
        var login = Assert.IsType<LoginViewModel>(k.Shell.Current);
        foreach (var c in "NOPE") login.KeyCommand.Execute(c.ToString());
        login.ValidateCommand.Execute(null);

        await Kiosk.Until(() => login.ErrorText is not null);
        Assert.False(k.Shell.IsLoggedIn);
        Assert.Same(login, k.Shell.Current);
    }

    [Fact]
    public async Task Balance_pays_everything_after_the_code_and_is_mirrored()
    {
        var (k, directory) = await StartAsync(5m);
        await using var _k = k;
        k.Sim.Scanner!.Scan("QR42");
        await Kiosk.Until(() => k.Shell.Current is CatalogViewModel);
        AddWater(k);
        k.Shell.ShowPaymentChoice();
        var choice = Assert.IsType<PaymentChoiceViewModel>(k.Shell.Current);
        Assert.True(choice.BalanceCoversAll);

        choice.PayWithBalanceCommand.Execute(null);
        var pad = Assert.IsType<PinPadViewModel>(k.Shell.Overlay);
        foreach (var d in "0000") pad.DigitCommand.Execute(d.ToString());
        await pad.ValidateCommand.ExecuteAsync(null);
        Assert.NotNull(pad.ErrorText);
        Assert.Same(choice, k.Shell.Current);

        foreach (var d in "1234") pad.DigitCommand.Execute(d.ToString());
        await pad.ValidateCommand.ExecuteAsync(null);

        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        var thanks = (ThanksViewModel)k.Shell.Current;
        Assert.Contains("1,00", thanks.BalanceChargedText, StringComparison.Ordinal);
        await Kiosk.Until(() => directory.MirroredBalance(42) == 4m);
        await Kiosk.Until(() => k.Shell.Customer?.Balance == 4m);
    }

    [Fact]
    public async Task Part_of_the_order_with_the_balance_and_the_rest_by_card()
    {
        var (k, directory) = await StartAsync(0.40m, pin: null); // no code on this account
        await using var _k = k;
        k.Sim.Scanner!.Scan("QR42");
        await Kiosk.Until(() => k.Shell.Current is CatalogViewModel);
        AddWater(k);
        k.Shell.ShowPaymentChoice();
        var choice = Assert.IsType<PaymentChoiceViewModel>(k.Shell.Current);
        Assert.False(choice.BalanceCoversAll);
        choice.UseBalanceCommand.Execute(null);
        Assert.Null(k.Shell.Overlay); // no code to ask
        Assert.Contains("0,60", choice.LeftToPayText, StringComparison.Ordinal);

        choice.PayByCardCommand.Execute(null);
        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        var thanks = (ThanksViewModel)k.Shell.Current;
        Assert.Contains("1,00", thanks.ChargedText, StringComparison.Ordinal);
        Assert.Contains("0,40", thanks.BalanceChargedText, StringComparison.Ordinal);
        await Kiosk.Until(() => directory.MirroredBalance(42) == 0m);
    }

    [Fact]
    public async Task Too_many_wrong_codes_lock_the_balance_for_the_visit()
    {
        var (k, _) = await StartAsync(5m);
        await using var _k = k;
        k.Sim.Scanner!.Scan("QR42");
        await Kiosk.Until(() => k.Shell.Current is CatalogViewModel);
        AddWater(k);
        k.Shell.ShowPaymentChoice();
        var choice = (PaymentChoiceViewModel)k.Shell.Current;
        choice.PayWithBalanceCommand.Execute(null);
        var pad = (PinPadViewModel)k.Shell.Overlay!;
        for (var i = 0; i < 3; i++)
        {
            pad.DigitCommand.Execute("9");
            await pad.ValidateCommand.ExecuteAsync(null);
        }
        Assert.IsType<MessageViewModel>(k.Shell.Overlay);
        Assert.True(k.Shell.BalanceLocked);
        Assert.False(choice.CanUseBalance);
    }

    [Fact]
    public async Task Change_the_changer_cannot_give_goes_to_the_balance()
    {
        var (k, directory) = await StartAsync(0m);
        await using var _k = k;
        k.Sim.Scanner!.Scan("QR42");
        await Kiosk.Until(() => k.Shell.Current is CatalogViewModel);
        AddWater(k);
        k.Sim.CoinChanger!.SetTubes(0);
        k.Shell.StartSale(Application.Sales.PaymentMethod.Cash);
        k.Sim.CoinChanger.Insert(2m);

        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        var thanks = (ThanksViewModel)k.Shell.Current;
        Assert.Null(thanks.OwedText);
        Assert.Contains("1,00", thanks.CreditedText, StringComparison.Ordinal);
        await Kiosk.Until(() => directory.MirroredBalance(42) == 1m);
    }
}
