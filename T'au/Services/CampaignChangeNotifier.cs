namespace Warhammer.Services;

// Singleton broadcast: a write to a campaign tells every open circuit (the War Room TV) to reload.
public sealed class CampaignChangeNotifier
{
    public event Action<int>? Changed;

    public void Notify(int campaignId) => Changed?.Invoke(campaignId);
}
