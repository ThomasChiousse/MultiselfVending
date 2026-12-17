using Microsoft.Extensions.Time.Testing;
using Vending.Application.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Simulators;
using Vending.Kiosk.Core.Localization;
using Vending.Kiosk.Core.ViewModels;

namespace Vending.Kiosk.Core.Tests;

public class HomeAndThanksTests
{
    private static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Successful_sale_returns_home_after_5_seconds()
    {
        var clock = Clock();
        await using var k = await Kiosk.StartAsync(clock);
        k.Shell.StartOrder();
        k.Shell.ShowThanks(1m, 0, 0, false);
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.IsType<ThanksViewModel>(k.Shell.Current);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(k.Shell.IsHome);
    }

    [Fact]
    public async Task Sale_with_a_refund_stays_15_seconds()
    {
        var clock = Clock();
        await using var k = await Kiosk.StartAsync(clock);
        k.Shell.StartOrder();
        k.Shell.ShowThanks(1m, 1.80m, 0, false);
        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.IsType<ThanksViewModel>(k.Shell.Current);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(k.Shell.IsHome);
    }

    [Fact]
    public async Task Videos_play_every_30_seconds_on_the_home_screen_only()
    {
        var clock = Clock();
        await using var k = await Kiosk.StartAsync(clock);
        using var videos = new HomeVideoScheduler(k.Shell, ["a.mp4", "b.mp4"]);
        var played = new List<string>();
        var stops = 0;
        videos.PlayRequested += (_, v) => played.Add(v);
        videos.StopRequested += (_, _) => stops++;

        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Empty(played);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["a.mp4"], played);

        videos.VideoEnded();
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(["a.mp4", "b.mp4"], played);

        videos.VideoTapped();
        Assert.Equal(1, stops);
        Assert.True(k.Shell.IsHome);
        k.Shell.StartOrder();
        Kiosk.Tick(clock, 60);
        Assert.Equal(2, played.Count);                       // no video while ordering
    }

    [Fact]
    public void Languages_are_not_duplicated()
    {
        var l = new Localizer(["fr-FR", "en-GB", "fr-FR", "en-GB"], "fr-FR");
        Assert.Equal(["FR", "EN"], l.Languages.Select(x => x.Code));
        Assert.Equal(["FR", "EN"], new Localizer([], "fr-FR").Languages.Select(x => x.Code));
    }

    [Fact]
    public async Task Category_disappears_when_nothing_in_it_can_be_bought_and_comes_back()
    {
        await using var k = await Kiosk.StartAsync();
        // Lemon tarts and chocolate tablets (also in desserts) gone: desserts only has the yoghurts stuck behind an expired one.
        k.Context.Inventory[new ChannelAddress(0, 15, 1)].Reset([]);
        k.Context.Inventory[new ChannelAddress(0, 12, 1)].Reset([]);
        k.Shell.StartOrder();
        Assert.DoesNotContain(k.Catalog.Categories, c => c.Name == "Desserts");

        k.Context.Inventory[new ChannelAddress(0, 15, 0)].RemoveFront();   // backoffice ejects the expired yoghurt
        k.Catalog.Refresh();
        Assert.Contains(k.Catalog.Categories, c => c.Name == "Desserts");
    }

    [Fact]
    public async Task Menu_disappears_when_one_of_its_steps_has_nothing_left()
    {
        await using var k = await Kiosk.StartAsync();
        k.Context.Inventory[new ChannelAddress(0, 15, 1)].Reset([]);         // no tart, yoghurt blocked: no dessert
        k.Shell.StartOrder();
        Assert.Empty(k.Catalog.MenuEntries);
    }

    [Fact]
    public async Task Tapping_a_video_closes_it_and_stays_on_the_home_screen()
    {
        var clock = Clock();
        await using var k = await Kiosk.StartAsync(clock);
        using var videos = new HomeVideoScheduler(k.Shell, ["a.mp4"]);
        var played = 0;
        videos.PlayRequested += (_, _) => played++;
        clock.Advance(TimeSpan.FromSeconds(30));
        videos.VideoTapped();
        Assert.True(k.Shell.IsHome);
        Assert.False(videos.IsPlaying);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(2, played);                              // still on the home screen: next video 30 s later
    }

    [Fact]
    public async Task Product_with_a_second_category_is_listed_in_both()
    {
        await using var k = await Kiosk.StartAsync();
        k.Shell.StartOrder();
        k.Select("Snacks");
        Assert.Contains(k.Catalog.Products, p => p.Name == "Tablette de chocolat");
        k.Select("Desserts");
        Assert.Contains(k.Catalog.Products, p => p.Name == "Tablette de chocolat");
    }
}
