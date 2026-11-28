using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Vending.Kiosk.Core.Logging;

namespace Vending.Kiosk.Core.Tests;

public class LoggingTests
{
    [Fact]
    public void Lines_go_to_one_file_per_month_in_a_folder_per_year_with_a_timestamp()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"vending-logs-{Guid.NewGuid():N}");
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 23, 59, 58, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        try
        {
            using (var provider = new MonthlyFileLoggerProvider(folder, clock))
            {
                var logger = provider.CreateLogger("Vending.Kiosk.Core.Something");
                logger.LogInformation("Order started");
                clock.Advance(TimeSpan.FromSeconds(3));      // midnight: December
                logger.LogWarning("Door opened");
            }

            var november = File.ReadAllLines(Path.Combine(folder, "2026", "11_november.txt"));
            Assert.Equal(["2026-11-30 23:59:58.000 [INF] Something: Order started"], november);
            var december = File.ReadAllLines(Path.Combine(folder, "2026", "12_december.txt"));
            Assert.Equal(["2026-12-01 00:00:01.000 [WRN] Something: Door opened"], december);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
