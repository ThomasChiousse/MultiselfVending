using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Vending.Application.Sales;
using Vending.Domain.Stock;
using Vending.Kiosk.Core.Logging;
using Vending.Kiosk.Core.ViewModels;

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

    [Fact]
    public async Task Sale_log_tells_the_cart_the_payment_means_every_204_status_and_the_stock()
    {
        using var logs = new MemoryLogs();
        await using var k = await Kiosk.StartAsync(logs: logs);
        k.Shell.StartOrder();
        k.Select("Boissons");
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Tile("Eau minérale 50 cl").AddCommand.Execute(null);
        k.Shell.StartSale(PaymentMethod.Card);
        await Kiosk.Until(() => k.Shell.Current is ThanksViewModel);

        Assert.Contains(logs.Lines, l => l.Contains("Cart: +1 × Eau minérale 50 cl (#10) → 2 in cart", StringComparison.Ordinal));
        Assert.Contains(logs.Lines, l => l.StartsWith("Payment method chosen: Card for 2", StringComparison.Ordinal));
        Assert.Contains(logs.Lines, l => l.Contains("Dispensed Eau minérale 50 cl (#10)", StringComparison.Ordinal)
                                          && l.Contains("all machines 8 → 7", StringComparison.Ordinal));
        Assert.Contains(logs.Lines, l => l.Contains("all machines 7 → 6", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Manager_log_names_the_product_and_the_change()
    {
        using var logs = new MemoryLogs();
        await using var k = await Kiosk.StartAsync(logs: logs);
        k.Shell.OpenManager(0);
        ((ManagerViewModel)k.Shell.Current).OpenChannel(new ChannelAddress(0, 11, 0));
        var editor = (ChannelEditorViewModel)k.Shell.Overlay!;
        await editor.DecreaseCommand.ExecuteAsync(editor.Batches[0]);

        Assert.Contains(logs.Lines, l => l.Contains("-1 × Eau minérale 50 cl (#10, batch 1) — Eau minérale 50 cl in channel: 8 → 7", StringComparison.Ordinal));
    }

    private sealed class MemoryLogs : ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();
        public IReadOnlyList<string> Lines => [.. _lines];
        public ILogger CreateLogger(string categoryName) => new Logger(_lines);
        public void Dispose() { }

        private sealed class Logger(System.Collections.Concurrent.ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue(formatter(state, exception));
        }
    }
}
