namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// End of sale. No button: back home by itself after a few seconds when everything went fine,
/// longer when there is something to read (refund, change not given, payment problem).
/// </summary>
public sealed class ThanksViewModel : ScreenViewModel
{
    private readonly ITimer _backHome;
    private readonly decimal _charged, _refunded, _owed, _balanceCharged, _credited;

    public ThanksViewModel(ShellViewModel shell, decimal charged, decimal refunded, decimal owed, bool paymentProblem,
        string? collectFrom = null, decimal balanceCharged = 0, decimal creditedToBalance = 0) : base(shell.L)
    {
        CollectFromText = collectFrom;
        _balanceCharged = balanceCharged;
        _credited = creditedToBalance;
        _charged = charged;
        _refunded = refunded;
        _owed = owed;
        PaymentProblem = paymentProblem;
        var options = shell.Context.Options.HomeScreen;
        Delay = TimeSpan.FromSeconds(IsAllGood ? options.ThanksSecondsSuccess : options.ThanksSecondsProblem);
        _backHome = shell.Context.Clock.CreateTimer(_ => shell.Ui.Post(() => { if (shell.Current == this) shell.GoHome(); }),
            null, Delay, Timeout.InfiniteTimeSpan);
    }

    public bool PaymentProblem { get; }

    /// <summary>Reminder of where the products are ("Vos produits sont dans : Machine 2").</summary>
    public string? CollectFromText { get; }
    public bool IsAllGood => _refunded == 0 && _owed == 0 && _credited == 0 && !PaymentProblem;
    public TimeSpan Delay { get; }

    /// <summary>Its own timer sends the customer home; no "are you still there?" here.</summary>
    public override bool AllowsInactivityTimeout => false;

    public string ChargedText => L.Format("Thanks.Charged", L.Money(_charged + _balanceCharged));

    /// <summary>"Dont 3,20 € pris sur votre solde".</summary>
    public string? BalanceChargedText => _balanceCharged > 0 ? L.Format("Thanks.FromBalance", L.Money(_balanceCharged)) : null;

    /// <summary>Change the coin changer could not give, added to the logged-in customer's balance instead.</summary>
    public string? CreditedText => _credited > 0 ? L.Format("Thanks.CreditedToBalance", L.Money(_credited)) : null;
    public string? RefundedText => _refunded > 0 ? L.Format("Thanks.Refunded", L.Money(_refunded)) : null;
    public string? OwedText => _owed > 0 ? L.Format("Thanks.Owed", L.Money(_owed)) : null;
    public string? ProblemText => PaymentProblem ? L["Thanks.CaptureProblem"] : null;

    public override void Dispose()
    {
        _backHome.Dispose();
        base.Dispose();
    }
}
