using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Payment.Ingenico;

public sealed class IngenicoOptions
{
    public required string PortName { get; init; }
    public TimeSpan StateTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Solvency waits for the customer to present a card.</summary>
    public TimeSpan SolvencyTimeout { get; init; } = TimeSpan.FromSeconds(120);
    public TimeSpan RegistrationTimeout { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan SettlementTimeout { get; init; } = TimeSpan.FromMinutes(3);
}

/// <summary>
/// Ingenico terminal (IUP250 / Self 4000) through the vendor DLL. Solvency = pre-authorisation,
/// registration = debit of the final amount. The DLL keeps the pending transaction internally,
/// so the authorisation has no reference of its own.
/// </summary>
public sealed partial class IngenicoTerminal : IPaymentTerminal, IDisposable
{
    private const string DllHeldReference = "ingenico-dll";

    private readonly IIngenicoDriver _driver;
    private readonly IngenicoOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;

    public IngenicoTerminal(IIngenicoDriver driver, IngenicoOptions options, ILogger<IngenicoTerminal>? logger = null)
    {
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Name => $"Ingenico ({_options.PortName})";

    public async Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var state = await RunAsync<IngenicoState>(
            h => _driver.StateReceived += h, h => _driver.StateReceived -= h,
            _driver.RequestState, _options.StateTimeout, cancellationToken).ConfigureAwait(false);
        return state is null
            ? new TerminalStatus(false, "No answer")
            : new TerminalStatus(state.IsReady, $"dispo={state.Availability} carte={state.Card} etat={state.State} peri={state.Peripherals}");
    }

    public async Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var reply = await RunAsync<IngenicoReply>(
            h => _driver.SolvencyReceived += h, h => _driver.SolvencyReceived -= h,
            () => _driver.RequestSolvency(amount), _options.SolvencyTimeout, cancellationToken).ConfigureAwait(false);

        if (reply is null) return new CardAuthorization(PaymentOutcome.NoResponse, amount, Message: "No answer from terminal");
        if (reply.IsOk) return new CardAuthorization(PaymentOutcome.Approved, amount, DllHeldReference);
        LogRefused("solvabilité", reply.ReportCode, reply.Diagnostic);
        return new CardAuthorization(PaymentOutcome.Declined, amount, Message: $"CR {reply.ReportCode} diag {reply.Diagnostic}");
    }

    public async Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentOutOfRangeException.ThrowIfNegative(finalAmount);
        if (!authorization.IsApproved) throw new InvalidOperationException("Only an approved authorisation can be completed.");
        if (finalAmount > authorization.Amount)
            throw new ArgumentOutOfRangeException(nameof(finalAmount), "Cannot debit more than was authorised.");

        var reply = await RunAsync<IngenicoRegistration>(
            h => _driver.RegistrationReceived += h, h => _driver.RegistrationReceived -= h,
            () => _driver.RequestRegistration(finalAmount), _options.RegistrationTimeout, cancellationToken).ConfigureAwait(false);

        if (reply is null) return new CardCompletion(PaymentOutcome.NoResponse, finalAmount, Message: "No answer from terminal");
        if (reply.IsOk) return new CardCompletion(PaymentOutcome.Approved, finalAmount, null, reply.CustomerReceipt, reply.MerchantReceipt);

        // A 0 € registration is answered "6": nothing was debited, which is exactly what a release means.
        if (finalAmount == 0 && reply.IsZeroAmount) return new CardCompletion(PaymentOutcome.Approved, 0m);

        LogRefused("enregistrement", reply.ReportCode, null);
        return new CardCompletion(PaymentOutcome.Declined, finalAmount, Message: $"CR {reply.ReportCode}");
    }

    public async Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default)
    {
        var reply = await RunAsync<IngenicoSettlement>(
            h => _driver.SettlementReceived += h, h => _driver.SettlementReceived -= h,
            _driver.StartSettlement, _options.SettlementTimeout, cancellationToken).ConfigureAwait(false);
        return reply is null ? new SettlementResult(false, "No answer") : new SettlementResult(reply.Success, reply.ReportCode);
    }

    /// <summary>Sends one request and waits for its single answer event. Null on timeout.</summary>
    private async Task<T?> RunAsync<T>(Action<EventHandler<T>> subscribe, Action<EventHandler<T>> unsubscribe,
        Action request, TimeSpan timeout, CancellationToken ct) where T : class
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? _, T e) => tcs.TrySetResult(e);
        subscribe(Handler);
        try
        {
            if (!_initialized)
            {
                _driver.Initialize(_options.PortName);
                _initialized = true;
            }
            request();
            return await tcs.Task.WaitAsync(timeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            LogTimeout(typeof(T).Name, timeout);
            return null;
        }
        finally
        {
            unsubscribe(Handler);
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _driver.Dispose();
        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ingenico refused {Step}: CR {Code} diag {Diag}")]
    private partial void LogRefused(string step, string code, string? diag);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ingenico: no {Reply} within {Timeout}")]
    private partial void LogTimeout(string reply, TimeSpan timeout);
}
