namespace Vending.Persistence.Tests;

public class DatabaseGuardTests
{
    [Theory]
    [InlineData("Server=home-sqlserver,3223;User Id=sa;Password=x;TrustServerCertificate=True")]
    [InlineData("Server=.;Database=master;Trusted_Connection=True")]
    [InlineData("Server=.;Initial Catalog=TEMPDB;Trusted_Connection=True")]
    public void Refuses_missing_or_system_database(string connectionString)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseGuard.CheckSqlServerTarget(connectionString));
        Assert.Contains("MultiselfVending", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Server=home-sqlserver,3223;Database=MultiselfVending;User Id=sa;Password=x")]
    [InlineData("Server=.;Initial Catalog=Vending;Trusted_Connection=True")]
    public void Accepts_a_dedicated_database(string connectionString) =>
        DatabaseGuard.CheckSqlServerTarget(connectionString);
}
