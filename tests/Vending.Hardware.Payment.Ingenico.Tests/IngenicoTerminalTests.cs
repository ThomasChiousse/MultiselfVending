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
        public event EventHandler<bool>? InitializationFinished;
        /// <summary>fin_initialisation's value; null = never raised.</summary>
        public bool? InitializationAnswer { get; set; } = true;

        // The vendor DLL answers on its own thread.
        private static void Later(Action a) => _ = Task.Run(async () => { await Task.Delay(10); a(); });

        public void Initialize(string portName)
        {
            Calls.Add($"init {portName}");
            if (InitializationAnswer is { } ok) Later(() => InitializationFinished?.Invoke(this, ok));
        }
        public void RequestState() { Calls.Add("etat"); if (State is { } s) Later(() => StateReceived?.Invoke(this, s)); }
        public void RequestSolvency(decimal amount) { Calls.Add($"solva {amount}"); if (OnSolvency(amount) is { } r) Later(() => SolvencyReceived?.Invoke(this, r)); }
        public void RequestRegistration(decimal amount) { Calls.Add($"enreg {amount}"); if (OnRegistration(amount) is { } r) Later(() => RegistrationReceived?.Invoke(this, r)); }
        public void StartSettlement() { Calls.Add("tlc"); Later(() => SettlementReceived?.Invoke(this, new IngenicoSettlement(true, "0"))); }
        public void Dispose() { }
    }

    private static IngenicoTerminal Create(FakeDriver driver) =>
        new(driver, new IngenicoOptions
        {
            PortName = "COM2", SolvencyTimeout = TimeSpan.FromMilliseconds(300), StateTimeout = TimeSpan.FromMilliseconds(300),
            InitializationTimeout = TimeSpan.FromMilliseconds(300), DelayAfterState = TimeSpan.FromMilliseconds(5),
        });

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
        Assert.Equal(["init COM2", "etat", "solva 10", "enreg 7.5"], driver.Calls);   // state first, like the old kiosk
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

    [Fact]
    public async Task A_terminal_that_never_confirms_initialisation_is_not_asked_and_initialised_again_next_time()
    {
        var driver = new FakeDriver { InitializationAnswer = null };
        using var terminal = Create(driver);
        var first = await terminal.AuthorizeAsync(5m);
        Assert.Equal(PaymentOutcome.NoResponse, first.Outcome);
        Assert.Equal(["init COM2"], driver.Calls);

        driver.InitializationAnswer = true;
        Assert.True((await terminal.AuthorizeAsync(5m)).IsApproved);
        Assert.Equal(["init COM2", "init COM2", "etat", "solva 5"], driver.Calls);
    }

    [Fact]
    public async Task A_terminal_refused_by_the_dll_licence_check_is_not_asked()
    {
        var driver = new FakeDriver { InitializationAnswer = false };
        using var terminal = Create(driver);
        Assert.Equal(PaymentOutcome.NoResponse, (await terminal.AuthorizeAsync(5m)).Outcome);
        Assert.Equal(["init COM2"], driver.Calls);
    }
}

public sealed class IngenicoLicenceTests
{
    [Fact]
    public void Missing_or_empty_licence_is_reported_and_a_present_one_is_not()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Contains("absent", IngenicoLicence.Problem(folder), StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(folder, "bleutec.txt"), " ");
            Assert.Contains("vide", IngenicoLicence.Problem(folder), StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(folder, "bleutec.txt"), "00000000000000000000000000000000");
            Assert.Null(IngenicoLicence.Problem(folder));
        }
        finally { Directory.Delete(folder, true); }
    }
}

public sealed class IngenicoTextSearchTests
{
    [Fact]
    public void Detects_ICU_which_hides_the_frame_markers_from_the_dll()
    {
        // Linux has no NLS: string search is ICU, exactly the case where CB.dll never sees the TPE's answers.
        if (!OperatingSystem.IsWindows()) Assert.NotNull(IngenicoTextSearch.Problem());
    }
}
