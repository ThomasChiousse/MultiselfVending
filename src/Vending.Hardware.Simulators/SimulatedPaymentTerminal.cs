using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Simulators;

/// <summary>Card terminal stand-in. The panel chooses what the next card does.</summary>
public sealed class SimulatedPaymentTerminal : IPaymentTerminal
{
    public string Name => "Simulated terminal";

    /// <summary>Outcome of the next pre-authorisation (reset to Approved after use).</summary>
    public PaymentOutcome NextAuthorization { get; set; } = PaymentOutcome.Approved;
    public bool IsReady { get; set; } = true;
    public TimeSpan CustomerDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Human-readable log of operations, for the panel.</summary>
    public event EventHandler<string>? Operation;

    public Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new TerminalStatus(IsReady, IsReady ? "ready" : "offline"));

    public async Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default)
    {
        Operation?.Invoke(this, $"Pre-authorisation {amount:0.00} € …");
        await Task.Delay(CustomerDelay, cancellationToken).ConfigureAwait(false);
        var outcome = NextAuthorization;
        NextAuthorization = PaymentOutcome.Approved;
        Operation?.Invoke(this, $"Pre-authorisation {amount:0.00} € → {outcome}");
        return new CardAuthorization(outcome, amount, outcome == PaymentOutcome.Approved ? Guid.NewGuid().ToString("N")[..12] : null);
    }

    public async Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        Operation?.Invoke(this, finalAmount == 0 ? "Pre-authorisation released" : $"Captured {finalAmount:0.00} €");
        return new CardCompletion(PaymentOutcome.Approved, finalAmount, "SIM-" + authorization.Reference,
            $"CARTE BANCAIRE\nSIMULATION\nMONTANT {finalAmount:0.00} EUR\n");
    }

    public Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default)
    {
        Operation?.Invoke(this, "Télécollecte");
        return Task.FromResult(new SettlementResult(true, "simulated"));
    }
}
