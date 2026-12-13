using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.AgeCheck;

namespace Vending.Hardware.AgeCheck;

/// <summary>
/// Age estimation with an ICU camera ("Age Verification - Poll" in the ICU Network API): GET /status every
/// 250 ms until a valid face is seen. Improvements on the previous kiosk: several readings of the same face are
/// taken and the median is used (one reading can be off by a few years), frames flagged as spoof are ignored,
/// the token is renewed on 401, and every device problem gives "no estimate" instead of an exception.
/// </summary>
public sealed partial class IcuAgeEstimator : IAgeEstimator, IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _http;
    private readonly IcuOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Uri _root;
    private string? _token;
    private DateTimeOffset _tokenExpires;

    public IcuAgeEstimator(IcuOptions options, HttpMessageHandler? handler = null, TimeProvider? clock = null, ILogger<IcuAgeEstimator>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _root = new Uri(options.UseHttps ? $"https://{options.Host}:44345/" : $"http://{options.Host}:8060/");
        _http = new HttpClient(handler ?? DefaultHandler(options), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(5) };
    }

    public string Name => $"ICU {_options.Host}";

    // The device's HTTPS certificate is self-signed: accepted for this device only (LAN), never elsewhere.
#pragma warning disable CA5359, CA2000
    private static HttpClientHandler DefaultHandler(IcuOptions options) => options.UseHttps
        ? new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }
        : new HttpClientHandler();
#pragma warning restore CA5359, CA2000

    public async Task<AgeEstimate?> EstimateAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // One scan at a time: a second caller waits (it would read the same face anyway).
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await PollAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AgeEstimate?> PollAsync(TimeSpan timeout, CancellationToken ct)
    {
        var start = _clock.GetTimestamp();
        var readings = new List<int>();
        int? tracking = null;
        var polls = 0;
        while (_clock.GetElapsedTime(start) < timeout)
        {
            ct.ThrowIfCancellationRequested();
            var next = _clock.GetElapsedTime(start) + _options.PollInterval;
            polls++;
            Reading? reading;
            try
            {
                reading = await ReadOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // device down, network, bad JSON: no estimate, the customer can log in instead
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogDeviceProblem(_options.Host, ex.Message);
                return null;
            }

            if (reading is { } r)
            {
                // A different face (tracking number changed): start again with that one.
                if (tracking is not null && r.Tracking is not null && r.Tracking != tracking) readings.Clear();
                tracking = r.Tracking ?? tracking;
                readings.Add(r.Age);
                if (readings.Count >= Math.Max(1, _options.ReadingsWanted)) break;
            }

            var wait = next - _clock.GetElapsedTime(start);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
        }

        var seconds = _clock.GetElapsedTime(start).TotalSeconds;
        if (readings.Count == 0)
        {
            LogNoFace(polls, seconds);
            return null;
        }
        readings.Sort();
        var estimate = new AgeEstimate(readings[readings.Count / 2], readings.Count, tracking);
        var all = string.Join("/", readings);
        LogEstimate(estimate.Age, all, polls, seconds);
        return estimate;
    }

    private readonly record struct Reading(int Age, int? Tracking);

    /// <summary>One GET /status: the age of the face in front of the camera, or null (none / not valid).</summary>
    private async Task<Reading?> ReadOnceAsync(CancellationToken ct)
    {
        var status = await GetStatusAsync(ct).ConfigureAwait(false);
        if (!string.Equals(status.DeviceState, "ready", StringComparison.OrdinalIgnoreCase)) return null;

        var frame = status.FaceInFrame?.Find(f => f.CameraIndex == _options.CameraIndex);
        if (frame is not null && (frame.Spoof || frame.SpoofTerminated || !frame.Face)) return null;

        var detections = status.Detections ?? [];
        var detection = detections.Find(d => string.Equals(d.Camera, $"camera-{_options.CameraIndex + 1}", StringComparison.OrdinalIgnoreCase))
            ?? (detections.Count == 1 ? detections[0] : null); // some firmwares name cameras differently
        return detection is { Age: > 0 } d ? new Reading(d.Age, d.TrackingNumber) : null;
    }

    private async Task<IcuStatus> GetStatusAsync(CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await TokenAsync(ct).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_root, "api/v1_0/status"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                _token = null; // expired or the device was reset: one new token
                continue;
            }
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<IcuStatus>(text, Json) ?? new IcuStatus();
        }
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is not null && _clock.GetUtcNow() < _tokenExpires) return _token;
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = _options.User,
            ["password"] = _options.Password,
        });
        using var response = await _http.PostAsync(new Uri(_root, "Token"), content, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("ICU refused the API credentials (Kiosk:AgeCheck:IcuUser / IcuPassword).");
        response.EnsureSuccessStatusCode();
        var token = JsonSerializer.Deserialize<TokenResponse>(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), Json);
        if (string.IsNullOrWhiteSpace(token?.AccessToken)) throw new InvalidOperationException("ICU returned no token.");
        _token = token.AccessToken;
        _tokenExpires = _clock.GetUtcNow().AddSeconds(Math.Max(0, (token.ExpiresIn > 0 ? token.ExpiresIn : 3600) - 60));
        return _token;
    }

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "ICU: estimated age {Age} (readings {Readings}, {Polls} polls, {Seconds:0.0} s)")]
    private partial void LogEstimate(int age, string readings, int polls, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "ICU: no valid face ({Polls} polls, {Seconds:0.0} s)")]
    private partial void LogNoFace(int polls, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ICU {Host} not usable: {Reason}")]
    private partial void LogDeviceProblem(string host, string reason);

    internal sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("expires_in")] public long ExpiresIn { get; set; }
    }

    internal sealed class IcuStatus
    {
        public string? DeviceState { get; set; }
        public List<FaceInFrameItem>? FaceInFrame { get; set; }
        public List<DetectionItem>? Detections { get; set; }
    }

    internal sealed class FaceInFrameItem
    {
        public int CameraIndex { get; set; }
        public bool Face { get; set; }
        public bool Spoof { get; set; }
        public bool SpoofTerminated { get; set; }
    }

    internal sealed class DetectionItem
    {
        public int Age { get; set; }
        public string? Camera { get; set; }
        public int? TrackingNumber { get; set; }
    }
}
