using Vending.Domain.Stock;

namespace Vending.Domain.Tests;

public class StockTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static ChannelAddress A(int tray, int ch, int machine = 0) => new(machine, tray, ch);

    [Fact]
    public void Only_the_front_product_of_a_mixed_channel_is_sellable()
    {
        var channel = new ChannelStock(A(11, 0), [new(1, 3, null), new(2, 5, null)]);
        Assert.Equal(1, channel.SellableProduct(Today));
        Assert.Equal(3, channel.SellableQuantity(1, Today));
        Assert.Equal(0, channel.SellableQuantity(2, Today));

        for (var i = 0; i < 3; i++) channel.RemoveFront();
        Assert.Equal(2, channel.SellableProduct(Today));
        Assert.Equal(5, channel.SellableQuantity(2, Today));
    }

    [Fact]
    public void Expired_front_unit_blocks_the_channel_and_is_reported_for_ejection()
    {
        var channel = new ChannelStock(A(12, 3), [new(1, 1, Today.AddDays(-1)), new(1, 4, Today.AddDays(3))]);
        var inventory = new Inventory([channel]);
        Assert.Null(channel.SellableProduct(Today));
        Assert.Equal(0, inventory.AvailableQuantity(1, Today));
        Assert.Single(inventory.ChannelsNeedingEjection(Today));

        channel.RemoveFront(); // backoffice ejection
        Assert.Equal(4, inventory.AvailableQuantity(1, Today));
    }

    [Fact]
    public void Refill_appends_behind_and_merges_identical_batches()
    {
        var channel = new ChannelStock(A(11, 1), [new(1, 2, Today)], capacity: 8);
        channel.LoadAtBack(new(1, 3, Today));
        channel.LoadAtBack(new(2, 3, null));
        Assert.Equal([new StockBatch(1, 5, Today), new StockBatch(2, 3, null)], channel.Batches);
        Assert.Throws<InvalidOperationException>(() => channel.LoadAtBack(new(2, 1, null)));
    }

    [Fact]
    public void Planner_reaches_a_product_behind_another_one_bought_in_the_same_order()
    {
        var inventory = new Inventory([new ChannelStock(A(11, 0), [new(1, 1, null), new(2, 5, null)])]);
        var plan = DispensePlanner.Plan(inventory, new Dictionary<int, int> { [2] = 2, [1] = 1 }, Today, _ => false);

        Assert.True(plan.IsComplete);
        Assert.Equal([1, 2, 2], plan.Steps.Select(s => s.ProductId));
        Assert.Equal([0, 1, 2], plan.Steps.Select(s => s.SequenceInChannel));
        Assert.Equal(1, inventory[A(11, 0)].Front!.ProductId); // the real inventory is untouched
    }

    [Fact]
    public void Planner_reports_what_cannot_be_served()
    {
        var inventory = new Inventory([new ChannelStock(A(11, 0), [new(1, 1, null), new(2, 5, null)])]);
        var plan = DispensePlanner.Plan(inventory, new Dictionary<int, int> { [2] = 1 }, Today, _ => false);
        Assert.False(plan.IsComplete);
        Assert.Equal(1, plan.Missing[2]);
        Assert.Empty(plan.Steps);
    }

    [Fact]
    public void Planner_sells_the_oldest_stock_first_and_skips_blocked_channels()
    {
        var older = new ChannelStock(A(13, 0), [new(1, 2, Today.AddDays(1))]);
        var newer = new ChannelStock(A(11, 0), [new(1, 6, Today.AddDays(5))]);
        var blocked = new ChannelStock(A(11, 1), [new(1, 6, Today)]) { IsBlocked = true };
        var plan = DispensePlanner.Plan(new Inventory([newer, older, blocked]), new Dictionary<int, int> { [1] = 3 }, Today, _ => false);

        var perChannel = plan.Steps.GroupBy(s => s.Channel).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(2, perChannel[A(13, 0)]); // both units expiring tomorrow go first
        Assert.Equal(1, perChannel[A(11, 0)]);
        Assert.False(perChannel.ContainsKey(A(11, 1)));
    }

    [Fact]
    public void Heavy_products_go_first_without_breaking_channel_order()
    {
        var light = new ChannelStock(A(11, 0), [new(1, 1, null)]);
        var mixed = new ChannelStock(A(12, 0), [new(3, 1, null), new(2, 1, null)]); // light 3 in front of heavy 2
        var heavyOnly = new ChannelStock(A(14, 0), [new(2, 1, null)]);
        var plan = DispensePlanner.Plan(new Inventory([light, mixed, heavyOnly]),
            new Dictionary<int, int> { [1] = 1, [2] = 2, [3] = 1 }, Today, id => id == 2);

        var order = plan.Steps.Select(s => (s.ProductId, s.Channel.Tray)).ToList();
        Assert.Equal((2, 14), order[0]);                       // heavy and reachable: first
        Assert.True(order.IndexOf((3, 12)) < order.IndexOf((2, 12))); // physical order kept in tray 12
    }
}
