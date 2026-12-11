using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Catalog;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>A run of identical units in the channel (front first).</summary>
public sealed record BatchRowViewModel(int Index, string Name, string? ImagePath, int Quantity, string ExpiryText, bool IsExpired, bool IsFront);

public sealed record ProductChoiceViewModel(Product Product, string Name, string? ImagePath);

/// <summary>
/// One channel (the old WindowInsertionJofemarSelected): what is in it front to back, quantities and expiry
/// dates, add a product behind, empty it, unblock it, dispense one unit to test.
/// Every change is saved immediately.
/// </summary>
public sealed partial class ChannelEditorViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;
    private readonly ManagerViewModel _manager;

    public ChannelEditorViewModel(ShellViewModel shell, ManagerViewModel manager, ChannelAddress address) : base(shell.L)
    {
        _shell = shell;
        _manager = manager;
        Address = address;
        var names = shell.Context.Catalog.Products.Values.Where(p => p.IsActive).Select(p => p.Name.Get(L.CatalogLanguage)).ToList();
        Letters = names.Where(n => n.Length > 0).Select(n => char.ToUpperInvariant(n[0]).ToString()).Distinct().Order(StringComparer.Ordinal).ToList();
        Build();
        SelectLetter(Letters.Count > 0 ? Letters[0] : null);
    }

    public ChannelAddress Address { get; }
    public string Title => $"{_shell.Context.MachineLabel(Address.Machine)} · {L.Format("Manager.Tray", Address.Tray - 10)} · {L.Format("Manager.Channel", Address.Channel + 1)}";

    public ObservableCollection<BatchRowViewModel> Batches { get; } = [];
    public IReadOnlyList<string> Letters { get; }
    public ObservableCollection<ProductChoiceViewModel> Products { get; } = [];

    [ObservableProperty] private string? _selectedLetter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedProductName))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private ProductChoiceViewModel? _selectedProduct;

    public string SelectedProductName => SelectedProduct?.Name ?? L["Editor.ChooseProduct"];

    [ObservableProperty] private int _addQuantity = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddExpiryText))]
    private DateOnly? _addExpiry;

    public string AddExpiryText => AddExpiry is { } d ? d.ToString("dd/MM/yyyy", L.Culture) : L["Editor.NoExpiry"];

    [ObservableProperty] private bool _isBlocked;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string? _statusText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand), nameof(DispenseOneCommand), nameof(ClearCommand))]
    private bool _isBusy;

    /// <summary>Manager overlays follow the manager's own 4-minute rule.</summary>
    public override bool AllowsInactivityTimeout => false;

    private StockAdministration Admin => _shell.Context.Admin ?? throw new InvalidOperationException("Stock administration unavailable.");

    private void Build()
    {
        var today = _shell.Context.Today;
        var channel = _shell.Context.Inventory.Channels.FirstOrDefault(c => c.Address == Address);
        Batches.Clear();
        var index = 0;
        foreach (var b in channel?.Batches ?? [])
        {
            var p = _shell.Product(b.ProductId);
            Batches.Add(new BatchRowViewModel(index, p?.Name.Get(L.CatalogLanguage) ?? $"#{b.ProductId}",
                p is { ImagePaths.Count: > 0 } ? p.ImagePaths[0] : null, b.Quantity,
                b.ExpiresOn is { } e ? e.ToString("dd/MM/yyyy", L.Culture) : L["Editor.NoExpiry"], b.IsExpired(today), index == 0));
            index++;
        }
        IsBlocked = channel?.IsBlocked == true;
        IsEmpty = Batches.Count == 0;
    }

    [RelayCommand]
    private void SelectLetter(string? letter)
    {
        SelectedLetter = letter;
        Products.Clear();
        foreach (var p in _shell.Context.Catalog.Products.Values.Where(p => p.IsActive)
                     .Select(p => new ProductChoiceViewModel(p, p.Name.Get(L.CatalogLanguage), p.ImagePaths.Count > 0 ? p.ImagePaths[0] : null))
                     .Where(p => letter is null || p.Name.StartsWith(letter, StringComparison.CurrentCultureIgnoreCase))
                     .OrderBy(p => p.Name, StringComparer.CurrentCulture))
            Products.Add(p);
    }

    [RelayCommand]
    private void ChooseProduct(ProductChoiceViewModel product)
    {
        SelectedProduct = product;
        // Perishables get a date to confirm; others none.
        AddExpiry = product.Product.IsPerishable ? _shell.Context.Today.AddDays(3) : null;
    }

    [RelayCommand] private void AddQuantityUp() => AddQuantity++;
    [RelayCommand] private void AddQuantityDown() => AddQuantity = Math.Max(1, AddQuantity - 1);
    [RelayCommand] private void AddExpiryLater() => AddExpiry = (AddExpiry ?? _shell.Context.Today).AddDays(1);
    [RelayCommand] private void AddExpiryEarlier() => AddExpiry = (AddExpiry ?? _shell.Context.Today).AddDays(-1);
    [RelayCommand] private void NoExpiry() => AddExpiry = null;

    private bool CanAdd() => SelectedProduct is not null && !IsBusy;

    /// <summary>Shown when the units being added expire before the same product already in the channel.</summary>
    [ObservableProperty] private string? _addWarning;

    /// <summary>
    /// Adds behind. Units that expire sooner than the same product already in the channel would be sold last:
    /// the manager is asked to confirm first.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private Task AddAsync()
    {
        var conflict = AddExpiry is { } added
            ? _shell.Context.Inventory.Channels.FirstOrDefault(c => c.Address == Address)?.Batches
                .Where(b => b.ProductId == SelectedProduct!.Product.Id && b.ExpiresOn is { } e && e > added)
                .Select(b => b.ExpiresOn).Max()
            : null;
        if (conflict is { } later)
        {
            AddWarning = L.Format("Editor.FresherBehind", SelectedProduct!.Name,
                AddExpiry!.Value.ToString("dd/MM/yyyy", L.Culture), later.ToString("dd/MM/yyyy", L.Culture));
            return Task.CompletedTask;
        }
        return ConfirmAddAsync();
    }

    [RelayCommand]
    private Task ConfirmAddAsync()
    {
        AddWarning = null;
        var product = SelectedProduct!;
        return Run(() => Admin.LoadAtBackAsync(Address, product.Product.Id, AddQuantity, AddExpiry));
    }

    [RelayCommand]
    private void CancelAdd() => AddWarning = null;

    [RelayCommand] private Task IncreaseAsync(BatchRowViewModel row) => Run(() => Admin.SetQuantityAsync(Address, row.Index, row.Quantity + 1));
    [RelayCommand] private Task DecreaseAsync(BatchRowViewModel row) => Run(() => Admin.SetQuantityAsync(Address, row.Index, row.Quantity - 1));
    [RelayCommand] private Task RemoveAsync(BatchRowViewModel row) => Run(() => Admin.RemoveBatchAsync(Address, row.Index));

    [RelayCommand]
    private Task ExpiryLaterAsync(BatchRowViewModel row) => Run(() => Admin.SetExpiryAsync(Address, row.Index, Expiry(row).AddDays(1)));

    [RelayCommand]
    private Task ExpiryEarlierAsync(BatchRowViewModel row) => Run(() => Admin.SetExpiryAsync(Address, row.Index, Expiry(row).AddDays(-1)));

    private DateOnly Expiry(BatchRowViewModel row) =>
        _shell.Context.Inventory.Channels.First(c => c.Address == Address).Batches[row.Index].ExpiresOn ?? _shell.Context.Today;

    private bool CanAct() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task ClearAsync() => Run(() => Admin.ClearAsync(Address));

    [RelayCommand]
    private Task UnblockAsync() => Run(() => Admin.SetBlockedAsync(Address, false));

    /// <summary>Test dispense / ejection of the front unit (recorded as an ejection, not a sale).</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task DispenseOneAsync()
    {
        IsBusy = true;
        StatusText = L["Editor.Dispensing"];
        try
        {
            var result = await Admin.DispenseOneAsync(Address).ConfigureAwait(true);
            StatusText = result.Outcome == DispenseOutcome.Delivered ? L["Editor.Dispensed"] : L.Format("Editor.NotDispensed", result.Detail);
        }
#pragma warning disable CA1031 // shown on screen, never closes the kiosk
        catch (Exception ex)
#pragma warning restore CA1031
        {
            StatusText = L["Manager.MachineNotAnswering"];
            _shell.Context.Log?.HardwareCommandFailed("test dispense", Address.Machine, ex.Message);
        }
        finally
        {
            IsBusy = false;
            Build();
        }
    }

    [RelayCommand]
    private void Close()
    {
        _shell.CloseOverlay();
        _manager.Refresh();
    }

    private async Task Run(Func<Task> change)
    {
        IsBusy = true;
        try
        {
            await change().ConfigureAwait(true);
            StatusText = null;
        }
#pragma warning disable CA1031 // shown on screen, never closes the kiosk
        catch (Exception ex)
#pragma warning restore CA1031
        {
            StatusText = L["Manager.MachineNotAnswering"];
            _shell.Context.Log?.HardwareCommandFailed("channel change", Address.Machine, ex.Message);
        }
        finally
        {
            IsBusy = false;
            Build();
        }
    }
}
