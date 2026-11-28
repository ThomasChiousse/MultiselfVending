namespace Vending.Hardware.Abstractions.Payment;

public enum PaymentOutcome
{
    Approved,
    Declined,
    Cancelled,
    Error,
    /// <summary>No answer from the terminal in time: the result is unknown, never treat as declined without checking.</summary>
    NoResponse,
}

public sealed record TerminalStatus(bool IsReady, string? Detail = null);

/// <summary>Result of a pre-authorisation. <see cref="Reference"/> is what the terminal needs to complete it later.</summary>
public sealed record CardAuthorization(PaymentOutcome Outcome, decimal Amount, string? Reference = null, string? Message = null)
{
    public bool IsApproved => Outcome == PaymentOutcome.Approved;
}

public sealed record CardCompletion(
    PaymentOutcome Outcome,
    decimal Amount,
    string? TransactionId = null,
    string? CustomerReceipt = null,
    string? MerchantReceipt = null,
    string? Message = null)
{
    public bool IsApproved => Outcome == PaymentOutcome.Approved;
}

public sealed record SettlementResult(bool IsAccepted, string? Message = null);

/// <summary>
/// A card terminal used in "pre-authorise, dispense, then complete with the real amount" mode.
/// Implementations: Ingenico (vendor DLL over RS232), PAX IM30 (MPAv6 bridge over TCP), simulator.
/// </summary>
public interface IPaymentTerminal
{
    string Name { get; }

    Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks the customer to present a card and reserves <paramref name="amount"/> (euros, incl. VAT).</summary>
    Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Debits <paramref name="finalAmount"/> (≤ authorised amount) once dispensing is over.
    /// 0 releases the authorisation: nothing is debited.
    /// </summary>
    Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default);

    /// <summary>Télécollecte: sends the day's transactions to the bank.</summary>
    Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default);
}
