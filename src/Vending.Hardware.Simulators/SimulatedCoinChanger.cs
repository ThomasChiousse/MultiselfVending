using Vending.Hardware.Abstractions.Cash;

namespace Vending.Hardware.Simulators;

/// <summary>Coin changer stand-in with tubes for 0.05–2 €. The panel inserts coins.</summary>
public sealed class SimulatedCoinChanger : ICoinChanger
{
    public static readonly decimal[] Coins = [2m, 1m, 0.50m, 0.20m, 0.10m, 0.05m];
    private readonly Dictionary<decimal, int> _tubes = Coins.ToDictionary(c => c, _ => 20);
    private readonly object _lock = new();

    public bool IsReady { get; private set; }
    public bool IsAccepting { get; private set; }
    public decimal ChangeStep => 0.05m;

    public event EventHandler<CoinInserted>? CoinInserted;
    public event EventHandler<decimal>? CoinDispensed;
    public event EventHandler<CoinChangerFault>? Fault { add { } remove { } }
    public event EventHandler? ReturnLeverPressed;
    public event EventHandler? StateChanged;

    public Task OpenAsync(CancellationToken cancellationToken = default)
    {
        IsReady = true;
        return Task.CompletedTask;
    }

    public void StartAccepting() { IsAccepting = true; StateChanged?.Invoke(this, EventArgs.Empty); }
    public void StopAccepting() { IsAccepting = false; StateChanged?.Invoke(this, EventArgs.Empty); }

    /// <summary>Panel: the customer drops a coin. Ignored (returned) while not accepting.</summary>
    public bool Insert(decimal value)
    {
        if (!IsAccepting) return false;
        bool toTubes;
        lock (_lock)
        {
            toTubes = _tubes.TryGetValue(value, out var count);
            if (toTubes) _tubes[value] = count + 1;
        }
        CoinInserted?.Invoke(this, new CoinInserted(value, toTubes ? CoinDestination.Tubes : CoinDestination.Cashbox));
        return true;
    }

    public void PressReturnLever() => ReturnLeverPressed?.Invoke(this, EventArgs.Empty);

    /// <summary>Panel: empty the tubes to test "cannot give change".</summary>
    public void SetTubes(int countPerCoin)
    {
        lock (_lock) foreach (var c in Coins) _tubes[c] = countPerCoin;
    }

    public decimal EstimateShortfall(decimal amount)
    {
        lock (_lock) return amount - Plan(amount, new Dictionary<decimal, int>(_tubes)).Sum();
    }

    public async Task<decimal> DispenseAsync(decimal amount, CancellationToken cancellationToken = default)
    {
        List<decimal> coins;
        lock (_lock) coins = Plan(amount, _tubes);
        foreach (var c in coins)
        {
            await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            CoinDispensed?.Invoke(this, c);
        }
        return coins.Sum();
    }

    /// <summary>Greedy payout from the given tubes (mutates them).</summary>
    private static List<decimal> Plan(decimal amount, Dictionary<decimal, int> tubes)
    {
        var result = new List<decimal>();
        foreach (var c in Coins)
        {
            while (amount >= c && tubes[c] > 0)
            {
                amount -= c;
                tubes[c]--;
                result.Add(c);
            }
        }
        return result;
    }

    public IReadOnlyList<TubeLevel> GetTubeLevels()
    {
        lock (_lock) return Coins.Select(c => new TubeLevel(c, _tubes[c])).ToList();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
