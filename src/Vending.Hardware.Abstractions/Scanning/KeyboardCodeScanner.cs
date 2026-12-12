using System.Text;

namespace Vending.Hardware.Abstractions.Scanning;

/// <summary>
/// Reader in keyboard mode ("douchette clavier"): it types the code like a keyboard, usually followed by Enter.
/// The app feeds every text typed in its window to <see cref="Feed"/>. A code ends with Enter / Tab, or after a
/// short silence (readers set without a suffix). Characters left alone for long are dropped.
/// </summary>
public sealed class KeyboardCodeScanner : ICodeScanner
{
    // QWERTY reader on an AZERTY Windows: what Windows types → what the reader meant.
    private static readonly Dictionary<char, char> QwertyOnAzerty = new()
    {
        ['a'] = 'q', ['q'] = 'a', ['z'] = 'w', ['w'] = 'z', ['A'] = 'Q', ['Q'] = 'A', ['Z'] = 'W', ['W'] = 'Z',
        [','] = 'm', ['?'] = 'M', ['m'] = ';', ['M'] = ':',
        ['&'] = '1', ['é'] = '2', ['"'] = '3', ['\''] = '4', ['('] = '5', ['-'] = '6', ['è'] = '7', ['_'] = '8', ['ç'] = '9', ['à'] = '0',
    };

    private readonly object _gate = new();
    private readonly StringBuilder _buffer = new();
    private readonly TimeProvider _clock;
    private readonly bool _qwerty;
    private readonly ITimer _silence;
    private readonly TimeSpan _endAfter;
    private DateTimeOffset _last;

    public KeyboardCodeScanner(bool scannerIsQwerty, TimeProvider? clock = null, TimeSpan? endAfterSilence = null)
    {
        _qwerty = scannerIsQwerty;
        _clock = clock ?? TimeProvider.System;
        _endAfter = endAfterSilence ?? TimeSpan.FromMilliseconds(300);
        _silence = _clock.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Off while a serial reader is in use: typed text is then ignored.</summary>
    public bool Enabled { get; set; }

    public event EventHandler<string>? CodeScanned;

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Text typed in the app (WPF TextInput: one or more characters, "\r" for Enter).</summary>
    public void Feed(string text)
    {
        if (!Enabled || string.IsNullOrEmpty(text)) return;
        string? done = null;
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (now - _last > TimeSpan.FromSeconds(1)) _buffer.Clear(); // leftovers, not part of this code
            _last = now;
            foreach (var c in text)
            {
                if (c is '\r' or '\n' or '\t')
                {
                    done = Take() ?? done;
                    continue;
                }
                if (char.IsControl(c) || _buffer.Length >= 200) continue;
                _buffer.Append(_qwerty && QwertyOnAzerty.TryGetValue(c, out var meant) ? meant : c);
            }
            _silence.Change(_buffer.Length > 0 ? _endAfter : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        if (done is not null) CodeScanned?.Invoke(this, done);
    }

    private void Flush()
    {
        string? code;
        lock (_gate) code = Take();
        if (code is not null) CodeScanned?.Invoke(this, code);
    }

    private string? Take()
    {
        var code = _buffer.ToString().Trim();
        _buffer.Clear();
        return code.Length >= 3 ? code : null; // a stray key is not a code
    }

    public ValueTask DisposeAsync()
    {
        _silence.Dispose();
        return ValueTask.CompletedTask;
    }
}
