using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Application.Sales;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk.Core.ViewModels;

public enum SalePhase { Paying, Dispensing, Finishing, Problem }

public enum UnitState { Waiting, Falling, Delivered, Failed }

public sealed partial class SaleUnitViewModel(int productId, string name, string? imagePath, Localization.Localizer l) : ObservableObject
{
    public int ProductId { get; } = productId;
    public string Name { get; } = name;
    public string? ImagePath { get; } = imagePath;
    public string Initials { get; } = ProductTileViewModel.Initial(name);
    public Guid? AttemptId { get; set; }

    /// <summary>Machine the unit was (last) dispensed from, e.g. "Machine 2".</summary>
    [ObservableProperty] private string? _machineLabel;
    public int? Machine { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private UnitState _state;

    public string StateText => State switch
    {
        UnitState.Waiting => l["Unit.Waiting"],
        UnitState.Falling => l["Unit.Falling"],
        UnitState.Delivered => l["Unit.Delivered"],
        _ => l["Unit.Failed"],
    };
}

/// <summary>
/// Payment, then dispensing, on one screen. Problems (declined card, cancelled) offer retry / other means / back.
/// Implements <see cref="ISaleProgress"/>: progress arrives on background threads and is posted to the UI.
/// </summary>
public sealed partial class SaleViewModel : ScreenViewModel, ISaleProgress
{
    private readonly ShellViewModel _shell;
    private CashSale? _cash;

    public SaleViewModel(ShellViewModel shell, PaymentMethod method) : base(shell.L)
    {
        _shell = shell;
        Method = method;
        foreach (var (productId, count) in shell.Cart!.RequestedUnits())
            for (var i = 0; i < count; i++)
            {
                var product = shell.Product(productId);
                Units.Add(new SaleUnitViewModel(productId, product?.Name.Get(L.CatalogLanguage) ?? "?",
                    product is { ImagePaths.Count: > 0 } ? product.ImagePaths[0] : null, L));
            }
        TotalText = L.Money(shell.Cart.TotalInclVat);
    }

    public PaymentMethod Method { get; }
    public bool IsCash => Method == PaymentMethod.Cash;
    public ObservableCollection<SaleUnitViewModel> Units { get; } = [];
    public string TotalText { get; }

    [ObservableProperty] private SalePhase _phase = SalePhase.Paying;
    [ObservableProperty] private string _instruction = "";
    [ObservableProperty] private string? _insertedText;
    [ObservableProperty] private string? _remainingText;
    [ObservableProperty] private string? _problemText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _canCancel;

    public bool CanUseOtherPayment => _shell.AvailablePaymentMethods.Count > 1;

    /// <summary>Machines holding the customer's products, e.g. "Machine 1 et Machine 3".</summary>
    public string? CollectFromText => CollectFrom(_shell, Units);

    internal static string? CollectFrom(ShellViewModel shell, IEnumerable<SaleUnitViewModel> units)
    {
        var machines = units.Where(u => u.State == UnitState.Delivered && u.Machine is not null)
            .Select(u => u.Machine!.Value).Distinct().Order().Select(shell.Context.MachineLabel).ToList();
        if (machines.Count == 0) return null;
        var list = machines.Count == 1 ? machines[0] : string.Join(", ", machines[..^1]) + " " + shell.L["Common.And"] + " " + machines[^1];
        return shell.L.Format("Sale.CollectFrom", list);
    }

    /// <summary>Something is going on that the customer must wait for: the screen shows the running clock.</summary>
    public bool IsBusy => Phase is SalePhase.Dispensing or SalePhase.Finishing;

    partial void OnPhaseChanged(SalePhase value) => OnPropertyChanged(nameof(IsBusy));

    /// <summary>
    /// "Are you still there?" only where nothing is at stake: a problem message, or cash before the first coin.
    /// Never while a card is being read, products are falling, or coins are inserted.
    /// </summary>
    public override bool AllowsInactivityTimeout =>
        Phase == SalePhase.Problem || (Phase == SalePhase.Paying && _cash is { Session.Inserted: 0 });

    /// <summary>Leaving the screen before anything was paid (e.g. inactivity): stop accepting coins.</summary>
    public override void Dispose()
    {
        if (_cash is { } sale && !sale.Session.Paid.IsCompleted) _ = sale.CancelAsync();
        base.Dispose();
    }

    public void Start()
    {
        Phase = SalePhase.Paying;
        ProblemText = null;
        if (Method == PaymentMethod.Card) _ = RunCardAsync();
        else StartCash();
    }

    private async Task RunCardAsync()
    {
        Instruction = L["Sale.PresentCard"];
        var ctx = _shell.Context;
        CardSaleResult result;
        try
        {
            result = await ctx.Card!.RunAsync(_shell.Cart!, ctx.Inventory, ctx.DispenseInfo, ctx.Today, ctx.Journal, this).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            _shell.Ui.Post(() => ShowProblem(ex.Message));
            return;
        }

        _shell.Ui.Post(() =>
        {
            switch (result.Status)
            {
                case CardSaleStatus.NotAvailable:
                    _shell.CartNoLongerAvailable(result.Missing!);
                    break;
                case CardSaleStatus.PaymentNotAuthorized:
                    _shell.Context.Log?.PaymentProblem($"card {result.Authorization?.Outcome}");
                    ShowProblem(result.Authorization?.Outcome switch
                    {
                        PaymentOutcome.Declined => L["Sale.Declined"],
                        PaymentOutcome.Cancelled => L["Sale.Cancelled"],
                        _ => L["Sale.TerminalError"],
                    });
                    break;
                default:
                    MarkUndelivered();
                    var cardWhere = CollectFromText;
                    _shell.Context.Log?.CardSaleFinished(result.Status, result.Charged, result.Refunded, cardWhere);
                    _shell.ShowThanks(result.Charged, result.Refunded, 0, result.Status == CardSaleStatus.CaptureFailed, cardWhere);
                    break;
            }
        });
    }

    private void StartCash()
    {
        var ctx = _shell.Context;
        _cash = ctx.Cash!.Start(_shell.Cart!, ctx.Inventory, ctx.DispenseInfo, ctx.Today, out var notAvailable, ctx.Journal, this);
        if (_cash is null)
        {
            _shell.CartNoLongerAvailable(notAvailable!.Missing!);
            return;
        }
        Instruction = L["Sale.InsertCoins"];
        CanCancel = true;
        UpdateCash(0);
        _cash.Session.Progress += (_, inserted) => _shell.Ui.Post(() => UpdateCash(inserted));
        _ = FinishCashAsync(_cash);
    }

    private void UpdateCash(decimal inserted)
    {
        InsertedText = L.Format("Sale.Inserted", L.Money(inserted));
        RemainingText = L.Format("Sale.Remaining", L.Money(_cash?.Session.Remaining ?? 0));
    }

    private async Task FinishCashAsync(CashSale sale)
    {
        var result = await sale.Result.ConfigureAwait(false);
        _shell.Ui.Post(() =>
        {
            if (result.Status == CashSaleStatus.Cancelled)
            {
                _shell.Context.Log?.CashSaleFinished(CashSaleStatus.Cancelled, 0, result.Payout.Paid, result.Owed, null);
                if (result.Owed > 0) _shell.ShowThanks(0, 0, result.Owed, false);
                else ShowProblem(L["Sale.Cancelled"]);
                return;
            }
            MarkUndelivered();
            var where = CollectFromText;
            _shell.Context.Log?.CashSaleFinished(result.Status, result.Charged, result.Refunded, result.Owed, where);
            _shell.ShowThanks(result.Charged, result.Refunded, result.Owed, false, where);
        });
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private async Task CancelAsync()
    {
        CanCancel = false;
        if (_cash is not null) await _cash.CancelAsync().ConfigureAwait(true);
    }

    [RelayCommand] private void Retry() => Start();
    [RelayCommand] private void OtherPayment() => _shell.ShowPaymentChoice();
    [RelayCommand] private void BackToCart() => _shell.ShowCatalog();

    private void ShowProblem(string text)
    {
        CanCancel = false;
        ProblemText = text;
        Phase = SalePhase.Problem;
    }

    private void MarkUndelivered()
    {
        foreach (var u in Units.Where(u => u.State != UnitState.Delivered)) u.State = UnitState.Failed;
    }

    // ---- ISaleProgress (background threads) -------------------------------------------------------

    void ISaleProgress.Stage(SaleStage stage) => _shell.Ui.Post(() =>
    {
        switch (stage)
        {
            case SaleStage.Dispensing:
                Phase = SalePhase.Dispensing;
                CanCancel = false;
                Instruction = L["Sale.Dispensing"];
                break;
            case SaleStage.Completing:
                Phase = SalePhase.Finishing;
                Instruction = L["Sale.Finishing"];
                break;
        }
    });

    void ISaleProgress.UnitStarted(Guid attemptId, int productId, Domain.Stock.ChannelAddress channel) => _shell.Ui.Post(() =>
    {
        var unit = Units.FirstOrDefault(u => u.ProductId == productId && u.AttemptId is null && u.State == UnitState.Waiting);
        if (unit is null) return;
        unit.AttemptId = attemptId;
        unit.Machine = channel.Machine;
        unit.MachineLabel = _shell.Context.MachineLabel(channel.Machine);
        unit.State = UnitState.Falling;
    });

    void ISaleProgress.UnitLeftChannel(Guid attemptId) => _shell.Ui.Post(() =>
    {
        if (Units.FirstOrDefault(u => u.AttemptId == attemptId) is { } unit)
        {
            unit.State = UnitState.Delivered;
            Instruction = L["Sale.Collect"];
            OnPropertyChanged(nameof(CollectFromText));
        }
    });

    void ISaleProgress.UnitFinished(Guid attemptId, DispenseResult result) => _shell.Ui.Post(() =>
    {
        if (Units.FirstOrDefault(u => u.AttemptId == attemptId) is not { } unit || unit.State == UnitState.Delivered) return;
        if (result.Outcome == DispenseOutcome.Delivered) unit.State = UnitState.Delivered;
        else
        {
            // May be retried from another channel: free the unit for the next attempt of this product.
            unit.AttemptId = null;
            unit.State = UnitState.Waiting;
        }
    });
}
