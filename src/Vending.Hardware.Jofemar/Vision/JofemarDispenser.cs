using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Vision;

public sealed class JofemarDispenserOptions
{
    public int DefaultSpeed { get; init; } = 20;
    public int DefaultPostDispenseTenths { get; init; } = 1;
    public ElevatorSettings Elevator { get; init; } = new();

    /// <summary>Longest time a token may stay open: queueing + dispensing + the customer's collection time.</summary>
    public TimeSpan MaxDispenseDuration { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Retries on the same channel after "queue full" or "removed from queue".</summary>
    public int MaxRequeues { get; init; } = 3;
    public TimeSpan RequeueDelay { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// One unit from one channel through JSD op. 155, followed until a final op. 204 status.
/// Mirrors what the old GestionJofemarV8.MajVente3 did, without the shared static state.
/// </summary>
public sealed partial class JofemarDispenser : IDispenser
{
    private readonly VisionClient _client;
    private readonly DispenseTokens _tokens;
    private readonly JofemarDispenserOptions _options;
    private readonly ILogger _logger;

    public JofemarDispenser(VisionClient client, DispenseTokens tokens, JofemarDispenserOptions? options = null,
        ILogger<JofemarDispenser>? logger = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _options = options ?? new JofemarDispenserOptions();
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public async Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observer);

        for (var attempt = 0; ; attempt++)
        {
            var token = _tokens.Next();
            var reports = Channel.CreateUnbounded<DispenseStatusReport>();
            void Handler(object? _, VisionEvent e)
            {
                if (e is DispenseStatusReport r && r.Token == token) reports.Writer.TryWrite(r);
            }

            _client.EventReceived += Handler;
            try
            {
                observer.TokenAssigned(token);
                try
                {
                    await _client.DispenseFromChannelAsync(token, request.Channel,
                        request.Speed ?? _options.DefaultSpeed,
                        request.PostDispenseTenths ?? _options.DefaultPostDispenseTenths,
                        request.HeavyOrFragile, _options.Elevator).ConfigureAwait(false);
                }
                catch (JConnectNotAcknowledgedException)
                {
                    return new DispenseResult(DispenseOutcome.NotDispensed, false, "JSD did not acknowledge the request");
                }

                var final = await FollowAsync(token, reports.Reader, observer, cancellationToken).ConfigureAwait(false);
                if (final is null)
                    return new DispenseResult(DispenseOutcome.Unknown, false, $"No final status for token {token}");

                var status = Describe(final);
                LogFinal(token, request.Channel, status);
                switch (final.State)
                {
                    case DispenseState.Collected:
                        return new DispenseResult(DispenseOutcome.Delivered, false, "Collected");
                    case DispenseState.CollectionTimeout:
                        return new DispenseResult(DispenseOutcome.Delivered, false, "Dispensed but not collected in time");

                    case DispenseState.QueueFull or DispenseState.RemovedFromQueue when attempt < _options.MaxRequeues:
                        await Task.Delay(_options.RequeueDelay, cancellationToken).ConfigureAwait(false);
                        continue;

                    case DispenseState.TokenNotFound:
                        return new DispenseResult(DispenseOutcome.Unknown, false, "JSD lost the token");

                    default:
                        if (final.Detail is DispenseDetail.SoldOut or DispenseDetail.MarkedSoldOutAfterAttempt)
                        {
                            // Our stock says there is product, the machine says empty: clear the flag so the
                            // channel can be tried again after a refill, and take it out of service for now.
                            await _client.ResetSoldOutChannelsAsync(request.Channel.Machine).ConfigureAwait(false);
                        }
                        return new DispenseResult(DispenseOutcome.NotDispensed, IsChannelProblem(final), status,
                            ChannelMissing: final.State is DispenseState.ChannelNotConnected or DispenseState.SelectionNotConfigured);
                }
            }
            finally
            {
                _client.EventReceived -= Handler;
            }
        }
    }

    /// <summary>Reads reports for the token until a final one; reports LeftChannel once. Null on timeout.</summary>
    private async Task<DispenseStatusReport?> FollowAsync(string token, ChannelReader<DispenseStatusReport> reports,
        IDispenseObserver observer, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.MaxDispenseDuration);
        var leftReported = false;
        var started = Environment.TickCount64;
        try
        {
            while (true)
            {
                var r = await reports.ReadAsync(timeout.Token).ConfigureAwait(false);
                var elapsed = Environment.TickCount64 - started;
                LogStatus(token, (int)r.State, r.State, r.Detail is { } d ? (int)d : null, r.Detail, elapsed);
                if (!leftReported && r.State.ProductLeftChannel())
                {
                    leftReported = true;
                    observer.LeftChannel();
                }
                if (r.State.IsFinal()) return r;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            LogTimeout(token);
            return null;
        }
    }

    /// <summary>"Failed (9), data 4 = 4 MotorConsumptionError": op. 204 state, plus data 4 when the machine gave one.</summary>
    internal static string Describe(DispenseStatusReport r) =>
        r.Detail is { } d and not DispenseDetail.None
            ? $"{r.State} ({(int)r.State}), data 4 = {(int)d} {d}"
            : $"{r.State} ({(int)r.State})";

    private static bool IsChannelProblem(DispenseStatusReport r) =>
        r.State is DispenseState.ChannelNotConnected or DispenseState.Failed or DispenseState.Expired
        || r.Detail is DispenseDetail.SoldOut or DispenseDetail.MarkedSoldOutAfterAttempt
            or DispenseDetail.MotorConsumptionError or DispenseDetail.ProductSensorError
            or DispenseDetail.ElevatorCannotReachTray or DispenseDetail.PerishableExpired;

    [LoggerMessage(Level = LogLevel.Information, Message = "Token {Token} on {Channel}: {Status}")]
    private partial void LogFinal(string token, Vending.Domain.Stock.ChannelAddress channel, string status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Op 204 token {Token}: state {StateCode} {State}, detail {DetailCode} {Detail} (+{Elapsed} ms)")]
    private partial void LogStatus(string token, int stateCode, DispenseState state, int? detailCode, DispenseDetail? detail, long elapsed);

    [LoggerMessage(Level = LogLevel.Error, Message = "Token {Token}: no final status, outcome unknown")]
    private partial void LogTimeout(string token);
}
