using Vending.Application.Dispensing;
using Vending.Application.Payments;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Cash;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Sales;

public enum CashSaleStatus { NotAvailable, Cancelled, Completed }

public sealed record CashSaleResult(
    CashSaleStatus Status,
    decimal Charged,
    decimal Refunded,
    CashPayout Payout,
    DispenseReport? Dispense,
    IReadOnlyDictionary<int, int>? Missing = null)
{
    /// <summary>What the tubes could not give back: credited to the customer's account or refunded from the backoffice.</summary>
    public decimal Owed => Payout.Owed;
}

/// <summary>A cash sale in progress: the screen shows <see cref="Session"/> and can cancel until fully paid.</summary>
public sealed class CashSale
{
    private readonly TaskCompletionSource _cancelRequested;

    internal CashSale(CashPaymentSession session, Task<CashSaleResult> result, TaskCompletionSource cancelRequested)
    {
        Session = session;
        Result = result;
        _cancelRequested = cancelRequested;
    }

    public CashPaymentSession Session { get; }

    /// <summary>Completes when the sale is over (dispensed and change given, or cancelled and refunded).</summary>
    public Task<CashSaleResult> Result { get; }

    /// <summary>
    /// Asks to cancel. Honoured only while the amount is not reached; if the last coin already arrived,
    /// the sale goes on and <see cref="Result"/> is the completed sale.
    /// </summary>
    public Task<CashSaleResult> CancelAsync()
    {
        _cancelRequested.TrySetResult();
        return Result;
    }
}

/// <summary>
/// Cash sale: availability check → accept coins → dispense → give back change plus the value of anything
/// that did not fall. Same refund rule as card payments.
/// </summary>
public sealed class CashSaleProcessor(ICoinChanger changer, DispenseOrchestrator orchestrator)
{
    public CashSale? Start(
        Cart cart,
        Inventory inventory,
        Func<int, ProductDispenseInfo> productInfo,
        DateOnly today,
        out CashSaleResult? notAvailable,
        ISaleJournal? journal = null,
        ISaleProgress? progress = null)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(productInfo);
        if (cart.IsEmpty) throw new InvalidOperationException("Cart is empty.");

        var requested = cart.RequestedUnits();
        var check = DispensePlanner.Plan(inventory, requested, today, id => productInfo(id).HeavyOrFragile);
        if (!check.IsComplete)
        {
            notAvailable = new CashSaleResult(CashSaleStatus.NotAvailable, 0, 0, new CashPayout(0, 0), null, check.Missing);
            return null;
        }
        notAvailable = null;

        journal ??= NullSaleJournal.Instance;
        var saleId = journal.Start(cart, PaymentMethod.Cash);
        var total = cart.TotalInclVat;
        var session = new CashPaymentSession(changer, total);
        var cancelRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        progress?.Stage(SaleStage.WaitingForPayment);
        session.Start();
        return new CashSale(session, RunAsync(), cancelRequested);

        async Task<CashSaleResult> RunAsync()
        {
            await Task.WhenAny(session.Paid, cancelRequested.Task).ConfigureAwait(false);
            if (!session.Paid.IsCompletedSuccessfully)
            {
                var refundAll = await session.CancelAsync(CancellationToken.None).ConfigureAwait(false);
                journal.Abandoned(saleId, refundAll.Owed > 0 ? $"Cancelled; {refundAll.Owed:0.00} owed to customer" : "Cancelled by customer");
                session.Dispose();
                return new CashSaleResult(CashSaleStatus.Cancelled, 0, 0, refundAll, null);
            }

            journal.Authorized(saleId, new CardAuthorization(PaymentOutcome.Approved, session.Inserted, "CASH"));
            progress?.Stage(SaleStage.Dispensing);
            var report = await orchestrator.RunAsync(inventory, requested, productInfo, today,
                new ProgressJournal(journal.Dispensing(saleId), progress), CancellationToken.None).ConfigureAwait(false);

            progress?.Stage(SaleStage.Completing);
            var refund = UnitShares.RefundFor(cart.Lines, report.NotDelivered);
            var payout = await session.SettleAsync(refund, CancellationToken.None).ConfigureAwait(false);
            journal.Finished(saleId, SaleStatus.Completed, total - refund, refund, null);
            progress?.Stage(SaleStage.Done);
            session.Dispose();
            return new CashSaleResult(CashSaleStatus.Completed, total - refund, refund, payout, report);
        }
    }
}
