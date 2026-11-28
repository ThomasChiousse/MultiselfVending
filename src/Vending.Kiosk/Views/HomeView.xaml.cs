using System.Windows;
using System.Windows.Controls;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Views;

/// <summary>Plays the home videos in a loop (muted). Without videos the blue background stays.</summary>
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
        Player.Source = new Uri(Videos[_index % Videos.Count]);
        _index++;
        Player.Play();
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e) => PlayNext();

    // Some Windows 10 IoT / N editions lack the media codecs: skip broken files instead of freezing.
    private void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        if (Videos.Count > 1) PlayNext();
    }
}
