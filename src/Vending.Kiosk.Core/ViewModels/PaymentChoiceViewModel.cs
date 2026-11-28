using CommunityToolkit.Mvvm.Input;
using Vending.Application.Sales;

namespace Vending.Kiosk.Core.ViewModels;

public sealed partial class PaymentChoiceViewModel(ShellViewModel shell, IReadOnlyList<PaymentMethod> methods) : ScreenViewModel(shell.L)
{
    public bool CardAvailable { get; } = methods.Contains(PaymentMethod.Card);
    public bool CashAvailable { get; } = methods.Contains(PaymentMethod.Cash);
    public string TotalText => L.Money(shell.Cart?.TotalInclVat ?? 0);

    [RelayCommand] private void PayByCard() => shell.StartSale(PaymentMethod.Card);
    [RelayCommand] private void PayByCash() => shell.StartSale(PaymentMethod.Cash);
    [RelayCommand] private void Back() => shell.ShowCatalog();
}
