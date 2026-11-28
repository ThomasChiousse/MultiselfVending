using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Persistence;

namespace Vending.Kiosk.Core.Infrastructure;

/// <summary>
/// What the manager screen does to stock: every change goes to the database (with a stock movement), then the
/// in-memory stock is reloaded so the catalogue reflects it at once.
/// </summary>
/// <summary>Channels of one tray before and after detection (numbers as shown: 1–10).</summary>
public sealed record TrayLayoutChange(int Machine, int Tray, IReadOnlyList<int> Before, IReadOnlyList<int> After);

/// <summary>A channel no longer plugged, with what our stock says it held (removed from stock when applied).</summary>
public sealed record RemovedChannel(ChannelAddress Address, IReadOnlyList<StockBatch> Content);

public sealed record LayoutDiff(
    IReadOnlyList<ChannelAddress> Added,
    IReadOnlyList<RemovedChannel> Removed,
    IReadOnlyList<TrayLayoutChange> Trays,
    IReadOnlyList<(int Machine, string Reason)> Failed)
{
    public bool HasChanges => Added.Count > 0 || Removed.Count > 0;
}

public sealed class StockAdministration(InventoryStore store, IDispenser dispenser, KioskContext context,
    Hardware.Abstractions.Machines.IChannelDetector? detector = null)
{
    public bool CanDetectChannels => detector is not null;

    /// <summary>
    /// Scans the machines and compares with the channels we know. Machines that could not be scanned are reported
    /// in <see cref="LayoutDiff.Failed"/> and left untouched.
    /// </summary>
    public async Task<LayoutDiff> DetectLayoutAsync(IReadOnlyList<int> machines, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (detector is null) throw new InvalidOperationException("No channel detector.");
        var added = new List<ChannelAddress>();
        var removed = new List<RemovedChannel>();
        var trays = new List<TrayLayoutChange>();
        var failed = new List<(int, string)>();

        for (var i = 0; i < machines.Count; i++)
        {
            var machine = machines[i];
            var slice = new Progress<double>(p => progress?.Report((i + p) / machines.Count));
            IReadOnlySet<ChannelAddress> found;
            try
            {
                found = await detector.DetectAsync(machine, slice, cancellationToken).ConfigureAwait(false);
            }
            catch (Hardware.Abstractions.Machines.ChannelDetectionException ex)
            {
                failed.Add((machine, ex.Message));
                continue;
            }

            var known = context.Inventory.Channels.Where(c => c.Address.Machine == machine).ToDictionary(c => c.Address);
            added.AddRange(found.Where(a => !known.ContainsKey(a)).OrderBy(a => a.Tray).ThenBy(a => a.Channel));
            removed.AddRange(known.Values.Where(c => !found.Contains(c.Address)).OrderBy(c => c.Address.Tray).ThenBy(c => c.Address.Channel)
                .Select(c => new RemovedChannel(c.Address, c.Batches.ToList())));

            for (var tray = 18; tray >= 11; tray--)
            {
                var before = known.Keys.Where(a => a.Tray == tray).Select(a => a.Channel + 1).Order().ToList();
                var after = found.Where(a => a.Tray == tray).Select(a => a.Channel + 1).Order().ToList();
                if (!before.SequenceEqual(after)) trays.Add(new TrayLayoutChange(machine, tray, before, after));
            }
        }
        progress?.Report(1);
        return new LayoutDiff(added, removed, trays, failed);
    }

    /// <summary>Applies a detected layout: new channels start empty, unplugged channels lose their stock.</summary>
    public async Task ApplyLayoutAsync(LayoutDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        await store.ApplyLayoutAsync(diff.Added, diff.Removed.Select(r => r.Address)).ConfigureAwait(false);
        foreach (var t in diff.Trays) context.Log?.TrayLayoutChanged(t.Machine, t.Tray, string.Join(" ", t.Before), string.Join(" ", t.After));
        await ReloadAsync().ConfigureAwait(false);
    }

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
