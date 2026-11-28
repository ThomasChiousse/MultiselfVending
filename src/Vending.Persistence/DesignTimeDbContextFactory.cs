using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Vending.Persistence;

/// <summary>Used only by `dotnet ef` to build migrations; never connects.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VendingDbContext>
{
    public VendingDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<VendingDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=Vending;Trusted_Connection=True")
            .Options);
}
