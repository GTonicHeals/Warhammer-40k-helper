using Microsoft.EntityFrameworkCore;

namespace Warhammer.Data;

// Links armies from before seats existed to their campaign player: a player army whose army sheet id
// equals a player's id ("p1", "p2") plays as that player. The oldest such army wins a seat; GM armies
// are never seated. Safe to run on every startup.
public static class SeatBackfill
{
    public static async Task<int> RunAsync(AppDbContext ctx, CancellationToken ct = default)
    {
        var players = await ctx.CampaignPlayers.AsNoTracking()
            .Select(p => new { p.CampaignId, p.Id }).ToListAsync(ct);
        var armies = await ctx.OrdersOfBattle.Where(o => !o.IsGmArmy).ToListAsync(ct);

        var seated = 0;
        foreach (var p in players)
        {
            var inCampaign = armies.Where(o => o.CampaignId == p.CampaignId).ToList();
            if (inCampaign.Any(o => o.SeatId == p.Id)) continue;
            var army = inCampaign.Where(o => o.SeatId == null && o.PlayerId == p.Id)
                                 .OrderBy(o => o.CreatedUtc).FirstOrDefault();
            if (army is null) continue;
            army.SeatId = p.Id;
            seated++;
        }
        if (seated > 0) await ctx.SaveChangesAsync(ct);
        return seated;
    }
}
