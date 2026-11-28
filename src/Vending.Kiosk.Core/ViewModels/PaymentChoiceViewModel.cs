using CommunityToolkit.Mvvm.Input;
using Vending.Application.Sales;
using Vending.Domain.Sales;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>Order recap, payment means, and "would you like a ticket?".</summary>
public sealed partial class PaymentChoiceViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public PaymentChoiceViewModel(ShellViewModel shell, IReadOnlyList<PaymentMethod> methods) : base(shell.L)
    {
        _shell = shell;
        CardAvailable = methods.Contains(PaymentMethod.Card);
        CashAvailable = methods.Contains(PaymentMethod.Cash);
        shell.PropertyChanged += OnShellChanged;
    }

    public bool CardAvailable { get; }
    public bool CashAvailable { get; }
    public string TotalText => L.Money(_shell.Cart?.TotalInclVat ?? 0);

    public IReadOnlyList<RecapLineViewModel> Lines => _shell.Cart?.Lines.Select(line => line switch
    {
        ProductLine p => new RecapLineViewModel(p.Product.Name.Get(L.CatalogLanguage), null,
            $"{p.Quantity} × {L.Money(p.Price.Final)}", L.Money(p.TotalInclVat),
            p.Product.ImagePaths.Count > 0 ? p.Product.ImagePaths[0] : null, false),
        MenuLine m => new RecapLineViewModel(m.Menu.Name.Get(L.CatalogLanguage),
            string.Join(", ", m.Choices.Select(c => c.Product.Name.Get(L.CatalogLanguage))),
            $"1 × {L.Money(m.Price)}", L.Money(m.TotalInclVat), m.Menu.ImagePath, true),
        _ => throw new NotSupportedException(),
    }).ToList() ?? [];

    /// <summary>The ticket question only makes sense when a printer is installed.</summary>
    public bool AsksForReceipt => _shell.Context.Options.Receipt.PrinterInstalled;
    public bool WantsReceipt => _shell.WantsReceipt;

    [RelayCommand] private void ReceiptYes() => _shell.WantsReceipt = true;
    [RelayCommand] private void ReceiptNo() => _shell.WantsReceipt = false;

    [RelayCommand] private void PayByCard() => _shell.StartSale(PaymentMethod.Card);
    [RelayCommand] private void PayByCash() => _shell.StartSale(PaymentMethod.Cash);
    [RelayCommand] private void Back() => _shell.ShowCatalog();

    private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.WantsReceipt)) OnPropertyChanged(nameof(WantsReceipt));
    }

    public override void Dispose()
    {
        _shell.PropertyChanged -= OnShellChanged;
        base.Dispose();
    }
}
