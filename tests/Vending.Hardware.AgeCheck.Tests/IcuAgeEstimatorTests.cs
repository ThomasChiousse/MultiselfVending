using System.Net;
using System.Text;

namespace Vending.Hardware.AgeCheck.Tests;

public class IcuAgeEstimatorTests
{
    /// <summary>Fake ICU: answers /Token, then each /status with the next body of the script (the last one repeats).</summary>
    private sealed class FakeIcu(params string[] statuses) : HttpMessageHandler
    {
        private int _next;
        public List<string> Requests { get; } = [];
        public bool RejectFirstStatus { get; init; }
        private bool _rejected;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add($"{request.Method} {path}");
            if (path == "/Token")
                return Json("""{"access_token":"T1","token_type":"bearer","expires_in":3600}""");
            if (RejectFirstStatus && !_rejected)
            {
                _rejected = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }
            Assert.Equal("Bearer T1", request.Headers.Authorization!.ToString());
            var body = statuses[Math.Min(_next++, statuses.Length - 1)];
            return Json(body);
        }

        private static Task<HttpResponseMessage> Json(string body) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private static string Face(int age, int tracking = 7, bool spoof = false) =>
        $$"""{"DeviceState":"ready","FaceInFrame":[{"CameraIndex":0,"Face":true,"Spoof":{{(spoof ? "true" : "false")}}}],"Detections":[{"Age":{{age}},"Camera":"camera-1","TrackingNumber":{{tracking}}}]}""";

    private const string Nobody = """{"DeviceState":"ready","FaceInFrame":[{"CameraIndex":0,"Face":false}],"Detections":[]}""";

    private static IcuAgeEstimator Icu(FakeIcu fake) =>
        new(new IcuOptions { Host = "10.0.0.5", PollInterval = TimeSpan.FromMilliseconds(5) }, fake);

    [Fact]
    public async Task Median_of_three_readings_of_the_same_face()
    {
        var fake = new FakeIcu(Nobody, Face(17), Face(23), Face(21), Face(40));
        using var icu = Icu(fake);
        var estimate = await icu.EstimateAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(21, estimate!.Age);
        Assert.Equal(3, estimate.Readings);
        Assert.Equal("POST /Token", fake.Requests[0]);
        Assert.Equal("GET /api/v1_0/status", fake.Requests[1]);
    }

    [Fact]
    public async Task Spoofed_frames_are_ignored_and_a_new_face_starts_again()
    {
        using var icu = Icu(new FakeIcu(Face(30, spoof: true), Face(16, tracking: 1), Face(25, tracking: 2), Face(26, tracking: 2), Face(27, tracking: 2)));
        var estimate = await icu.EstimateAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(26, estimate!.Age);
        Assert.Equal(2, estimate.TrackingNumber);
    }

    [Fact]
    public async Task Nobody_in_front_gives_no_estimate_at_the_end_of_the_time()
    {
        using var icu = Icu(new FakeIcu(Nobody));
        Assert.Null(await icu.EstimateAsync(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task Rejected_token_is_renewed_once()
    {
        var fake = new FakeIcu(Face(30)) { RejectFirstStatus = true };
        using var icu = Icu(fake);
        Assert.Equal(30, (await icu.EstimateAsync(TimeSpan.FromSeconds(5)))!.Age);
        Assert.Equal(2, fake.Requests.Count(r => r == "POST /Token"));
    }

    [Fact]
    public async Task Unreachable_device_gives_no_estimate_instead_of_an_exception()
    {
        using var icu = new IcuAgeEstimator(new IcuOptions { Host = "127.0.0.1" }, new ThrowingHandler());
        Assert.Null(await icu.EstimateAsync(TimeSpan.FromSeconds(1)));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("No route to host");
    }
}
