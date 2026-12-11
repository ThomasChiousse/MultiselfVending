using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vending.Application.Configuration;

namespace Vending.Integration.Smocli;

/// <summary>
/// The SMOCLI web API: a bearer token (POST /TOKEN, user + password), then this kiosk's shop id
/// (GET api/Info/GetMag?id=ShopCode). The token is kept until shortly before it expires.
/// </summary>
public sealed class SmocliApi(HttpClient http, SmocliOptions options, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private string? _token;
    private DateTimeOffset _tokenValidUntil;

    internal sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("expires_in")] public long ExpiresIn { get; set; }
    }

    private Uri Url(string relative) => new(new Uri(options.ApiBaseUrl.TrimEnd('/') + "/"), relative);

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_token is not null && _clock.GetUtcNow() < _tokenValidUntil) return _token;
        if (string.IsNullOrWhiteSpace(options.ApiUser))
            throw new InvalidOperationException("Kiosk:Accounts:Smocli:ApiUser / ApiPassword are not set (appsettings.local.json).");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = options.ApiUser,
            ["password"] = options.ApiPassword,
        });
        using var response = await http.PostAsync(Url("TOKEN"), content, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var token = JsonSerializer.Deserialize<TokenResponse>(body);
        if (string.IsNullOrEmpty(token?.AccessToken)) throw new InvalidOperationException("SMOCLI API returned no access_token.");
        _token = token.AccessToken;
        // Renewed one minute early; 1 h when the server does not say.
        _tokenValidUntil = _clock.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(60, token.ExpiresIn > 0 ? token.ExpiresIn : 3600) - 60);
        return _token;
    }

    /// <summary>The shop id of this kiosk in SMOCLI (IDEN_MAGASIN).</summary>
    public async Task<int> GetStoreIdAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.ShopCode))
            throw new InvalidOperationException("Kiosk:Accounts:Smocli:ShopCode (or StoreId) is not set.");
        var token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("api/Info/GetMag?id=" + Uri.EscapeDataString(options.ShopCode)));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = (await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Trim().Trim('"');
        return int.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new InvalidOperationException($"SMOCLI API: unexpected shop id \"{body}\" for {options.ShopCode}.");
    }
}
