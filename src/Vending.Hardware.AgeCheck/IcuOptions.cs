namespace Vending.Hardware.AgeCheck;

public sealed class IcuOptions
{
    /// <summary>IP address (or host name) of the ICU on the local network.</summary>
    public required string Host { get; init; }

    /// <summary>HTTPS (port 44345, the device's own certificate is accepted) or HTTP (port 8060).</summary>
    public bool UseHttps { get; init; }

    /// <summary>API credentials set on the device (factory: apiuser / apipassword).</summary>
    public string User { get; init; } = "apiuser";
    public string Password { get; init; } = "apipassword";

    /// <summary>Camera used (0 = first).</summary>
    public int CameraIndex { get; init; }

    /// <summary>Time between two status requests (the API's flowchart uses 250 ms).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Readings of the same face before deciding (median); fewer if time runs out.</summary>
    public int ReadingsWanted { get; init; } = 3;
}
