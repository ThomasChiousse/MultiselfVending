namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// Home-screen videos: after <c>SecondsBetweenVideos</c> on the home screen, asks the view to play the next video
/// (in its own window); when it ends, waits again before the next one. Tapping the video closes it.
/// Leaving the home screen stops the schedule.
/// </summary>
public sealed class HomeVideoScheduler : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly IReadOnlyList<string> _videos;
    private readonly TimeSpan _gap;
    private ITimer? _timer;
    private int _next;

    public HomeVideoScheduler(ShellViewModel shell, IReadOnlyList<string> videos)
    {
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _videos = videos ?? [];
        _gap = TimeSpan.FromSeconds(shell.Context.Options.HomeScreen.SecondsBetweenVideos);
        _shell.PropertyChanged += OnShellChanged;
        if (_shell.IsHome) Arm();
    }

    /// <summary>The view opens the video window with this file.</summary>
    public event EventHandler<string>? PlayRequested;

    /// <summary>The view closes the video window.</summary>
    public event EventHandler? StopRequested;

    public bool IsPlaying { get; private set; }

    /// <summary>The video played to its end (or could not be played).</summary>
    public void VideoEnded()
    {
        IsPlaying = false;
        if (_shell.IsHome) Arm();
    }

    /// <summary>
    /// The customer touched the video: close it and show the home screen (to order, log in, or see the account
    /// tutorial). If they stay idle there, the next video comes after the usual pause.
    /// </summary>
    public void VideoTapped()
    {
        IsPlaying = false;
        StopRequested?.Invoke(this, EventArgs.Empty);
        _shell.Touch();
        if (_shell.IsHome) Arm();
    }

    private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.Current)) return;
        if (_shell.IsHome)
        {
            if (!IsPlaying) Arm();
        }
        else
        {
            Disarm();
            if (IsPlaying)
            {
                IsPlaying = false;
                StopRequested?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void Arm()
    {
        Disarm();
        if (_videos.Count == 0) return;
        _timer = _shell.Context.Clock.CreateTimer(_ => _shell.Ui.Post(Play), null, _gap, Timeout.InfiniteTimeSpan);
    }

    private void Disarm()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void Play()
    {
        if (!_shell.IsHome || IsPlaying || _videos.Count == 0) return;
        IsPlaying = true;
        PlayRequested?.Invoke(this, _videos[_next++ % _videos.Count]);
    }

    public void Dispose()
    {
        Disarm();
        _shell.PropertyChanged -= OnShellChanged;
    }
}
