namespace Vending.Hardware.Abstractions.Scanning;

/// <summary>
/// The serial reader if its port opens at start-up, otherwise the keyboard-mode reader (no endless retries on a
/// port that does not exist). Once the serial port has opened, it is reopened if the reader is unplugged.
/// </summary>
public sealed class SerialOrKeyboardScanner : ICodeScanner
{
    private readonly LineCodeScanner? _serial;
    private readonly KeyboardCodeScanner _keyboard;
    private readonly TimeSpan _openTimeout;

    public SerialOrKeyboardScanner(LineCodeScanner? serial, KeyboardCodeScanner keyboard, TimeSpan? openTimeout = null)
    {
        _serial = serial;
        _keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        _openTimeout = openTimeout ?? TimeSpan.FromSeconds(10);
        if (_serial is not null)
        {
            _serial.CodeScanned += Forward;
            _serial.Failed += (_, ex) => Failed?.Invoke(this, ex);
        }
        _keyboard.CodeScanned += Forward;
    }

    public event EventHandler<string>? CodeScanned;

    /// <summary>Serial port problems (for the log).</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>"serial" or "keyboard" once started.</summary>
    public string ActiveMode { get; private set; } = "none";

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        var serialOk = false;
        if (_serial is not null)
        {
            await _serial.StartAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                serialOk = await _serial.FirstOpen.WaitAsync(_openTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                serialOk = false;
            }
            if (!serialOk) await _serial.DisposeAsync().ConfigureAwait(false);
        }
        _keyboard.Enabled = !serialOk;
        ActiveMode = serialOk ? "serial" : "keyboard";
    }

    private void Forward(object? sender, string code) => CodeScanned?.Invoke(this, code);

    public async ValueTask DisposeAsync()
    {
        if (_serial is not null) await _serial.DisposeAsync().ConfigureAwait(false);
        await _keyboard.DisposeAsync().ConfigureAwait(false);
    }
}
