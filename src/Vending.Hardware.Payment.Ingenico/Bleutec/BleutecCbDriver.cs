#if HAS_BLEUTEC_CB
using System.IO.Ports;
using Bleutec;
using Bleutec.CB;

namespace Vending.Hardware.Payment.Ingenico.Bleutec;

/// <summary>
/// Real driver over the vendor DLL. Written from the DLL's public surface and the old CBManager;
/// NOT compiled in CI (the DLL is not in git) — build once on Windows with lib/Bleutec.CB.dll to check names.
/// </summary>
public sealed class BleutecCbDriver : IIngenicoDriver
{
    private readonly CarteBancaire _cb = new();
    private SerialPort? _port;

    public event EventHandler<IngenicoState>? StateReceived;
    public event EventHandler<IngenicoReply>? SolvencyReceived;
    public event EventHandler<IngenicoRegistration>? RegistrationReceived;
    public event EventHandler<IngenicoSettlement>? SettlementReceived;

    public BleutecCbDriver()
    {
        _cb.fin_demande_etat += r => StateReceived?.Invoke(this,
            new IngenicoState(r.succes, r.Disponibilite, r.carte, r.etat, r.peripheriques));
        _cb.fin_demande_solvabilite += r => SolvencyReceived?.Invoke(this,
            new IngenicoReply(r.compte_rendu, r.Diag.ToString()));
        _cb.fin_demande_enregistrement += r => RegistrationReceived?.Invoke(this,
            new IngenicoRegistration(r.compte_rendu, r.ticket_client?.contenu, r.ticket_commercant?.contenu));
        _cb.fin_demande_lancement_telecollecte += r => SettlementReceived?.Invoke(this,
            new IngenicoSettlement(true, r?.ToString()));
    }

    public void Initialize(string portName)
    {
        _port = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One);
        _cb.initialize(_port, Mode.REEL);
    }

    public void RequestState() => _cb.TPE_demande_etat();
    public void RequestSolvency(decimal amount) => _cb.TPE_demande_solvabilite(amount);
    public void RequestRegistration(decimal amount) => _cb.TPE_demande_enregistrement(amount);
    public void StartSettlement() => _cb.TPE_lancement_telecollecte();

    public void Dispose() => _port?.Dispose();
}
#endif
