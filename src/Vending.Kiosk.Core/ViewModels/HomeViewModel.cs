using CommunityToolkit.Mvvm.Input;

namespace Vending.Kiosk.Core.ViewModels;

public sealed partial class HomeViewModel(ShellViewModel shell) : ScreenViewModel(shell.L)
{
    public ShellViewModel Shell { get; } = shell;
    public IReadOnlyList<string> Videos => Shell.Videos;
    public string ShopName => Shell.Context.Options.Shop.Name;

    [RelayCommand]
    private void Start() => Shell.StartOrder();
}
