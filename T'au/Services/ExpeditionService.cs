using Microsoft.EntityFrameworkCore;
using Warhammer.Data;
using Warhammer.Helpers;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;

namespace Warhammer.Services;

// The party on the Campaign Map: which army it is, where it stands, and its token.
// Every write is a targeted update (never a whole-campaign save), then tells the War Room to reload.
public class ExpeditionService(
    IDbContextFactory<AppDbContext> dbFactory,
    CampaignManagerService          campaigns,
    CampaignChangeNotifier?         notifier = null)
{
    public const int MaxTokenImageChars = 200_000;
    public const string JpegDataUrlPrefix = "data:image/jpeg;base64,";

    private static readonly System.Buffers.SearchValues<char> Base64Chars =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=");

    public async Task<Expedition> GetAsync()
    {
        var campaignId = await campaigns.GetCurrentCampaignIdAsync();
        await using var ctx = await dbFactory.CreateDbContextAsync();
        return await GetOrCreateAsync(ctx, campaignId);
    }

    public async Task<OrderOfBattle?> GetPartyArmyAsync()
    {
        var e = await GetAsync();
        if (e.PartyOrderId is null) return null;
        await using var ctx = await dbFactory.CreateDbContextAsync();
        return await ctx.OrdersOfBattle.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == e.PartyOrderId && o.CampaignId == e.CampaignId);
    }

    public async Task SetPartyArmyAsync(string? orderId)
    {
        var campaignId = await campaigns.GetCurrentCampaignIdAsync();
        await using var ctx = await dbFactory.CreateDbContextAsync();
        if (orderId is not null &&
            !await ctx.OrdersOfBattle.AnyAsync(o => o.Id == orderId && o.CampaignId == campaignId && !o.IsGmArmy))
            throw new InvalidOperationException("The party army must be a player army of this campaign.");

        await GetOrCreateAsync(ctx, campaignId);
        await ctx.Expeditions.Where(e => e.CampaignId == campaignId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.PartyOrderId, orderId));
        notifier?.Notify(campaignId);
    }

    // False (nothing written) when the territory is hidden and the caller did not ask to reveal it.
    public async Task<bool> MovePartyAsync(string territoryId, bool revealIfHidden = false)
    {
        var campaignId = await campaigns.GetCurrentCampaignIdAsync();
        await using var ctx = await dbFactory.CreateDbContextAsync();
        var territories = ctx.Nodes.OfType<Territory>().Where(t => t.Id == territoryId && t.CampaignId == campaignId);
        var isPublic = await territories.Select(t => (bool?)t.IsPublic).FirstOrDefaultAsync();
        if (isPublic is null) throw new InvalidOperationException("That is not a territory of this campaign.");
        if (!isPublic.Value)
        {
            if (!revealIfHidden) return false;
            await territories.ExecuteUpdateAsync(s => s.SetProperty(t => t.IsPublic, true));
        }

        await GetOrCreateAsync(ctx, campaignId);
        await ctx.Expeditions.Where(e => e.CampaignId == campaignId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.PartyTerritoryId, territoryId));
        notifier?.Notify(campaignId);
        return true;
    }

    public async Task SetTokenPresetAsync(string presetId)
    {
        if (TokenPresets.Find(presetId) is null)
            throw new InvalidOperationException($"Unknown token preset '{presetId}'.");
        var campaignId = await campaigns.GetCurrentCampaignIdAsync();
        await using var ctx = await dbFactory.CreateDbContextAsync();
        await GetOrCreateAsync(ctx, campaignId);
        await ctx.Expeditions.Where(e => e.CampaignId == campaignId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.TokenPresetId, presetId)
                .SetProperty(e => e.TokenImage, (string?)null));
        notifier?.Notify(campaignId);
    }

    public async Task SetTokenImageAsync(string dataUrl)
    {
        // Only what the upload makes (a base64 JPEG): the value lands in a CSS url(), so nothing
        // else, no svg and no quote, may get through.
        if (dataUrl is null || !dataUrl.StartsWith(JpegDataUrlPrefix, StringComparison.Ordinal) ||
            dataUrl.Length == JpegDataUrlPrefix.Length ||
            dataUrl.AsSpan(JpegDataUrlPrefix.Length).ContainsAnyExcept(Base64Chars))
            throw new InvalidOperationException("The token must be a base64 JPEG data URL.");
        if (dataUrl.Length > MaxTokenImageChars)
            throw new InvalidOperationException("The token image is too large.");
        var campaignId = await campaigns.GetCurrentCampaignIdAsync();
        await using var ctx = await dbFactory.CreateDbContextAsync();
        await GetOrCreateAsync(ctx, campaignId);
        await ctx.Expeditions.Where(e => e.CampaignId == campaignId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.TokenImage, dataUrl));
        notifier?.Notify(campaignId);
    }

    public static string TokenUrl(Expedition e) =>
        e.TokenImage
        ?? TokenPresets.Find(e.TokenPresetId)?.Url
        ?? TokenPresets.Find(TokenPresets.DefaultId)!.Url;

    private static async Task<Expedition> GetOrCreateAsync(AppDbContext ctx, int campaignId)
    {
        var existing = await ctx.Expeditions.AsNoTracking().FirstOrDefaultAsync(e => e.CampaignId == campaignId);
        if (existing is not null) return existing;

        var players = await ctx.OrdersOfBattle.AsNoTracking()
            .Where(o => o.CampaignId == campaignId && !o.IsGmArmy)
            .Select(o => o.Id).Take(2).ToListAsync();
        var created = new Expedition { CampaignId = campaignId, PartyOrderId = players.Count == 1 ? players[0] : null };
        ctx.Expeditions.Add(created);
        try
        {
            await ctx.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another scope inserted the row first (TV and GM tab loading together): use theirs.
            ctx.Entry(created).State = EntityState.Detached;
            return await ctx.Expeditions.AsNoTracking().FirstAsync(e => e.CampaignId == campaignId);
        }
        ctx.Entry(created).State = EntityState.Detached;
        return created;
    }
}
