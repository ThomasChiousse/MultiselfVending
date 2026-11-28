using Vending.Domain.Common;
using Vending.Hardware.Abstractions.Cash;

namespace Vending.Application.Payments;

/// <summary>Money given back to a customer. <see cref="Owed"/> is what the changer could not pay and must be settled otherwise.</summary>
public sealed record CashPayout(decimal Requested, decimal Paid)
{
    public decimal Owed => Requested - Paid;
}

/// <summary>
/// One cash payment on the coin changer:
/// accept coins until the amount is reached, then — once dispensing is over — give back the overpayment plus
/// the price of anything that did not fall. What the tubes cannot pay is reported as owed (credited to the
/// customer's account, or logged for a refund from the backoffice), never silently kept.
/// </summary>
public sealed class CashPaymentSession : IDisposable
{
    private readonly ICoinChanger _changer;
    private readonly TaskCompletionSource _paid = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _lock = new();
    private bool _accepting;

    public CashPaymentSession(ICoinChanger changer, decimal amountDue)
    {
        ArgumentNullException.ThrowIfNull(changer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountDue);
        _changer = changer;
        AmountDue = amountDue;
    }

    public decimal AmountDue { get; }
    public decimal Inserted { get; private set; }
    public decimal Remaining => Math.Max(0, AmountDue - Inserted);
    public decimal Overpaid => Math.Max(0, Inserted - AmountDue);

    /// <summary>Raised after each coin with the total inserted so far.</summary>
    public event EventHandler<decimal>? Progress;

    /// <summary>Completes once the inserted amount covers the amount due.</summary>
    public Task Paid => _paid.Task;

    /// <summary>
    /// Change cannot be guaranteed for an overpayment of <paramref name="maxOverpayment"/>;
    /// the screen should warn "exact change only" when this returns false.
    /// </summary>
    public bool CanGiveChangeUpTo(decimal maxOverpayment) => _changer.EstimateShortfall(maxOverpayment) == 0;

    public void Start()
    {
        lock (_lock)
        {
            if (_accepting) return;
            _accepting = true;
        }
        _changer.CoinInserted += OnCoin;
        _changer.StartAccepting();
    }

    private void OnCoin(object? sender, CoinInserted coin)
    {
        bool reached;
        decimal total;
        lock (_lock)
        {
            if (!_accepting) return;
            Inserted += coin.Value;
            total = Inserted;
            reached = Inserted >= AmountDue;
            if (reached) StopLocked();
        }
        Progress?.Invoke(this, total);
        if (reached) _paid.TrySetResult();
    }

    private void StopLocked()
    {
        _accepting = false;
        _changer.CoinInserted -= OnCoin;
        _changer.StopAccepting();
    }

    /// <summary>Customer cancelled before paying in full: everything inserted goes back.</summary>
    public Task<CashPayout> CancelAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock) { if (_accepting) StopLocked(); }
        _paid.TrySetCanceled(cancellationToken);
        return PayBackAsync(Inserted, cancellationToken);
    }

    /// <summary>
    /// After dispensing: <paramref name="notDispensedValue"/> is the price of the items that did not fall.
    /// Pays back the overpayment plus that value.
    /// </summary>
    public Task<CashPayout> SettleAsync(decimal notDispensedValue, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(notDispensedValue);
        if (!Paid.IsCompletedSuccessfully) throw new InvalidOperationException("The amount due has not been inserted.");
        return PayBackAsync(Overpaid + Math.Min(notDispensedValue, AmountDue), cancellationToken);
    }

    private async Task<CashPayout> PayBackAsync(decimal amount, CancellationToken ct)
    {
        amount = MoneyMath.RoundCents(amount);
        if (amount <= 0) return new CashPayout(0, 0);

        var shortfall = _changer.EstimateShortfall(amount);
        var payable = RoundDownToStep(amount - shortfall, _changer.ChangeStep);
        var paid = payable > 0 ? await _changer.DispenseAsync(payable, ct).ConfigureAwait(false) : 0m;
        return new CashPayout(amount, paid);
    }

    internal static decimal RoundDownToStep(decimal amount, decimal step) =>
        step <= 0 ? amount : Math.Floor(amount / step) * step;

    public void Dispose()
    {
        lock (_lock) { if (_accepting) StopLocked(); }
    }
}
