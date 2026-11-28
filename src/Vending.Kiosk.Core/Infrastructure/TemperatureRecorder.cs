using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Machines;
using Vending.Persistence;
using Vending.Persistence.Entities;

namespace Vending.Kiosk.Core.Infrastructure;

/// <summary>
/// Every few minutes, stores the last known temperature of each machine (the JSD reports it by itself about every
/// 2 minutes; we also ask after each record). The backoffice draws monitoring curves from these rows.
/// </summary>
public sealed partial class TemperatureRecorder : IDisposable
{
    private readonly IMachineMonitor _machines;
    private readonly IDbContextFactory<VendingDbContext> _contexts;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly ITimer _timer;
    private int _busy;

    public TemperatureRecorder(IMachineMonitor machines, IDbContextFactory<VendingDbContext> contexts, TimeProvider clock,
        TimeSpan interval, ILogger? logger = null)
    {
        _machines = machines;
        _contexts = contexts;
        _clock = clock;
        _logger = logger ?? NullLogger.Instance;
        _timer = clock.CreateTimer(_ => _ = RecordAsync(), null, interval, interval);
    }

    /// <summary>Writes one row per machine with a known temperature, then asks the machines for fresh values.</summary>
    public async Task RecordAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var now = _clock.GetUtcNow();
            var rows = _machines.Machines.Where(m => m.Temperature is not null).Select(m => new TemperatureReadingEntity
            {
                Machine = m.Machine, At = now, Temperature = m.Temperature, Setpoint = m.Setpoint, CoolUnitOn = m.CoolUnitOn, DoorOpen = m.IsDoorOpen,
            }).ToList();
            if (rows.Count > 0)
            {
                await using var db = await _contexts.CreateDbContextAsync().ConfigureAwait(false);
                db.TemperatureReadings.AddRange(rows);
                await db.SaveChangesAsync().ConfigureAwait(false);
                foreach (var r in rows) LogRecorded(r.Machine, r.Temperature, r.Setpoint);
            }
            await _machines.RefreshAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A failed record must not stop the next ones.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    public void Dispose() => _timer.Dispose();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Temperature machine {Machine}: {Temperature} °C (setpoint {Setpoint})")]
    private partial void LogRecorded(int machine, decimal? temperature, decimal? setpoint);

    [LoggerMessage(Level = LogLevel.Error, Message = "Temperature record failed")]
    private partial void LogFailed(Exception ex);
}
