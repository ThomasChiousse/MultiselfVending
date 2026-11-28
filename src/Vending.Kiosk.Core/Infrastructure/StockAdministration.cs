using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Persistence;

namespace Vending.Kiosk.Core.Infrastructure;

/// <summary>
/// What the manager screen does to stock: every change goes to the database (with a stock movement), then the
/// in-memory stock is reloaded so the catalogue reflects it at once.
/// </summary>
public sealed class StockAdministration(InventoryStore store, IDispenser dispenser, KioskContext context)
{
    public async Task LoadAtBackAsync(ChannelAddress channel, int productId, int quantity, DateOnly? expiresOn)
    {
        await store.LoadAtBackAsync(channel, new StockBatch(productId, quantity, expiresOn)).ConfigureAwait(false);
        context.Log?.StockLoaded(channel, productId, quantity, expiresOn);
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task SetQuantityAsync(ChannelAddress channel, int batchIndex, int quantity)
    {
        await store.SetBatchQuantityAsync(channel, batchIndex, quantity).ConfigureAwait(false);
        context.Log?.StockQuantity(channel, batchIndex, quantity);
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task SetExpiryAsync(ChannelAddress channel, int batchIndex, DateOnly? expiresOn)
    {
        await store.SetBatchExpiryAsync(channel, batchIndex, expiresOn).ConfigureAwait(false);
        context.Log?.StockExpiry(channel, batchIndex, expiresOn);
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task RemoveBatchAsync(ChannelAddress channel, int batchIndex)
    {
        await store.RemoveBatchAsync(channel, batchIndex).ConfigureAwait(false);
        context.Log?.StockRemoved(channel, batchIndex);
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task ClearAsync(ChannelAddress channel)
    {
        await store.ClearAsync(channel).ConfigureAwait(false);
        context.Log?.StockCleared(channel);
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task SetBlockedAsync(ChannelAddress channel, bool blocked)
    {
        await store.SetBlockedAsync(channel, blocked).ConfigureAwait(false);
        context.Log?.ChannelBlocked(channel, blocked);
        await ReloadAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Dispenses the front unit (test, or ejection of an expired unit). Recorded as an ejection, never as a sale.
    /// Note: the machine refuses to dispense while its door is open.
    /// </summary>
    public async Task<DispenseResult> DispenseOneAsync(ChannelAddress channel, CancellationToken cancellationToken = default)
    {
        var product = context.Inventory.Channels.FirstOrDefault(c => c.Address == channel)?.Front?.ProductId;
        var info = product is { } id ? context.DispenseInfo(id) : new Application.Dispensing.ProductDispenseInfo(false);
        var observer = new LeftObserver();
        var result = await dispenser.DispenseAsync(
            new DispenseRequest(channel, info.HeavyOrFragile, info.Settings?.Speed, info.Settings?.PostDispenseTenths),
            observer, cancellationToken).ConfigureAwait(false);
        if (observer.Left || result.Outcome == DispenseOutcome.Delivered)
            await store.RecordEjectionAsync(channel, CancellationToken.None).ConfigureAwait(false);
        context.Log?.TestDispense(channel, result.Outcome, result.Detail);
        await ReloadAsync().ConfigureAwait(false);
        return result;
    }

    public async Task ReloadAsync() => context.Inventory = await store.LoadAsync().ConfigureAwait(false);

    private sealed class LeftObserver : IDispenseObserver
    {
        public bool Left { get; private set; }
        public void TokenAssigned(string token) { }
        public void LeftChannel() => Left = true;
    }
}
