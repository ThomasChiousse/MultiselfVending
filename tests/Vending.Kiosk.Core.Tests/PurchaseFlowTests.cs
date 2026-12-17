using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Vending.Application.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Simulators;
using Vending.Kiosk.Core.ViewModels;
using Vending.Persistence;

namespace Vending.Kiosk.Core.Tests;

public class PurchaseFlowTests
{
    [Fact]
    public async Task Card_purchase_from_home_to_thanks()
    {
        await using var k = await Kiosk.StartAsync();
        Assert.True(k.Shell.IsHome);
        ((HomeViewModel)k.Shell.Current).StartCommand.Execute(null);

        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        Assert.Equal("1,00 €", k.Catalog.Cart.TotalText.Replace(' ', ' ').Replace(' ', ' '));

        k.Catalog.CheckoutCommand.Execute(null);
        var reco = Assert.IsType<RecommendationsViewModel>(k.Shell.Overlay);   // chocolate tablet: global recommendation
        Assert.Contains(reco.Items, i => i.Name == "Tablette de chocolat");
        reco.ContinueCommand.Execute(null);

        var choice = Assert.IsType<PaymentChoiceViewModel>(k.Shell.Current);
        Assert.True(choice.CardAvailable && choice.CashAvailable);
        choice.PayByCardCommand.Execute(null);

        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        var thanks = (ThanksViewModel)k.Shell.Current;
        Assert.Contains("1,00", thanks.ChargedText, StringComparison.Ordinal);
        Assert.Null(thanks.RefundedText);

        var db = await k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>().CreateDbContextAsync();
        await using (db)
        {
            var sale = await db.Sales.SingleAsync();
            Assert.Equal((int)SaleStatus.Completed, sale.Status);
            Assert.Equal(1.00m, sale.Charged);
        }
        Assert.Equal(7, k.Context.Inventory[new ChannelAddress(0, 11, 0)].TotalUnits);
    }

    [Fact]
    public async Task Jammed_channel_is_not_charged()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Dispenser!.SetFault(new ChannelAddress(0, 11, 1), SimulatedFault.Jam);   // the only cola channel
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Cola 33 cl").AddCommand.Execute(null);
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Card);

        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        var thanks = (ThanksViewModel)k.Shell.Current;
        Assert.Contains("1,00", thanks.ChargedText, StringComparison.Ordinal);
        Assert.NotNull(thanks.RefundedText);
        Assert.True(k.Context.Inventory[new ChannelAddress(0, 11, 1)].IsBlocked);
    }

    [Fact]
    public async Task Cash_purchase_gives_change()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Snacks");
        k.Tile("Chips nature").AddCommand.Execute(null);   // 1.20
        k.Shell.StartSale(PaymentMethod.Cash);

        var sale = Assert.IsType<SaleViewModel>(k.Shell.Current);
        Assert.True(sale.CancelCommand.CanExecute(null));
        k.Sim.CoinChanger!.Insert(2m);

        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        Assert.Contains("1,20", ((ThanksViewModel)k.Shell.Current).ChargedText, StringComparison.Ordinal);

        // Tubes start at 20 coins each: the 2 € went in, 0.80 came back as 0.50 + 0.20 + 0.10.
        var tubes = k.Sim.CoinChanger.GetTubeLevels().ToDictionary(t => t.CoinValue, t => t.Count);
        Assert.Equal(21, tubes[2m]);
        Assert.Equal(19, tubes[0.50m]);
        Assert.Equal(19, tubes[0.20m]);
        Assert.Equal(19, tubes[0.10m]);
        Assert.Equal(20, tubes[0.05m]);
    }

    [Fact]
    public async Task Menu_with_supplement_needs_every_step()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Catalog.MenuEntries.Single().OpenCommand.Execute(null);

        var builder = Assert.IsType<MenuBuilderViewModel>(k.Shell.Overlay);
        Assert.False(builder.ConfirmCommand.CanExecute(null));
        builder.ToggleCommand.Execute(builder.Steps[0].Options.Single(o => o.Name == "Salade César"));       // +0.50
        builder.ToggleCommand.Execute(builder.Steps[1].Options.Single(o => o.Name == "Boisson énergisante 25 cl")); // +0.50
        Assert.False(builder.ConfirmCommand.CanExecute(null));                                                // dessert still missing
        Assert.False(builder.Steps[2].Options.Single(o => o.Name == "Yaourt aux fruits").IsAvailable);     // blocked by the expired one
        builder.ToggleCommand.Execute(builder.Steps[2].Options.Single(o => o.Name == "Tarte au citron"));     // +0.30
        Assert.True(builder.ConfirmCommand.CanExecute(null));
        builder.ConfirmCommand.Execute(null);

        Assert.Null(k.Shell.Overlay);
        Assert.Equal(9.80m, k.Shell.Cart!.TotalInclVat);                                                      // 8.50 + 0.50 + 0.50 + 0.30
        Assert.Equal("Formule midi", k.Catalog.Cart.Lines.Single().Label);
    }

    [Fact]
    public async Task Expired_front_and_hidden_products_are_handled_in_the_catalogue()
    {
        // 10:00, outside the demo's 15:00–17:00 happy hour (which would make the bar 0,88 €).
        await using var k = await Kiosk.StartAsync(new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero)));
        k.Shell.StartOrder();
        k.Select("Desserts");
        Assert.False(k.Tile("Yaourt aux fruits").IsAvailable);   // expired unit in front: blocked until ejected

        k.Select("Snacks");
        Assert.False(k.Tile("Barre chocolatée").IsAvailable);    // behind the crisps
        k.Tile("Chips nature").AddCommand.Execute(null);
        k.Tile("Chips nature").AddCommand.Execute(null);
        Assert.True(k.Tile("Barre chocolatée").IsAvailable);     // reachable once both crisps are in the order
        Assert.Equal("0,90 €", k.Tile("Barre chocolatée").PriceText.Replace(' ', ' ').Replace(' ', ' '));
    }

    [Fact]
    public async Task Switching_language_translates_catalogue_and_keeps_euros()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Shell.SetLanguageCommand.Execute("en-GB");
        k.Select("Drinks");
        var water = k.Tile("Still water 50 cl");
        Assert.Equal("€1.00", water.PriceText);
        Assert.Equal("Your cart is empty", k.Shell.L["Cart.Empty"]);

        k.Shell.GoHome();
        Assert.Equal("fr-FR", k.Shell.L.Culture.Name);           // next customer starts in French
    }

    [Fact]
    public async Task Inactivity_asks_if_the_customer_is_still_there_then_goes_home()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        await using var k = await Kiosk.StartAsync(clock);
        k.Shell.StartOrder();
        k.Select("Snacks");
        k.Tile("Chips nature").ShowDetailsCommand.Execute(null);
        var sheet = k.Shell.Overlay;

        Kiosk.Tick(clock, 59);
        Assert.Same(sheet, k.Shell.Overlay);
        Kiosk.Tick(clock, 1);
        var popup = Assert.IsType<StillThereViewModel>(k.Shell.Overlay);
        Assert.Equal(10, popup.SecondsLeft);

        Kiosk.Tick(clock, 3);
        Assert.Equal(7, popup.SecondsLeft);
        popup.YesCommand.Execute(null);
        Assert.Same(sheet, k.Shell.Overlay);              // back to the product sheet
        Assert.IsType<CatalogViewModel>(k.Shell.Current);

        Kiosk.Tick(clock, 59);
        Assert.Same(sheet, k.Shell.Overlay);
        Kiosk.Tick(clock, 1);
        Assert.IsType<StillThereViewModel>(k.Shell.Overlay);
        Kiosk.Tick(clock, 10);            // nobody answers: defaults to "no"
        Assert.True(k.Shell.IsHome);
        Assert.Null(k.Shell.Overlay);
    }

    [Fact]
    public async Task Never_asks_while_money_is_involved()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        await using var k = await Kiosk.StartAsync(clock);
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Cash);
        k.Sim.CoinChanger!.Insert(0.50m);                   // coins in: the customer must not lose them

        Kiosk.Tick(clock, 300);
        Assert.IsType<SaleViewModel>(k.Shell.Current);
        Assert.Null(k.Shell.Overlay);
    }

    [Fact]
    public async Task Cash_without_coins_can_time_out_and_stops_accepting()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        await using var k = await Kiosk.StartAsync(clock);
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Cash);
        Assert.True(k.Sim.CoinChanger!.IsAccepting);

        Kiosk.Tick(clock, 70);
        Assert.True(k.Shell.IsHome);
        await Kiosk.Until(() => !k.Sim.CoinChanger.IsAccepting);
    }

    [Fact]
    public async Task Declined_card_offers_retry_and_other_payment()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Terminal!.NextAuthorization = Hardware.Abstractions.Payment.PaymentOutcome.Declined;
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Card);

        var sale = (SaleViewModel)k.Shell.Current;
        await Kiosk.Until(() => sale.Phase == SalePhase.Problem);
        Assert.Equal("Paiement refusé", sale.ProblemText);
        Assert.True(sale.CanUseOtherPayment);

        sale.RetryCommand.Execute(null);                          // next card is approved
        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
    }

    [Fact]
    public async Task Declined_card_leaves_the_product_on_sale()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Terminal!.NextAuthorization = Hardware.Abstractions.Payment.PaymentOutcome.Declined;
        k.Shell.StartOrder();
        k.Select("Boissons");
        var before = k.Context.Inventory.Channels.Sum(c => c.IsBlocked ? 0 : c.TotalUnits);
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Card);
        var sale = (SaleViewModel)k.Shell.Current;
        await Kiosk.Until(() => sale.Phase == SalePhase.Problem);

        k.Shell.GoHome("test");
        k.Shell.StartOrder();
        k.Select("Boissons");
        Assert.True(k.Tile("Eau minérale 50 cl").IsAvailable);
        Assert.Equal(before, k.Context.Inventory.Channels.Sum(c => c.IsBlocked ? 0 : c.TotalUnits));
    }
}
