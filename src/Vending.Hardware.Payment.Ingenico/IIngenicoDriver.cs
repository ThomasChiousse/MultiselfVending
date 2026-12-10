namespace Vending.Hardware.Payment.Ingenico;

/// <summary>State reply ("demande d'état"): all codes at 0 means the terminal is ready.</summary>
public sealed record IngenicoState(bool Success, int Availability, int Card, int State, int Peripherals)
{
    public bool IsReady => Success && Availability == 0 && Card == 0 && State == 0 && Peripherals == 0;
}

/// <summary>"Compte rendu" of a solvency or registration request: "0" = OK, "6" = request for 0 € (nothing debited).</summary>
public sealed record IngenicoReply(string ReportCode, string? Diagnostic = null)
{
    public bool IsOk => ReportCode == "0";
    public bool IsZeroAmount => ReportCode == "6";
}

public sealed record IngenicoRegistration(string ReportCode, string? CustomerReceipt, string? MerchantReceipt)
{
    public bool IsOk => ReportCode == "0";
    public bool IsZeroAmount => ReportCode == "6";
}

public sealed record IngenicoSettlement(bool Success, string? ReportCode);

/// <summary>
/// The calls we use from the vendor's event-based <c>Bleutec.CB.CarteBancaire</c>, with plain types.
/// The real implementation is <c>BleutecCbDriver</c>, compiled only when the vendor DLL is in <c>lib/</c>.
/// Every request answers through exactly one event.
/// </summary>
public interface IIngenicoDriver : IDisposable
{
    event EventHandler<IngenicoState>? StateReceived;
    event EventHandler<IngenicoReply>? SolvencyReceived;
    event EventHandler<IngenicoRegistration>? RegistrationReceived;
    event EventHandler<IngenicoSettlement>? SettlementReceived;

    /// <summary>The DLL's "fin_initialisation": true when the terminal answered after <see cref="Initialize"/>.</summary>
    event EventHandler<bool>? InitializationFinished;

    void Initialize(string portName);
    void RequestState();
    void RequestSolvency(decimal amount);
    void RequestRegistration(decimal amount);
    void StartSettlement();
}
