using System.Collections.Concurrent;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;

namespace Vending.Hardware.Simulators;

public enum SimulatedFault
{
    None,
    /// <summary>Motor jam: nothing falls, channel unusable.</summary>
    Jam,
    /// <summary>Machine says the channel is empty although our stock says otherwise.</summary>
    SoldOut,
    /// <summary>The unit falls, then the status is lost (like a JSD reset mid-dispense).</summary>
    LoseStatus,
}

public sealed class SimulatedDispenserOptions
{
    public TimeSpan FallDuration { get; set; } = TimeSpan.FromSeconds(1.5);
    /// <summary>Null = units wait in the hatch until <see cref="SimulatedDispenser.CollectAll"/>.</summary>
    public TimeSpan? AutoCollectAfter { get; set; } = TimeSpan.FromSeconds(4);
    public TimeSpan CollectionTimeout { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>JSD + ES-Plus stand-in. Faults can be set per channel from the simulator panel.</summary>
public sealed class SimulatedDispenser(SimulatedDispenserOptions? options = null) : IDispenser
{
    private readonly ConcurrentDictionary<ChannelAddress, SimulatedFault> _faults = new();
    private readonly ConcurrentDictionary<Guid, (ChannelAddress Channel, TaskCompletionSource Collected)> _hatch = new();

    public SimulatedDispenserOptions Options { get; } = options ?? new SimulatedDispenserOptions();

    /// <summary>Raised when units arrive in or leave the hatch; argument = units waiting.</summary>
    public event EventHandler<int>? HatchChanged;

    public int UnitsInHatch => _hatch.Count;

    public void SetFault(ChannelAddress channel, SimulatedFault fault)
    {
        if (fault == SimulatedFault.None) _faults.TryRemove(channel, out _);
        else _faults[channel] = fault;
    }

    public SimulatedFault FaultOf(ChannelAddress channel) => _faults.GetValueOrDefault(channel);

    /// <summary>The customer takes everything out of the hatch.</summary>
    public void CollectAll()
    {
        foreach (var key in _hatch.Keys)
            if (_hatch.TryRemove(key, out var unit)) unit.Collected.TrySetResult();
        HatchChanged?.Invoke(this, 0);
    }

    public async Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observer);
        observer.TokenAssigned("SIM" + Random.Shared.Next(10, 99));
        await Task.Delay(Options.FallDuration, cancellationToken).ConfigureAwait(false);

        switch (FaultOf(request.Channel))
        {
            case SimulatedFault.Jam:
                return new DispenseResult(DispenseOutcome.NotDispensed, true, "Failed (MotorConsumptionError) [simulated]");
            case SimulatedFault.SoldOut:
                return new DispenseResult(DispenseOutcome.NotDispensed, true, "NotPerformed (SoldOut) [simulated]");
            case SimulatedFault.LoseStatus:
                observer.LeftChannel();
                return new DispenseResult(DispenseOutcome.Unknown, false, "No final status [simulated]");
        }

        observer.LeftChannel();
        var id = Guid.NewGuid();
        var collected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _hatch[id] = (request.Channel, collected);
        HatchChanged?.Invoke(this, _hatch.Count);

        var waits = new List<Task> { collected.Task, Task.Delay(Options.CollectionTimeout, cancellationToken) };
        if (Options.AutoCollectAfter is { } auto) waits.Add(Task.Delay(auto, cancellationToken));
        var first = await Task.WhenAny(waits).ConfigureAwait(false);
        var timedOut = first == waits[1];
        if (_hatch.TryRemove(id, out _)) HatchChanged?.Invoke(this, _hatch.Count);

        return new DispenseResult(DispenseOutcome.Delivered, false, timedOut ? "Dispensed but not collected in time [simulated]" : "Collected [simulated]");
    }
}
