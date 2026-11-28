using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Vending.Kiosk.Core.Logging;

/// <summary>
/// Text log files, one per month in a folder per year: <c>logs\2026\11_november.txt</c>.
/// Every line starts with the local date and time: <c>2026-11-28 18:57:38.123 [INF] Kiosk: Order started</c>.
/// Lines are flushed at once, so nothing is lost if the PC loses power.
/// </summary>
[ProviderAlias("File")]
public sealed class MonthlyFileLoggerProvider : ILoggerProvider
{
    private readonly string _folder;
    private readonly TimeProvider _clock;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private string? _currentPath;

    public MonthlyFileLoggerProvider(string folder, TimeProvider? clock = null)
    {
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>"logs\2026\11_november.txt" for November 2026.</summary>
    public static string PathFor(string folder, DateTime localTime)
    {
        var month = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(localTime.Month).ToLowerInvariant();
        return Path.Combine(folder, localTime.Year.ToString(CultureInfo.InvariantCulture),
            $"{localTime.Month:00}_{month}.txt");
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, ShortName(categoryName));

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var now = _clock.GetLocalNow().DateTime;
        var line = new StringBuilder()
            .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(" [").Append(Level(level)).Append("] ")
            .Append(category).Append(": ").Append(message);
        if (exception is not null) line.AppendLine().Append("    ").Append(exception.ToString().Replace("\n", "\n    ", StringComparison.Ordinal));

        lock (_lock)
        {
            try
            {
                var path = PathFor(_folder, now);
                if (path != _currentPath)
                {
                    _writer?.Dispose();
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
                    {
                        AutoFlush = true,
                    };
                    _currentPath = path;
                }
                _writer!.WriteLine(line.ToString());
            }
            catch (IOException)
            {
                // Logging must never break the kiosk (disk full, file locked...).
                _currentPath = null;
            }
            catch (UnauthorizedAccessException)
            {
                _currentPath = null;
            }
        }
    }

    private static string Level(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "---",
    };

    /// <summary>"Vending.Hardware.Jofemar.JConnect.JConnectLink" → "JConnectLink".</summary>
    private static string ShortName(string category)
    {
        var dot = category.LastIndexOf('.');
        return dot >= 0 ? category[(dot + 1)..] : category;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class FileLogger(MonthlyFileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (!IsEnabled(logLevel)) return;
            provider.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}

public static class MonthlyFileLoggerExtensions
{
    /// <summary>Adds the monthly text files; levels are filtered with "Logging:File:LogLevel" (or "Logging:LogLevel").</summary>
    public static ILoggingBuilder AddMonthlyFiles(this ILoggingBuilder builder, string folder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<ILoggerProvider>(sp => new MonthlyFileLoggerProvider(folder, sp.GetService<TimeProvider>()));
        return builder;
    }
}
