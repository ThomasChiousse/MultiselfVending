namespace Vending.Hardware.Payment.Pax;

/// <summary>Connection to the MPAv6 bridge app running on the PAX IM30.</summary>
public sealed class MpaBridgeOptions
{
    public required string Host { get; init; }
    public int Port { get; init; } = 5050;

    /// <summary>Shared secret expected by the bridge. Comes from configuration/secrets, never from code.</summary>
    public required string Token { get; init; }

    /// <summary>MPA instance used for télécollecte (e.g. "MPA-EMV1").</summary>
    public string? CollectInstanceName { get; init; }

    /// <summary>ISO 4217 numeric code; 978 = EUR.</summary>
    public string Currency { get; init; } = "978";

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Short commands (ping, status, collect).</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Card transactions wait for the customer; the test scripts use 130 s.</summary>
    public TimeSpan TransactionTimeout { get; init; } = TimeSpan.FromSeconds(130);
}
