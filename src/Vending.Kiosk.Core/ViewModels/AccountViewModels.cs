using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// "Se connecter": show the account's QR code to the reader, or type the code under it on the screen keyboard.
/// </summary>
public sealed partial class LoginViewModel(ShellViewModel shell) : ScreenViewModel(shell.L)
{
    public const int MaxLength = 30;

    /// <summary>Keys of the screen keyboard: digits then letters (account codes are upper-case letters and digits).</summary>
    public static IReadOnlyList<string> DigitKeys { get; } = [.. "1234567890".Select(c => c.ToString())];
    public static IReadOnlyList<IReadOnlyList<string>> LetterRows { get; } =
        [[.. "AZERTYUIOP".Select(c => c.ToString())], [.. "QSDFGHJKLM".Select(c => c.ToString())], [.. "WXCVBN".Select(c => c.ToString())]];

    public bool HasScanner => shell.Context.Scanner is not null;

    /// <summary>Accounts are created in the mobile app (otherwise the manager creates them in the backoffice).</summary>
    public bool MobileApp => shell.Context.Options.Features.MobileApp;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ValidateCommand))]
    private string _code = "";

    [ObservableProperty] private string? _errorText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ValidateCommand))]
    private bool _busy;

    [RelayCommand]
    private void Key(string key)
    {
        shell.Touch();
        ErrorText = null;
        if (Code.Length < MaxLength) Code += key;
    }

    [RelayCommand]
    private void Backspace()
    {
        shell.Touch();
        if (Code.Length > 0) Code = Code[..^1];
    }

    [RelayCommand]
    private void Clear()
    {
        shell.Touch();
        Code = "";
        ErrorText = null;
    }

    private bool CanValidate => !Busy && Code.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanValidate))]
    private void Validate() => Submit(Code);

    /// <summary>Typed code or code read by the QR reader.</summary>
    public void Submit(string code)
    {
        if (Busy || string.IsNullOrWhiteSpace(code)) return;
        Busy = true;
        ErrorText = null;
        shell.LogIn(code, error =>
        {
            Busy = false;
            ErrorText = error;
        });
    }

    [RelayCommand]
    private void HowToCreateAccount() => shell.ShowAccountTutorial();

    [RelayCommand]
    private void Back() => shell.GoHome("login cancelled");
}

/// <summary>Code of the account, asked before the balance is used.</summary>
public sealed partial class PinPadViewModel(ShellViewModel shell, Action unlocked) : ScreenViewModel(shell.L)
{
    public const int MaxLength = 8;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mask))]
    [NotifyCanExecuteChangedFor(nameof(ValidateCommand))]
    private string _pin = "";

    [ObservableProperty] private string? _errorText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ValidateCommand))]
    private bool _busy;

    /// <summary>One dot per digit typed (the code itself is never shown).</summary>
    public string Mask => new('●', Pin.Length);

    public string Title => L.Format("Pin.Title", shell.CustomerName ?? "");

    [RelayCommand]
    private void Digit(string digit)
    {
        shell.Touch();
        ErrorText = null;
        if (Pin.Length < MaxLength) Pin += digit;
    }

    [RelayCommand]
    private void Backspace()
    {
        shell.Touch();
        if (Pin.Length > 0) Pin = Pin[..^1];
    }

    private bool CanValidate => !Busy && Pin.Length > 0;

    [RelayCommand(CanExecute = nameof(CanValidate))]
    private async Task ValidateAsync()
    {
        Busy = true;
        var ok = await shell.CheckPinAsync(Pin).ConfigureAwait(true);
        Busy = false;
        Pin = "";
        if (!ReferenceEquals(shell.Overlay, this)) return;
        if (ok)
        {
            shell.CloseOverlay();
            unlocked();
        }
        else if (shell.BalanceLocked)
        {
            shell.ShowMessage(L["Account.PinLocked"]);
        }
        else
        {
            ErrorText = L.Format("Pin.Wrong", shell.PinAttemptsLeft);
        }
    }

    [RelayCommand]
    private void Cancel() => shell.CloseOverlay();
}

/// <summary>"Comment créer un compte": steps, the web app's QR code, what an account gives.</summary>
public sealed partial class AccountTutorialViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public AccountTutorialViewModel(ShellViewModel shell) : base(shell.L)
    {
        _shell = shell;
        PhoneImage = "media/account/phone.png";
        QrImage = "media/account/qrcode.png";
    }

    public IReadOnlyList<TutorialStep> Steps => [new(1, L["Tutorial.Step1"]), new(2, L["Tutorial.Step2"]), new(3, L["Tutorial.Step3"])];
    public IReadOnlyList<string> Features => [L["Tutorial.Feature1"], L["Tutorial.Feature2"], L["Tutorial.Feature3"], L["Tutorial.Feature4"]];

    /// <summary>Pictures next to the exe (media/account, copied from the project's media folder): the phone and the web app's QR code.</summary>
    public string PhoneImage { get; }
    public string QrImage { get; }

    [RelayCommand]
    private void Login() => _shell.ShowLogin();

    [RelayCommand]
    private void Back()
    {
        if (_shell.Cart is null) _shell.GoHome("tutorial closed");
        else _shell.ShowCatalog();
    }
}

public sealed record TutorialStep(int Number, string Text);
