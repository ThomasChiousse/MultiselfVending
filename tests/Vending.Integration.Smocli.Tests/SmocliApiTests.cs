using System.Net;
using Vending.Application.Configuration;

namespace Vending.Integration.Smocli.Tests;

public sealed class SmocliApiTests
{
    private sealed class FakeServer : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body, string? Auth)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!.AbsoluteUri, body, request.Headers.Authorization?.ToString()));
            return request.RequestUri!.AbsolutePath switch
            {
                "/TOKEN" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"abc","token_type":"bearer","expires_in":1209599}""") },
                "/api/Info/GetMag" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("\"42\"") },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }
    }

    [Fact]
    public async Task Token_then_shop_id_with_the_bearer_token_and_the_token_is_reused()
    {
        var server = new FakeServer();
        using var http = new HttpClient(server);
        var api = new SmocliApi(http, new SmocliOptions { ApiBaseUrl = "https://api.test:1512", ApiUser = "kiosk", ApiPassword = "p&ss", ShopCode = "M 12" });

        Assert.Equal(42, await api.GetStoreIdAsync());
        Assert.Equal(42, await api.GetStoreIdAsync());

        Assert.Equal(3, server.Requests.Count); // one token for both calls
        var token = server.Requests[0];
        Assert.Equal("https://api.test:1512/TOKEN", token.Url);
        Assert.Equal("grant_type=password&username=kiosk&password=p%26ss", token.Body);
        Assert.Equal("https://api.test:1512/api/Info/GetMag?id=M%2012", server.Requests[1].Url);
        Assert.Equal("Bearer abc", server.Requests[1].Auth);
    }

    [Fact]
    public async Task Configured_shop_id_is_used_without_calling_the_api()
    {
        using var directory = new SmocliDirectory(new SmocliOptions { StoreId = "7" }, api: null);
        Assert.Equal(7, await directory.StoreIdAsync());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    [InlineData("O", true)]
    [InlineData("1", true)]
    [InlineData("N", false)]
    [InlineData("", false)]
    public void Verifier_column_is_read_whatever_its_type(object value, bool verified) =>
        Assert.Equal(verified, SmocliDirectory.IsVerified(value));

    [Fact]
    public void Verifier_null_means_not_verified() => Assert.False(SmocliDirectory.IsVerified(DBNull.Value));
}
