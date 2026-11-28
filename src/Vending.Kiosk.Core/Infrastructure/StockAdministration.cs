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
        foreach (var r in diff.Removed)
        {
            var content = Describe(r.Content);
            context.Log?.ChannelUnplugged(r.Address, content);
        }
        foreach (var a in diff.Added) context.Log?.ChannelPlugged(a);
        foreach (var t in diff.Trays) context.Log?.TrayLayoutChanged(t.Machine, t.Tray, string.Join(" ", t.Before), string.Join(" ", t.After));
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task LoadAtBackAsync(ChannelAddress channel, int productId, int quantity, DateOnly? expiresOn)
    {
        var before = UnitsOf(channel, productId);
        await store.LoadAtBackAsync(channel, new StockBatch(productId, quantity, expiresOn)).ConfigureAwait(false);
        await ReloadAsync().ConfigureAwait(false);
        var name = NameOf(productId);
        var after = UnitsOf(channel, productId);
        context.Log?.StockLoaded(channel, quantity, name, productId, expiresOn, before, after);
    }

    public async Task SetQuantityAsync(ChannelAddress channel, int batchIndex, int quantity)
    {
        var batch = BatchAt(channel, batchIndex);
        var before = batch is null ? 0 : UnitsOf(channel, batch.ProductId);
        await store.SetBatchQuantityAsync(channel, batchIndex, quantity).ConfigureAwait(false);
        await ReloadAsync().ConfigureAwait(false);
        if (batch is null) return;
        var delta = (quantity - batch.Quantity).ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture);
        var name = NameOf(batch.ProductId);
        var after = UnitsOf(channel, batch.ProductId);
        var number = batchIndex + 1;
        context.Log?.StockQuantity(channel, delta, name, batch.ProductId, number, before, after);
    }

    public async Task SetExpiryAsync(ChannelAddress channel, int batchIndex, DateOnly? expiresOn)
    {
        var batch = BatchAt(channel, batchIndex);
        await store.SetBatchExpiryAsync(channel, batchIndex, expiresOn).ConfigureAwait(false);
        await ReloadAsync().ConfigureAwait(false);
        if (batch is null) return;
        var name = NameOf(batch.ProductId);
        context.Log?.StockExpiry(channel, batch.Quantity, name, batch.ProductId, batch.ExpiresOn, expiresOn);
    }

    public async Task RemoveBatchAsync(ChannelAddress channel, int batchIndex)
    {
        var batch = BatchAt(channel, batchIndex);
        var before = batch is null ? 0 : UnitsOf(channel, batch.ProductId);
        await store.RemoveBatchAsync(channel, batchIndex).ConfigureAwait(false);
        await ReloadAsync().ConfigureAwait(false);
        if (batch is null) return;
        var name = NameOf(batch.ProductId);
        var after = UnitsOf(channel, batch.ProductId);
        context.Log?.StockRemoved(channel, batch.Quantity, name, batch.ProductId, before, after);
    }

    public async Task ClearAsync(ChannelAddress channel)
    {
        var content = Describe(Find(channel)?.Batches ?? []);
        await store.ClearAsync(channel).ConfigureAwait(false);
        context.Log?.StockCleared(channel, content);
        await ReloadAsync().ConfigureAwait(false);
    }

    private ChannelStock? Find(ChannelAddress channel) => context.Inventory.Channels.FirstOrDefault(c => c.Address == channel);

    private StockBatch? BatchAt(ChannelAddress channel, int index) =>
        Find(channel)?.Batches is { } b && index >= 0 && index < b.Count ? b[index] : null;

    /// <summary>Units of this product in the channel (all batches).</summary>
    private int UnitsOf(ChannelAddress channel, int productId) =>
        Find(channel)?.Batches.Where(b => b.ProductId == productId).Sum(b => b.Quantity) ?? 0;

    private string NameOf(int productId) => context.Catalog.FindProduct(productId)?.Name.ToString() ?? "?";

    private string Describe(IEnumerable<StockBatch> batches)
    {
        var text = string.Join(", ", batches.Select(b => $"{b.Quantity} × {NameOf(b.ProductId)}"));
        return text.Length == 0 ? "empty" : text;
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
        var product = Find(channel)?.Front?.ProductId;
        var info = product is { } id ? context.DispenseInfo(id) : new Application.Dispensing.ProductDispenseInfo(false);
        var observer = new LeftObserver();
        var result = await dispenser.DispenseAsync(
            new DispenseRequest(channel, info.HeavyOrFragile, info.Settings?.Speed, info.Settings?.PostDispenseTenths),
            observer, cancellationToken).ConfigureAwait(false);
        if (observer.Left || result.Outcome == DispenseOutcome.Delivered)
            await store.RecordEjectionAsync(channel, CancellationToken.None).ConfigureAwait(false);
        var name = product is { } p ? NameOf(p) : "empty channel";
        context.Log?.TestDispense(channel, name, result.Outcome, result.Detail);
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
