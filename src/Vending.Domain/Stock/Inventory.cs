namespace Vending.Domain.Stock;

/// <summary>Every channel of one payment module (up to 4 machines behind one JSD).</summary>
public sealed class Inventory
{
    private readonly Dictionary<ChannelAddress, ChannelStock> _channels;

    public Inventory(IEnumerable<ChannelStock> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        _channels = channels.ToDictionary(c => c.Address);
    }

    public IReadOnlyCollection<ChannelStock> Channels => _channels.Values;

    public ChannelStock this[ChannelAddress address] => _channels[address];

    /// <summary>
    /// Units of a product reachable right now without buying anything else (what the catalogue shows).
    /// Units hidden behind another product are not counted; <see cref="DispensePlanner"/> can still reach
    /// them when the order also contains the products in front.
    /// </summary>
    public int AvailableQuantity(int productId, DateOnly today) =>
        _channels.Values.Sum(c => c.SellableQuantity(productId, today));

    public IEnumerable<ChannelStock> ChannelsNeedingEjection(DateOnly today) =>
        _channels.Values.Where(c => c.IsFrontExpired(today));

    public Inventory Clone() => new(_channels.Values.Select(c => c.Clone()));
}
