using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Payment.Ingenico.Tests;

public class IngenicoTerminalTests
{
    private sealed class FakeDriver : IIngenicoDriver
    {
        public Func<decimal, IngenicoReply?> OnSolvency { get; set; } = _ => new IngenicoReply("0");
        public Func<decimal, IngenicoRegistration?> OnRegistration { get; set; } = _ => new IngenicoRegistration("0", "ticket client", "ticket commercant");
        public IngenicoState? State { get; set; } = new(true, 0, 0, 0, 0);
        public List<string> Calls { get; } = [];

        public event EventHandler<IngenicoState>? StateReceived;
        public event EventHandler<IngenicoReply>? SolvencyReceived;
        public event EventHandler<IngenicoRegistration>? RegistrationReceived;
        public event EventHandler<IngenicoSettlement>? SettlementReceived;

        // The vendor DLL answers on its own thread.
        private static void Later(Action a) => _ = Task.Run(async () => { await Task.Delay(10); a(); });

        public void Initialize(string portName) => Calls.Add($"init {portName}");
        public void RequestState() { Calls.Add("etat"); if (State is { } s) Later(() => StateReceived?.Invoke(this, s)); }
        public void RequestSolvency(decimal amount) { Calls.Add($"solva {amount}"); if (OnSolvency(amount) is { } r) Later(() => SolvencyReceived?.Invoke(this, r)); }
        public void RequestRegistration(decimal amount) { Calls.Add($"enreg {amount}"); if (OnRegistration(amount) is { } r) Later(() => RegistrationReceived?.Invoke(this, r)); }
        public void StartSettlement() { Calls.Add("tlc"); Later(() => SettlementReceived?.Invoke(this, new IngenicoSettlement(true, "0"))); }
        public void Dispose() { }
    }

    private static IngenicoTerminal Create(FakeDriver driver) =>
        new(driver, new IngenicoOptions { PortName = "COM2", SolvencyTimeout = TimeSpan.FromMilliseconds(300), StateTimeout = TimeSpan.FromMilliseconds(300) });

    [Fact]
    public async Task Pre_auth_then_registration_of_the_final_amount()
    {
        var driver = new FakeDriver();
        using var terminal = Create(driver);

        var auth = await terminal.AuthorizeAsync(10m);
        var done = await terminal.CompleteAsync(auth, 7.5m);

        Assert.True(auth.IsApproved);
        Assert.True(done.IsApproved);
        Assert.Equal("ticket client", done.CustomerReceipt);
        Assert.Equal(["init COM2", "solva 10", "enreg 7.5"], driver.Calls);
    }

    [Fact]
    public async Task Zero_registration_answered_6_is_a_successful_release()
    {
        var driver = new FakeDriver { OnRegistration = a => new IngenicoRegistration(a == 0 ? "6" : "0", null, null) };
        using var terminal = Create(driver);
        var auth = await terminal.AuthorizeAsync(4m);
        var release = await terminal.CompleteAsync(auth, 0m);
        Assert.True(release.IsApproved);
        Assert.Equal(0m, release.Amount);
    }

    [Fact]
    public async Task Refused_solvency_is_declined_with_codes()
    {
        var driver = new FakeDriver { OnSolvency = _ => new IngenicoReply("2", "51") };
        using var terminal = Create(driver);
        var auth = await terminal.AuthorizeAsync(3m);
        Assert.Equal(PaymentOutcome.Declined, auth.Outcome);
        Assert.Contains("51", auth.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_answer_is_no_response()
    {
        var driver = new FakeDriver { OnSolvency = _ => null };
        using var terminal = Create(driver);
        Assert.Equal(PaymentOutcome.NoResponse, (await terminal.AuthorizeAsync(3m)).Outcome);
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, false)]
    [InlineData(false, 0, false)]
    public async Task Status_is_ready_only_when_all_codes_are_zero(bool success, int card, bool ready)
    {
        var driver = new FakeDriver { State = new IngenicoState(success, 0, card, 0, 0) };
        using var terminal = Create(driver);
        Assert.Equal(ready, (await terminal.GetStatusAsync()).IsReady);
    }
}
