using Bannerlord.PartyAI.Models;
using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace Bannerlord.PartyAI.Compat;

/// <summary>
/// Validates and executes a party-specific purchase using IHM pricing and cooldown state.
/// </summary>
internal static class IhmPurchaseService
{
    private const string HireCooldownKey = "Hire10";

    internal static IhmRecruitmentBridge.HireResult TryHireTemplateMatch(
        MobileParty party,
        Settlement settlement,
        PartyAiEntitySettings settings)
    {
        if (!settings.AllowRecruitment)
            return new(false, "PAC recruitment is disabled for this party");
        if (party?.LeaderHero is not Hero leader)
            return new(false, "party has no leader");
        if (party.CurrentSettlement != settlement)
            return new(false, "party is not inside the target settlement");

        var match = IhmSettlementPool.FindBestTemplateMatch(settlement, settings);
        if (match is null)
            return new(false, "the IHM settlement pool no longer matches the template");

        int freeSlots = party.Party.PartySizeLimit - party.Party.NumberOfAllMembers;
        if (freeSlots <= 0)
            return new(false, "party has no free troop slots", match.AdvertisedTroop);

        int wage = Campaign.Current.Models.PartyWageModel
            .GetCharacterWage(match.AdvertisedTroop);
        int availableWageBudget = party.GetAvailableWageBudget();
        if (availableWageBudget < wage)
            return new(false, "party wage budget is too low", match.AdvertisedTroop);
        if (!IhmApiBinding.PurchaseApisAvailable)
            return new(false, "IHM campaign purchase state is unavailable", match.AdvertisedTroop);

        try
        {
            int cooldownDays = IhmApiBinding.GetCooldownDays(settlement);
            if (!IhmApiBinding.CanHire(settlement, HireCooldownKey, cooldownDays))
                return new(false, "IHM settlement cooldown is active", match.AdvertisedTroop);

            float priceMultiplier = IhmApiBinding.GetSetting("GlobalPriceMult", 1f);
            int unitPrice = (int)(GetBasePrice(settlement, match.AdvertisedTroop)
                * priceMultiplier);
            if (settlement.Owner == Hero.MainHero)
                unitPrice /= 2;

            int requestedCount = Math.Max(
                1,
                IhmApiBinding.GetSetting("PlayerRecruitCount", 1));
            int affordableCount = unitPrice > 0
                ? leader.Gold / unitPrice
                : requestedCount;
            int wageAffordableCount = wage > 0
                ? availableWageBudget / wage
                : requestedCount;
            int count = Math.Min(
                requestedCount,
                Math.Min(
                    freeSlots,
                    Math.Min(affordableCount, wageAffordableCount)));
            if (count <= 0)
                return new(false, "party leader cannot afford the advertised troop", match.AdvertisedTroop);

            int totalPrice = unitPrice * count;
            leader.ChangeHeroGold(-totalPrice);
            party.MemberRoster.AddToCounts(match.AdvertisedTroop, count);
            IhmApiBinding.MarkCooldown(settlement, HireCooldownKey);

            return new(
                true,
                "hired through the IHM-compatible settlement transaction",
                match.AdvertisedTroop,
                count,
                totalPrice);
        }
        catch (Exception ex)
        {
            return new(
                false,
                $"IHM purchase invocation failed: {ex.GetBaseException().Message}",
                match.AdvertisedTroop);
        }
    }

    private static int GetBasePrice(
        Settlement settlement,
        CharacterObject troop)
    {
        int tierPrice = settlement.IsCastle
            ? 300
            : settlement.IsTown
                ? 100
                : 50;
        return tierPrice * troop.Tier;
    }
}
