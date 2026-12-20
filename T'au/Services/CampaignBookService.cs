using Microsoft.EntityFrameworkCore;
using Warhammer.Data;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;

namespace Warhammer.Services;

// The Campaign Book: shelved, cleaned copies of campaigns that new runs start from.
// Book entries are Campaigns rows with IsBookEntry = true (see CampaignManagerService, which hides them).
public class CampaignBookService(
    IDbContextFactory<AppDbContext> dbFactory,
    CampaignManagerService          campaigns,
    ILogger<CampaignBookService>    logger)
{
    public async Task<IReadOnlyList<OrderOfBattle>> ListArmiesAsync(int campaignId)
    {
        await using var ctx = await dbFactory.CreateDbContextAsync();
        return await ctx.OrdersOfBattle.AsNoTracking()
            .Where(o => o.CampaignId == campaignId)
            .OrderBy(o => o.ArmyName)
            .ToListAsync();
    }

    // Copies a campaign into the book, cleaned for a new group. The source campaign is not changed.
    public async Task<int> ShelveAsync(int campaignId, string name, string blurb,
                                       IReadOnlyCollection<string> keptArmyIds, bool clearTerritoryControl)
    {
        var (campaign, armies) = await LoadGraphAsync(campaignId, keptArmyIds.Contains);

        if (!string.IsNullOrWhiteSpace(name)) campaign.CampaignName = name.Trim();
        campaign.IsBookEntry   = true;
        campaign.BookBlurb     = blurb.Trim();
        campaign.LastOpenedUtc = null;
        CleanForNewGroup(campaign, armies, clearTerritoryControl);

        var id = await SaveCopyAsync(campaign, armies);
        logger.LogInformation("Shelved campaign {Source} as book entry {Id}", campaignId, id);
        return id;
    }

    public async Task<IReadOnlyList<BookEntrySummary>> ListAsync()
    {
        await using var ctx = await dbFactory.CreateDbContextAsync();
        var rows = await ctx.Campaigns
            .Where(c => c.IsBookEntry)
            .Select(c => new
            {
                c.Id, c.CampaignName, c.BookBlurb,
                Territories = c.MapNodes.Count(n => n is Territory),
                Armies      = ctx.OrdersOfBattle.Count(o => o.CampaignId == c.Id),
            })
            .ToListAsync();

        return rows
            .Select(r => new BookEntrySummary(r.Id, r.CampaignName, FirstLine(r.BookBlurb), r.Territories, r.Armies))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<BookEntry?> LoadAsync(int bookEntryId)
    {
        await using var ctx = await dbFactory.CreateDbContextAsync();
        if (!await ctx.Campaigns.AnyAsync(c => c.Id == bookEntryId && c.IsBookEntry)) return null;
        var (campaign, armies) = await LoadGraphAsync(bookEntryId);
        return new BookEntry(campaign, armies);
    }

    public async Task SetBlurbAsync(int bookEntryId, string blurb)
    {
        var trimmed = (blurb ?? "").Trim();
        await using var ctx = await dbFactory.CreateDbContextAsync();
        await ctx.Campaigns.Where(c => c.Id == bookEntryId && c.IsBookEntry)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.BookBlurb, trimmed));
    }

    // Copies a book entry as a new live campaign, makes it current and returns it loaded.
    public async Task<Campaign> StartRunAsync(int bookEntryId, string name)
    {
        await using (var ctx = await dbFactory.CreateDbContextAsync())
        {
            if (!await ctx.Campaigns.AnyAsync(c => c.Id == bookEntryId && c.IsBookEntry))
                throw new InvalidOperationException($"Campaign {bookEntryId} is not a Campaign Book entry.");
        }

        var (campaign, armies) = await LoadGraphAsync(bookEntryId);
        if (!string.IsNullOrWhiteSpace(name)) campaign.CampaignName = name.Trim();
        campaign.IsBookEntry   = false;
        campaign.BookBlurb     = "";
        campaign.LastOpenedUtc = null;

        var id = await SaveCopyAsync(campaign, armies);
        logger.LogInformation("Started run {Id} from book entry {Entry}", id, bookEntryId);
        await campaigns.SwitchToAsync(id);
        return await campaigns.LoadCampaignAsync();
    }

    // Detached graph with fresh IDs everywhere, ready to be inserted as a new campaign.
    // keepArmy sees each army's original ID; null keeps them all.
    private async Task<(Campaign Campaign, List<OrderOfBattle> Armies)> LoadGraphAsync(
        int campaignId, Func<string, bool>? keepArmy = null)
    {
        await using var ctx = await dbFactory.CreateDbContextAsync();
        var campaign = await ctx.Campaigns
            .Include(c => c.Players)
            .Include(c => c.MapNodes)
            .Include(c => c.GmNotebook)
            .AsSplitQuery()
            .AsNoTracking()
            .SingleAsync(c => c.Id == campaignId);
        var armies = await ctx.OrdersOfBattle.Include(o => o.Units).AsNoTracking()
            .Where(o => o.CampaignId == campaignId)
            .OrderBy(o => o.ArmyName)
            .ToListAsync();
        if (keepArmy is not null) armies = armies.Where(a => keepArmy(a.Id)).ToList();

        campaign.Id = 0;
        campaign.BattleHistory = new();

        var nodeIds = campaign.MapNodes.ToDictionary(n => n.Id, _ => Guid.NewGuid().ToString());
        string Remap(string id) => nodeIds.TryGetValue(id, out var mapped) ? mapped : id;
        foreach (var n in campaign.MapNodes)
        {
            n.Id = nodeIds[n.Id];
            n.CampaignId = 0;
            n.ConnectedNodeIds = n.ConnectedNodeIds.Select(Remap).ToList();
            if (n is CampaignEvent { AttachedToNodeId: { } attached } ev) ev.AttachedToNodeId = Remap(attached);
        }
        foreach (var note in campaign.GmNotebook)
        {
            note.Id = Guid.NewGuid().ToString();
            note.CampaignId = 0;
            if (note.NodeId is { } nodeId) note.NodeId = Remap(nodeId);
        }
        foreach (var p in campaign.Players) p.CampaignId = 0;

        var now = DateTime.UtcNow;
        var armyIds = new Dictionary<string, string>();
        foreach (var army in armies)
        {
            var newId = Guid.NewGuid().ToString();
            armyIds[army.Id] = newId;
            army.Id = newId;
            army.CreatedUtc = army.UpdatedUtc = now;
            foreach (var u in army.Units)
            {
                u.Id = Guid.NewGuid().ToString();
                u.OrderOfBattleId = army.Id;
            }
        }
        // Holders follow their army into the copy; a holder whose army was dropped is cleared.
        // What the player had been shown never carries over (and no Expedition row is copied).
        foreach (var t in campaign.MapNodes.OfType<Territory>())
        {
            if (t.ControllingOrderId is { } oldArmy)
            {
                if (armyIds.TryGetValue(oldArmy, out var newArmy)) t.ControllingOrderId = newArmy;
                else { t.ControllingOrderId = null; t.ControllingPlayerId = null; }
            }
            t.OwnerKnown = false;
            t.KnownControllingPlayerId = t.KnownControllingOrderId = null;
        }
        return (campaign, armies);
    }

    private static void CleanForNewGroup(Campaign campaign, List<OrderOfBattle> armies, bool clearTerritoryControl)
    {
        var seat = 0;
        foreach (var p in campaign.Players.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            p.Name = $"Player {++seat}";
            p.Wins = p.Losses = p.VictoryPoints = p.CampaignPoints = 0;
        }
        foreach (var n in campaign.MapNodes)
        {
            if (n is CampaignEvent ev) ev.IsEventRevealed = false;
            if (clearTerritoryControl && n is Territory t) { t.ControllingPlayerId = null; t.ControllingOrderId = null; }
        }
        foreach (var note in campaign.GmNotebook)
        {
            note.IsPublic = false;
            note.RevealedAt = null;
        }
        foreach (var army in armies)
        {
            army.RequisitionLog = new();
            foreach (var u in army.Units)
            {
                u.Xp = u.BattlesPlayed = u.BattlesSurvived = u.UnitsDestroyed = u.ModelsLost = u.WoundsLost = 0;
                u.LegendaryVeteransUsed = false;
                u.BattleHonours = new();
                u.BattleScars = new();
            }
        }
    }

    private async Task<int> SaveCopyAsync(Campaign campaign, List<OrderOfBattle> armies)
    {
        await using var ctx = await dbFactory.CreateDbContextAsync();
        await using var tx = await ctx.Database.BeginTransactionAsync();
        ctx.Campaigns.Add(campaign);
        await ctx.SaveChangesAsync();
        foreach (var army in armies) army.CampaignId = campaign.Id;
        ctx.OrdersOfBattle.AddRange(armies);
        await ctx.SaveChangesAsync();
        await tx.CommitAsync();
        return campaign.Id;
    }

    private static string FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
}
