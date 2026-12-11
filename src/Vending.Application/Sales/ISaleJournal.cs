using Vending.Application.Dispensing;
using Vending.Domain.Sales;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Sales;

public enum PaymentMethod { Card, Cash, Account }

/// <summary>
/// A logged-in customer paying part of the sale (<see cref="BalancePart"/>) with their balance, the rest by card
/// or cash. If some units do not fall, the card / cash part is refunded first: the balance pays at most
/// what was delivered.
/// </summary>
public sealed record SaleCustomer(int CustomerId, decimal BalancePart = 0)
{
    /// <summary>Balance part actually used for <paramref name="total"/> (never more than the total).</summary>
    public decimal PartOf(decimal total) => Math.Clamp(BalancePart, 0, total);

    /// <summary>What the balance pays once <paramref name="charge"/> (value delivered) is known.</summary>
    public decimal BalanceCharge(decimal total, decimal charge) => Math.Min(PartOf(total), charge);
}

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

    /// <summary>The sale is made by a logged-in customer who pays <paramref name="balancePart"/> with their balance.</summary>
    void Customer(Guid saleId, int customerId, decimal balancePart) { }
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
