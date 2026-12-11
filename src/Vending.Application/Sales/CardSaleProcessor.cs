using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Application.Dispensing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Sales;

public enum CardSaleStatus
{
    /// <summary>Not everything in the cart can be dispensed: nothing was charged, the customer should adjust the cart.</summary>
    NotAvailable,
    /// <summary>The terminal declined, the customer cancelled, or it did not answer. Nothing dispensed.</summary>
    PaymentNotAuthorized,
    /// <summary>Dispensing ran and the final amount (possibly 0) was captured.</summary>
    Completed,
    /// <summary>Dispensing ran but the capture failed or got no answer: must be resolved (retry / backoffice alert).</summary>
    CaptureFailed,
}

public sealed record CardSaleResult(
    CardSaleStatus Status,
    decimal Authorized,
    decimal Charged,
    decimal Refunded,
    DispenseReport? Dispense,
    CardAuthorization? Authorization,
    CardCompletion? Completion,
    IReadOnlyDictionary<int, int>? Missing = null,
    /// <summary>Taken from the customer's balance (on top of <see cref="Charged"/> on the card).</summary>
    decimal BalanceCharged = 0,
    Guid? SaleId = null);

/// <summary>
/// Card sale: check availability → pre-authorise the total → dispense → capture only what was delivered
/// (release with 0 € when nothing fell). The customer is never charged for a unit that did not reach them.
/// </summary>
public sealed partial class CardSaleProcessor(IPaymentTerminal terminal, DispenseOrchestrator orchestrator,
    ILogger<CardSaleProcessor>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<CardSaleResult> RunAsync(
        Cart cart,
        Inventory inventory,
        Func<int, ProductDispenseInfo> productInfo,
        DateOnly today,
        ISaleJournal? journal = null,
        ISaleProgress? progress = null,
        SaleCustomer? customer = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(productInfo);
        if (cart.IsEmpty) throw new InvalidOperationException("Cart is empty.");

        var requested = cart.RequestedUnits();
        var check = DispensePlanner.Plan(inventory, requested, today, id => productInfo(id).HeavyOrFragile);
        if (!check.IsComplete)
            return new CardSaleResult(CardSaleStatus.NotAvailable, 0, 0, 0, null, null, null, check.Missing);

        journal ??= NullSaleJournal.Instance;
        var saleId = journal.Start(cart, PaymentMethod.Card);
        var total = cart.TotalInclVat;
        var balancePart = customer?.PartOf(total) ?? 0;
        if (balancePart >= total) throw new InvalidOperationException("The balance covers everything: use the account sale.");
        if (customer is not null) journal.Customer(saleId, customer.CustomerId, balancePart);
        var cardTotal = total - balancePart;
        progress?.Stage(SaleStage.WaitingForPayment);
        var auth = await terminal.AuthorizeAsync(cardTotal, cancellationToken).ConfigureAwait(false);
        if (!auth.IsApproved)
        {
            LogNotAuthorized(cardTotal, auth.Outcome, auth.Message);
            journal.Abandoned(saleId, $"{auth.Outcome}: {auth.Message}");
            return new CardSaleResult(CardSaleStatus.PaymentNotAuthorized, 0, 0, 0, null, auth, null, SaleId: saleId);
        }

        // From here on the customer's money is reserved: dispensing and capture must not be cancelled half-way.
        journal.Authorized(saleId, auth);
        progress?.Stage(SaleStage.Dispensing);
        var report = await orchestrator.RunAsync(inventory, requested, productInfo, today,
                new ProgressJournal(journal.Dispensing(saleId), progress), CancellationToken.None)
            .ConfigureAwait(false);

        var refund = UnitShares.RefundFor(cart.Lines, report.NotDelivered);
        var balanceCharge = Math.Min(balancePart, total - refund);
        var charge = total - refund - balanceCharge; // card part: refunds come off the card first
        progress?.Stage(SaleStage.Completing);
        var completion = await terminal.CompleteAsync(auth, charge, CancellationToken.None).ConfigureAwait(false);
        progress?.Stage(SaleStage.Done);

        if (!completion.IsApproved)
        {
            LogCaptureFailed(charge, completion.Outcome, completion.Message);
            journal.Finished(saleId, SaleStatus.CaptureFailed, 0, refund, completion);
            return new CardSaleResult(CardSaleStatus.CaptureFailed, cardTotal, 0, refund, report, auth, completion, null, balanceCharge, saleId);
        }
        journal.Finished(saleId, SaleStatus.Completed, charge, refund, completion);
        return new CardSaleResult(CardSaleStatus.Completed, cardTotal, charge, refund, report, auth, completion, null, balanceCharge, saleId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Card pre-authorisation of {Amount} not approved: {Outcome} {Message}")]
    private partial void LogNotAuthorized(decimal amount, PaymentOutcome outcome, string? message);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Capture of {Amount} failed after dispensing: {Outcome} {Message}")]
    private partial void LogCaptureFailed(decimal amount, PaymentOutcome outcome, string? message);
}
