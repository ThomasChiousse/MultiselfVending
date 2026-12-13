using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Vending.Kiosk.Animations;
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
        CartAnimator.Layer = AnimationLayer;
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

    /// <summary>
    /// Runs before the button's command, so the product can still be photographed before the cart refresh
    /// rebuilds it. A button tagged "AddToCart" flies the nearest element tagged "Card" to the cart: an ancestor
    /// (product card) or, failing that, something next to it (picture of the product sheet).
    /// </summary>
    private void OnAnyButtonClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { Tag: "AddToCart" } button || !button.IsEnabled) return;
        // A restricted product without proof of age opens the age popup instead of going to the cart.
        if (button.DataContext is ProductTileViewModel tile && !_shell.CanBuy(tile.Product)) return;
        CartAnimator.FlyToCart(FindCard(button) ?? button);
    }

    private static FrameworkElement? FindCard(DependencyObject start)
    {
        for (var current = start; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { Tag: "Card" } self) return self;
            if (FindTaggedDescendant(current) is { } nearby) return nearby;
        }
        return null;
    }

    private static FrameworkElement? FindTaggedDescendant(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement { Tag: "Card" } card) return card;
            if (FindTaggedDescendant(child) is { } deeper) return deeper;
        }
        return null;
    }
}
