using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vending.Kiosk;

/// <summary>
/// Home-screen video in its own window, over the kiosk window and with the same size and position;
/// the video is scaled to fit (letterboxed). A touch closes it.
/// </summary>
public sealed class VideoWindow : Window
{
    private readonly MediaElement _player;

    public VideoWindow(Window owner, string path)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Owner = owner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = owner.Topmost;
        Background = Brushes.Black;
        if (owner.WindowState == WindowState.Maximized)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Loaded += (_, _) => WindowState = WindowState.Maximized;
        }
        else
        {
            Left = owner.Left;
            Top = owner.Top;
            Width = owner.ActualWidth;
            Height = owner.ActualHeight;
        }

        _player = new MediaElement
        {
            Source = new Uri(path),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            Stretch = Stretch.Uniform,
            IsMuted = true,
        };
        _player.MediaEnded += (_, _) => Finish(tapped: false);
        // Some Windows 10 IoT / N editions lack the codecs: skip the video instead of showing a black window.
        _player.MediaFailed += (_, _) => Finish(tapped: false);
        Content = new Grid { Children = { _player } };
        Loaded += (_, _) => _player.Play();
        PreviewMouseDown += (_, _) => Finish(tapped: true);
        PreviewTouchDown += (_, e) => { e.Handled = true; Finish(tapped: true); };
    }

    /// <summary>True when the customer touched the video, false when it ended by itself.</summary>
    public event EventHandler<bool>? Finished;

    private bool _done;

    private void Finish(bool tapped)
    {
        if (_done) return;
        _done = true;
        _player.Stop();
        Finished?.Invoke(this, tapped);
        Close();
    }

    /// <summary>Closed from outside (the customer left the home screen another way).</summary>
    public void Stop()
    {
        if (_done) return;
        _done = true;
        _player.Stop();
        Close();
    }
}
