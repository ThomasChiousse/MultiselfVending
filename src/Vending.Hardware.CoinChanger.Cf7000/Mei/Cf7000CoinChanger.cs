#if HAS_CF7000
// Arguments are plain getters on MEI event args; nothing expensive to skip.
#pragma warning disable CA1873
using MEI.CF7000Coin;
using MEI.Coins;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Cash;

namespace Vending.Hardware.CoinChanger.Cf7000.Mei;

/// <summary>MEI CF7000 over USB, through MEI's "CF7000 API.dll" (requires SiUSBXp.dll next to the exe and an x86 process).</summary>
public sealed partial class Cf7000CoinChanger(decimal changeStep = 0.05m, ILogger<Cf7000CoinChanger>? logger = null) : ICoinChanger
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private readonly object _payoutLock = new();
    private CF7XXX? _changer;
    private TaskCompletionSource<decimal>? _payout;
    private decimal _paidOut;

    public bool IsReady { get; private set; }
    public decimal ChangeStep => changeStep;

    public event EventHandler<CoinInserted>? CoinInserted;
    public event EventHandler<decimal>? CoinDispensed;
    public event EventHandler<CoinChangerFault>? Fault;
    public event EventHandler? ReturnLeverPressed;

    public Task OpenAsync(CancellationToken cancellationToken = default)
    {
        var c = new CF7XXX();
        c.OnStateChanged += (_, e) =>
        {
            IsReady = e.GetChangerState() == ChangerStatus.Opened;
            LogState(e.GetChangerState());
        };
        c.OnCoinAccepted += (_, e) => CoinInserted?.Invoke(this, new CoinInserted(e.Value, e.CoinRoute switch
        {
            CoinRoute.Tubes => CoinDestination.Tubes,
            CoinRoute.Cashbox => CoinDestination.Cashbox,
            _ => CoinDestination.Unknown,
        }));
        c.OnCoinRejected += (_, e) => LogRejected(e.Value);
        c.OnCoinDispensed += (_, e) =>
        {
            lock (_payoutLock) _paidOut += e.Value;
            CoinDispensed?.Invoke(this, e.Value);
        };
        c.OnSubDispenseCompleted += (_, e) =>
        {
            TaskCompletionSource<decimal>? done;
            decimal total;
            lock (_payoutLock) { done = _payout; total = _paidOut; }
            done?.TrySetResult(total);
        };
        c.OnEscrowLever += (_, _) => ReturnLeverPressed?.Invoke(this, EventArgs.Empty);
        c.OnCommFault += (_, e) =>
        {
            IsReady = false;
            Fault?.Invoke(this, new CoinChangerFault(e.Fault.ToString(), "USB communication fault", true));
        };
        c.OnCoinFault += (_, e) => Fault?.Invoke(this, new CoinChangerFault(((CoinFaultType)e.GetValue()).ToString(), "Coin fault", false));
        c.OnCoinExtFault += (_, e) => LogExtFault((CoinExtFaultType)e.GetValue());

        c.Open();
        c.EnableAutoEscrow = true;
        _changer = c;
        return Task.CompletedTask;
    }

    private CF7XXX Changer => _changer ?? throw new InvalidOperationException("Coin changer is not open.");

    public void StartAccepting()
    {
        Changer.Enable();
        Changer.BeginTransaction();
    }

    public void StopAccepting()
    {
        Changer.EndTransaction();
        Changer.Disable();
    }

    public decimal EstimateShortfall(decimal amount) => Changer.EstimateShortfall(amount);

    public async Task<decimal> DispenseAsync(decimal amount, CancellationToken cancellationToken = default)
    {
        if (amount <= 0) return 0;
        var tcs = new TaskCompletionSource<decimal>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_payoutLock) { _payout = tcs; _paidOut = 0; }
        try
        {
            Changer.DispenseChange(amount);
            return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
        }
        catch (InsufficientChangeException ex)
        {
            LogInsufficient(amount, ex.Shortfall);
            lock (_payoutLock) return _paidOut;
        }
        catch (TimeoutException)
        {
            lock (_payoutLock) return _paidOut; // what we saw leave; the caller records the rest as owed
        }
        finally
        {
            lock (_payoutLock) _payout = null;
        }
    }

    public IReadOnlyList<TubeLevel> GetTubeLevels() =>
        _changer?.QryTubeStatus().Select(t => new TubeLevel(t.QryValue(), t.QryCount())).ToList() ?? [];

    public ValueTask DisposeAsync()
    {
        try { _changer?.Close(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { LogCloseFailed(ex); }
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "CF7000 state: {State}")]
    private partial void LogState(ChangerStatus state);
    [LoggerMessage(Level = LogLevel.Debug, Message = "CF7000 rejected a coin of {Value}")]
    private partial void LogRejected(decimal value);
    [LoggerMessage(Level = LogLevel.Information, Message = "CF7000 extended status: {Status}")]
    private partial void LogExtFault(CoinExtFaultType status);
    [LoggerMessage(Level = LogLevel.Warning, Message = "CF7000 could not pay {Amount}: short by {Shortfall}")]
    private partial void LogInsufficient(decimal amount, decimal shortfall);
    [LoggerMessage(Level = LogLevel.Warning, Message = "CF7000 close failed")]
    private partial void LogCloseFailed(Exception ex);
}
#endif
