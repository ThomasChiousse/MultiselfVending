using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Payment.Pax;

/// <summary>
/// PAX IM30 through the MPAv6 TCP bridge. One TCP connection per command, one JSON line each way.
/// AUTHORIZE = pre-authorisation, REGISTER = completion with the final amount, COLLECT = télécollecte.
/// </summary>
public sealed partial class MpaBridgeTerminal(MpaBridgeOptions options, ILogger<MpaBridgeTerminal>? logger = null) : IPaymentTerminal, IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Name => $"PAX IM30 (MPA bridge {options.Host}:{options.Port})";

    public async Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var reply = await SendAsync(new MpaRequest { RequestId = NewId(), Command = "PING", Token = options.Token },
                options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            return new TerminalStatus(reply.Status == "PONG", reply.Status);
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or JsonException)
        {
            return new TerminalStatus(false, ex.Message);
        }
    }

    public async Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var request = new MpaRequest
        {
            RequestId = NewId(), Command = "AUTHORIZE", Token = options.Token,
            Amount = ToCents(amount), Currency = options.Currency,
        };
        var reply = await TransactAsync(request, cancellationToken).ConfigureAwait(false);
        if (reply is null) return new CardAuthorization(PaymentOutcome.NoResponse, amount, Message: "No answer from terminal");

        var outcome = MapOutcome(reply.Status);
        var reference = reply.MpaResponse?.TransactionUniqueId;
        if (outcome == PaymentOutcome.Approved && string.IsNullOrEmpty(reference))
            return new CardAuthorization(PaymentOutcome.Error, amount, Message: "Approved without transactionUniqueId");
        return new CardAuthorization(outcome, amount, reference, reply.MpaResponse?.ResponseInfo ?? reply.Status);
    }

    public async Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentOutOfRangeException.ThrowIfNegative(finalAmount);
        if (!authorization.IsApproved || authorization.Reference is null)
            throw new InvalidOperationException("Only an approved authorisation can be completed.");
        if (finalAmount > authorization.Amount)
            throw new ArgumentOutOfRangeException(nameof(finalAmount), "Cannot debit more than was authorised.");

        // Bridge contract: REGISTER with amount 0 releases the pre-authorisation (nothing is debited).
        var request = new MpaRequest
        {
            RequestId = NewId(), Command = "REGISTER", Token = options.Token,
            Amount = ToCents(finalAmount), Currency = options.Currency, TransactionUniqueId = authorization.Reference,
        };
        var reply = await TransactAsync(request, cancellationToken).ConfigureAwait(false);
        if (reply is null) return new CardCompletion(PaymentOutcome.NoResponse, finalAmount, Message: "No answer from terminal");

        var r = reply.MpaResponse;
        var debited = r?.TransactionAmount is { } cents && long.TryParse(cents, CultureInfo.InvariantCulture, out var c) ? c / 100m : finalAmount;
        return new CardCompletion(MapOutcome(reply.Status), debited, r?.TransactionUniqueId,
            Decode(r?.CardholderReceipt), r?.MerchantReceipt, r?.ResponseInfo ?? reply.Status);
    }

    public async Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default)
    {
        var reply = await SendAsync(new MpaRequest
        {
            RequestId = NewId(), Command = "COLLECT", Token = options.Token, InstanceName = options.CollectInstanceName,
        }, options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        // The bridge queues the télécollecte and answers immediately.
        return new SettlementResult(reply.Status is "QUEUED" or "APPROVED", reply.Status);
    }

    /// <summary>For transactions a lost connection means "unknown result", not "declined".</summary>
    private async Task<MpaReply?> TransactAsync(MpaRequest request, CancellationToken ct)
    {
        try
        {
            return await SendAsync(request, options.TransactionTimeout, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or JsonException)
        {
            LogNoResponse(request.Command, request.RequestId, ex);
            return null;
        }
    }

    private async Task<MpaReply> SendAsync(MpaRequest request, TimeSpan timeout, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout + options.ConnectTimeout);
            using var client = new TcpClient();
            try
            {
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token))
                {
                    connectCts.CancelAfter(options.ConnectTimeout);
                    await client.ConnectAsync(options.Host, options.Port, connectCts.Token).ConfigureAwait(false);
                }

                var stream = client.GetStream();
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);

                LogSending(request.Command, request.RequestId, request.Amount);
                await writer.WriteLineAsync(JsonSerializer.Serialize(request, Json).AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                var line = await reader.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false)
                    ?? throw new IOException("Bridge closed the connection without answering.");

                var reply = JsonSerializer.Deserialize<MpaReply>(line.TrimStart('﻿'), Json)
                    ?? throw new JsonException("Empty reply.");
                if (reply.RequestId is not null && reply.RequestId != request.RequestId)
                    LogRequestIdMismatch(request.RequestId, reply.RequestId);
                LogReply(request.Command, request.RequestId, reply.Status);
                return reply;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"MPA bridge did not answer {request.Command} within {timeout.TotalSeconds:0} s.");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    internal static PaymentOutcome MapOutcome(string? status) => status switch
    {
        "APPROVED" => PaymentOutcome.Approved,
        "DECLINED" => PaymentOutcome.Declined,
        "CANCELLED" => PaymentOutcome.Cancelled,
        _ => PaymentOutcome.Error,
    };

    internal static long ToCents(decimal euros) => (long)Math.Round(euros * 100m, MidpointRounding.AwayFromZero);

    /// <summary>Receipts come with HTML entities (&amp;#39;) and mixed line endings.</summary>
    private static string? Decode(string? receipt) =>
        receipt is null ? null : WebUtility.HtmlDecode(receipt).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];

    [LoggerMessage(Level = LogLevel.Information, Message = "MPA ← {Command} {RequestId} amount={Cents}")]
    private partial void LogSending(string command, string requestId, long? cents);

    [LoggerMessage(Level = LogLevel.Information, Message = "MPA → {Command} {RequestId}: {Status}")]
    private partial void LogReply(string command, string requestId, string? status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MPA reply for {Expected} carries requestId {Actual}")]
    private partial void LogRequestIdMismatch(string expected, string actual);

    [LoggerMessage(Level = LogLevel.Error, Message = "MPA {Command} {RequestId}: no usable answer, result unknown")]
    private partial void LogNoResponse(string command, string requestId, Exception ex);
}
