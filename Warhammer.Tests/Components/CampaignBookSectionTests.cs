using AngleSharp.Html.Dom;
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

public class CampaignBookSectionTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly CampaignManagerService _mgr;
    private readonly CampaignBookService _book;
    private readonly int _src;

    public CampaignBookSectionTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _mgr  = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        _book = new CampaignBookService(CreateFactory(), _mgr, NullLogger<CampaignBookService>.Instance);
        _ctx.Services.AddSingleton(_mgr);
        _ctx.Services.AddSingleton(_book);
        _src = CampaignBookServiceTests.SeedPlayedAsync(CreateContext).GetAwaiter().GetResult();
    }

    private IRenderedComponent<Campaigns> RenderAsGm()
    {
        _ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role);
        var cut = _ctx.RenderComponent<Campaigns>();
        cut.WaitForElement("#campaign-book");
        return cut;
    }

    [Fact]
    public void Non_GM_sees_no_book_section_or_shelve_buttons()
    {
        _ctx.AddTestAuthorization().SetAuthorized("player");
        var cut = _ctx.RenderComponent<Campaigns>();
        cut.WaitForElement(".campaigns-table");

        cut.FindAll("#campaign-book").Should().BeEmpty();
        cut.FindAll(".shelve-btn").Should().BeEmpty();
    }

    [Fact]
    public void GM_shelve_panel_ticks_GM_armies_by_default()
    {
        var cut = RenderAsGm();

        cut.Find(".shelve-btn").Click();

        cut.WaitForAssertion(() =>
        {
            var boxes = cut.FindAll(".shelve-army").Cast<IHtmlInputElement>().ToDictionary(b => b.Value);
            boxes["gm"].IsChecked.Should().BeTrue();
            boxes["pl"].IsChecked.Should().BeFalse();
        });
    }

    [Fact]
    public async Task GM_shelving_adds_a_book_entry()
    {
        var cut = RenderAsGm();
        cut.Find(".shelve-btn").Click();
        cut.WaitForElement("#shelve-name").Input("Arc I");
        cut.Find("#shelve-blurb").Input("Ten against the storm");

        cut.Find("#shelve-confirm").Click();

        cut.WaitForAssertion(() => cut.Find(".book-entry").TextContent.Should().Contain("Arc I"));
        (await _book.ListAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task GM_can_delete_a_book_entry()
    {
        await _book.ShelveAsync(_src, "Arc I", "", ["gm"], false);
        var cut = RenderAsGm();
        cut.WaitForElement(".book-entry");

        cut.Find(".book-delete").Click();
        cut.WaitForElement(".book-delete-input").Input("Arc I");
        cut.Find(".book-delete-confirm").Click();

        cut.WaitForAssertion(() => cut.FindAll(".book-entry").Should().BeEmpty());
        (await _book.ListAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Start_run_of_entry_deleted_elsewhere_shows_error()
    {
        var id = await _book.ShelveAsync(_src, "Arc I", "", ["gm"], false);
        var cut = RenderAsGm();
        cut.WaitForElement(".book-entry");
        cut.Find(".book-start").Click();
        await _mgr.DeleteCampaignAsync(id);

        cut.WaitForElement("#run-confirm").Click();

        cut.WaitForElement(".alert-danger").TextContent.Should().Contain("no longer");
        cut.FindAll(".book-entry").Should().BeEmpty("the list is refreshed");
    }

    [Fact]
    public async Task GM_start_run_switches_to_new_campaign()
    {
        await _book.ShelveAsync(_src, "Arc I", "", ["gm"], false);
        var cut = RenderAsGm();
        cut.WaitForElement(".book-entry");

        cut.Find(".book-start").Click();
        cut.WaitForElement("#run-name").Input("Run 2");
        cut.Find("#run-confirm").Click();

        cut.WaitForAssertion(() =>
        {
            var current = _mgr.GetCurrentCampaignIdAsync().GetAwaiter().GetResult();
            using var db = CreateContext();
            var c = db.Campaigns.AsNoTracking().Single(x => x.Id == current);
            c.CampaignName.Should().Be("Run 2");
            c.IsBookEntry.Should().BeFalse();
        });
    }

    void IDisposable.Dispose()
    {
        _ctx.Dispose();
        base.Dispose();
    }
}
