using Bannerlord.PartyAI.Domain;
using Bannerlord.PartyAI.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace Bannerlord.PartyAI.Compat;

/// <summary>
/// Applies IHM settlement-tier rules and PAC template matching to IHM troop pools.
/// </summary>
internal static class IhmSettlementPool
{
    internal static IhmRecruitmentBridge.TemplateMatch? FindBestTemplateMatch(
        Settlement settlement,
        PartyAiEntitySettings settings)
    {
        if (settlement is null || settings?.PartyTemplate is null)
            return null;

        var eligibleTroops = GetEligibleTroops(settlement);
        if (eligibleTroops.Count == 0)
            return null;

        IhmRecruitmentBridge.TemplateMatch? best = null;
        foreach (CharacterObject advertised in eligibleTroops)
        {
            if (advertised is null || advertised.IsHero)
                continue;

            var desiredTargets = Recruitment.UpgradeTargets(
                advertised,
                maxTierOnly: true,
                template: settings.PartyTemplate);

            foreach (CharacterObject desired in desiredTargets)
            {
                if (desired is null || !settings.PartyTemplate.Troops.Contains(desired))
                    continue;

                var candidate = new IhmRecruitmentBridge.TemplateMatch(
                    advertised,
                    desired);
                if (best is null
                    || candidate.DesiredTemplateTroop.Tier > best.DesiredTemplateTroop.Tier
                    || (candidate.DesiredTemplateTroop.Tier == best.DesiredTemplateTroop.Tier
                        && candidate.AdvertisedTroop.Tier > best.AdvertisedTroop.Tier))
                {
                    best = candidate;
                }
            }
        }

        if (best is null)
            IhmRecruitmentDiagnostics.LogRejectedPoolOnce(
                settlement,
                settings,
                eligibleTroops);

        return best;
    }

    internal static IReadOnlyList<CharacterObject> GetEligibleTroops(
        Settlement settlement) =>
        IhmApiBinding.GetTroopsForSettlement(settlement)
            .Where(t => IsTierAllowedForSettlement(t.Tier, settlement))
            .ToList();

    private static bool IsTierAllowedForSettlement(
        int tier,
        Settlement settlement)
    {
        if (settlement.IsVillage)
            return tier == 3;
        if (settlement.IsTown)
            return tier == 4;
        return settlement.IsCastle && tier >= 5 && tier <= 7;
    }
}
