using Microsoft.EntityFrameworkCore;
using Vending.Domain.Stock;
using Vending.Persistence.Entities;

namespace Vending.Persistence;

/// <summary>Channels and their ordered batches ↔ <see cref="Inventory"/>. Every change is also written to StockMovements.</summary>
public sealed class InventoryStore(IDbContextFactory<VendingDbContext> contexts, TimeProvider clock)
{
    public async Task<Inventory> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var channels = await db.Channels.AsNoTracking().Include(c => c.Batches).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new Inventory(channels.Select(c => new ChannelStock(
            new ChannelAddress(c.Machine, c.Tray, c.Channel),
            c.Batches.OrderBy(b => b.Position).Select(b => new StockBatch(b.ProductId, b.Quantity, b.ExpiresOn)),
            c.Capacity) { IsBlocked = c.IsBlocked }));
    }

    /// <summary>Operator refill: units go behind what is already in the channel. Clears the blocked flag.</summary>
    public async Task LoadAtBackAsync(ChannelAddress address, StockBatch batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var channel = await GetOrCreateAsync(db, address, cancellationToken).ConfigureAwait(false);
        var next = channel.Batches.Count == 0 ? 0 : channel.Batches.Max(b => b.Position) + 1;
        channel.Batches.Add(new StockBatchEntity { Position = next, ProductId = batch.ProductId, Quantity = batch.Quantity, ExpiresOn = batch.ExpiresOn });
        channel.IsBlocked = false;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.StockMovements.Add(new StockMovementEntity
        {
            At = clock.GetUtcNow(), ChannelId = channel.Id, ProductId = batch.ProductId, Delta = batch.Quantity, Reason = StockMovementReason.Refill,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<ChannelEntity> GetOrCreateAsync(VendingDbContext db, ChannelAddress a, CancellationToken ct)
    {
        var channel = await db.Channels.Include(c => c.Batches)
            .FirstOrDefaultAsync(c => c.Machine == a.Machine && c.Tray == a.Tray && c.Channel == a.Channel, ct).ConfigureAwait(false);
        if (channel is not null) return channel;
        channel = new ChannelEntity { Machine = a.Machine, Tray = a.Tray, Channel = a.Channel };
        db.Channels.Add(channel);
        return channel;
    }

    internal static ChannelEntity GetOrCreate(VendingDbContext db, ChannelAddress a)
    {
        var channel = db.Channels.Include(c => c.Batches)
            .FirstOrDefault(c => c.Machine == a.Machine && c.Tray == a.Tray && c.Channel == a.Channel);
        if (channel is not null) return channel;
        channel = new ChannelEntity { Machine = a.Machine, Tray = a.Tray, Channel = a.Channel };
        db.Channels.Add(channel);
        return channel;
    }

    /// <summary>Removes one unit from the front batch, inside the caller's context. Returns the product removed, or null if empty.</summary>
    internal static int? TakeFront(ChannelEntity channel)
    {
        var front = channel.Batches.OrderBy(b => b.Position).FirstOrDefault();
        if (front is null) return null;
        front.Quantity--;
        if (front.Quantity == 0) channel.Batches.Remove(front);
        return front.ProductId;
    }
}
