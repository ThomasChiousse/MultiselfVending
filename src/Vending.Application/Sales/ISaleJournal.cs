using Vending.Application.Dispensing;
using Vending.Domain.Sales;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Sales;

public enum PaymentMethod { Card, Cash, Account }

public enum SaleStatus
{
    /// <summary>Cart frozen, payment not obtained yet. Nothing reserved.</summary>
    Started,
    /// <summary>Money reserved (card pre-auth / cash inserted / balance held): dispensing may be in progress.</summary>
    Authorized,
    Completed,
    /// <summary>Payment refused, cancelled or unavailable: nothing dispensed, nothing charged.</summary>
    Abandoned,
    /// <summary>Dispensed but the final capture failed: needs a retry or a backoffice action.</summary>
    CaptureFailed,
    /// <summary>Finished on restart after a crash, from what the journal recorded.</summary>
    Recovered,
}

/// <summary>
/// Durable record of a sale as it progresses. Each call is persisted before returning, so after a crash
/// <see cref="SaleRecovery"/> knows what was reserved and what was dispensed.
/// </summary>
public interface ISaleJournal
{
    /// <summary>Records the cart (lines and per-unit shares) and returns the sale id.</summary>
    Guid Start(Cart cart, PaymentMethod method);

    void Authorized(Guid saleId, CardAuthorization authorization);
    void Abandoned(Guid saleId, string reason);

    /// <summary>Journal for the dispense attempts of this sale (also applies stock movements).</summary>
    IDispenseJournal Dispensing(Guid saleId);

    void Finished(Guid saleId, SaleStatus status, decimal charged, decimal refunded, CardCompletion? completion);
}

public sealed class NullSaleJournal : ISaleJournal
{
    public static readonly NullSaleJournal Instance = new();
    public Guid Start(Cart cart, PaymentMethod method) => Guid.NewGuid();
    public void Authorized(Guid saleId, CardAuthorization authorization) { }
    public void Abandoned(Guid saleId, string reason) { }
    public IDispenseJournal Dispensing(Guid saleId) => NullDispenseJournal.Instance;
    public void Finished(Guid saleId, SaleStatus status, decimal charged, decimal refunded, CardCompletion? completion) { }
}
