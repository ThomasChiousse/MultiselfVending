using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Domain.Sales;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Sales;

public sealed record RecordedAttempt(int ProductId, bool LeftChannel, DispenseOutcome? Outcome)
{
    /// <summary>Same rule as live: delivered, or seen leaving the channel.</summary>
    public bool CountsAsDelivered => Outcome == DispenseOutcome.Delivered || LeftChannel;
}

public sealed record UnfinishedSale(
    Guid SaleId,
    SaleStatus Status,
    PaymentMethod Method,
    decimal Total,
    string? AuthorizationReference,
    decimal AuthorizedAmount,
    IReadOnlyList<(int ProductId, decimal Amount)> Units,
    IReadOnlyList<RecordedAttempt> Attempts);

public interface IUnfinishedSaleStore
{
    Task<IReadOnlyList<UnfinishedSale>> GetUnfinishedAsync(CancellationToken cancellationToken = default);
}

public sealed record RecoveredSale(Guid SaleId, SaleStatus Status, decimal Charged, decimal Refunded);

/// <summary>
/// Runs at start-up, before the kiosk accepts customers. Every sale left half-way by a crash is closed from
/// what the journal recorded: nothing reserved → abandoned; card reserved → capture exactly what fell
/// (0 € = release); cash/account → the owed amount is recorded for the backoffice.
/// </summary>
public sealed partial class SaleRecovery(IUnfinishedSaleStore store, ISaleJournal journal, IPaymentTerminal? terminal,
    ILogger<SaleRecovery>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<IReadOnlyList<RecoveredSale>> RecoverAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<RecoveredSale>();
        foreach (var sale in await store.GetUnfinishedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (sale.Status == SaleStatus.Started)
            {
                journal.Abandoned(sale.SaleId, "Interrupted before payment");
                results.Add(new RecoveredSale(sale.SaleId, SaleStatus.Abandoned, 0, 0));
                continue;
            }

            var delivered = sale.Attempts.Where(a => a.CountsAsDelivered)
                .GroupBy(a => a.ProductId).ToDictionary(g => g.Key, g => g.Count());
            var notDelivered = sale.Units.GroupBy(u => u.ProductId)
                .Select(g => (g.Key, Missing: g.Count() - delivered.GetValueOrDefault(g.Key)))
                .Where(x => x.Missing > 0).ToDictionary(x => x.Key, x => x.Missing);
            var refund = UnitShares.RefundFor(sale.Units, notDelivered);
            var charge = sale.Total - refund;

            var status = SaleStatus.Recovered;
            CardCompletion? completion = null;
            if (sale.Method == PaymentMethod.Card)
            {
                if (terminal is null || sale.AuthorizationReference is null)
                {
                    status = SaleStatus.CaptureFailed;
                }
                else
                {
                    var auth = new CardAuthorization(PaymentOutcome.Approved, sale.AuthorizedAmount, sale.AuthorizationReference);
                    completion = await terminal.CompleteAsync(auth, charge, cancellationToken).ConfigureAwait(false);
                    if (!completion.IsApproved) status = SaleStatus.CaptureFailed;
                }
            }

            LogRecovered(sale.SaleId, sale.Method, charge, refund, status);
            journal.Finished(sale.SaleId, status, status == SaleStatus.CaptureFailed ? 0 : charge, refund, completion);
            results.Add(new RecoveredSale(sale.SaleId, status, charge, refund));
        }
        return results;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recovered sale {SaleId} ({Method}): charge {Charge}, refund {Refund} → {Status}")]
    private partial void LogRecovered(Guid saleId, PaymentMethod method, decimal charge, decimal refund, SaleStatus status);
}
