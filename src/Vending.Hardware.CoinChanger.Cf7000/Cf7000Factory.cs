using Vending.Hardware.Abstractions.Cash;

namespace Vending.Hardware.CoinChanger.Cf7000;

public static class Cf7000Factory
{
    /// <summary>The real MEI changer when built with lib/CF7000 API.dll; null otherwise.</summary>
    public static ICoinChanger? TryCreate(decimal changeStep)
    {
#if HAS_CF7000
        return new Mei.Cf7000CoinChanger(changeStep);
#else
        _ = changeStep;
        return null;
#endif
    }
}
