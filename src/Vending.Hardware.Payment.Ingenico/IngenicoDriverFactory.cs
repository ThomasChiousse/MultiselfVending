namespace Vending.Hardware.Payment.Ingenico;

public static class IngenicoDriverFactory
{
    /// <summary>The real driver when built with lib/Bleutec.CB.dll; null otherwise.</summary>
    public static IIngenicoDriver? TryCreate() =>
#if HAS_BLEUTEC_CB
        new Bleutec.BleutecCbDriver();
#else
        null;
#endif
}
