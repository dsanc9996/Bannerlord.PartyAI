using Bannerlord.PartyAI.Domain;
using Bannerlord.PartyAI.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace Bannerlord.PartyAI.Compat;

/// <summary>
/// Owns IHM compatibility log formatting and duplicate suppression.
/// </summary>
internal static class IhmRecruitmentDiagnostics
{
    private static readonly HashSet<string> LoggedPoolEvaluations = new();

    internal static void LogRejectedPoolOnce(
        Settlement settlement,
        PartyAiEntitySettings settings,
        IReadOnlyList<CharacterObject> eligibleTroops)
    {
        var template = settings.PartyTemplate;
        if (template is null)
            return;

        var templateTroops = template.Troops?
            .Where(t => t is not null)
            .OrderBy(t => t.StringId)
            .ToList() ?? new List<CharacterObject>();
        string templateSignature = string.Join(",", templateTroops.Select(t => t.StringId));
        string poolSignature = string.Join(",", eligibleTroops
            .Where(t => t is not null)
            .OrderBy(t => t.StringId)
            .Select(t => t.StringId));
        string evaluationKey =
            $"{settlement.StringId}|{templateSignature}|{poolSignature}";
        if (!LoggedPoolEvaluations.Add(evaluationKey))
            return;

        var highTierTroops = eligibleTroops
            .Where(t => t is not null && t.Tier >= 5)
            .ToList();
        if (highTierTroops.Count == 0)
            return;

        string desired = templateTroops.Count == 0
            ? "<empty template>"
            : string.Join(", ", templateTroops.Select(t =>
                $"{t.Name} [{t.StringId}] (T{t.Tier})"));
        string highTierEligible = string.Join(", ", highTierTroops.Select(t =>
        {
            var destinations = Recruitment.UpgradeTargets(
                t,
                maxTierOnly: true,
                template: template);
            string destinationText = destinations.Count == 0
                ? "no template destination"
                : string.Join("/", destinations.Select(d =>
                    $"{d.Name} [{d.StringId}]"));
            return $"{t.Name} [{t.StringId}] (T{t.Tier}) -> {destinationText}";
        }));

        Debug.Print(
            $"[PAC-IHM][POOL] {settlement.Name} [{settlement.StringId}] " +
            $"({settlement.Culture?.Name}, " +
            $"{(settlement.IsCastle ? "castle" : settlement.IsTown ? "town" : "village")}) " +
            $"has no match. Template: {desired}. " +
            $"High-tier eligible ({highTierTroops.Count}/{eligibleTroops.Count}): " +
            $"{highTierEligible}.");
    }

    internal static void LogAssemblyUnavailable() => Debug.Print(
        "[PAC-IHM] IHM.dll is not loaded; IHM recruitment advertisement is disabled.");

    internal static void LogTroopProviderMissing() => Debug.Print(
        "[PAC-IHM] Could not find IHM.GetTroopsForSettlement(...) with a Settlement parameter.");

    internal static void LogProviderTargetUnavailable() => Debug.Print(
        "[PAC-IHM] Found GetTroopsForSettlement, but could not obtain an instance for any matching method.");

    internal static void LogProviderBound(MethodInfo method) => Debug.Print(
        $"[PAC-IHM] Bound IHM advertisement provider: " +
        $"{method.DeclaringType?.FullName}.{method.Name}(" +
        $"{string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})");

    internal static void LogPurchaseApisBound(bool complete) => Debug.Print(
        complete
            ? "[PAC-IHM] Bound IHM settlement-pool and cooldown APIs."
            : "[PAC-IHM] IHM purchase APIs are incomplete; navigation will remain read-only.");

    internal static void LogTroopLookupFailure(
        Settlement settlement,
        Exception exception) => Debug.Print(
        $"[PAC-IHM] GetTroopsForSettlement failed for {settlement?.Name}: " +
        $"{exception.GetBaseException().Message}");

    internal static void LogReflectionLoadFailure(
        ReflectionTypeLoadException exception)
    {
        string errors = string.Join(" | ", exception.LoaderExceptions
            .Where(e => e is not null)
            .Select(e => e!.Message));
        Debug.Print($"[PAC-IHM] IHM reflection load failure: {errors}");
    }

    internal static void LogInitializationFailure(Exception exception) =>
        Debug.Print(
            $"[PAC-IHM] IHM bridge initialization failed: " +
            $"{exception.GetBaseException().Message}");
}
