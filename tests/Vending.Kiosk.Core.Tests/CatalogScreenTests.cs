using Vending.Domain.Stock;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Core.Tests;

public class CatalogScreenTests
{
    [Fact]
    public async Task Categories_without_stock_are_hidden_and_menus_listed_separately()
    {
        await using var k = await Kiosk.StartAsync();
        // Empty every Plats channel: the category must disappear.
        foreach (var tray13 in k.Context.Inventory.Channels.Where(c => c.Address.Tray is 13 or 14)) tray13.Reset([]);
        k.Shell.StartOrder();

        Assert.Equal(["Boissons", "Snacks", "Desserts"], k.Catalog.Categories.Select(c => c.Name));
        Assert.Empty(k.Catalog.MenuEntries);        // no main course left: the lunch menu cannot be served
        Assert.False(k.Catalog.HasMenus);
    }

    [Fact]
    public async Task Servable_menu_is_listed_with_its_badge()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        var menu = Assert.Single(k.Catalog.MenuEntries);
        Assert.Equal("Formule midi", menu.Name);
        Assert.Equal("Formule", menu.Badge);
        Assert.True(k.Catalog.Categories[0].IsSelected);
    }

    [Fact]
    public async Task Product_sheet_adds_the_chosen_quantity_within_stock()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Snacks");
        k.Tile("Chips nature").ShowDetailsCommand.Execute(null);

        var sheet = Assert.IsType<ProductDetailsViewModel>(k.Shell.Overlay);
        sheet.IncrementCommand.Execute(null);
        Assert.Equal(2, sheet.Quantity);
        Assert.False(sheet.IncrementCommand.CanExecute(null));   // only 2 bags of crisps in the machine
        Assert.Contains("2,40", sheet.TotalText, StringComparison.Ordinal);

        sheet.AddCommand.Execute(null);
        Assert.Null(k.Shell.Overlay);
        Assert.Equal(2, k.Shell.Cart!.RequestedUnits()[20]);
    }

    [Fact]
    public async Task Product_in_a_single_menu_opens_it_with_the_product_chosen()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Plats");
        k.Tile("Salade César").ShowDetailsCommand.Execute(null);

        var sheet = Assert.IsType<ProductDetailsViewModel>(k.Shell.Overlay);
        Assert.True(sheet.IsInMenus);
        sheet.ShowMenusCommand.Execute(null);

        var builder = Assert.IsType<MenuBuilderViewModel>(k.Shell.Overlay);
        Assert.True(builder.Steps[0].Options.Single(o => o.Name == "Salade César").IsSelected);
        Assert.Contains("9,00", builder.TotalText, StringComparison.Ordinal);    // 8.50 + 0.50 supplement
    }

    [Fact]
    public async Task Product_in_no_menu_has_no_menu_button()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Snacks");
        k.Tile("Chips nature").ShowDetailsCommand.Execute(null);
        Assert.False(((ProductDetailsViewModel)k.Shell.Overlay!).IsInMenus);
    }

    [Fact]
    public async Task Payment_screen_shows_recap_and_ticket_question_even_with_one_payment_means()
    {
        await using var k = await Kiosk.StartAsync(overrides: new() { ["Kiosk:Payment:Cash"] = "false" });
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.ShowPaymentChoice();

        var pay = Assert.IsType<PaymentChoiceViewModel>(k.Shell.Current);
        var line = Assert.Single(pay.Lines);
        Assert.Equal("Eau minérale 50 cl", line.Label);
        Assert.StartsWith("2 × 1,00", line.QuantityText.Replace(' ', ' ').Replace(' ', ' '), StringComparison.Ordinal);
        Assert.True(pay.AsksForReceipt);
        Assert.False(pay.WantsReceipt);
        pay.ReceiptYesCommand.Execute(null);
        Assert.True(pay.WantsReceipt);
        Assert.True(k.Shell.WantsReceipt);
    }

    [Fact]
    public async Task Dispensing_recap_carries_product_pictures()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Snacks");
        k.Tile("Chips nature").AddCommand.Execute(null);
        k.Shell.StartSale(Application.Sales.PaymentMethod.Card);
        var sale = (SaleViewModel)k.Shell.Current;
        Assert.Equal("chips.png", sale.Units.Single().ImagePath);
        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
    }

    [Fact]
    public async Task Customer_is_told_which_machine_holds_the_products()
    {
        await using var k = await Kiosk.StartAsync(overrides: new() { ["Kiosk:Jsd:Machines:0:Number"] = "0", ["Kiosk:Jsd:Machines:0:Label"] = "Distributeur gauche" });
        k.Shell.StartOrder();
        k.Select("Snacks");
        k.Tile("Chips nature").AddCommand.Execute(null);
        k.Shell.StartSale(Application.Sales.PaymentMethod.Card);
        var sale = (SaleViewModel)k.Shell.Current;

        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        Assert.Equal("Distributeur gauche", sale.Units.Single().MachineLabel);
        Assert.Equal("Vos produits sont dans : Distributeur gauche", ((ThanksViewModel)k.Shell.Current).CollectFromText);
    }
}
