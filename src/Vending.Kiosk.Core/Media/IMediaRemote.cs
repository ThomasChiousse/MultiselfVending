namespace Vending.Kiosk.Core.Media;

/// <summary>Connection details read from the MediaServer table (written by the backoffice).</summary>
public sealed record MediaServerSettings(string Host, int Port, string UserName, string Password, bool UseTls,
    string ImageFolder, string VideoFolder)
{
    /// <summary>Never shows the password.</summary>
    public override string ToString() => $"{(UseTls ? "ftps" : "ftp")}://{UserName}@{Host}:{Port}";
}

/// <summary>Where missing pictures and videos are fetched from (the FTP server in production).</summary>
public interface IMediaRemote
{
    Task<IMediaConnection> ConnectAsync(MediaServerSettings server, CancellationToken cancellationToken = default);
}

public interface IMediaConnection : IAsyncDisposable
{
    /// <summary>Copies the remote file to <paramref name="localPath"/>; false when the server does not have it.</summary>
    Task<bool> DownloadAsync(string remotePath, string localPath, CancellationToken cancellationToken = default);
}
