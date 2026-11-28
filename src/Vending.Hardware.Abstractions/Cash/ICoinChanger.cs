namespace Vending.Hardware.Abstractions.Cash;

public enum CoinDestination { Tubes, Cashbox, Unknown }

public sealed record CoinInserted(decimal Value, CoinDestination Destination);

public sealed record TubeLevel(decimal CoinValue, int Count);

public sealed record CoinChangerFault(string Code, string Description, bool IsCommunicationFault);

/// <summary>A coin acceptor/changer (MEI CF7000 over USB, or a simulator).</summary>
public interface ICoinChanger : IAsyncDisposable
{
    bool IsReady { get; }

    /// <summary>Smallest amount the changer can give back (e.g. 0.05 € when 1 and 2 cent tubes are absent).</summary>
    decimal ChangeStep { get; }

    event EventHandler<CoinInserted>? CoinInserted;
    event EventHandler<decimal>? CoinDispensed;
    event EventHandler<CoinChangerFault>? Fault;

    /// <summary>Customer pressed the return lever.</summary>
    event EventHandler? ReturnLeverPressed;

    Task OpenAsync(CancellationToken cancellationToken = default);

    void StartAccepting();
    void StopAccepting();

    /// <summary>Part of <paramref name="amount"/> the tubes cannot pay back right now (0 when it can all be returned).</summary>
    decimal EstimateShortfall(decimal amount);

    /// <summary>Pays out coins and completes when the changer reports the payout finished. Returns the amount paid out.</summary>
    Task<decimal> DispenseAsync(decimal amount, CancellationToken cancellationToken = default);

    IReadOnlyList<TubeLevel> GetTubeLevels();
}
