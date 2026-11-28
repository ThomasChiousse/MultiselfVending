using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Vending.Persistence;

/// <summary>
/// Checks run before migrating, so a wrong connection string fails with a clear message instead of
/// creating tables in master or in another application's database.
/// </summary>
public static class DatabaseGuard
{
    private static readonly string[] SystemDatabases = ["master", "model", "msdb", "tempdb"];

    /// <summary>The connection string must name the kiosk's own database (Database= / Initial Catalog=).</summary>
    public static void CheckSqlServerTarget(string connectionString)
    {
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException(
                "The SQL Server connection string has no database name. Add e.g. \"Database=MultiselfVending;\" " +
                "otherwise SQL Server uses the login's default database (usually master).");
        if (SystemDatabases.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The connection string points to the system database '{name}'. Use a dedicated database, e.g. \"Database=MultiselfVending;\".");
    }

    /// <summary>
    /// Refuses to migrate a database that already holds tables this application did not create, or that was
    /// created by migrations this build does not know (older development build).
    /// </summary>
    public static async Task CheckSchemaOwnershipAsync(VendingDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false)) return; // does not exist yet: will be created

        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var known = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var dbName = db.Database.GetDbConnection().Database;

        var unknown = applied.Where(m => !known.Contains(m)).ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException(
                $"Database '{dbName}' was created by another build of the kiosk (migration {unknown[0]} is unknown to this one). " +
                "During development, drop that database and start again.");

        if (applied.Count == 0)
        {
            var tables = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name <> '__EFMigrationsHistory'")
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            if (tables > 0)
                throw new InvalidOperationException(
                    $"Database '{dbName}' already contains {tables} table(s) that were not created by this application. " +
                    "Point the connection string to a new, empty database (e.g. \"Database=MultiselfVending;\").");
        }
    }
}
