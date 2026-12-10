namespace Vending.Hardware.Payment.Ingenico;

public static class IngenicoDriverFactory
{
    /// <summary>The real driver when built with lib/CB.dll; null otherwise.</summary>
    /// <param name="ui">Thread to use the vendor DLL from (the UI thread, as the previous kiosk did).</param>
    /// <param name="dllLogFile">Where the DLL writes its own log; null = off.</param>
    public static IIngenicoDriver? TryCreate(SynchronizationContext? ui = null, string? dllLogFile = null) =>
#if HAS_BLEUTEC_CB
        new Bleutec.BleutecCbDriver(ui, dllLogFile);
#else
        null;
#endif
}
