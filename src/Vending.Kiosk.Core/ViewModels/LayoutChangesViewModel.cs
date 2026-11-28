using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk.Core.ViewModels;

public sealed record LayoutTrayLine(string Title, string Before, string After);

public sealed record LayoutRemovedLine(string Channel, string Content);

/// <summary>
/// Result of channel detection, before anything is changed: trays whose channels differ (before / after),
/// unplugged channels and the products that will leave the stock, new channels (empty).
/// </summary>
public sealed partial class LayoutChangesViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;
    private readonly ManagerViewModel _manager;
    private readonly LayoutDiff _diff;

    public LayoutChangesViewModel(ShellViewModel shell, ManagerViewModel manager, LayoutDiff diff) : base(shell.L)
    {
        _shell = shell;
        _manager = manager;
        _diff = diff;
        Trays = diff.Trays.Select(t => new LayoutTrayLine(
            $"{shell.Context.MachineLabel(t.Machine)} · {L.Format("Manager.Tray", t.Tray - 10)}",
            t.Before.Count == 0 ? "–" : string.Join("  ", t.Before),
            t.After.Count == 0 ? "–" : string.Join("  ", t.After))).ToList();
        Removed = diff.Removed.Select(r => new LayoutRemovedLine(
            $"{shell.Context.MachineLabel(r.Address.Machine)} · {L.Format("Manager.Tray", r.Address.Tray - 10)} · {L.Format("Manager.Channel", r.Address.Channel + 1)}",
            r.Content.Count == 0 ? L["Manager.Empty"]
                : string.Join(", ", r.Content.Select(b => $"{b.Quantity} × {shell.Product(b.ProductId)?.Name.Get(L.CatalogLanguage) ?? "?"}")))).ToList();
        AddedText = diff.Added.Count == 0 ? null : string.Join(", ", diff.Added.Select(a =>
            $"{shell.Context.MachineLabel(a.Machine)} · {L.Format("Manager.Tray", a.Tray - 10)} · {L.Format("Manager.Channel", a.Channel + 1)}"));
    }

    public IReadOnlyList<LayoutTrayLine> Trays { get; }
    public IReadOnlyList<LayoutRemovedLine> Removed { get; }
    public bool HasRemoved => Removed.Count > 0;
    public string? AddedText { get; }

    /// <summary>Manager overlays follow the manager's own 4-minute rule.</summary>
    public override bool AllowsInactivityTimeout => false;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isBusy;

    private bool CanApply() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        IsBusy = true;
        try
        {
            await _shell.Context.Admin!.ApplyLayoutAsync(_diff).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
        _shell.CloseOverlay();
        _manager.StatusText = L["Manager.LayoutApplied"];
        _manager.Refresh();
    }

    [RelayCommand]
    private void Cancel() => _shell.CloseOverlay();
}
