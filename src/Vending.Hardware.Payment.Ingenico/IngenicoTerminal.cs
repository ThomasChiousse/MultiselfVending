using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Payment.Ingenico;

public sealed class IngenicoOptions
{
    public required string PortName { get; init; }
    public TimeSpan StateTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Wait for the DLL's "fin_initialisation" after initialize().</summary>
    public TimeSpan InitializationTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The previous kiosk always asked the state first, then waited 1 s before the solvency request.</summary>
    public TimeSpan DelayAfterState { get; init; } = TimeSpan.FromSeconds(1);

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

        // Same sequence as the previous kiosk: state, 1 s, then solvency.
        var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        LogStateBeforeSolvency(status.IsReady, status.Detail ?? "");
        // The DLL ignores every request until it has accepted the terminal: no point asking.
        if (!_initialized) return new CardAuthorization(PaymentOutcome.NoResponse, amount, Message: "Terminal not usable");
        await Task.Delay(_options.DelayAfterState, cancellationToken).ConfigureAwait(false);

        LogSolvencyRequested(amount);
        var reply = await RunAsync<IngenicoReply>(
            h => _driver.SolvencyReceived += h, h => _driver.SolvencyReceived -= h,
            () => _driver.RequestSolvency(amount), _options.SolvencyTimeout, cancellationToken).ConfigureAwait(false);

        if (reply is null) return new CardAuthorization(PaymentOutcome.NoResponse, amount, Message: "No answer from terminal");
        LogAnswer("solvabilité", reply.ReportCode, reply.Diagnostic);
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

        LogRegistrationRequested(finalAmount);
        var reply = await RunAsync<IngenicoRegistration>(
            h => _driver.RegistrationReceived += h, h => _driver.RegistrationReceived -= h,
            () => _driver.RequestRegistration(finalAmount), _options.RegistrationTimeout, cancellationToken).ConfigureAwait(false);

        if (reply is null) return new CardCompletion(PaymentOutcome.NoResponse, finalAmount, Message: "No answer from terminal");
        LogAnswer("enregistrement", reply.ReportCode, null);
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
                // Not usable = every request would be silently ignored by the DLL. Tried again next time.
                _initialized = await InitializeAsync(ct).ConfigureAwait(false);
                if (!_initialized) return null;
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

    /// <summary>
    /// initialize() on the port, then waits for the DLL's "fin_initialisation" (logged either way).
    /// True only when the DLL accepted the terminal: it asks the TPE its number and checks it against
    /// bleutec.txt (licence file next to the exe); until then it ignores every request.
    /// </summary>
    private async Task<bool> InitializeAsync(CancellationToken ct)
    {
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? _, bool ok) => finished.TrySetResult(ok);
        _driver.InitializationFinished += Handler;
        try
        {
            LogInitializing(_options.PortName, System.Globalization.CultureInfo.CurrentCulture.Name,
                IngenicoTextSearch.Problem() is null ? "OK (NLS)" : "BROKEN (ICU): the DLL cannot read the TPE's frames");
            _driver.Initialize(_options.PortName);
            try
            {
                var ok = await finished.Task.WaitAsync(_options.InitializationTimeout, ct).ConfigureAwait(false);
                if (ok) LogInitialized();
                else LogRefusedByDll();
                return ok;
            }
            catch (TimeoutException)
            {
                LogInitializationSilent(_options.InitializationTimeout);
                return false;
            }
        }
        finally
        {
            _driver.InitializationFinished -= Handler;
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingenico: initialize on {Port} (culture {Culture}, frame search {FrameSearch})")]
    private partial void LogInitializing(string port, string culture, string frameSearch);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingenico: fin_initialisation = True, terminal usable")]
    private partial void LogInitialized();

    [LoggerMessage(Level = LogLevel.Error, Message = "Ingenico: fin_initialisation = False, the DLL refuses the terminal: " +
        "bleutec.txt missing next to the exe or made for another TPE, port busy, or no answer from the TPE. Card payment unavailable, retried at the next payment")]
    private partial void LogRefusedByDll();

    [LoggerMessage(Level = LogLevel.Error, Message = "Ingenico: no fin_initialisation within {Timeout}: the TPE did not answer the DLL " +
        "(port, cable, or system not in NLS globalization mode). Card payment unavailable, retried at the next payment")]
    private partial void LogInitializationSilent(TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingenico: state before solvency: ready = {Ready} ({Detail})")]
    private partial void LogStateBeforeSolvency(bool ready, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingenico: TPE_demande_solvabilite({Amount})")]
    private partial void LogSolvencyRequested(decimal amount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingenico: TPE_demande_enregistrement({Amount})")]
    private partial void LogRegistrationRequested(decimal amount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingenico: answer to {Request}: CR {Code}, diag {Diagnostic}")]
    private partial void LogAnswer(string request, string code, string? diagnostic);
}
