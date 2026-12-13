using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// "Produit réservé aux majeurs": scan the face (ICU), or log in (QR code to the reader or code typed), with
/// how to create an account. When allowed, the action that was asked (add to cart, open the sheet) goes on.
/// </summary>
public sealed partial class AgeCheckViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;
    private readonly Action _action;
    private ITimer? _progressTimer;

    public AgeCheckViewModel(ShellViewModel shell, Product product, Action action) : base(shell.L)
    {
        _shell = shell;
        _action = action;
        Product = product;
    }

    public Product Product { get; }
    public string Title => L.Format("Age.Title", Product.MinimumAge ?? 18);
    public string ProductName => Product.Name.Get(L.CatalogLanguage);

    public bool CanScan => _shell.HasAgeCamera && _shell.AgeScansLeft > 0;
    public bool CanLogin => _shell.AccountsEnabled;
    public bool ShowsTutorial => _shell.AccountsEnabled && _shell.Context.Options.Features.MobileApp;
    public string? ManagerCreatesAccountsText =>
        _shell.AccountsEnabled && !_shell.Context.Options.Features.MobileApp ? L["Age.AskTheManager"] : null;
    public string Hint => (CanScan, CanLogin) switch
    {
        (true, true) => L["Age.HintScanOrLogin"],
        (true, false) => L["Age.HintScan"],
        (false, true) => L["Age.HintLogin"],
        _ => L["Age.HintNone"],
    };

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(BackCommand), nameof(LoginCommand))]
    private bool _scanning;

    /// <summary>0–100 while scanning.</summary>
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string? _errorText;

    /// <summary>Scans are not interrupted by "are you still there?".</summary>
    public override bool AllowsInactivityTimeout => !Scanning;

    private bool NotScanning => !Scanning;

    [RelayCommand(CanExecute = nameof(NotScanning))]
    private async Task ScanAsync()
    {
        if (!CanScan) return;
        Scanning = true;
        ErrorText = null;
        Progress = 0;
        _shell.Touch();
        var started = _shell.Context.Clock.GetTimestamp();
        var duration = TimeSpan.FromSeconds(_shell.Context.Options.AgeCheck.IcuScanSeconds);
        _progressTimer = _shell.Context.Clock.CreateTimer(_ => _shell.Ui.Post(() =>
        {
            if (Scanning) Progress = Math.Min(100, _shell.Context.Clock.GetElapsedTime(started) / duration * 100);
        }), null, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100));

        int? age;
        try
        {
            age = await _shell.ScanAgeAsync().ConfigureAwait(true);
        }
        finally
        {
            _progressTimer.Dispose();
            _progressTimer = null;
            Scanning = false;
            _shell.Touch();
        }

        if (_shell.CanBuy(Product))
        {
            Progress = 100;
            Allowed();
            return;
        }
        Progress = 0;
        ErrorText = age is null ? L["Age.NoFace"] : L["Age.NotConfirmed"];
        OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(Hint));
    }

    [RelayCommand(CanExecute = nameof(NotScanning))]
    private void Login() => _shell.LoginForAge(this, _action);

    [RelayCommand]
    private void HowToCreateAccount() => _shell.ShowAccountTutorial();

    [RelayCommand(CanExecute = nameof(NotScanning))]
    private void Back() => _shell.EndAgeCheck(this, null);

    /// <summary>A QR code read while the popup is open did not log in.</summary>
    public void LoginFailed(string text) => ErrorText = text;

    /// <summary>Logged in or scan passed: the popup closes and the action goes on.</summary>
    internal void Allowed() => _shell.EndAgeCheck(this, _action);

    public override void Dispose()
    {
        _progressTimer?.Dispose();
        base.Dispose();
    }
}
