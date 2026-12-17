using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Domain.Catalog;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;

namespace Vending.Application.Dispensing;

public sealed class DispenseOrchestratorOptions
{
    /// <summary>Requests open at the same time (the JSD queue holds 20). Several units share one elevator trip.</summary>
    public int MaxConcurrentDispenses { get; init; } = 10;

    /// <summary>Re-planning rounds after failures (each round may use other channels).</summary>
    public int MaxRounds { get; init; } = 3;

    /// <summary>False: a failed channel is only skipped for the rest of the sale, not taken out of service.</summary>
    public bool BlockChannelAfterFailure { get; init; } = true;
}

/// <summary>How a product must be dispensed.</summary>
public sealed record ProductDispenseInfo(bool HeavyOrFragile, DispenseSettings? Settings = null, string? Name = null);

public sealed record DispenseAttempt(Guid Id, int ProductId, ChannelAddress Channel, DispenseResult? Result, bool LeftChannel)
{
    /// <summary>Not sent because the unit in front of it in the same channel failed.</summary>
    public bool Skipped => Result is null;
}

public sealed class DispenseReport
{
    internal DispenseReport(IReadOnlyDictionary<int, int> requested, IReadOnlyList<DispenseAttempt> attempts)
    {
        Requested = requested;
        Attempts = attempts;
        Delivered = attempts.Where(a => a.Result?.Outcome == DispenseOutcome.Delivered || IsUnknownButFell(a))
            .GroupBy(a => a.ProductId).ToDictionary(g => g.Key, g => g.Count());
    }

    public IReadOnlyDictionary<int, int> Requested { get; }
    public IReadOnlyList<DispenseAttempt> Attempts { get; }

    /// <summary>Units the customer received, per product.</summary>
    public IReadOnlyDictionary<int, int> Delivered { get; }

    /// <summary>Units requested but not received, per product (refunded / not captured).</summary>
    public IReadOnlyDictionary<int, int> NotDelivered => Requested
        .Select(kv => (kv.Key, Missing: kv.Value - Delivered.GetValueOrDefault(kv.Key)))
        .Where(x => x.Missing > 0).ToDictionary(x => x.Key, x => x.Missing);

    public bool IsComplete => NotDelivered.Count == 0;

    /// <summary>Attempts that ended without a clear status: raise an alert to the backoffice.</summary>
    public IEnumerable<DispenseAttempt> NeedsAttention => Attempts.Where(a => a.Result?.Outcome == DispenseOutcome.Unknown);

    /// <summary>The unit left its channel but we lost the final status: it went to the customer side, count it.</summary>
    private static bool IsUnknownButFell(DispenseAttempt a) => a.Result?.Outcome == DispenseOutcome.Unknown && a.LeftChannel;
}

/// <summary>
/// Dispenses a sale: plans channels, sends requests (several at once, physical order kept within a channel,
/// heavy first), decrements stock as units leave their channel, takes failing channels out of service and
/// re-plans what is missing on other channels. Units with an unknown fate are never retried (no double dispense).
/// </summary>
public sealed partial class DispenseOrchestrator(IDispenser dispenser, DispenseOrchestratorOptions? options = null,
    ILogger<DispenseOrchestrator>? logger = null)
{
    private readonly DispenseOrchestratorOptions _options = options ?? new DispenseOrchestratorOptions();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<DispenseReport> RunAsync(
        Inventory inventory,
        IReadOnlyDictionary<int, int> requested,
        Func<int, ProductDispenseInfo> productInfo,
        DateOnly today,
        IDispenseJournal? journal = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(productInfo);
        journal ??= NullDispenseJournal.Instance;

        var attempts = new List<DispenseAttempt>();
        var remaining = requested.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        var skipped = new SaleSkips();

        try
        {
        for (var round = 1; round <= _options.MaxRounds && remaining.Count > 0; round++)
        {
            var plan = DispensePlanner.Plan(inventory, remaining, today, id => productInfo(id).HeavyOrFragile);
            if (plan.Steps.Count == 0) break;
            LogRound(round, plan.Steps.Count);

            var results = await RunRoundAsync(inventory, plan, productInfo, journal, skipped, cancellationToken).ConfigureAwait(false);
            attempts.AddRange(results);

            foreach (var a in results.Where(Settled))
            {
                remaining[a.ProductId]--;
                if (remaining[a.ProductId] == 0) remaining.Remove(a.ProductId);
            }
        }
        }
        finally
        {
            // Channels only skipped for this sale go back on sale.
            lock (skipped)
                foreach (var address in skipped.ForThisSale.Except(skipped.ForGood))
                    inventory[address].IsBlocked = false;
        }

        return new DispenseReport(requested, attempts);

        // Delivered, or unknown (never retried): no longer to be dispensed.
        static bool Settled(DispenseAttempt a) => a.Result?.Outcome is DispenseOutcome.Delivered or DispenseOutcome.Unknown;
    }

    private async Task<List<DispenseAttempt>> RunRoundAsync(Inventory inventory, DispensePlan plan,
        Func<int, ProductDispenseInfo> productInfo, IDispenseJournal journal, SaleSkips skipped, CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(_options.MaxConcurrentDispenses);
        var stockLock = new object();
        // Completes true when the unit left its channel (the next one may go), false when it failed (skip the rest).
        var channelGates = new Dictionary<ChannelAddress, Task<bool>>();
        var running = new List<Task<DispenseAttempt>>();

        try
        {
            foreach (var step in plan.Steps)
            {
                var previous = channelGates.GetValueOrDefault(step.Channel);
                var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                channelGates[step.Channel] = gate.Task;

                await slots.WaitAsync(ct).ConfigureAwait(false); // taken in plan order, so requests go out heavy-first
                running.Add(RunStepAsync(step, previous, gate));
            }
        }
        catch (OperationCanceledException)
        {
            // Stop launching; still wait below for what is already running before the semaphore goes away.
        }

        var done = await Task.WhenAll(running).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return [.. done];

        async Task<DispenseAttempt> RunStepAsync(DispenseStep step, Task<bool>? previous, TaskCompletionSource<bool> gate)
        {
            var id = Guid.NewGuid();
            try
            {
                if (previous is not null && !await previous.ConfigureAwait(false))
                {
                    gate.TrySetResult(false);
                    return new DispenseAttempt(id, step.ProductId, step.Channel, null, false);
                }

                var info = productInfo(step.ProductId);
                var observer = new StepObserver(id, journal, () =>
                {
                    lock (stockLock) TakeFront(inventory, step.Channel, step.ProductId, info.Name);
                    gate.TrySetResult(true);
                });

                journal.AttemptStarted(id, step.ProductId, step.Channel);
                var request = new DispenseRequest(step.Channel, info.HeavyOrFragile, info.Settings?.Speed, info.Settings?.PostDispenseTenths);
                var result = await dispenser.DispenseAsync(request, observer, ct).ConfigureAwait(false);
                // Set not to block channels: the failure is recorded, the channel stays on sale.
                if (!_options.BlockChannelAfterFailure && result.ChannelUnusable && !result.ChannelMissing)
                    result = result with { ChannelUnusable = false };
                journal.AttemptFinished(id, result);

                if (result.Outcome == DispenseOutcome.Delivered && !observer.HasLeft)
                    observer.LeftChannel(); // some paths jump straight to "collected"

                if (!observer.HasLeft)
                {
                    // Not dispensed, or unknown before the unit moved: out of service (until a refill or reset), or
                    // at least out of this sale's way (the next rounds use other channels).
                    var forGood = result.ChannelUnusable || result.Outcome == DispenseOutcome.Unknown;
                    lock (skipped)
                    {
                        (forGood ? skipped.ForGood : skipped.ForThisSale).Add(step.Channel);
                        lock (stockLock) inventory[step.Channel].IsBlocked = true;
                    }
                    LogNotDispensed(step.ProductId, step.Channel, result.Detail);
                    gate.TrySetResult(false);
                }
                return new DispenseAttempt(id, step.ProductId, step.Channel, result, observer.HasLeft);
            }
            catch
            {
                gate.TrySetResult(false);
                throw;
            }
            finally
            {
                slots.Release();
            }
        }
    }

    private void TakeFront(Inventory inventory, ChannelAddress address, int expectedProduct, string? name)
    {
        var channel = inventory[address];
        var channelBefore = UnitsOf(channel, expectedProduct);
        var totalBefore = inventory.Channels.Sum(c => UnitsOf(c, expectedProduct));
        if (channel.Front is null)
        {
            LogStockMismatch(channel.Address, expectedProduct, null);
            return;
        }
        var taken = channel.RemoveFront();
        if (taken.ProductId != expectedProduct) LogStockMismatch(channel.Address, expectedProduct, taken.ProductId);
        var channelAfter = UnitsOf(channel, expectedProduct);
        var totalAfter = inventory.Channels.Sum(c => UnitsOf(c, expectedProduct));
        LogStock(name ?? "?", expectedProduct, address, channelBefore, channelAfter, totalBefore, totalAfter);
    }

    private static int UnitsOf(ChannelStock channel, int productId) =>
        channel.Batches.Where(b => b.ProductId == productId).Sum(b => b.Quantity);

    private sealed class StepObserver(Guid id, IDispenseJournal journal, Action onLeft) : IDispenseObserver
    {
        private int _left;
        public bool HasLeft => Volatile.Read(ref _left) == 1;
        public void TokenAssigned(string token) => journal.TokenAssigned(id, token);

        public void LeftChannel()
        {
            if (Interlocked.Exchange(ref _left, 1) == 1) return;
            journal.LeftChannel(id);
            onLeft();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Dispense round {Round}: {Count} unit(s)")]
    private partial void LogRound(int round, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dispensed {Product} (#{ProductId}) from {Channel}: channel {ChannelBefore} → {ChannelAfter}, all machines {TotalBefore} → {TotalAfter}")]
    private partial void LogStock(string product, int productId, ChannelAddress channel, int channelBefore, int channelAfter, int totalBefore, int totalAfter);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Product {ProductId} not dispensed from {Channel}: {Detail}")]
    private partial void LogNotDispensed(int productId, ChannelAddress channel, string detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Stock mismatch on {Channel}: expected product {Expected}, front was {Actual}")]
    private partial void LogStockMismatch(ChannelAddress channel, int expected, int? actual);

    /// <summary>Channels that failed during one sale.</summary>
    private sealed class SaleSkips
    {
        public HashSet<ChannelAddress> ForGood { get; } = [];
        public HashSet<ChannelAddress> ForThisSale { get; } = [];
    }
}
