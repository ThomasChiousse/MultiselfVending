using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Vending.Hardware.Payment.Pax.Tests;

/// <summary>Loopback TCP server behaving like the MPAv6 bridge: reads one JSON line, answers one line, closes.</summary>
internal sealed class FakeBridge : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public FakeBridge(Func<JsonObject, string?> respond)
    {
        _listener.Start();
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync(_stop.Token);
                var request = JsonNode.Parse(line!)!.AsObject();
                Requests.Add(request);
                var answer = respond(request);
                if (answer is not null) await writer.WriteLineAsync(answer);
            }
        });
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public List<JsonObject> Requests { get; } = [];

    public MpaBridgeOptions Options(TimeSpan? transactionTimeout = null) => new()
    {
        Host = "127.0.0.1", Port = Port, Token = "test-token", CollectInstanceName = "MPA-EMV1",
        TransactionTimeout = transactionTimeout ?? TimeSpan.FromSeconds(5),
    };

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try { await _loop; } catch (OperationCanceledException) { } catch (SocketException) { } catch (ObjectDisposedException) { }
        _stop.Dispose();
    }
}
