using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Vending.Persistence.Tests;

/// <summary>Fresh in-memory SQLite database per test (the schema is the same model; SQL Server uses the migrations).</summary>
internal sealed class TestDb : IDbContextFactory<VendingDbContext>, IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<VendingDbContext> _options;

    public TestDb()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<VendingDbContext>().UseSqlite(_connection).Options;
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
    }

    public VendingDbContext CreateDbContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}
