using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Persistence;

namespace Vending.Kiosk.Core.Media;

public sealed record MediaSyncResult(int Missing, int Downloaded, int NotOnServer, int Failed, string? Error = null)
{
    public static readonly MediaSyncResult NothingToDo = new(0, 0, 0, 0);
}

/// <summary>A home video as the backoffice set it (file name relative to the local video folder).</summary>
public sealed record HomeVideo(int Id, string FileName, bool IsEnabled, int SortOrder, int? ShowFrom, int? ShowUntil);

/// <summary>
/// Local pictures and videos. The database says which files are needed (catalogue image fields, HomeVideos);
/// whatever is missing locally is fetched from the media server (FTP) — at start-up and then every few
/// minutes, in the background. Files are written as "name.part" then renamed, so a cut download never shows.
/// </summary>
public sealed partial class MediaLibrary : IDisposable
{
    private static readonly string[] VideoExtensions = [".mp4", ".wmv", ".avi", ".mov", ".mkv"];

    private readonly IDbContextFactory<VendingDbContext> _contexts;
    private readonly IMediaRemote? _remote;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _syncing = new(1, 1);
    private volatile IReadOnlyList<HomeVideo> _videos = [];
    private ITimer? _timer;

    public MediaLibrary(IDbContextFactory<VendingDbContext> contexts, IMediaRemote? remote, string imageFolder, string videoFolder,
        TimeProvider? clock = null, ILogger<MediaLibrary>? logger = null)
    {
        _contexts = contexts ?? throw new ArgumentNullException(nameof(contexts));
        _remote = remote;
        ImageFolder = Path.GetFullPath(imageFolder);
        VideoFolder = Path.GetFullPath(videoFolder);
        _clock = clock ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string ImageFolder { get; }
    public string VideoFolder { get; }

    /// <summary>Raised (on a background thread) after a synchronisation that downloaded at least one file.</summary>
    public event EventHandler<MediaSyncResult>? FilesDownloaded;

    /// <summary>Synchronises now, then every <paramref name="interval"/>.</summary>
    public void Start(TimeSpan interval)
    {
        _timer?.Dispose();
        _timer = _clock.CreateTimer(_ => _ = SyncInBackgroundAsync(), null, TimeSpan.Zero, interval);
    }

    private async Task SyncInBackgroundAsync()
    {
        try
        {
            await SyncAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a failed background sync is logged and retried at the next tick
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogSyncCrashed(ex);
        }
    }

    /// <summary>Reloads the video list and downloads every missing file. Never runs twice at the same time.</summary>
    public async Task<MediaSyncResult> SyncAsync(CancellationToken cancellationToken = default)
    {
        if (!await _syncing.WaitAsync(0, cancellationToken).ConfigureAwait(false)) return MediaSyncResult.NothingToDo;
        try
        {
            var (server, images, videos) = await ReadDatabaseAsync(cancellationToken).ConfigureAwait(false);
            _videos = videos;

            var wanted = new List<(string Remote, string Local)>();
            foreach (var name in images) Add(name, server?.ImageFolder, ImageFolder);
            foreach (var v in videos.Where(v => v.IsEnabled)) Add(v.FileName, server?.VideoFolder, VideoFolder);
            if (wanted.Count == 0) return MediaSyncResult.NothingToDo;

            if (server is null || _remote is null)
            {
                LogNoServer(wanted.Count);
                return new MediaSyncResult(wanted.Count, 0, 0, 0, "no media server");
            }

            var where = server.ToString();
            LogSyncStarted(wanted.Count, where);
            var result = await DownloadAllAsync(server, wanted, cancellationToken).ConfigureAwait(false);
            LogSyncFinished(result.Downloaded, result.NotOnServer, result.Failed);
            if (result.Downloaded > 0) FilesDownloaded?.Invoke(this, result);
            return result;

            void Add(string name, string? remoteFolder, string localFolder)
            {
                if (!TryLocalPath(localFolder, name, out var local))
                {
                    LogBadName(name);
                    return;
                }
                if (File.Exists(local) || wanted.Any(w => string.Equals(w.Local, local, StringComparison.OrdinalIgnoreCase))) return;
                wanted.Add((RemotePath(remoteFolder ?? "/", name), local));
            }
        }
        finally
        {
            _syncing.Release();
        }
    }

    /// <summary>
    /// Pictures a screen is about to show (e.g. the category the customer just opened): those missing locally
    /// are fetched now. A name the server did not have, or that failed, is not asked again for two minutes.
    /// Returns how many files arrived. Never throws: the screen shows its placeholder meanwhile.
    /// </summary>
    public async Task<int> EnsureImagesAsync(IEnumerable<string?> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        try
        {
            var now = _clock.GetUtcNow();
            var missing = new List<(string Name, string Local)>();
            foreach (var name in names)
            {
                if (string.IsNullOrWhiteSpace(name) || !TryLocalPath(ImageFolder, name, out var local) || File.Exists(local)) continue;
                if (_recentMisses.TryGetValue(local, out var until) && until > now) continue;
                if (missing.Any(m => string.Equals(m.Local, local, StringComparison.OrdinalIgnoreCase))) continue;
                missing.Add((name, local));
            }
            if (missing.Count == 0 || _remote is null) return 0;
            await _onDemand.WaitAsync(cancellationToken).ConfigureAwait(false); // one screen request at a time

            try
            {
                // A previous request may have brought them, or just found them missing on the server.
                var now2 = _clock.GetUtcNow();
                missing.RemoveAll(m => File.Exists(m.Local) || (_recentMisses.TryGetValue(m.Local, out var retry) && retry > now2));
                if (missing.Count == 0) return 0;
                var server = await ReadServerAsync(cancellationToken).ConfigureAwait(false);
                if (server is null) return 0;
                var wanted = missing.Select(m => (RemotePath(server.ImageFolder, m.Name), m.Local)).ToList();
                var result = await DownloadAllAsync(server, wanted, cancellationToken).ConfigureAwait(false);
                foreach (var (_, local) in wanted)
                    if (!File.Exists(local)) _recentMisses[local] = _clock.GetUtcNow() + MissRetryDelay;
                if (result.Downloaded > 0)
                {
                    LogOnDemand(result.Downloaded);
                    FilesDownloaded?.Invoke(this, result);
                }
                return result.Downloaded;
            }
            finally
            {
                _onDemand.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
#pragma warning disable CA1031 // a screen asking for pictures must never fail because of the media server
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogSyncCrashed(ex);
            return 0;
        }
    }

    private static readonly TimeSpan MissRetryDelay = TimeSpan.FromMinutes(2);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _recentMisses = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _onDemand = new(1, 1);

    private async Task<MediaSyncResult> DownloadAllAsync(MediaServerSettings server, List<(string Remote, string Local)> wanted, CancellationToken ct)
    {
        int downloaded = 0, notOnServer = 0, failed = 0;
        try
        {
            await using var connection = await _remote!.ConnectAsync(server, ct).ConfigureAwait(false);
            foreach (var (remote, local) in wanted)
            {
                ct.ThrowIfCancellationRequested();
                switch (await DownloadOneAsync(connection, remote, local, ct).ConfigureAwait(false))
                {
                    case true: downloaded++; break;
                    case false: notOnServer++; break;
                    default: failed++; break;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var where = server.ToString();
            LogConnectFailed(where, ex.Message);
            return new MediaSyncResult(wanted.Count, downloaded, notOnServer, wanted.Count - downloaded - notOnServer, ex.Message);
        }
        return new MediaSyncResult(wanted.Count, downloaded, notOnServer, failed);
    }

    private async Task<MediaServerSettings?> ReadServerAsync(CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var s = await db.MediaServer.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return ToSettings(s);
    }

    private static MediaServerSettings? ToSettings(Persistence.Entities.MediaServerEntity? s) =>
        s is { IsEnabled: true, Host.Length: > 0 }
            ? new MediaServerSettings(s.Host.Trim(), s.Port, s.UserName, s.Password, s.UseTls, s.ImageFolder, s.VideoFolder)
            : null;

    /// <summary>true = downloaded, false = not on the server, null = transfer failed.</summary>
    private async Task<bool?> DownloadOneAsync(IMediaConnection connection, string remote, string local, CancellationToken ct)
    {
        var part = $"{local}.{Guid.NewGuid():N}.part"; // the periodic sync and a screen may fetch the same file
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            if (!await connection.DownloadAsync(remote, part, ct).ConfigureAwait(false))
            {
                LogNotOnServer(remote);
                return false;
            }
            File.Move(part, local, overwrite: true);
            var bytes = new FileInfo(local).Length;
            LogDownloaded(remote, bytes);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogDownloadFailed(remote, ex.Message);
            return null;
        }
        finally
        {
            TryDelete(part);
        }
    }

    private async Task<(MediaServerSettings? Server, IReadOnlyCollection<string> Images, IReadOnlyList<HomeVideo> Videos)> ReadDatabaseAsync(CancellationToken ct)
    {
        await using var db = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var s = await db.MediaServer.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var server = ToSettings(s);

        var images = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var paths in await db.Products.AsNoTracking().Select(p => p.ImagePaths).ToListAsync(ct).ConfigureAwait(false))
            images.UnionWith(paths.Where(p => !string.IsNullOrWhiteSpace(p)));
        images.UnionWith(await db.Categories.AsNoTracking().Where(c => c.ImagePath != null && c.ImagePath != "").Select(c => c.ImagePath!).ToListAsync(ct).ConfigureAwait(false));
        images.UnionWith(await db.Menus.AsNoTracking().Where(m => m.ImagePath != null && m.ImagePath != "").Select(m => m.ImagePath!).ToListAsync(ct).ConfigureAwait(false));

        var videos = (await db.HomeVideos.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Id)
            .Select(v => new HomeVideo(v.Id, v.FileName, v.IsEnabled, v.SortOrder, v.ShowFrom, v.ShowUntil))
            .ToList();
        return (server, images, videos);
    }

    /// <summary>
    /// Videos to play today, in order: enabled, in their yearly period (if any) and present locally. While the
    /// backoffice has not declared any video, every video file found in the local folder plays.
    /// </summary>
    public IReadOnlyList<string> VideosToPlay(DateOnly today)
    {
        var videos = _videos;
        if (videos.Count == 0)
        {
            return Directory.Exists(VideoFolder)
                ? Directory.GetFiles(VideoFolder).Where(f => VideoExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
        }
        var list = new List<string>();
        foreach (var v in videos)
        {
            if (!v.IsEnabled || !YearlyPeriod.Contains(v.ShowFrom, v.ShowUntil, today)) continue;
            if (TryLocalPath(VideoFolder, v.FileName, out var path) && File.Exists(path)) list.Add(path);
        }
        return list;
    }

    /// <summary>
    /// Local file for a name coming from the database. Refuses anything that would land outside the folder
    /// ("..\", absolute paths, drive letters) so a bad value cannot overwrite kiosk files.
    /// </summary>
    public static bool TryLocalPath(string folder, string name, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(name) || name.Contains(':', StringComparison.Ordinal) || Path.IsPathRooted(name)
            || name.StartsWith('/') || name.StartsWith('\\') || name.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return false;
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, name.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        path = full;
        return true;
    }

    public static string RemotePath(string folder, string name) =>
        (string.IsNullOrEmpty(folder) ? "/" : folder.Replace('\\', '/').TrimEnd('/') + "/") + name.Replace('\\', '/');

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _syncing.Dispose();
        _onDemand.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media: {Count} file(s) missing locally but no media server is set (MediaServer table)")]
    private partial void LogNoServer(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Media: {Count} file(s) missing locally, fetching from {Server}")]
    private partial void LogSyncStarted(int count, string server);

    [LoggerMessage(Level = LogLevel.Information, Message = "Media: {Downloaded} downloaded, {NotOnServer} not on the server, {Failed} failed")]
    private partial void LogSyncFinished(int downloaded, int notOnServer, int failed);

    [LoggerMessage(Level = LogLevel.Information, Message = "Media: downloaded {Remote} ({Bytes} bytes)")]
    private partial void LogDownloaded(string remote, long bytes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media: {Remote} is not on the server")]
    private partial void LogNotOnServer(string remote);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media: download of {Remote} failed: {Error}")]
    private partial void LogDownloadFailed(string remote, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media: cannot reach {Server}: {Error}")]
    private partial void LogConnectFailed(string server, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media: file name refused (outside the media folder): {Name}")]
    private partial void LogBadName(string name);

    [LoggerMessage(Level = LogLevel.Information, Message = "Media: {Count} picture(s) fetched for the screen being shown")]
    private partial void LogOnDemand(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Media: synchronisation crashed")]
    private partial void LogSyncCrashed(Exception ex);
}
