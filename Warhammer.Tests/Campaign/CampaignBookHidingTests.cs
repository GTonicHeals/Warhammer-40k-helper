using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Services;
using Warhammer.Tests.TestInfrastructure;
using CampaignEntity = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Campaign;

// Book entries live in the Campaigns table but must never be played or listed as campaigns.
public class CampaignBookHidingTests : SqliteTestBase
{
    private CampaignManagerService Svc() =>
        new(CreateFactory(), NullLogger<CampaignManagerService>.Instance);

    private async Task<int> SeedAsync(string name, bool book, DateTime? lastOpened)
    {
        await using var ctx = CreateContext();
        var c = new CampaignEntity { CampaignName = name, IsBookEntry = book, LastOpenedUtc = lastOpened };
        ctx.Campaigns.Add(c);
        await ctx.SaveChangesAsync();
        return c.Id;
    }

    [Fact]
    public async Task Book_entry_is_never_current()
    {
        await SeedAsync("Book", book: true, DateTime.UtcNow);
        var live = await SeedAsync("Live", book: false, DateTime.UtcNow.AddHours(-1));

        (await Svc().GetCurrentCampaignIdAsync()).Should().Be(live);
    }

    [Fact]
    public async Task Only_book_entries_seeds_a_default_live_campaign()
    {
        var book = await SeedAsync("Book", book: true, DateTime.UtcNow);

        var id = await Svc().GetCurrentCampaignIdAsync();

        id.Should().NotBe(book);
        await using var ctx = CreateContext();
        (await ctx.Campaigns.FindAsync(id))!.IsBookEntry.Should().BeFalse();
    }

    [Fact]
    public async Task List_excludes_book_entries()
    {
        await SeedAsync("Live", book: false, null);
        await SeedAsync("Book", book: true, null);

        (await Svc().ListCampaignsAsync()).Select(c => c.Name).Should().Equal("Live");
    }

    [Fact]
    public async Task Switching_to_a_book_entry_throws()
    {
        await SeedAsync("Live", book: false, null);
        var book = await SeedAsync("Book", book: true, null);

        await Svc().Invoking(s => s.SwitchToAsync(book)).Should().ThrowAsync<InvalidOperationException>();
    }
}
