using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Tests;

/// <summary>Plays the JSD on a <see cref="FakeTransport"/>: ACKs each request and answers with scripted messages.</summary>
internal sealed class ScriptedJsd : IAsyncDisposable
{
    private readonly FakeTransport _transport;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private byte _id = 100;

    public ScriptedJsd(FakeTransport transport, Func<AppMessage, IEnumerable<AppMessage>> script)
    {
        _transport = transport;
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                JConnectFrame frame;
                try { frame = await _transport.NextFrameFromLinkAsync(TimeSpan.FromSeconds(30), _stop.Token); }
                catch (OperationCanceledException) { return; }
                if (frame.Code != FrameCode.Data) continue; // our ACKs of the JSD's frames
                _transport.JsdSends(JConnectFrame.Ack(frame.Id));
                if (!AppMessage.TryDecode(frame.Data, out var request)) continue;
                Received.Add(request!);
                foreach (var answer in script(request!))
                {
                    await Task.Delay(5);
                    _transport.JsdSends(new JConnectFrame(FrameCode.Data, _id++, answer.Encode()));
                }
            }
        });
    }

    public List<AppMessage> Received { get; } = [];

    public static AppMessage Status(string token, int state, string channel = "0.11.0", int detail = 0) =>
        AppMessage.Csv(402, 204, token, state, channel, detail);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _loop.WaitAsync(TimeSpan.FromSeconds(1)); } catch (TimeoutException) { }
        _stop.Dispose();
    }
}
