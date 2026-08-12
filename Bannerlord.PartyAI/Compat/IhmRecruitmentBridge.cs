using Bannerlord.PartyAI.Models;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace Bannerlord.PartyAI.Compat;

/// <summary>
/// Stable PAC-facing facade for the optional Improved Hire Mercenaries integration.
/// </summary>
internal static class IhmRecruitmentBridge
{
    public sealed record TemplateMatch(
        CharacterObject AdvertisedTroop,
        CharacterObject DesiredTemplateTroop);

    public sealed record HireResult(
        bool Success,
        string Reason,
        CharacterObject? Troop = null,
        int Count = 0,
        int Price = 0);

    internal static bool IsAvailable => IhmApiBinding.IsAvailable;

    internal static TemplateMatch? FindBestTemplateMatch(
        Settlement settlement,
        PartyAiEntitySettings settings) =>
        IhmSettlementPool.FindBestTemplateMatch(settlement, settings);

    internal static bool HasTemplateMatch(
        Settlement settlement,
        PartyAiEntitySettings settings) =>
        FindBestTemplateMatch(settlement, settings) is not null;

    internal static HireResult TryHireTemplateMatch(
        MobileParty party,
        Settlement settlement,
        PartyAiEntitySettings settings) =>
        IhmPurchaseService.TryHireTemplateMatch(party, settlement, settings);
}
