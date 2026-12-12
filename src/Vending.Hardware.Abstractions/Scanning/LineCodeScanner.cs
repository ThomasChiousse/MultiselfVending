using System.Text;
using Vending.Hardware.Abstractions.Transport;

namespace Vending.Hardware.Abstractions.Scanning;

/// <summary>
/// Reader in serial / virtual COM port mode: each code arrives as text ended by CR and/or LF.
/// The port is reopened after a few seconds if it fails (reader unplugged, port busy). With
/// <paramref name="giveUpIfFirstOpenFails"/>, a port that cannot be opened at all at start-up is not retried
/// (<see cref="FirstOpen"/> then gives false).
/// </summary>
public sealed class LineCodeScanner(Func<IByteTransport> openTransport, TimeSpan? retryDelay = null, bool giveUpIfFirstOpenFails = false)
    : ICodeScanner
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromSeconds(5);
    private readonly TaskCompletionSource<bool> _firstOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _loop;
    private int _disposed;

    /// <summary>True once the port has opened; false if the first attempt failed.</summary>
    public Task<bool> FirstOpen => _firstOpen.Task;

    public event EventHandler<string>? CodeScanned;

    /// <summary>Port problems (for the log); the scanner keeps retrying.</summary>
    public event EventHandler<Exception>? Failed;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _loop ??= Task.Run(RunAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    private async Task RunAsync()
    {
        var buffer = new byte[256];
        var line = new StringBuilder();
        while (!_stop.IsCancellationRequested)
        {
            IByteTransport? transport = null;
            try
            {
                transport = openTransport();
                await transport.OpenAsync(_stop.Token).ConfigureAwait(false);
                _firstOpen.TrySetResult(true);
                while (!_stop.IsCancellationRequested)
                {
                    var n = await transport.ReadAsync(buffer, _stop.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    foreach (var c in Encoding.Latin1.GetString(buffer, 0, n))
                    {
                        if (c is '\r' or '\n')
                        {
                            var code = line.ToString().Trim();
                            line.Clear();
                            if (code.Length > 0) CodeScanned?.Invoke(this, code);
                        }
                        else if (!char.IsControl(c) && line.Length < 200) line.Append(c);
                    }
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // the reader is optional: keep retrying
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Failed?.Invoke(this, ex);
                if (_firstOpen.TrySetResult(false) && giveUpIfFirstOpenFails) return;
            }
            finally
            {
                if (transport is not null) await transport.DisposeAsync().ConfigureAwait(false);
            }
            try { await Task.Delay(_retryDelay, _stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _firstOpen.TrySetResult(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _stop.Dispose();
    }
}
