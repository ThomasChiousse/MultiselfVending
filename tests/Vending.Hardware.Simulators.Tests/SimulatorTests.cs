using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Simulators.Tests;

public class SimulatorTests
{
    private sealed class Observer : IDispenseObserver
    {
        public bool Left { get; private set; }
        public void TokenAssigned(string token) { }
        public void LeftChannel() => Left = true;
    }

    private static readonly ChannelAddress Ch = new(0, 11, 0);

    private static SimulatedDispenser Fast(TimeSpan? auto = null) => new(new SimulatedDispenserOptions
    {
        FallDuration = TimeSpan.FromMilliseconds(5), AutoCollectAfter = auto, CollectionTimeout = TimeSpan.FromSeconds(5),
    });

    [Fact]
    public async Task Unit_waits_in_the_hatch_until_collected()
    {
        var sim = Fast();
        var obs = new Observer();
        var task = sim.DispenseAsync(new DispenseRequest(Ch, false), obs);
        while (sim.UnitsInHatch == 0) await Task.Delay(5);
        Assert.False(task.IsCompleted);
        Assert.True(obs.Left);
        sim.CollectAll();
        Assert.Equal(DispenseOutcome.Delivered, (await task).Outcome);
    }

    [Theory]
    [InlineData(SimulatedFault.Jam, DispenseOutcome.NotDispensed, false)]
    [InlineData(SimulatedFault.SoldOut, DispenseOutcome.NotDispensed, false)]
    [InlineData(SimulatedFault.LoseStatus, DispenseOutcome.Unknown, true)]
    public async Task Faults(SimulatedFault fault, DispenseOutcome expected, bool left)
    {
        var sim = Fast(TimeSpan.FromMilliseconds(5));
        sim.SetFault(Ch, fault);
        var obs = new Observer();
        Assert.Equal(expected, (await sim.DispenseAsync(new DispenseRequest(Ch, false), obs)).Outcome);
        Assert.Equal(left, obs.Left);
    }

    [Fact]
    public async Task Terminal_uses_the_chosen_outcome_once()
    {
        var t = new SimulatedPaymentTerminal { CustomerDelay = TimeSpan.Zero, NextAuthorization = PaymentOutcome.Declined };
        Assert.Equal(PaymentOutcome.Declined, (await t.AuthorizeAsync(1m)).Outcome);
        Assert.True((await t.AuthorizeAsync(1m)).IsApproved);
    }

    [Fact]
    public async Task Coin_changer_gives_change_from_its_tubes()
    {
        var c = new SimulatedCoinChanger();
        await c.OpenAsync();
        Assert.False(c.Insert(2m)); // not accepting yet
        c.StartAccepting();
        Assert.True(c.Insert(2m));
        Assert.Equal(0m, c.EstimateShortfall(0.85m));
        Assert.Equal(0.85m, await c.DispenseAsync(0.85m));

        c.SetTubes(0);
        Assert.Equal(1.30m, c.EstimateShortfall(1.30m));
    }
}

public class SimulatedMachinesTests
{
    [Fact]
    public async Task Setpoint_is_clamped_to_plus_2_and_kept_across_restarts()
    {
        var file = Path.Combine(Path.GetTempPath(), $"sim-machines-{Guid.NewGuid():N}.json");
        try
        {
            var first = new SimulatedMachines([0], file);
            await first.SetTemperatureAsync(0, -3m, coolUnitOn: false);
            Assert.Equal(2m, first.Machines[0].Setpoint);

            var restarted = new SimulatedMachines([0], file);
            Assert.Equal(2m, restarted.Machines[0].Setpoint);
            Assert.False(restarted.Machines[0].CoolUnitOn);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
