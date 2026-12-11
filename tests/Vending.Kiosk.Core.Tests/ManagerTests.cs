using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Vending.Application.Sales;
using Vending.Domain.Stock;
using Vending.Kiosk.Core.ViewModels;
using Vending.Persistence;
using Vending.Persistence.Entities;

namespace Vending.Kiosk.Core.Tests;

public class ManagerTests
{
    private static ChannelAddress A(int tray, int ch) => new(0, tray, ch);

    [Fact]
    public async Task Opening_a_door_on_the_home_screen_opens_the_manager_on_that_machine()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Machines!.SetDoor(0, open: true);

        var manager = Assert.IsType<ManagerViewModel>(k.Shell.Current);
        Assert.Equal(0, manager.SelectedMachine);
        Assert.True(manager.IsDoorOpen);
        Assert.Equal(15, manager.Trays[0].Tray);                  // highest tray holding channels first
        Assert.DoesNotContain(manager.Trays, t => t.Tray > 15);   // empty trays are not drawn
        var tray12 = manager.Trays.Single(t => t.Tray == 12);
        Assert.Equal(2, tray12.Cells.Count);
        Assert.Equal("Chips nature", tray12.Cells[0].Name);
        Assert.Equal("+ 6 Barre chocolatée", tray12.Cells[0].Detail);
        Assert.Equal(ChannelCellState.Expired, manager.Trays.Single(t => t.Tray == 15).Cells[0].State);
    }

    [Fact]
    public async Task Door_opened_during_a_cash_payment_waits_for_the_end_of_the_sale()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Cash);
        k.Sim.CoinChanger!.Insert(0.50m);

        k.Sim.Machines!.SetDoor(0, open: true);
        Assert.IsType<SaleViewModel>(k.Shell.Current);           // the customer's money comes first

        k.Sim.CoinChanger.Insert(0.50m);
        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);
        k.Shell.GoHome();
        Assert.IsType<ManagerViewModel>(k.Shell.Current);
    }

    [Fact]
    public async Task Forgotten_manager_screen_closes_after_4_minutes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        await using var k = await Kiosk.StartAsync(clock);
        k.Sim.Machines!.SetDoor(0, open: true);
        Assert.IsType<ManagerViewModel>(k.Shell.Current);

        Kiosk.Tick(clock, 239);
        Assert.IsType<ManagerViewModel>(k.Shell.Current);
        Assert.Null(k.Shell.Overlay);                            // never "are you still there?" for the manager
        Kiosk.Tick(clock, 1);
        Assert.True(k.Shell.IsHome);
    }

    [Fact]
    public async Task Manager_loads_a_new_channel_and_it_is_saved_and_sellable()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Machines!.SetDoor(0, open: true);
        var manager = (ManagerViewModel)k.Shell.Current;

        k.Sim.Channels!.Plug(A(16, 0));                            // spiral physically plugged on tray 16
        await manager.DetectChannelsCommand.ExecuteAsync(null);
        var changes = Assert.IsType<LayoutChangesViewModel>(k.Shell.Overlay);
        Assert.False(changes.HasRemoved);
        Assert.Contains("6", changes.Trays.Single().Title);
        Assert.Equal("–", changes.Trays.Single().Before);
        Assert.Equal("1", changes.Trays.Single().After);
        await changes.ApplyCommand.ExecuteAsync(null);
        Assert.Equal("Nouvelle configuration des voies enregistrée.", manager.StatusText);
        Assert.Equal(16, manager.Trays[0].Tray);

        manager.OpenChannel(A(16, 0));
        var editor = Assert.IsType<ChannelEditorViewModel>(k.Shell.Overlay);
        Assert.Equal(A(16, 0), editor.Address);
        editor.SelectLetterCommand.Execute("E");
        editor.ChooseProductCommand.Execute(editor.Products.Single(p => p.Name == "Eau minérale 50 cl"));
        editor.AddQuantityUpCommand.Execute(null);
        editor.AddQuantityUpCommand.Execute(null);
        await editor.AddCommand.ExecuteAsync(null);

        Assert.Equal(3, Assert.Single(editor.Batches).Quantity);
        Assert.Equal(11, k.Context.Inventory.AvailableQuantity(10, k.Context.Today));   // 8 + 3

        await using var db = await k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>().CreateDbContextAsync();
        Assert.Equal(3, await db.StockMovements.Where(m => m.Reason == StockMovementReason.Refill).SumAsync(m => m.Delta));
    }

    [Fact]
    public async Task Detection_without_differences_changes_nothing()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.OpenManager(0);
        var manager = (ManagerViewModel)k.Shell.Current;
        Assert.True(manager.CanDetectChannels);

        await manager.DetectChannelsCommand.ExecuteAsync(null);

        Assert.Null(k.Shell.Overlay);
        Assert.Equal("Aucune différence : les voies branchées correspondent.", manager.StatusText);
    }

    [Fact]
    public async Task Unplugged_channel_is_listed_with_its_products_and_cleared_only_when_applied()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.OpenManager(0);
        var manager = (ManagerViewModel)k.Shell.Current;
        var before = k.Context.Inventory[A(11, 0)].Batches.Sum(b => b.Quantity);
        k.Sim.Channels!.Unplug(A(11, 0));

        await manager.DetectChannelsCommand.ExecuteAsync(null);
        var changes = Assert.IsType<LayoutChangesViewModel>(k.Shell.Overlay);
        var removed = Assert.Single(changes.Removed);
        Assert.Contains($"{before} × ", removed.Content);
        Assert.Contains(A(11, 0), k.Context.Inventory.Channels.Select(c => c.Address));   // not yet

        changes.CancelCommand.Execute(null);
        Assert.Contains(A(11, 0), k.Context.Inventory.Channels.Select(c => c.Address));

        await manager.DetectChannelsCommand.ExecuteAsync(null);
        await ((LayoutChangesViewModel)k.Shell.Overlay!).ApplyCommand.ExecuteAsync(null);

        Assert.DoesNotContain(A(11, 0), k.Context.Inventory.Channels.Select(c => c.Address));
        await using var db = await k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>().CreateDbContextAsync();
        Assert.Equal(-before, await db.StockMovements.Where(m => m.Reason == StockMovementReason.ChannelRemoved).SumAsync(m => m.Delta));
        Assert.Equal(1, await db.Channels.CountAsync(c => !c.IsPresent));
    }

    [Fact]
    public async Task Ejecting_the_expired_front_unit_unblocks_the_product_and_is_not_a_sale()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Machines!.SetDoor(0, open: true);
        var manager = (ManagerViewModel)k.Shell.Current;
        manager.Trays.Single(t => t.Tray == 15).Cells[0].OpenCommand.Execute(null);
        var editor = (ChannelEditorViewModel)k.Shell.Overlay!;
        Assert.True(editor.Batches[0].IsExpired);

        await editor.DispenseOneCommand.ExecuteAsync(null);

        Assert.Equal("Produit distribué", editor.StatusText);
        Assert.False(editor.Batches[0].IsExpired);
        Assert.Equal(6, k.Context.Inventory.AvailableQuantity(40, k.Context.Today));
        await using var db = await k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>().CreateDbContextAsync();
        Assert.Equal(-1, await db.StockMovements.Where(m => m.Reason == StockMovementReason.Ejection).SumAsync(m => m.Delta));
        Assert.Empty(db.Sales);
    }

    [Fact]
    public async Task Quantities_and_dates_are_edited_in_place()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.OpenManager(0);
        var manager = (ManagerViewModel)k.Shell.Current;
        manager.OpenChannel(A(11, 0));
        var editor = (ChannelEditorViewModel)k.Shell.Overlay!;

        await editor.DecreaseCommand.ExecuteAsync(editor.Batches[0]);
        Assert.Equal(7, editor.Batches[0].Quantity);
        await editor.ExpiryLaterCommand.ExecuteAsync(editor.Batches[0]);
        Assert.Equal(k.Context.Today.AddDays(1), k.Context.Inventory[A(11, 0)].Batches[0].ExpiresOn);
        await editor.ClearCommand.ExecuteAsync(null);
        Assert.True(editor.IsEmpty);

        editor.CloseCommand.Execute(null);
        Assert.Equal("Vide", manager.Trays.Single(t => t.Tray == 11).Cells[0].Name);
        manager.ExitCommand.Execute(null);
        Assert.True(k.Shell.IsHome);
    }

    [Fact]
    public async Task Temperature_cannot_go_below_plus_2_and_cooling_can_be_turned_off_door_closed()
    {
        await using var k = await Kiosk.StartAsync();
        k.Sim.Machines!.SetDoor(0, open: true);
        var manager = (ManagerViewModel)k.Shell.Current;
        for (var i = 0; i < 10; i++) manager.SetpointDownCommand.Execute(null);
        Assert.Equal(2m, manager.Setpoint);

        await manager.ToggleCoolingCommand.ExecuteAsync(null);
        Assert.Equal("Fermez la porte pour régler la température", manager.StatusText);
        Assert.True(k.Sim.Machines.Machines[0].CoolUnitOn);

        k.Sim.Machines.SetDoor(0, open: false);
        await manager.ToggleCoolingCommand.ExecuteAsync(null);
        Assert.False(k.Sim.Machines.Machines[0].CoolUnitOn);
        Assert.Equal("Remettre le froid", manager.CoolingText);

        await manager.ApplyTemperatureCommand.ExecuteAsync(null);    // setpoint sent, cooling stays off
        Assert.Equal(2m, k.Sim.Machines.Machines[0].Setpoint);
        Assert.False(k.Sim.Machines.Machines[0].CoolUnitOn);
    }

    [Fact]
    public async Task A_machine_that_does_not_answer_the_cooling_command_shows_a_message_instead_of_crashing()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.OpenManager(0);
        var manager = (ManagerViewModel)k.Shell.Current;
        k.Sim.Machines!.CommandFailure = new TimeoutException("no ACK");

        await manager.ToggleCoolingCommand.ExecuteAsync(null);
        Assert.Equal("La machine ne répond pas, réessayez dans quelques secondes.", manager.StatusText);
        Assert.Equal("Couper le froid", manager.CoolingText); // unchanged: the machine never confirmed

        k.Sim.Machines.CommandFailure = null;
        await manager.ToggleCoolingCommand.ExecuteAsync(null);
        Assert.False(k.Sim.Machines.Machines[0].CoolUnitOn);
    }

    [Fact]
    public async Task Ctrl_shift_M_opens_the_manager_from_the_home_screen_only()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Shell.OpenManagerShortcutCommand.Execute(null);
        Assert.IsNotType<ManagerViewModel>(k.Shell.Current); // never in the middle of an order

        k.Shell.GoHome();
        k.Shell.OpenManagerShortcutCommand.Execute(null);
        Assert.IsType<ManagerViewModel>(k.Shell.Current);
    }

    [Fact]
    public async Task Adding_units_that_expire_sooner_behind_asks_for_confirmation()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.OpenManager(0);
        ((ManagerViewModel)k.Shell.Current).OpenChannel(A(13, 0));      // sandwiches expiring today + 2
        var editor = (ChannelEditorViewModel)k.Shell.Overlay!;
        editor.SelectLetterCommand.Execute("S");
        editor.ChooseProductCommand.Execute(editor.Products.Single(p => p.Name == "Sandwich jambon-beurre"));
        editor.AddExpiryEarlierCommand.Execute(null);
        editor.AddExpiryEarlierCommand.Execute(null);                     // today + 1: sooner than the ones in place

        await editor.AddCommand.ExecuteAsync(null);
        Assert.NotNull(editor.AddWarning);
        Assert.Single(editor.Batches);                                    // nothing added yet

        editor.CancelAddCommand.Execute(null);
        Assert.Null(editor.AddWarning);

        await editor.AddCommand.ExecuteAsync(null);
        await editor.ConfirmAddCommand.ExecuteAsync(null);
        Assert.Equal(2, editor.Batches.Count);

        editor.AddExpiryLaterCommand.Execute(null);
        editor.AddExpiryLaterCommand.Execute(null);
        editor.AddExpiryLaterCommand.Execute(null);                       // later than everything: no question
        await editor.AddCommand.ExecuteAsync(null);
        Assert.Null(editor.AddWarning);
        Assert.Equal(3, editor.Batches.Count);
    }
}

public class TemperatureHistoryTests
{
    [Fact]
    public async Task Temperatures_are_recorded_every_10_minutes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        await using var k = await Kiosk.StartAsync(clock);
        var contexts = k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>();

        clock.Advance(TimeSpan.FromMinutes(9));
        await using (var db = await contexts.CreateDbContextAsync()) Assert.Empty(db.TemperatureReadings);

        clock.Advance(TimeSpan.FromMinutes(1));
        await Kiosk.Until(() => { using var db = contexts.CreateDbContext(); return db.TemperatureReadings.Any(); });
        clock.Advance(TimeSpan.FromMinutes(10));
        await Kiosk.Until(() => { using var db = contexts.CreateDbContext(); return db.TemperatureReadings.Count() == 2; });

        await using var check = await contexts.CreateDbContextAsync();
        var row = await check.TemperatureReadings.FirstAsync();
        Assert.Equal(0, row.Machine);
        Assert.Equal(4.5m, row.Temperature);
        Assert.Equal(4m, row.Setpoint);
        Assert.False(row.Synced);
    }
}
