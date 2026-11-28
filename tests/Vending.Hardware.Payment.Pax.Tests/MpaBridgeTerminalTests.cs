using System.Text.Json.Nodes;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Hardware.Payment.Pax.Tests;

public class MpaBridgeTerminalTests
{
    // Shapes taken from responses recorded on a real IM30; merchant identifiers replaced.
    private static string Approved(string id, string subType, string cents) => $$$"""
        {"version":1,"requestId":"{{{id}}}","status":"APPROVED","mpaResponse":{"responseType":"TRANSACTION","responseResult":"00",
        "transactionUniqueId":"2f18bff7-f00f-4e04-9a87-481ccc245e2f","transactionSubType":"{{{subType}}}","transactionCurrency":"978",
        "transactionAmount":"{{{cents}}}","cardholderReceipt":"CARTE BANCAIRE\nCREDIT AGRICOLE PROVENCE COTE D&#39;AZUR\r\nMONTANT RÉEL\r\n1,00 €\r\n",
        "merchantReceipt":"{}","instanceName":"MPA-SC1"}}
        """.ReplaceLineEndings("");

    private static string Cancelled(string id) =>
        $$$"""{"version":1,"requestId":"{{{id}}}","status":"CANCELLED","mpaResponse":{"responseType":"TRANSACTION","responseResult":"02","responseInfo":"Aborted by user","transactionAmount":"0"}}""";

    private static string Id(JsonObject r) => r["requestId"]!.GetValue<string>();

    [Fact]
    public async Task Ping_reports_ready()
    {
        await using var bridge = new FakeBridge(r => $$"""{"version":1,"requestId":"{{Id(r)}}","status":"PONG"}""");
        using var terminal = new MpaBridgeTerminal(bridge.Options());
        var status = await terminal.GetStatusAsync();
        Assert.True(status.IsReady);
        Assert.Equal("test-token", bridge.Requests[0]["token"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unreachable_bridge_is_not_ready()
    {
        using var terminal = new MpaBridgeTerminal(new MpaBridgeOptions { Host = "127.0.0.1", Port = 1, Token = "x" });
        Assert.False((await terminal.GetStatusAsync()).IsReady);
    }

    [Fact]
    public async Task Authorize_then_register_sends_cents_and_reuses_the_transaction_id()
    {
        await using var bridge = new FakeBridge(r => r["command"]!.GetValue<string>() switch
        {
            "AUTHORIZE" => Approved(Id(r), "INITIALIZATION", "1250"),
            "REGISTER" => Approved(Id(r), "COMPLETION", "870"),
            _ => null,
        });
        using var terminal = new MpaBridgeTerminal(bridge.Options());

        var auth = await terminal.AuthorizeAsync(12.50m);
        Assert.True(auth.IsApproved);
        Assert.Equal("2f18bff7-f00f-4e04-9a87-481ccc245e2f", auth.Reference);

        var done = await terminal.CompleteAsync(auth, 8.70m);
        Assert.True(done.IsApproved);
        Assert.Equal(8.70m, done.Amount);
        Assert.Contains("D'AZUR", done.CustomerReceipt, StringComparison.Ordinal); // HTML entity decoded
        Assert.DoesNotContain("\r", done.CustomerReceipt, StringComparison.Ordinal);

        Assert.Equal(1250, bridge.Requests[0]["amount"]!.GetValue<long>());
        Assert.Equal("978", bridge.Requests[0]["currency"]!.GetValue<string>());
        Assert.Equal(870, bridge.Requests[1]["amount"]!.GetValue<long>());
        Assert.Equal(auth.Reference, bridge.Requests[1]["transactionUniqueId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Release_is_a_register_for_zero()
    {
        await using var bridge = new FakeBridge(r => r["command"]!.GetValue<string>() == "AUTHORIZE"
            ? Approved(Id(r), "INITIALIZATION", "500")
            : Approved(Id(r), "COMPLETION", "0"));
        using var terminal = new MpaBridgeTerminal(bridge.Options());

        var auth = await terminal.AuthorizeAsync(5m);
        var release = await terminal.CompleteAsync(auth, 0m);

        Assert.True(release.IsApproved);
        Assert.Equal(0m, release.Amount);
        Assert.Equal("REGISTER", bridge.Requests[1]["command"]!.GetValue<string>());
        Assert.Equal(0, bridge.Requests[1]["amount"]!.GetValue<long>());
        Assert.Equal(auth.Reference, bridge.Requests[1]["transactionUniqueId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Customer_abort_is_cancelled_not_error()
    {
        await using var bridge = new FakeBridge(r => Cancelled(Id(r)));
        using var terminal = new MpaBridgeTerminal(bridge.Options());
        var auth = await terminal.AuthorizeAsync(1m);
        Assert.Equal(PaymentOutcome.Cancelled, auth.Outcome);
        Assert.Equal("Aborted by user", auth.Message);
    }

    [Fact]
    public async Task Silent_bridge_gives_no_response_instead_of_declined()
    {
        await using var bridge = new FakeBridge(_ => null);
        using var terminal = new MpaBridgeTerminal(bridge.Options(TimeSpan.FromMilliseconds(300)));
        var auth = await terminal.AuthorizeAsync(1m);
        Assert.Equal(PaymentOutcome.NoResponse, auth.Outcome);
    }

    [Fact]
    public async Task Cannot_complete_for_more_than_authorised()
    {
        using var terminal = new MpaBridgeTerminal(new MpaBridgeOptions { Host = "x", Token = "x" });
        var auth = new CardAuthorization(PaymentOutcome.Approved, 5m, "ref");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => terminal.CompleteAsync(auth, 6m));
    }

    [Fact]
    public async Task Collect_is_queued_with_the_instance_name()
    {
        await using var bridge = new FakeBridge(r => $$"""{"version":1,"requestId":"{{Id(r)}}","status":"QUEUED"}""");
        using var terminal = new MpaBridgeTerminal(bridge.Options());
        Assert.True((await terminal.SettleAsync()).IsAccepted);
        Assert.Equal("MPA-EMV1", bridge.Requests[0]["instanceName"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(0.1, 10)]
    [InlineData(12.345, 1235)]
    [InlineData(1, 100)]
    public void Euros_to_cents(decimal euros, long cents) => Assert.Equal(cents, MpaBridgeTerminal.ToCents(euros));
}
