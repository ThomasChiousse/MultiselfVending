using FluentFTP;

namespace Vending.Kiosk.Core.Media;

/// <summary>FTP / explicit FTPS through FluentFTP. One connection per synchronisation.</summary>
public sealed class FtpMediaRemote : IMediaRemote
{
    public async Task<IMediaConnection> ConnectAsync(MediaServerSettings server, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        var client = new AsyncFtpClient(server.Host, server.UserName, server.Password, server.Port);
        client.Config.EncryptionMode = server.UseTls ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None;
        client.Config.ConnectTimeout = 15_000;
        client.Config.ReadTimeout = 30_000;
        client.Config.DataConnectionConnectTimeout = 15_000;
        client.Config.DataConnectionReadTimeout = 60_000;
        try
        {
            await client.Connect(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
            throw;
        }
        return new Connection(client);
    }

    private sealed class Connection(AsyncFtpClient client) : IMediaConnection
    {
        public async Task<bool> DownloadAsync(string remotePath, string localPath, CancellationToken cancellationToken = default)
        {
            if (!await client.FileExists(remotePath, cancellationToken).ConfigureAwait(false)) return false;
            var status = await client.DownloadFile(localPath, remotePath, FtpLocalExists.Overwrite, FtpVerify.None, null, cancellationToken)
                .ConfigureAwait(false);
            return status == FtpStatus.Success;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (client.IsConnected) await client.Disconnect().ConfigureAwait(false);
            }
            finally
            {
                client.Dispose();
            }
        }
    }
}
