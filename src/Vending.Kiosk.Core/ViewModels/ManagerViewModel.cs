using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Machines;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>Screens that rebuild themselves when an overlay closes (stock or cart may have changed).</summary>
public interface IRefreshable
{
    void Refresh();
}

public enum ChannelCellState { Empty, Ok, ExpiresSoon, Expired, Blocked }

/// <summary>One channel in the machine grid.</summary>
public sealed class ChannelCellViewModel(ChannelAddress address, string name, string? imagePath, string unitsText,
    ChannelCellState state, string? detail, Action<ChannelAddress> open)
{
    public ChannelAddress Address { get; } = address;
    public string Label { get; } = (address.Channel + 1).ToString(CultureInfo.InvariantCulture);
    public string Name { get; } = name;
    public string? ImagePath { get; } = imagePath;
    public string UnitsText { get; } = unitsText;
    public ChannelCellState State { get; } = state;

    /// <summary>"+ 6 Chips" when other products sit behind the front one.</summary>
    public string? Detail { get; } = detail;
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(address));
}

/// <summary>An empty tray the manager can start a channel on.</summary>
public sealed class TrayChoiceViewModel(int tray, string label, Action<int> addChannel)
{
    public int Tray { get; } = tray;
    public string Label { get; } = label;
    public IRelayCommand AddChannelCommand { get; } = new RelayCommand(() => addChannel(tray));
}

/// <summary>One tray (shelf): 18 is the top, 11 the bottom.</summary>
public sealed class TrayRowViewModel(int tray, string label, IReadOnlyList<ChannelCellViewModel> cells, Action<int> addChannel)
{
    public int Tray { get; } = tray;
    public string Label { get; } = label;
    public IReadOnlyList<ChannelCellViewModel> Cells { get; } = cells;
    public bool CanAddChannel => Cells.Count < 10;
    public IRelayCommand AddChannelCommand { get; } = new RelayCommand(() => addChannel(tray), () => cells.Count < 10);
}

/// <summary>
/// Manager screen (replaces the old WindowInsertionJofemarV8): one machine at a time, its trays and channels as a
/// grid; tapping a channel opens its editor. Opened when a machine door opens; closes after 4 minutes untouched.
/// </summary>
public sealed partial class ManagerViewModel : ScreenViewModel, IRefreshable
{
    private readonly ShellViewModel _shell;
    private readonly IMachineMonitor? _monitor;

    public ManagerViewModel(ShellViewModel shell, int machine) : base(shell.L)
    {
        _shell = shell;
        _monitor = shell.Context.Machines;
        Machines = shell.Context.Options.Jsd.MachinesOrDefault.Select(m => m.Number)
            .Concat(shell.Context.Inventory.Channels.Select(c => c.Address.Machine))
            .Append(machine).Distinct().Order().ToList();
        _selectedMachine = machine;
        if (_monitor is not null) _monitor.StateChanged += OnMachineState;
        Refresh();
    }

    public IReadOnlyList<int> Machines { get; }
    /// <summary>Trays that hold at least one channel, top to bottom.</summary>
    public ObservableCollection<TrayRowViewModel> Trays { get; } = [];

    /// <summary>Trays without any channel yet (not drawn); the manager can create a channel on them.</summary>
    public ObservableCollection<TrayChoiceViewModel> EmptyTrays { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MachineLabel))]
    private int _selectedMachine;

    public string MachineLabel => _shell.Context.MachineLabel(SelectedMachine);
    public bool HasSeveralMachines => Machines.Count > 1;
    public bool HasEmptyTrays => EmptyTrays.Count > 0;

    [ObservableProperty] private string? _statusText;
    [ObservableProperty] private string _temperatureText = "–";
    [ObservableProperty] private bool _isDoorOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetpointText))]
    private decimal _setpoint = 4m;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoolingText))]
    private bool _coolUnitOn = true;

    /// <summary>Label of the cooling button: what pressing it will do.</summary>
    public string CoolingText => CoolUnitOn ? L["Manager.CoolingOff"] : L["Manager.CoolingOn"];

    public string SetpointText => Setpoint.ToString("+0.0;-0.0", L.Culture) + " °C";
    public string AutoExitText => L.Format("Manager.AutoExit", _shell.Context.Options.HomeScreen.ManagerInactivitySeconds / 60);

    /// <summary>The manager must never time out into "are you still there?": it has its own 4-minute exit.</summary>
    public override bool AllowsInactivityTimeout => false;

    public void SelectMachine(int machine)
    {
        _editingSetpoint = false;
        SelectedMachine = machine;
        Refresh();
    }

    [RelayCommand]
    private void PreviousMachine() => SelectMachine(Machines[(Machines.ToList().IndexOf(SelectedMachine) - 1 + Machines.Count) % Machines.Count]);

    [RelayCommand]
    private void NextMachine() => SelectMachine(Machines[(Machines.ToList().IndexOf(SelectedMachine) + 1) % Machines.Count]);

    [RelayCommand]
    private void Exit() => _shell.GoHome("manager left");

    /// <summary>The manager is choosing a setpoint: machine reports must not overwrite it until it is sent.</summary>
    private bool _editingSetpoint;

    [RelayCommand]
    private void SetpointUp()
    {
        _editingSetpoint = true;
        Setpoint = TemperatureLimits.Clamp(Setpoint + 0.5m);
    }

    [RelayCommand]
    private void SetpointDown()
    {
        _editingSetpoint = true;
        Setpoint = TemperatureLimits.Clamp(Setpoint - 0.5m);
    }

    /// <summary>Turns the refrigeration unit off (or back on), keeping the setpoint.</summary>
    [RelayCommand]
    private Task ToggleCoolingAsync() => SendTemperatureAsync(!CoolUnitOn);

    [RelayCommand]
    private Task ApplyTemperatureAsync() => SendTemperatureAsync(CoolUnitOn);

    /// <summary>Sends setpoint and cooling to the JSD (op. 106); its answer (op. 208) updates the screen.</summary>
    private async Task SendTemperatureAsync(bool coolUnitOn)
    {
        if (_monitor is null) return;
        if (IsDoorOpen)
        {
            StatusText = L["Manager.CloseDoorForTemperature"];
            return;
        }
        await _monitor.SetTemperatureAsync(SelectedMachine, Setpoint, coolUnitOn).ConfigureAwait(true);
        _editingSetpoint = false;
        CoolUnitOn = coolUnitOn;
        StatusText = coolUnitOn ? L.Format("Manager.SetpointSent", SetpointText) : L["Manager.CoolingStopped"];
        _shell.Context.Log?.TemperatureSet(SelectedMachine, Setpoint, coolUnitOn ? "on" : "off");
    }

    public void OpenChannel(ChannelAddress address) => _shell.Overlay = new ChannelEditorViewModel(_shell, this, address);

    private void AddChannel(int tray)
    {
        var used = _shell.Context.Inventory.Channels.Where(c => c.Address.Machine == SelectedMachine && c.Address.Tray == tray)
            .Select(c => c.Address.Channel).ToHashSet();
        var free = Enumerable.Range(0, 10).First(i => !used.Contains(i));
        OpenChannel(new ChannelAddress(SelectedMachine, tray, free));
    }

    public void Refresh()
    {
        var ctx = _shell.Context;
        var today = ctx.Today;
        Trays.Clear();
        EmptyTrays.Clear();
        for (var tray = 18; tray >= 11; tray--)
        {
            var cells = ctx.Inventory.Channels
                .Where(c => c.Address.Machine == SelectedMachine && c.Address.Tray == tray)
                .OrderBy(c => c.Address.Channel)
                .Select(c => Cell(c, today))
                .ToList();
            if (cells.Count > 0) Trays.Add(new TrayRowViewModel(tray, L.Format("Manager.Tray", tray - 10), cells, AddChannel));
            else EmptyTrays.Insert(0, new TrayChoiceViewModel(tray, (tray - 10).ToString(CultureInfo.InvariantCulture), AddChannel));
        }
        OnPropertyChanged(nameof(HasEmptyTrays));
        UpdateMachineState(_monitor?.Machines.FirstOrDefault(m => m.Machine == SelectedMachine));
    }

    private ChannelCellViewModel Cell(ChannelStock c, DateOnly today)
    {
        var front = c.Front;
        var product = front is null ? null : _shell.Product(front.ProductId);
        var state = c.IsBlocked ? ChannelCellState.Blocked
            : front is null ? ChannelCellState.Empty
            : front.IsExpired(today) ? ChannelCellState.Expired
            : c.Batches.Any(b => b.ExpiresOn is { } e && e <= today.AddDays(1)) ? ChannelCellState.ExpiresSoon
            : ChannelCellState.Ok;
        var behind = c.Batches.Skip(1).Where(b => b.ProductId != front?.ProductId).ToList();
        var detail = behind.Count == 0 ? null
            : "+ " + string.Join(", ", behind.Select(b => $"{b.Quantity} {_shell.Product(b.ProductId)?.Name.Get(L.CatalogLanguage) ?? "?"}"));
        return new ChannelCellViewModel(c.Address,
            product?.Name.Get(L.CatalogLanguage) ?? L["Manager.Empty"],
            product is { ImagePaths.Count: > 0 } ? product.ImagePaths[0] : null,
            L.Format("Manager.Units", c.TotalUnits), state, detail, OpenChannel);
    }

    private void OnMachineState(object? sender, MachineState state) => _shell.Ui.Post(() =>
    {
        if (state.Machine == SelectedMachine) UpdateMachineState(state);
    });

    private void UpdateMachineState(MachineState? state)
    {
        if (state is null) return;
        IsDoorOpen = state.IsDoorOpen;
        TemperatureText = state.Temperature is { } t ? t.ToString("0.0", L.Culture) + " °C" : "–";
        if (state.Setpoint is { } s && !_editingSetpoint) Setpoint = s;
        if (state.CoolUnitOn is { } on) CoolUnitOn = on;
    }

    protected override void OnCultureChanged() => Refresh();

    public override void Dispose()
    {
        if (_monitor is not null) _monitor.StateChanged -= OnMachineState;
        base.Dispose();
    }
}
