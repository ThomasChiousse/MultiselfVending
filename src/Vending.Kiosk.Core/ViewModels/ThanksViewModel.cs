using CommunityToolkit.Mvvm.Input;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>End of sale. Goes back home by itself after a short delay.</summary>
public sealed partial class ThanksViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;
    private readonly ITimer _backHome;
    private readonly decimal _charged, _refunded, _owed;

    public ThanksViewModel(ShellViewModel shell, decimal charged, decimal refunded, decimal owed, bool paymentProblem) : base(shell.L)
    {
        _shell = shell;
        _charged = charged;
        _refunded = refunded;
        _owed = owed;
        PaymentProblem = paymentProblem;
        _backHome = shell.Context.Clock.CreateTimer(_ => shell.Ui.Post(() => { if (shell.Current == this) shell.GoHome(); }),
            null, AutoReturn, Timeout.InfiniteTimeSpan);
    }

    public static readonly TimeSpan AutoReturn = TimeSpan.FromSeconds(15);

    public bool PaymentProblem { get; }
    public string ChargedText => L.Format("Thanks.Charged", L.Money(_charged));
    public string? RefundedText => _refunded > 0 ? L.Format("Thanks.Refunded", L.Money(_refunded)) : null;
    public string? OwedText => _owed > 0 ? L.Format("Thanks.Owed", L.Money(_owed)) : null;
    public string? ProblemText => PaymentProblem ? L["Thanks.CaptureProblem"] : null;

    [RelayCommand]
    private void NewOrder() => _shell.GoHome();

    public override void Dispose()
    {
        _backHome.Dispose();
        base.Dispose();
    }
}
