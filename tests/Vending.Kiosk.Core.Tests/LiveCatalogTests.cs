using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vending.Kiosk.Core.Media;
using Vending.Kiosk.Core.ViewModels;
using Vending.Persistence;
using Vending.Persistence.Entities;

namespace Vending.Kiosk.Core.Tests;

/// <summary>Backoffice changes reach the kiosk without a restart.</summary>
public sealed class LiveCatalogTests : IDisposable
{
    private readonly string _images = Path.Combine(Path.GetTempPath(), $"vending-live-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_images)) Directory.Delete(_images, recursive: true);
    }

    private static async Task ChangeAsync(Kiosk k, Action<VendingDbContext> change)
    {
        await using var db = await k.Services.GetRequiredService<IDbContextFactory<VendingDbContext>>().CreateDbContextAsync();
        change(db);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_product_renamed_in_the_database_shows_at_the_next_order()
    {
        await using var k = await Kiosk.StartAsync();
        await ChangeAsync(k, db => db.Products.Single(p => p.Id == 10).Name = new Translations { ["fr"] = "Eau de source 50 cl" });

        k.Shell.StartOrder();
        k.Select("Boissons");
        await Kiosk.Until(() => k.Catalog.Products.Any(p => p.Name == "Eau de source 50 cl"));
    }

    [Fact]
    public async Task A_new_product_can_be_loaded_by_the_manager_without_a_restart()
    {
        await using var k = await Kiosk.StartAsync();
        await ChangeAsync(k, db =>
        {
            var model = db.Products.AsNoTracking().Single(p => p.Id == 10);
            db.Products.Add(new ProductEntity
            {
                CategoryId = model.CategoryId, VatRateId = model.VatRateId, SalePriceInclVat = 2.5m,
                Name = new Translations { ["fr"] = "Limonade artisanale" },
            });
        });

        k.Shell.OpenManager(0);
        await Kiosk.Until(() => k.Context.Catalog.Products.Values.Any(p => p.Name.ToString() == "Limonade artisanale" && p.Id > 41));   // id generated
        ((ManagerViewModel)k.Shell.Current).OpenChannel(new Domain.Stock.ChannelAddress(0, 11, 0));
        var editor = (ChannelEditorViewModel)k.Shell.Overlay!;
        editor.SelectLetterCommand.Execute("L");
        Assert.Contains(editor.Products, p => p.Name == "Limonade artisanale");
    }

    [Fact]
    public async Task Opening_a_category_fetches_its_missing_pictures_and_redraws_the_tiles()
    {
        var remote = new FakeRemote { ["/images/eau-v2.png"] = [1, 2, 3] };
        await using var k = await Kiosk.StartAsync(
            overrides: new() { ["Kiosk:Media:ImageFolder"] = _images, ["Kiosk:Media:SyncMinutes"] = "0" },
            configure: s => s.AddSingleton<IMediaRemote>(remote));
        await ChangeAsync(k, db =>
        {
            db.MediaServer.Add(new MediaServerEntity { Host = "ftp.example.test", UserName = "u", Password = "p" });
            db.Products.Single(p => p.Id == 10).ImagePaths = ["eau-v2.png", "not-uploaded-yet.png"];
        });

        k.Shell.StartOrder();
        await Kiosk.Until(() => k.Context.Catalog.FindProduct(10)!.ImagePaths.Contains("eau-v2.png"));
        k.Select("Boissons");

        await Kiosk.Until(() => File.Exists(Path.Combine(_images, "eau-v2.png")));
        await Kiosk.Until(() => remote.Requested.Contains("/images/not-uploaded-yet.png"));
        await Task.Delay(300);                                 // let the batch in progress finish

        var asked = remote.Requested.Count;
        k.Select("Boissons");                                  // the missing one is not asked again right away
        await Task.Delay(200);
        Assert.Equal(asked, remote.Requested.Count);
    }
}
