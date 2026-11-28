namespace Vending.Domain.Stock;

public sealed record DispenseStep(int ProductId, ChannelAddress Channel, bool IsHeavy, int SequenceInChannel);

public sealed record DispensePlan(IReadOnlyList<DispenseStep> Steps, IReadOnlyDictionary<int, int> Missing)
{
    public bool IsComplete => Missing.Count == 0;
}

/// <summary>
/// Decides which channel each requested unit falls from.
/// <list type="bullet">
/// <item>Works on a simulated copy of the inventory, so buying the p1 in front of a p2 makes that p2 reachable in the same order.</item>
/// <item>Prefers the channel whose front unit expires first (sell oldest stock first), then the fullest channel.</item>
/// <item>Order: steps from the same channel keep their physical order; among the next step of each channel, heavy/fragile products go first.</item>
/// </list>
/// </summary>
public static class DispensePlanner
{
    public static DispensePlan Plan(
        Inventory inventory,
        IReadOnlyDictionary<int, int> requestedQuantities,
        DateOnly today,
        Func<int, bool> isHeavy)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(requestedQuantities);
        ArgumentNullException.ThrowIfNull(isHeavy);

        var sim = inventory.Clone();
        var remaining = requestedQuantities.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        var allocated = new List<(int ProductId, ChannelAddress Channel)>();

        // Repeat until a full pass allocates nothing: each pass can expose new fronts.
        bool progress;
        do
        {
            progress = false;
            foreach (var productId in remaining.Keys.Order().ToList())
            {
                while (remaining[productId] > 0)
                {
                    var channel = sim.Channels
                        .Where(c => c.SellableProduct(today) == productId)
                        .OrderBy(c => c.Front!.ExpiresOn ?? DateOnly.MaxValue)
                        .ThenByDescending(c => c.SellableQuantity(productId, today))
                        .ThenBy(c => c.Address.Machine).ThenBy(c => c.Address.Tray).ThenBy(c => c.Address.Channel)
                        .FirstOrDefault();
                    if (channel is null) break;

                    channel.RemoveFront();
                    allocated.Add((productId, channel.Address));
                    remaining[productId]--;
                    progress = true;
                }
            }
        } while (progress && remaining.Values.Any(v => v > 0));

        var steps = Order(allocated, isHeavy);
        var missing = remaining.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        return new DispensePlan(steps, missing);
    }

    private static List<DispenseStep> Order(List<(int ProductId, ChannelAddress Channel)> allocated, Func<int, bool> isHeavy)
    {
        var perChannel = allocated
            .GroupBy(a => a.Channel)
            .ToDictionary(g => g.Key, g => new Queue<(int ProductId, ChannelAddress Channel)>(g));
        var sequence = new Dictionary<ChannelAddress, int>();
        var result = new List<DispenseStep>(allocated.Count);

        while (perChannel.Values.Any(q => q.Count > 0))
        {
            var next = perChannel
                .Where(kv => kv.Value.Count > 0)
                .Select(kv => kv.Value.Peek())
                .OrderByDescending(s => isHeavy(s.ProductId))
                .ThenBy(s => s.Channel.Machine).ThenBy(s => s.Channel.Tray).ThenBy(s => s.Channel.Channel)
                .First();
            perChannel[next.Channel].Dequeue();
            var seq = sequence.GetValueOrDefault(next.Channel);
            sequence[next.Channel] = seq + 1;
            result.Add(new DispenseStep(next.ProductId, next.Channel, isHeavy(next.ProductId), seq));
        }
        return result;
    }
}
