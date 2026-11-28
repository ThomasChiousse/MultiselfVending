using System.Windows;
using System.Windows.Controls;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Views;

/// <summary>Plays the home videos in a loop (muted) over the blue area; the drawings show when there are none.</summary>
public partial class HomeView : UserControl
{
    private int _index;

    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) => PlayNext();
    }

    private IReadOnlyList<string> Videos => (DataContext as HomeViewModel)?.Videos ?? [];

    private void PlayNext()
    {
        if (Videos.Count == 0) return;
        Player.Visibility = Visibility.Visible;
        Drawings.Visibility = Visibility.Collapsed;
        Player.Source = new Uri(Videos[_index % Videos.Count]);
        _index++;
        Player.Play();
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e) => PlayNext();

    // Some Windows 10 IoT / N editions lack the media codecs: fall back to the drawings instead of a black area.
    private void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        Player.Visibility = Visibility.Collapsed;
        Drawings.Visibility = Visibility.Visible;
    }
}
