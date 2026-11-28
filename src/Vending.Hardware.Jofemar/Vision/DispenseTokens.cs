namespace Vending.Hardware.Jofemar.Vision;

/// <summary>
/// Generates J-Connect dispense tokens: up to 5 alphanumeric characters (the JSD truncates longer ones).
/// Base-36 counter starting at a random point, so tokens from before a restart are unlikely to collide.
/// </summary>
public sealed class DispenseTokens
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const long Space = 36L * 36 * 36 * 36 * 36;
    private long _counter;

    public DispenseTokens(long? seed = null) => _counter = seed ?? Random.Shared.NextInt64(Space);

    public string Next()
    {
        var value = Interlocked.Increment(ref _counter) % Space;
        Span<char> chars = stackalloc char[5];
        for (var i = 4; i >= 0; i--) { chars[i] = Alphabet[(int)(value % 36)]; value /= 36; }
        return new string(chars);
    }
}
