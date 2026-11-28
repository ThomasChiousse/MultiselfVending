using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vending.Kiosk.Core.Media;
using Vending.Persistence;
using Vending.Persistence.Entities;

namespace Vending.Kiosk.Core.Tests;

public class YearlyPeriodTests
{
    [Theory]
    [InlineData(null, null, 2026, 7, 14, true)]
    [InlineData(1201, 1231, 2026, 12, 1, true)]
    [InlineData(1201, 1231, 2026, 12, 31, true)]
    [InlineData(1201, 1231, 2026, 11, 30, false)]
    [InlineData(1201, 1231, 2027, 1, 1, false)]
    [InlineData(1215, 106, 2027, 1, 6, true)]     // crosses the new year
    [InlineData(1215, 106, 2026, 12, 20, true)]
    [InlineData(1215, 106, 2027, 1, 7, false)]
    [InlineData(1215, 106, 2026, 12, 14, false)]
    public void Period_repeats_every_year(int? from, int? until, int y, int m, int d, bool expected) =>
        Assert.Equal(expected, YearlyPeriod.Contains(from, until, new DateOnly(y, m, d)));

    [Fact]
    public void Validates_month_day_values()
    {
        Assert.True(YearlyPeriod.IsValid(1225));
        Assert.True(YearlyPeriod.IsValid(229));
        Assert.False(YearlyPeriod.IsValid(1232));
        Assert.False(YearlyPeriod.IsValid(1301));
        Assert.False(YearlyPeriod.IsValid(1200));
    }
}

public sealed class MediaTests : IAsyncDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"vending-media-{Guid.NewGuid():N}");
    private string Images => Path.Combine(_root, "images");
    private string Videos => Path.Combine(_root, "videos");

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        return ValueTask.CompletedTask;
    }

    private static async Task<(Kiosk Kiosk, IDbContextFactory<VendingDbContext> Db)> DatabaseAsync(Action<VendingDbContext> setup)
    {
        var k = await Kiosk.StartAsync();
        var contexts = k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>();
        await using var db = await contexts.CreateDbContextAsync();
        db.Products.ExecuteUpdate(p => p.SetProperty(x => x.ImagePaths, new List<string>()));
        db.Categories.ExecuteUpdate(c => c.SetProperty(x => x.ImagePath, (string?)null));
        db.Menus.ExecuteUpdate(m => m.SetProperty(x => x.ImagePath, (string?)null));
        setup(db);
        await db.SaveChangesAsync();
        return (k, contexts);
    }

    private static MediaServerEntity Server() => new() { Host = "ftp.example.test", Port = 2121, UserName = "kiosk", Password = "secret" };

    [Fact]
    public async Task Missing_pictures_and_videos_are_fetched_once_and_kept()
    {
        var (k, contexts) = await DatabaseAsync(db =>
        {
            db.MediaServer.Add(Server());
            var product = db.Products.First();
            product.ImagePaths = ["new-chips.png", "missing.png"];
            db.Categories.First().ImagePath = "drinks/cat.png";
            db.HomeVideos.Add(new HomeVideoEntity { Id = 1, FileName = "promo.mp4" });
            db.HomeVideos.Add(new HomeVideoEntity { Id = 2, FileName = "off.mp4", IsEnabled = false });
        });
        await using var kiosk = k;
        Directory.CreateDirectory(Images);
        var remote = new FakeRemote { ["/images/new-chips.png"] = [1, 2, 3], ["/images/drinks/cat.png"] = [4], ["/videos/promo.mp4"] = [5, 6], ["/videos/off.mp4"] = [7] };
        using var media = new MediaLibrary(contexts, remote, Images, Videos);

        var result = await media.SyncAsync();

        Assert.Equal(new MediaSyncResult(4, 3, 1, 0), result);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(Images, "new-chips.png")));
        Assert.True(File.Exists(Path.Combine(Images, "drinks", "cat.png")));
        Assert.True(File.Exists(Path.Combine(Videos, "promo.mp4")));
        Assert.False(File.Exists(Path.Combine(Videos, "off.mp4")));                   // disabled: not fetched
        Assert.Empty(Directory.GetFiles(_root, "*.part", SearchOption.AllDirectories));
        Assert.Equal("ftp://kiosk@ftp.example.test:2121", remote.LastServer);

        var again = await media.SyncAsync();
        Assert.Equal(1, again.Missing);                                               // only the one the server lacks
        Assert.Equal(0, again.Downloaded);
    }

    [Fact]
    public async Task Names_that_would_leave_the_media_folder_are_refused()
    {
        var (k, contexts) = await DatabaseAsync(db =>
        {
            db.MediaServer.Add(Server());
            db.Products.First().ImagePaths = ["../../evil.dll", "C:\\Windows\\x.png", "/etc/x.png", "ok.png"];
        });
        await using var kiosk = k;
        var remote = new FakeRemote { ["/images/ok.png"] = [1] };
        using var media = new MediaLibrary(contexts, remote, Images, Videos);

        var result = await media.SyncAsync();

        Assert.Equal(1, result.Missing);
        Assert.Equal(["/images/ok.png"], remote.Requested);
        Assert.False(MediaLibrary.TryLocalPath(Images, "..\\x.png", out _));
        Assert.True(MediaLibrary.TryLocalPath(Images, "sub\\x.png", out var sub));
        Assert.Equal(Path.Combine(Path.GetFullPath(Images), "sub", "x.png"), sub);
    }

    [Fact]
    public async Task Without_a_media_server_nothing_is_attempted_and_connection_errors_are_survived()
    {
        var (k, contexts) = await DatabaseAsync(db => db.Products.First().ImagePaths = ["a.png"]);
        await using var kiosk = k;
        var remote = new FakeRemote { ["/images/a.png"] = [1] };
        using var media = new MediaLibrary(contexts, remote, Images, Videos);

        Assert.Equal("no media server", (await media.SyncAsync()).Error);
        Assert.Null(remote.LastServer);

        await using (var db = await contexts.CreateDbContextAsync())
        {
            db.MediaServer.Add(Server());
            await db.SaveChangesAsync();
        }
        remote.Unreachable = true;
        var failed = await media.SyncAsync();
        Assert.Equal(1, failed.Failed);
        Assert.NotNull(failed.Error);

        remote.Unreachable = false;
        Assert.Equal(1, (await media.SyncAsync()).Downloaded);                        // retried at the next run
    }

    [Fact]
    public async Task Videos_played_today_follow_the_switch_the_period_and_the_files_present()
    {
        var (k, contexts) = await DatabaseAsync(db =>
        {
            db.HomeVideos.Add(new HomeVideoEntity { Id = 1, FileName = "always.mp4", SortOrder = 2 });
            db.HomeVideos.Add(new HomeVideoEntity { Id = 2, FileName = "christmas.mp4", SortOrder = 1, ShowFrom = 1201, ShowUntil = 1231 });
            db.HomeVideos.Add(new HomeVideoEntity { Id = 3, FileName = "disabled.mp4", IsEnabled = false });
            db.HomeVideos.Add(new HomeVideoEntity { Id = 4, FileName = "not-downloaded.mp4" });
        });
        await using var kiosk = k;
        Directory.CreateDirectory(Videos);
        foreach (var f in new[] { "always.mp4", "christmas.mp4", "disabled.mp4" }) await File.WriteAllBytesAsync(Path.Combine(Videos, f), [0]);
        using var media = new MediaLibrary(contexts, null, Images, Videos);
        await media.SyncAsync();

        Assert.Equal(["always.mp4"], media.VideosToPlay(new DateOnly(2026, 11, 30)).Select(Path.GetFileName));
        Assert.Equal(["christmas.mp4", "always.mp4"], media.VideosToPlay(new DateOnly(2026, 12, 24)).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Real_ftp_transfer_against_a_local_server()
    {
        await using var ftp = await LocalFtpServer.TryStartAsync(Path.Combine(_root, "server"));
        if (ftp is null) return; // python3 + pyftpdlib not installed: covered by the fake-remote tests
        Directory.CreateDirectory(Path.Combine(_root, "server", "images"));
        await File.WriteAllTextAsync(Path.Combine(_root, "server", "images", "photo.png"), "picture bytes");
        var server = new MediaServerSettings("127.0.0.1", ftp.Port, "kiosk", "pw", false, "/images", "/videos");

        await using var connection = await new FtpMediaRemote().ConnectAsync(server);
        var local = Path.Combine(_root, "photo.png");
        Assert.True(await connection.DownloadAsync("/images/photo.png", local));
        Assert.Equal("picture bytes", await File.ReadAllTextAsync(local));
        Assert.False(await connection.DownloadAsync("/images/nope.png", Path.Combine(_root, "nope.png")));
    }

    private sealed class FakeRemote : Dictionary<string, byte[]>, IMediaRemote
    {
        public bool Unreachable { get; set; }
        public string? LastServer { get; private set; }
        public List<string> Requested { get; } = [];

        public Task<IMediaConnection> ConnectAsync(MediaServerSettings server, CancellationToken cancellationToken = default)
        {
            LastServer = server.ToString();
            if (Unreachable) throw new SocketException((int)SocketError.ConnectionRefused);
            return Task.FromResult<IMediaConnection>(new Connection(this));
        }

        private sealed class Connection(FakeRemote files) : IMediaConnection
        {
            public async Task<bool> DownloadAsync(string remotePath, string localPath, CancellationToken cancellationToken = default)
            {
                files.Requested.Add(remotePath);
                if (!files.TryGetValue(remotePath, out var bytes)) return false;
                await File.WriteAllBytesAsync(localPath, bytes, cancellationToken);
                return true;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class LocalFtpServer(Process process, int port) : IAsyncDisposable
    {
        public int Port { get; } = port;

        public static async Task<LocalFtpServer?> TryStartAsync(string folder)
        {
            Directory.CreateDirectory(folder);
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            var script = "import sys\nfrom pyftpdlib.authorizers import DummyAuthorizer\nfrom pyftpdlib.handlers import FTPHandler\n"
                + "from pyftpdlib.servers import FTPServer\na=DummyAuthorizer()\na.add_user('kiosk','pw',sys.argv[1],perm='elr')\n"
                + "h=FTPHandler\nh.authorizer=a\nFTPServer(('127.0.0.1',int(sys.argv[2])),h).serve_forever()\n";
            var scriptFile = Path.Combine(Path.GetTempPath(), $"ftpd-{Guid.NewGuid():N}.py");
            await File.WriteAllTextAsync(scriptFile, script);
            Process? p;
            try
            {
                p = Process.Start(new ProcessStartInfo("python3") { ArgumentList = { "-I", scriptFile, folder, port.ToString(System.Globalization.CultureInfo.InvariantCulture) }, RedirectStandardError = true, RedirectStandardOutput = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return null;
            }
            if (p is null) return null;
            for (var i = 0; i < 50; i++)
            {
                if (p.HasExited) return null;
                try
                {
                    using var c = new TcpClient();
                    await c.ConnectAsync(IPAddress.Loopback, port);
                    return new LocalFtpServer(p, port);
                }
                catch (SocketException)
                {
                    await Task.Delay(100);
                }
            }
            p.Kill();
            p.Dispose();
            return null;
        }

        public async ValueTask DisposeAsync()
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync();
            process.Dispose();
        }
    }
}
