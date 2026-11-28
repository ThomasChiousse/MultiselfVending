using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Vending.Persistence.Entities;

namespace Vending.Persistence;

/// <summary>Database of one payment module (local SQL Server). The central API uses the same model per shop.</summary>
public sealed class VendingDbContext(DbContextOptions<VendingDbContext> options) : DbContext(options)
{
    public DbSet<VatRateEntity> VatRates => Set<VatRateEntity>();
    public DbSet<CategoryEntity> Categories => Set<CategoryEntity>();
    public DbSet<ProductEntity> Products => Set<ProductEntity>();
    public DbSet<GlobalRecommendationEntity> GlobalRecommendations => Set<GlobalRecommendationEntity>();
    public DbSet<HappyHourEntity> HappyHours => Set<HappyHourEntity>();
    public DbSet<MenuEntity> Menus => Set<MenuEntity>();
    public DbSet<ChannelEntity> Channels => Set<ChannelEntity>();
    public DbSet<StockBatchEntity> StockBatches => Set<StockBatchEntity>();
    public DbSet<StockMovementEntity> StockMovements => Set<StockMovementEntity>();
    public DbSet<SaleEntity> Sales => Set<SaleEntity>();
    public DbSet<DispenseAttemptEntity> DispenseAttempts => Set<DispenseAttemptEntity>();
    public DbSet<TemperatureReadingEntity> TemperatureReadings => Set<TemperatureReadingEntity>();
    public DbSet<MediaServerEntity> MediaServer => Set<MediaServerEntity>();
    public DbSet<HomeVideoEntity> HomeVideos => Set<HomeVideoEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        // Euros with cents; VAT and discount percentages with 2 decimals too.
        configurationBuilder.Properties<decimal>().HavePrecision(10, 2);
    }

    /// <remarks>
    /// Catalogue ids (VAT rates, categories, products, happy hours, menus, menu steps) are assigned by the central
    /// backoffice and copied as-is to every kiosk, so they are not generated locally. Local data (channels, stock,
    /// sales, attempts) uses generated ids.
    /// </remarks>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        var b = modelBuilder;

        b.Entity<MediaServerEntity>(e =>
        {
            e.ToTable("MediaServer");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Host).HasMaxLength(200);
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Password).HasMaxLength(200);
            e.Property(x => x.ImageFolder).HasMaxLength(400);
            e.Property(x => x.VideoFolder).HasMaxLength(400);
        });

        b.Entity<HomeVideoEntity>(e =>
        {
            e.ToTable("HomeVideos");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.FileName).HasMaxLength(400);
        });

        b.Entity<VatRateEntity>(e =>
        {
            e.ToTable("VatRates");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Code).HasMaxLength(20);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<CategoryEntity>(e =>
        {
            e.ToTable("Categories");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasConversion(TranslationsConverter, TranslationsComparer).IsRequired();
            e.Property(x => x.ImagePath).HasMaxLength(400);
            e.HasOne<CategoryEntity>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProductEntity>(e =>
        {
            e.ToTable("Products");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasConversion(TranslationsConverter, TranslationsComparer).IsRequired();
            e.Property(x => x.Description).HasConversion(NullableTranslationsConverter, NullableTranslationsComparer);
            e.Property(x => x.ImagePaths).HasConversion(StringListConverter, StringListComparer);
            e.Property(x => x.Barcode).HasMaxLength(64);
            e.HasIndex(x => x.Barcode);
            e.HasOne<CategoryEntity>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.VatRate).WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Associations).WithOne().HasForeignKey(a => a.ProductId);
        });

        b.Entity<ProductAssociationEntity>(e =>
        {
            e.ToTable("ProductAssociations");
            e.HasKey(x => new { x.ProductId, x.AssociatedProductId });
            e.HasOne<ProductEntity>().WithMany().HasForeignKey(x => x.AssociatedProductId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<GlobalRecommendationEntity>(e =>
        {
            e.ToTable("GlobalRecommendations");
            e.HasKey(x => x.ProductId);
            e.HasOne<ProductEntity>().WithMany().HasForeignKey(x => x.ProductId);
        });

        b.Entity<HappyHourEntity>(e =>
        {
            e.ToTable("HappyHours");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasMany(x => x.Products).WithOne().HasForeignKey(p => p.HappyHourId);
        });
        b.Entity<HappyHourProductEntity>(e =>
        {
            e.ToTable("HappyHourProducts");
            e.HasKey(x => new { x.HappyHourId, x.ProductId });
            e.HasOne<ProductEntity>().WithMany().HasForeignKey(x => x.ProductId);
        });

        b.Entity<MenuEntity>(e =>
        {
            e.ToTable("Menus");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasConversion(TranslationsConverter, TranslationsComparer).IsRequired();
            e.Property(x => x.Description).HasConversion(NullableTranslationsConverter, NullableTranslationsComparer);
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(s => s.MenuId);
        });
        b.Entity<MenuStepEntity>(e =>
        {
            e.ToTable("MenuSteps");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasConversion(TranslationsConverter, TranslationsComparer).IsRequired();
            e.HasMany(x => x.Options).WithOne().HasForeignKey(o => o.MenuStepId);
        });
        b.Entity<MenuOptionEntity>(e =>
        {
            e.ToTable("MenuOptions");
            e.HasKey(x => new { x.MenuStepId, x.ProductId });
            e.HasOne<ProductEntity>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ChannelEntity>(e =>
        {
            e.ToTable("Channels");
            e.HasIndex(x => new { x.Machine, x.Tray, x.Channel }).IsUnique();
            e.Property(x => x.IsPresent).HasDefaultValue(true);
            e.HasMany(x => x.Batches).WithOne().HasForeignKey(s => s.ChannelId);
        });
        b.Entity<StockBatchEntity>(e =>
        {
            e.ToTable("StockBatches");
            e.HasIndex(x => new { x.ChannelId, x.Position }).IsUnique();
            e.HasOne<ProductEntity>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StockMovementEntity>(e =>
        {
            e.ToTable("StockMovements");
            e.HasIndex(x => x.Synced);
            e.HasOne<ChannelEntity>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SaleEntity>(e =>
        {
            e.ToTable("Sales");
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.Synced);
            e.Property(x => x.AuthorizationReference).HasMaxLength(100);
            e.Property(x => x.TransactionId).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SaleId);
            e.HasMany(x => x.Units).WithOne().HasForeignKey(u => u.SaleId);
            e.HasMany(x => x.Attempts).WithOne().HasForeignKey(a => a.SaleId);
        });
        b.Entity<SaleLineEntity>(e =>
        {
            e.ToTable("SaleLines");
            e.Property(x => x.Label).HasMaxLength(200);
        });
        b.Entity<SaleUnitEntity>(e => e.ToTable("SaleUnits"));
        b.Entity<TemperatureReadingEntity>(e =>
        {
            e.ToTable("TemperatureReadings");
            e.HasIndex(x => new { x.Machine, x.At });
            e.HasIndex(x => x.Synced);
        });
        b.Entity<DispenseAttemptEntity>(e =>
        {
            e.ToTable("DispenseAttempts");
            e.Property(x => x.Token).HasMaxLength(5).IsFixedLength(false);
            e.Property(x => x.Detail).HasMaxLength(200);
            e.HasOne<ChannelEntity>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static readonly JsonSerializerOptions Json = new();

    private static readonly ValueConverter<Translations, string> TranslationsConverter = new(
        v => JsonSerializer.Serialize(v, Json),
        v => new Translations(JsonSerializer.Deserialize<Dictionary<string, string>>(v, Json) ?? new()));

    private static readonly ValueConverter<Translations?, string?> NullableTranslationsConverter = new(
        v => v == null ? null : JsonSerializer.Serialize(v, Json),
        v => v == null ? null : new Translations(JsonSerializer.Deserialize<Dictionary<string, string>>(v, Json) ?? new()));

    private static readonly ValueComparer<Translations> TranslationsComparer = new(
        (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
        v => JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
        v => new Translations(v));

    private static readonly ValueComparer<Translations?> NullableTranslationsComparer = new(
        (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
        v => v == null ? 0 : JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
        v => v == null ? null : new Translations(v));

    private static readonly ValueConverter<List<string>, string> StringListConverter = new(
        v => JsonSerializer.Serialize(v, Json),
        v => JsonSerializer.Deserialize<List<string>>(v, Json) ?? new List<string>());

    private static readonly ValueComparer<List<string>> StringListComparer = new(
        (a, b) => a!.SequenceEqual(b!),
        v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode(StringComparison.Ordinal))),
        v => v.ToList());
}
