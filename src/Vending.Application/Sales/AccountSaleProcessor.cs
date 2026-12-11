using Vending.Application.Dispensing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Sales;

public enum AccountSaleStatus { NotAvailable, Completed }

public sealed record AccountSaleResult(
    AccountSaleStatus Status,
    /// <summary>What the balance must pay: the value of what was delivered.</summary>
    decimal Charged,
    decimal Refunded,
    DispenseReport? Dispense,
    Guid? SaleId = null,
    IReadOnlyDictionary<int, int>? Missing = null);

/// <summary>
/// Sale paid entirely with the customer's balance: availability check → dispense → the caller debits
/// <see cref="AccountSaleResult.Charged"/> (only what was delivered).
/// </summary>
public sealed class AccountSaleProcessor(DispenseOrchestrator orchestrator)
{
    public async Task<AccountSaleResult> RunAsync(
        Cart cart,
        Inventory inventory,
        Func<int, ProductDispenseInfo> productInfo,
        DateOnly today,
        SaleCustomer customer,
        ISaleJournal? journal = null,
        ISaleProgress? progress = null)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(productInfo);
        ArgumentNullException.ThrowIfNull(customer);
        if (cart.IsEmpty) throw new InvalidOperationException("Cart is empty.");
        var total = cart.TotalInclVat;
        if (customer.PartOf(total) < total) throw new InvalidOperationException("The balance does not cover the cart.");

        var requested = cart.RequestedUnits();
        var check = DispensePlanner.Plan(inventory, requested, today, id => productInfo(id).HeavyOrFragile);
        if (!check.IsComplete) return new AccountSaleResult(AccountSaleStatus.NotAvailable, 0, 0, null, null, check.Missing);

        journal ??= NullSaleJournal.Instance;
        var saleId = journal.Start(cart, PaymentMethod.Account);
        journal.Customer(saleId, customer.CustomerId, total);
        journal.Authorized(saleId, new CardAuthorization(PaymentOutcome.Approved, total, "ACCOUNT"));
        progress?.Stage(SaleStage.Dispensing);
        var report = await orchestrator.RunAsync(inventory, requested, productInfo, today,
            new ProgressJournal(journal.Dispensing(saleId), progress), CancellationToken.None).ConfigureAwait(false);

        progress?.Stage(SaleStage.Completing);
        var refund = UnitShares.RefundFor(cart.Lines, report.NotDelivered);
        journal.Finished(saleId, SaleStatus.Completed, 0, refund, null); // the balance part is recorded by the debit
        progress?.Stage(SaleStage.Done);
        return new AccountSaleResult(AccountSaleStatus.Completed, total - refund, refund, report, saleId);
    }
}
