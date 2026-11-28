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
        var channels = await db.Channels.AsNoTracking().Include(c => c.Batches).Where(c => c.IsPresent).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new Inventory(channels.Select(c => new ChannelStock(
            new ChannelAddress(c.Machine, c.Tray, c.Channel),
            c.Batches.OrderBy(b => b.Position).Select(b => new StockBatch(b.ProductId, b.Quantity, b.ExpiresOn)))
        { IsBlocked = c.IsBlocked }));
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

    /// <summary>
    /// Applies a detected layout: removed channels lose their stock (logged as ChannelRemoved) and are marked absent;
    /// added channels are created (or brought back) empty.
    /// </summary>
    public async Task ApplyLayoutAsync(IEnumerable<ChannelAddress> added, IEnumerable<ChannelAddress> removed, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        foreach (var address in removed)
        {
            var channel = await GetOrCreateAsync(db, address, cancellationToken).ConfigureAwait(false);
            if (channel.Id == 0) continue;
            foreach (var b in channel.Batches.ToList())
            {
                channel.Batches.Remove(b);
                Log(db, channel, b.ProductId, -b.Quantity, StockMovementReason.ChannelRemoved);
            }
            channel.IsPresent = false;
            channel.IsBlocked = false;
        }
        foreach (var address in added)
        {
            var channel = await GetOrCreateAsync(db, address, cancellationToken).ConfigureAwait(false);
            foreach (var b in channel.Batches.ToList())
            {
                channel.Batches.Remove(b);
                if (channel.Id != 0) Log(db, channel, b.ProductId, -b.Quantity, StockMovementReason.ChannelRemoved);
            }
            channel.IsPresent = true;
            channel.IsBlocked = false;
        }
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---- manager operations: each change is applied in the database and logged as a stock movement ----------

    /// <summary>Removes the batch at <paramref name="index"/> (0 = front).</summary>
    public Task RemoveBatchAsync(ChannelAddress address, int index, CancellationToken cancellationToken = default) =>
        ChangeAsync(address, (db, channel, batches) =>
        {
            var batch = batches[index];
            channel.Batches.Remove(batch);
            Log(db, channel, batch.ProductId, -batch.Quantity, StockMovementReason.Correction);
        }, cancellationToken);

    public Task SetBatchQuantityAsync(ChannelAddress address, int index, int quantity, CancellationToken cancellationToken = default) =>
        ChangeAsync(address, (db, channel, batches) =>
        {
            ArgumentOutOfRangeException.ThrowIfNegative(quantity);
            var batch = batches[index];
            var delta = quantity - batch.Quantity;
            if (delta == 0) return;
            if (quantity == 0) channel.Batches.Remove(batch);
            else batch.Quantity = quantity;
            Log(db, channel, batch.ProductId, delta, StockMovementReason.Correction);
        }, cancellationToken);

    public Task SetBatchExpiryAsync(ChannelAddress address, int index, DateOnly? expiresOn, CancellationToken cancellationToken = default) =>
        ChangeAsync(address, (_, _, batches) => batches[index].ExpiresOn = expiresOn, cancellationToken);

    /// <summary>Empties the channel (operator took everything out).</summary>
    public Task ClearAsync(ChannelAddress address, CancellationToken cancellationToken = default) =>
        ChangeAsync(address, (db, channel, batches) =>
        {
            foreach (var b in batches)
            {
                channel.Batches.Remove(b);
                Log(db, channel, b.ProductId, -b.Quantity, StockMovementReason.Correction);
            }
        }, cancellationToken);

    public Task SetBlockedAsync(ChannelAddress address, bool blocked, CancellationToken cancellationToken = default) =>
        ChangeAsync(address, (_, channel, _) => channel.IsBlocked = blocked, cancellationToken);

    /// <summary>A unit left the channel outside a sale (manager test dispense / ejection of an expired unit).</summary>
    public Task RecordEjectionAsync(ChannelAddress address, CancellationToken cancellationToken = default) =>
        ChangeAsync(address, (db, channel, _) =>
        {
            if (TakeFront(channel) is { } product) Log(db, channel, product, -1, StockMovementReason.Ejection);
        }, cancellationToken);

    private async Task ChangeAsync(ChannelAddress address, Action<VendingDbContext, ChannelEntity, List<StockBatchEntity>> change, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var channel = await GetOrCreateAsync(db, address, ct).ConfigureAwait(false);
        if (channel.Id == 0) await db.SaveChangesAsync(ct).ConfigureAwait(false);
        change(db, channel, channel.Batches.OrderBy(b => b.Position).ToList());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private void Log(VendingDbContext db, ChannelEntity channel, int productId, int delta, StockMovementReason reason) =>
        db.StockMovements.Add(new StockMovementEntity
        {
            At = clock.GetUtcNow(), ChannelId = channel.Id, ProductId = productId, Delta = delta, Reason = reason,
        });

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
