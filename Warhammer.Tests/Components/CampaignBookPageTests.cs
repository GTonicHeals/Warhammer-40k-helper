using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Campaign;
using Warhammer.Services;
using Warhammer.Services.Auth;
using Warhammer.Tests.Campaign;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class CampaignBookPageTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly CampaignManagerService _mgr;
    private readonly CampaignBookService _book;
    private readonly int _src;
    private readonly int _entry;

    public CampaignBookPageTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _mgr  = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        _book = new CampaignBookService(CreateFactory(), _mgr, NullLogger<CampaignBookService>.Instance);
        _ctx.Services.AddSingleton(_mgr);
        _ctx.Services.AddSingleton(_book);
        _src   = CampaignBookServiceTests.SeedPlayedAsync(CreateContext).GetAwaiter().GetResult();
        _entry = _book.ShelveAsync(_src, "Arc I", "Ten against the storm", ["gm"], false).GetAwaiter().GetResult();
    }

    private IRenderedComponent<CampaignBook> RenderAsGm(int id)
    {
        _ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role);
        return _ctx.RenderComponent<CampaignBook>(p => p.Add(x => x.Id, id));
    }

    [Fact]
    public void Non_GM_sees_notice()
    {
        _ctx.AddTestAuthorization().SetAuthorized("player");
        var cut = _ctx.RenderComponent<CampaignBook>(p => p.Add(x => x.Id, _entry));

        cut.WaitForElement("#gm-only-notice").TextContent.Should().Contain("Campaign Book");
        cut.FindAll("#book-summary").Should().BeEmpty();
    }

    [Fact]
    public void GM_sees_all_sections()
    {
        var cut = RenderAsGm(_entry);
        cut.WaitForElement("#book-summary");

        foreach (var id in new[] { "#book-map", "#book-territories", "#book-notes", "#book-armies", "#book-requisitions" })
            cut.FindAll(id).Should().ContainSingle(id);
        cut.Find("#book-blurb").TextContent.Should().Contain("Ten against the storm");
    }

    [Fact]
    public void Facts_count_territories_events_notes_and_requisitions()
    {
        var cut = RenderAsGm(_entry);

        var facts = cut.WaitForElement("#book-facts").TextContent;
        facts.Should().Contain("2 territories").And.Contain("1 secret event").And.Contain("1 GM note")
             .And.Contain("1 requisition").And.Contain("Ironstorm").And.Contain("Ultramarines");
    }

    [Fact]
    public void Territories_show_secret_event_text()
    {
        var cut = RenderAsGm(_entry);

        cut.WaitForElement("#book-territories").TextContent.Should().Contain("Orks in the reeds");
    }

    [Fact]
    public async Task Blurb_can_be_edited()
    {
        var cut = RenderAsGm(_entry);
        cut.WaitForElement("#book-blurb-edit").Click();
        cut.WaitForElement("#book-blurb-text").Input("A new back cover");
        cut.Find("#book-blurb-save").Click();

        cut.WaitForAssertion(() => cut.Find("#book-blurb").TextContent.Should().Contain("A new back cover"));
        (await _book.LoadAsync(_entry))!.Campaign.BookBlurb.Should().Be("A new back cover");
    }

    [Fact]
    public void Start_run_from_book_page_switches()
    {
        var cut = RenderAsGm(_entry);
        cut.WaitForElement("#book-start").Click();
        cut.WaitForElement("#run-confirm").Click();

        cut.WaitForAssertion(() =>
        {
            var current = _mgr.GetCurrentCampaignIdAsync().GetAwaiter().GetResult();
            using var db = CreateContext();
            var c = db.Campaigns.AsNoTracking().Single(x => x.Id == current);
            c.Id.Should().NotBe(_src).And.NotBe(_entry);
            c.CampaignName.Should().Be("Arc I");
            c.IsBookEntry.Should().BeFalse();
        });
    }

    [Fact]
    public async Task Start_run_of_entry_deleted_elsewhere_shows_error()
    {
        var cut = RenderAsGm(_entry);
        cut.WaitForElement("#book-start").Click();
        await _mgr.DeleteCampaignAsync(_entry);

        cut.WaitForElement("#run-confirm").Click();

        cut.WaitForElement("#book-error").TextContent.Should().Contain("no longer");
    }

    [Fact]
    public void Live_campaign_id_shows_not_found()
    {
        var cut = RenderAsGm(_src);

        cut.WaitForElement("#book-not-found");
        cut.Markup.Should().NotContain("Ten against the storm").And.NotContain("Orks in the reeds");
    }

    void IDisposable.Dispose()
    {
        _ctx.Dispose();
        base.Dispose();
    }
}
