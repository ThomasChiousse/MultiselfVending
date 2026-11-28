namespace Vending.Domain.Stock;

/// <summary>A run of identical units loaded together (same product, same expiry date).</summary>
public sealed record StockBatch(int ProductId, int Quantity, DateOnly? ExpiresOn)
{
    public bool IsExpired(DateOnly today) => ExpiresOn is { } e && e < today;
}

/// <summary>
/// What is physically in one channel, front (next to fall) first.
/// A channel may hold several products one behind the other: only the front unit can be sold,
/// and an expired front unit blocks everything behind it until it is ejected from the backoffice.
/// </summary>
public sealed class ChannelStock
{
    private readonly List<StockBatch> _batches;

    public ChannelStock(ChannelAddress address, IEnumerable<StockBatch>? batches = null, int? capacity = null)
    {
        Address = address;
        Capacity = capacity;
        _batches = (batches ?? []).Where(b => b.Quantity > 0).ToList();
        if (Capacity is { } c && TotalUnits > c)
            throw new ArgumentException($"Channel {address} holds {TotalUnits} units but its capacity is {c}.", nameof(batches));
    }

    public ChannelAddress Address { get; }
    public int? Capacity { get; }

    /// <summary>Out of service (fault, failed dispense...). Set by the dispense orchestrator, cleared by a refill or reset.</summary>
    public bool IsBlocked { get; set; }

    public IReadOnlyList<StockBatch> Batches => _batches;
    public int TotalUnits => _batches.Sum(b => b.Quantity);
    public StockBatch? Front => _batches.Count > 0 ? _batches[0] : null;

    /// <summary>True when the next unit to fall is past its expiry date (needs a backoffice ejection).</summary>
    public bool IsFrontExpired(DateOnly today) => Front?.IsExpired(today) == true;

    /// <summary>Product sellable right now from this channel, or null.</summary>
    public int? SellableProduct(DateOnly today) =>
        IsBlocked || Front is null || Front.IsExpired(today) ? null : Front.ProductId;

    /// <summary>
    /// How many units of <paramref name="productId"/> can be sold in a row from the front,
    /// stopping at the first other product or expired unit.
    /// </summary>
    public int SellableQuantity(int productId, DateOnly today)
    {
        if (IsBlocked) return 0;
        var count = 0;
        foreach (var b in _batches)
        {
            if (b.ProductId != productId || b.IsExpired(today)) break;
            count += b.Quantity;
        }
        return count;
    }

    /// <summary>Operator refill: new units go behind what is already there.</summary>
    public void LoadAtBack(StockBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Quantity <= 0) throw new ArgumentOutOfRangeException(nameof(batch), "Quantity must be positive.");
        if (Capacity is { } c && TotalUnits + batch.Quantity > c)
            throw new InvalidOperationException($"Channel {Address} would exceed its capacity of {c}.");
        if (_batches.Count > 0 && _batches[^1] is var last && last.ProductId == batch.ProductId && last.ExpiresOn == batch.ExpiresOn)
            _batches[^1] = last with { Quantity = last.Quantity + batch.Quantity };
        else
            _batches.Add(batch);
    }

    /// <summary>One unit left the channel (sale or ejection). Returns what it was.</summary>
    public StockBatch RemoveFront()
    {
        var front = Front ?? throw new InvalidOperationException($"Channel {Address} is empty.");
        if (front.Quantity == 1) _batches.RemoveAt(0);
        else _batches[0] = front with { Quantity = front.Quantity - 1 };
        return front with { Quantity = 1 };
    }

    /// <summary>Replace the whole content (operator re-did the channel). Also clears <see cref="IsBlocked"/>.</summary>
    public void Reset(IEnumerable<StockBatch> batches)
    {
        _batches.Clear();
        _batches.AddRange(batches.Where(b => b.Quantity > 0));
        IsBlocked = false;
    }

    public ChannelStock Clone() => new(Address, _batches, Capacity) { IsBlocked = IsBlocked };
}
