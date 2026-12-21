using Microsoft.EntityFrameworkCore;
using Warhammer.Data;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Services.Crusade;

namespace Warhammer.Services;

public sealed record StartingUnit(string RosterId, string DatasheetName);

public sealed record PlayerDraft(string Name, string HomeSheetId, string ArmyName, int SupplyLimit,
                                 IReadOnlyList<StartingUnit> Units);

// The Game Master's campaign setup: each player is a seat plus the Crusade army that plays as it,
// with starting units from any army sheet.
public sealed class PlayerSetupService(IDbContextFactory<AppDbContext> dbFactory, CampaignManagerService campaigns,
                                       CrusadeManagerService crusades, RosterLoadService rosters,
                                       ILogger<PlayerSetupService> logger)
{
    // Checks every draft before writing anything, then saves all players, armies and cards at once.
    // Returns the new seat ids in draft order.
    public async Task<IReadOnlyList<string>> AddPlayersAsync(IReadOnlyList<PlayerDraft> drafts)
    {
        if (drafts.Count == 0) throw new ArgumentException("Set up at least one player.");

        var built = new List<(PlayerDraft Draft, OrderOfBattle Army)>();
        for (var i = 0; i < drafts.Count; i++)
        {
            var d = drafts[i];
            var who = string.IsNullOrWhiteSpace(d.Name) ? $"Player {i + 1}" : d.Name.Trim();
            if (string.IsNullOrWhiteSpace(d.Name)) throw new ArgumentException($"Player {i + 1} needs a name.");
            var roster = string.IsNullOrEmpty(d.HomeSheetId) ? null : await rosters.LoadRosterAsync(d.HomeSheetId);
            var force = roster?.Roster?.Forces?.FirstOrDefault();
            if (force is null) throw new ArgumentException($"{who} needs a home army sheet.");

            var army = new OrderOfBattle
            {
                ArmyName = string.IsNullOrWhiteSpace(d.ArmyName) ? who : d.ArmyName.Trim(),
                PlayerId = d.HomeSheetId,
                Faction = force.CatalogueName ?? d.HomeSheetId,
                DetachmentName = force.Selections.FirstOrDefault(s => s.Name == "Detachment")
                    ?.Selections?.FirstOrDefault()?.Name ?? "",
                SupplyLimit = d.SupplyLimit > 0 ? d.SupplyLimit : 1000,
                IsGmArmy = false,
            };
            foreach (var u in d.Units)
            {
                var units = await rosters.UnitsByNameAsync(u.RosterId);
                if (!units.TryGetValue(u.DatasheetName, out var sheet))
                    throw new ArgumentException($"{who}: {u.DatasheetName} is not in army sheet {u.RosterId}.");
                army.Units.Add(GrantRules.CardFor(sheet.Name ?? u.DatasheetName, GrantRules.PointsOf(sheet),
                                                  sheet, u.RosterId, d.HomeSheetId));
            }
            built.Add((d, army));
        }

        var campaignId = await campaigns.GetCurrentCampaignIdAsync();
        var seats = new List<string>();
        await using (var ctx = await dbFactory.CreateDbContextAsync())
        {
            var taken = await ctx.CampaignPlayers.Where(p => p.CampaignId == campaignId).Select(p => p.Id).ToListAsync();
            foreach (var (draft, army) in built)
            {
                var seat = NextSeatId(taken);
                taken.Add(seat);
                seats.Add(seat);
                ctx.CampaignPlayers.Add(new CampaignPlayer { Id = seat, CampaignId = campaignId, Name = draft.Name.Trim() });
                army.CampaignId = campaignId;
                army.SeatId = seat;
                ctx.OrdersOfBattle.Add(army);
            }
            await ctx.SaveChangesAsync();
        }
        logger.LogInformation("Set up {Count} players in campaign {Id}", seats.Count, campaignId);

        campaigns.Invalidate();
        await crusades.LoadAllCrusadesAsync();
        return seats;
    }

    public static string NextSeatId(IEnumerable<string> existingIds)
    {
        var max = existingIds
            .Where(id => id.Length > 1 && id[0] == 's' && int.TryParse(id[1..], out _))
            .Select(id => int.Parse(id[1..]))
            .DefaultIfEmpty(0).Max();
        return $"s{max + 1}";
    }
}
