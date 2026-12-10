#if HAS_BLEUTEC_CB
using System.IO.Ports;
using Bleutec;
using Bleutec.CB;

namespace Vending.Hardware.Payment.Ingenico.Bleutec;

/// <summary>
/// Real driver over the vendor DLL (CB.dll), used like the previous kiosk did: the <see cref="CarteBancaire"/>
/// object is created, initialised and called on the UI thread (the DLL dates from 2012 and may rely on a
/// Windows message loop), serial port 9600 8N1, <see cref="Mode.REEL"/>.
/// </summary>
public sealed class BleutecCbDriver : IIngenicoDriver
{
    private readonly SynchronizationContext? _ui;
    private readonly string? _dllLogFile;
    private CarteBancaire _cb = null!;
    private SerialPort? _port;

    public event EventHandler<IngenicoState>? StateReceived;
    public event EventHandler<IngenicoReply>? SolvencyReceived;
    public event EventHandler<IngenicoRegistration>? RegistrationReceived;
    public event EventHandler<IngenicoSettlement>? SettlementReceived;
    public event EventHandler<bool>? InitializationFinished;

    /// <param name="ui">Thread the DLL is used from (the WPF UI thread); null = the calling thread.</param>
    /// <param name="dllLogFile">The DLL's own log ("ChangementLog"); null = off.</param>
    public BleutecCbDriver(SynchronizationContext? ui = null, string? dllLogFile = null)
    {
        _ui = ui;
        _dllLogFile = dllLogFile;
        OnUi(() =>
        {
            _cb = new CarteBancaire();
            _cb.fin_initialisation += ok => InitializationFinished?.Invoke(this, ok);
            _cb.fin_demande_etat += r => StateReceived?.Invoke(this,
                new IngenicoState(r.succes, r.Disponibilite, r.carte, r.etat, r.peripheriques));
            _cb.fin_demande_solvabilite += r => SolvencyReceived?.Invoke(this,
                new IngenicoReply(r.compte_rendu, r.Diag.ToString()));
            _cb.fin_demande_enregistrement += r => RegistrationReceived?.Invoke(this,
                new IngenicoRegistration(r.compte_rendu, r.ticket_client?.contenu, r.ticket_commercant?.contenu));
            _cb.fin_demande_lancement_telecollecte += r => SettlementReceived?.Invoke(this,
                new IngenicoSettlement(true, r?.ToString()));
        });
    }

    public void Initialize(string portName) => OnUi(() =>
    {
        if (_dllLogFile is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_dllLogFile)!);
            _cb.ChangementLog(true, _dllLogFile);
        }
        // A retry re-initialises: the previous port must be released first, or the new one cannot open.
        _port?.Dispose();
        _port = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One);
        _cb.initialize(_port, Mode.REEL);
    });

    public void RequestState() => OnUi(() => _cb.TPE_demande_etat());
    public void RequestSolvency(decimal amount) => OnUi(() => _cb.TPE_demande_solvabilite(amount));
    public void RequestRegistration(decimal amount) => OnUi(() => _cb.TPE_demande_enregistrement(amount));
    public void StartSettlement() => OnUi(() => _cb.TPE_lancement_telecollecte());

    /// <summary>"IsUsable" as the DLL reports it (for the log).</summary>
    public bool IsUsable
    {
        get
        {
            var usable = false;
            OnUi(() => usable = _cb.IsUsable);
            return usable;
        }
    }

    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) action();
        else
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? error = null;
            _ui.Send(_ =>
            {
                try { action(); }
                catch (Exception ex) { error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
            }, null);
            error?.Throw();
        }
    }

    public void Dispose() => _port?.Dispose();
}
#endif
