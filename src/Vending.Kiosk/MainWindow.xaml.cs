using System.Windows;
using System.Windows.Input;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _shell;

    public MainWindow(ShellViewModel shell, bool fullScreen)
    {
        _shell = shell;
        InitializeComponent();
        DataContext = shell;
        if (fullScreen)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Topmost = true;
        }
        else
        {
            Width = 560;
            Height = 1000;
        }
    }

    private void OnActivity(object sender, InputEventArgs e) => _shell.Touch();
}
