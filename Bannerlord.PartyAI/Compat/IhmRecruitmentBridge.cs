using Bannerlord.PartyAI.Domain;
using Bannerlord.PartyAI.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace Bannerlord.PartyAI.Compat;

/// <summary>
/// Read-only integration with Improved Hire Mercenaries (IHM).
///
/// This class does not hire troops and does not alter IHM state.
/// It only asks IHM which troops are advertised for a settlement,
/// then checks whether those troops can satisfy the PAC party template.
/// </summary>
internal static class IhmRecruitmentBridge
{
    private const string IhmAssemblyName = "IHM";
    private const string TroopLookupMethodName = "GetTroopsForSettlement";

    private static bool _initialized;
    private static MethodInfo? _getTroopsForSettlement;
    private static object? _methodTarget;
    private static MethodInfo? _canHire;
    private static MethodInfo? _markCooldown;
    private static MethodInfo? _getCooldownDays;
    private static Type? _campaignBehaviorType;
    private static Type? _settingsType;
    private static readonly HashSet<string> LoggedPoolEvaluations = new();

    public sealed record TemplateMatch(
        CharacterObject AdvertisedTroop,
        CharacterObject DesiredTemplateTroop);

    public sealed record HireResult(
        bool Success,
        string Reason,
        CharacterObject? Troop = null,
        int Count = 0,
        int Price = 0);

    internal static bool IsAvailable =>
        EnsureInitialized();

    internal static TemplateMatch? FindBestTemplateMatch(
        Settlement settlement,
        PartyAiEntitySettings settings)
    {
        if (settlement is null || settings?.PartyTemplate is null)
        {
            return null;
        }

        var advertisedTroops = GetTroopsForSettlement(settlement);
        if (advertisedTroops.Count == 0)
        {
            return null;
        }

        TemplateMatch? best = null;

        foreach (CharacterObject advertised in advertisedTroops)
        {
            if (advertised is null || advertised.IsHero)
            {
                continue;
            }

            // PAC already knows how to traverse:
            // Centurion -> Praetorian, Bow Maiden -> Valkyrie, etc.
            //
            // maxTierOnly:true gives us the terminal template-valid destination(s)
            // reachable from the IHM-advertised troop.
            var desiredTargets = Recruitment.UpgradeTargets(
                advertised,
                maxTierOnly: true,
                template: settings.PartyTemplate);

            foreach (CharacterObject desired in desiredTargets)
            {
                if (desired is null)
                {
                    continue;
                }

                // The troop must actually resolve into the selected PAC template.
                if (!settings.PartyTemplate.Troops.Contains(desired))
                {
                    continue;
                }

                var candidate = new TemplateMatch(advertised, desired);

                // Prefer the highest-tier desired result. This makes a T6
                // destination such as Praetorian/Valkyrie/Immortal win when
                // multiple template-valid paths are possible.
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
        {
            LogRejectedPoolOnce(settlement, settings, advertisedTroops);
        }

        return best;
    }

    private static void LogRejectedPoolOnce(
        Settlement settlement,
        PartyAiEntitySettings settings,
        IReadOnlyList<CharacterObject> advertisedTroops)
    {
        var template = settings.PartyTemplate;
        if (template is null)
        {
            return;
        }

        var templateTroops = template.Troops?
            .Where(t => t is not null)
            .OrderBy(t => t.StringId)
            .ToList() ?? new List<CharacterObject>();

        string templateSignature = string.Join(
            ",",
            templateTroops.Select(t => t.StringId));
        string poolSignature = string.Join(
            ",",
            advertisedTroops
                .Where(t => t is not null)
                .OrderBy(t => t.StringId)
                .Select(t => t.StringId));
        string evaluationKey =
            $"{settlement.StringId}|{templateSignature}|{poolSignature}";

        if (!LoggedPoolEvaluations.Add(evaluationKey))
        {
            return;
        }

        var highTierAdvertisedTroops = advertisedTroops
            .Where(t => t is not null && t.Tier >= 5)
            .ToList();
        if (highTierAdvertisedTroops.Count == 0)
        {
            return;
        }

        string desired = templateTroops.Count == 0
            ? "<empty template>"
            : string.Join(
                ", ",
                templateTroops.Select(t =>
                    $"{t.Name} [{t.StringId}] (T{t.Tier})"));
        string highTierAdvertised = string.Join(
            ", ",
            highTierAdvertisedTroops
                .Select(t =>
                {
                    var destinations = Recruitment.UpgradeTargets(
                        t,
                        maxTierOnly: true,
                        template: template);
                    string destinationText = destinations.Count == 0
                        ? "no template destination"
                        : string.Join(
                            "/",
                            destinations.Select(d =>
                                $"{d.Name} [{d.StringId}]"));

                    return $"{t.Name} [{t.StringId}] (T{t.Tier}) -> " +
                        destinationText;
                }));

        Debug.Print(
            $"[PAC-IHM][POOL] {settlement.Name} [{settlement.StringId}] " +
            $"({settlement.Culture?.Name}, " +
            $"{(settlement.IsCastle ? "castle" : settlement.IsTown ? "town" : "village")}) " +
            $"has no match. Template: {desired}. " +
            $"High-tier eligible ({highTierAdvertisedTroops.Count}/" +
            $"{advertisedTroops.Count}): {highTierAdvertised}.");
    }

    internal static bool HasTemplateMatch(
        Settlement settlement,
        PartyAiEntitySettings settings)
    {
        return FindBestTemplateMatch(settlement, settings) is not null;
    }

    internal static IReadOnlyList<CharacterObject> GetTroopsForSettlement(
        Settlement settlement)
    {
        if (!EnsureInitialized() || _getTroopsForSettlement is null)
        {
            return Array.Empty<CharacterObject>();
        }

        try
        {
            object?[] args = BuildArguments(_getTroopsForSettlement, settlement);
            object? raw = _getTroopsForSettlement.Invoke(_methodTarget, args);
            return ExtractCharacterObjects(raw)
                .Where(t => IsTierAllowedForSettlement(t.Tier, settlement))
                .ToList();
        }
        catch (Exception ex)
        {
            Debug.Print(
                $"[PAC-IHM] GetTroopsForSettlement failed for " +
                $"{settlement?.Name}: {ex.GetBaseException().Message}");

            return Array.Empty<CharacterObject>();
        }
    }

    internal static HireResult TryHireTemplateMatch(
        MobileParty party,
        Settlement settlement,
        PartyAiEntitySettings settings)
    {
        if (!settings.AllowRecruitment)
        {
            return new(false, "PAC recruitment is disabled for this party");
        }

        if (party?.LeaderHero is not Hero leader)
        {
            return new(false, "party has no leader");
        }

        if (party.CurrentSettlement != settlement)
        {
            return new(false, "party is not inside the target settlement");
        }

        var match = FindBestTemplateMatch(settlement, settings);
        if (match is null)
        {
            return new(false, "the IHM settlement pool no longer matches the template");
        }

        int freeSlots = party.Party.PartySizeLimit - party.Party.NumberOfAllMembers;
        if (freeSlots <= 0)
        {
            return new(false, "party has no free troop slots", match.AdvertisedTroop);
        }

        int wage = Campaign.Current.Models.PartyWageModel
            .GetCharacterWage(match.AdvertisedTroop);
        int availableWageBudget = party.GetAvailableWageBudget();
        if (availableWageBudget < wage)
        {
            return new(false, "party wage budget is too low", match.AdvertisedTroop);
        }

        object? behavior = ResolveCampaignBehavior();
        if (behavior is null
            || _canHire is null
            || _markCooldown is null
            || _getCooldownDays is null)
        {
            return new(false, "IHM campaign purchase state is unavailable", match.AdvertisedTroop);
        }

        try
        {
            int cooldownDays = (int)(_getCooldownDays.Invoke(
                behavior,
                new object?[] { settlement }) ?? 0);
            bool canHire = (bool)(_canHire.Invoke(
                behavior,
                new object?[] { settlement, "Hire10", cooldownDays }) ?? false);
            if (!canHire)
            {
                return new(false, "IHM settlement cooldown is active", match.AdvertisedTroop);
            }

            float priceMultiplier = GetIhmSetting("GlobalPriceMult", 1f);
            int unitPrice = (int)(GetBasePrice(settlement, match.AdvertisedTroop)
                * priceMultiplier);
            if (settlement.Owner == Hero.MainHero)
            {
                unitPrice /= 2;
            }

            int requestedCount = Math.Max(1, GetIhmSetting("PlayerRecruitCount", 1));
            int affordableCount = unitPrice > 0 ? leader.Gold / unitPrice : requestedCount;
            int wageAffordableCount = wage > 0
                ? availableWageBudget / wage
                : requestedCount;
            int count = Math.Min(
                requestedCount,
                Math.Min(
                    freeSlots,
                    Math.Min(affordableCount, wageAffordableCount)));
            if (count <= 0)
            {
                return new(false, "party leader cannot afford the advertised troop", match.AdvertisedTroop);
            }

            int totalPrice = unitPrice * count;
            leader.ChangeHeroGold(-totalPrice);
            party.MemberRoster.AddToCounts(match.AdvertisedTroop, count);
            _markCooldown.Invoke(
                behavior,
                new object?[] { settlement, "Hire10" });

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

    private static bool IsTierAllowedForSettlement(
        int tier,
        Settlement settlement)
    {
        if (settlement.IsVillage)
        {
            return tier == 3;
        }

        if (settlement.IsTown)
        {
            return tier == 4;
        }

        return settlement.IsCastle && tier >= 5 && tier <= 7;
    }

    private static T GetIhmSetting<T>(string propertyName, T fallback)
    {
        try
        {
            if (_settingsType is null)
            {
                return fallback;
            }

            Type? globalSettingsDefinition = AppDomain.CurrentDomain
                .GetAssemblies()
                .Select(a => a.GetType(
                    "MCM.Abstractions.Base.Global.GlobalSettings`1",
                    throwOnError: false))
                .FirstOrDefault(t => t is not null);
            if (globalSettingsDefinition is null)
            {
                return fallback;
            }

            Type closedSettings = globalSettingsDefinition
                .MakeGenericType(_settingsType);
            object? instance = closedSettings
                .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?
                .GetValue(null);
            object? value = _settingsType
                .GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)?
                .GetValue(instance);

            return value is T typed ? typed : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static bool EnsureInitialized()
    {
        if (_initialized)
        {
            return _getTroopsForSettlement is not null;
        }

        _initialized = true;

        try
        {
            Assembly? ihmAssembly = AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(a =>
                    string.Equals(
                        a.GetName().Name,
                        IhmAssemblyName,
                        StringComparison.OrdinalIgnoreCase));

            if (ihmAssembly is null)
            {
                Debug.Print("[PAC-IHM] IHM.dll is not loaded; IHM recruitment advertisement is disabled.");
                return false;
            }

            var candidates = ihmAssembly
                .GetTypes()
                .SelectMany(t => t.GetMethods(
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.Static |
                    BindingFlags.Instance))
                .Where(m => m.Name == TroopLookupMethodName)
                .Where(m => m.GetParameters().Any(
                    p => typeof(Settlement).IsAssignableFrom(p.ParameterType)))
                .OrderByDescending(m => m.IsStatic)
                .ThenBy(m => m.GetParameters().Length)
                .ToList();

            if (candidates.Count == 0)
            {
                Debug.Print(
                    "[PAC-IHM] Could not find IHM.GetTroopsForSettlement(...) " +
                    "with a Settlement parameter.");
                return false;
            }

            foreach (MethodInfo candidate in candidates)
            {
                object? target = ResolveTarget(candidate);

                if (!candidate.IsStatic && target is null)
                {
                    continue;
                }

                _getTroopsForSettlement = candidate;
                _methodTarget = target;

                Debug.Print(
                    $"[PAC-IHM] Bound IHM advertisement provider: " +
                    $"{candidate.DeclaringType?.FullName}.{candidate.Name}(" +
                    $"{string.Join(", ", candidate.GetParameters().Select(p => p.ParameterType.Name))})");

                BindRecruitmentApis(ihmAssembly);
                return true;
            }

            Debug.Print(
                "[PAC-IHM] Found GetTroopsForSettlement, but could not obtain " +
                "an instance for any matching method.");

            return false;
        }
        catch (ReflectionTypeLoadException ex)
        {
            string errors = string.Join(
                " | ",
                ex.LoaderExceptions
                    .Where(e => e is not null)
                    .Select(e => e!.Message));

            Debug.Print($"[PAC-IHM] IHM reflection load failure: {errors}");
            return false;
        }
        catch (Exception ex)
        {
            Debug.Print(
                $"[PAC-IHM] IHM bridge initialization failed: " +
                $"{ex.GetBaseException().Message}");

            return false;
        }
    }

    private static void BindRecruitmentApis(Assembly ihmAssembly)
    {
        const BindingFlags allMethods = BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;

        _campaignBehaviorType = ihmAssembly.GetType(
            "Routiers.RoutiersCampaignBehavior");
        _settingsType = ihmAssembly.GetType("Routiers.RoutiersSettings");

        _canHire = _campaignBehaviorType?.GetMethod("CanHire", allMethods);
        _markCooldown = _campaignBehaviorType?.GetMethod(
            "MarkCooldown",
            allMethods);
        _getCooldownDays = _campaignBehaviorType?.GetMethod(
            "GetCooldownDays",
            allMethods);

        if (_canHire is not null
            && _markCooldown is not null
            && _getCooldownDays is not null)
        {
            Debug.Print(
                "[PAC-IHM] Bound IHM settlement-pool and cooldown APIs.");
        }
        else
        {
            Debug.Print(
                "[PAC-IHM] IHM purchase APIs are incomplete; navigation will " +
                "remain read-only.");
        }
    }

    private static object? ResolveCampaignBehavior()
    {
        if (_campaignBehaviorType is null || Campaign.Current is null)
        {
            return null;
        }

        try
        {
            MethodInfo? getter = typeof(Campaign)
                .GetMethods(
                    BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.Instance)
                .FirstOrDefault(m =>
                    m.Name == "GetCampaignBehavior"
                    && m.IsGenericMethodDefinition
                    && m.GetParameters().Length == 0);

            return getter?
                .MakeGenericMethod(_campaignBehaviorType)
                .Invoke(Campaign.Current, null);
        }
        catch
        {
            return null;
        }
    }

    private static object? ResolveTarget(MethodInfo method)
    {
        if (method.IsStatic)
        {
            return null;
        }

        Type? declaringType = method.DeclaringType;
        if (declaringType is null)
        {
            return null;
        }

        // Common mod singleton pattern: public/static Instance property.
        PropertyInfo? instanceProperty = declaringType.GetProperty(
            "Instance",
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Static);

        if (instanceProperty?.GetValue(null) is object propertyInstance)
        {
            return propertyInstance;
        }

        FieldInfo? instanceField = declaringType.GetField(
            "Instance",
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Static);

        if (instanceField?.GetValue(null) is object fieldInstance)
        {
            return fieldInstance;
        }

        // Last-resort support for utility/service classes with a parameterless ctor.
        ConstructorInfo? ctor = declaringType.GetConstructor(
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Instance,
            binder: null,
            Type.EmptyTypes,
            modifiers: null);

        return ctor?.Invoke(null);
    }

    private static object?[] BuildArguments(
        MethodInfo method,
        Settlement settlement)
    {
        ParameterInfo[] parameters = method.GetParameters();
        object?[] args = new object?[parameters.Length];

        for (int i = 0; i < parameters.Length; i++)
        {
            ParameterInfo p = parameters[i];
            Type t = p.ParameterType;

            if (typeof(Settlement).IsAssignableFrom(t))
            {
                args[i] = settlement;
            }
            else if (typeof(CultureObject).IsAssignableFrom(t))
            {
                args[i] = settlement.Culture;
            }
            else if (typeof(Hero).IsAssignableFrom(t))
            {
                // Read-only visibility query. MainHero is the safest identity
                // when IHM asks who is querying settlement availability.
                args[i] = Hero.MainHero;
            }
            else if (p.HasDefaultValue)
            {
                args[i] = p.DefaultValue;
            }
            else if (t == typeof(bool))
            {
                args[i] = false;
            }
            else if (t.IsEnum || t.IsValueType)
            {
                args[i] = Activator.CreateInstance(t);
            }
            else
            {
                args[i] = null;
            }
        }

        return args;
    }

    private static IReadOnlyList<CharacterObject> ExtractCharacterObjects(
        object? raw)
    {
        if (raw is null)
        {
            return Array.Empty<CharacterObject>();
        }

        if (raw is CharacterObject single)
        {
            return new[] { single };
        }

        if (raw is not IEnumerable enumerable)
        {
            return Array.Empty<CharacterObject>();
        }

        List<CharacterObject> result = new();

        foreach (object? item in enumerable)
        {
            if (item is CharacterObject troop)
            {
                result.Add(troop);
                continue;
            }

            if (item is null)
            {
                continue;
            }

            // Tolerate IHM returning wrappers, tuples, or view models.
            Type itemType = item.GetType();

            foreach (PropertyInfo property in itemType.GetProperties(
                         BindingFlags.Public |
                         BindingFlags.NonPublic |
                         BindingFlags.Instance))
            {
                if (!typeof(CharacterObject).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                if (property.GetValue(item) is CharacterObject wrapped)
                {
                    result.Add(wrapped);
                    break;
                }
            }

            foreach (FieldInfo field in itemType.GetFields(
                         BindingFlags.Public |
                         BindingFlags.NonPublic |
                         BindingFlags.Instance))
            {
                if (!typeof(CharacterObject).IsAssignableFrom(field.FieldType))
                {
                    continue;
                }

                if (field.GetValue(item) is CharacterObject wrapped)
                {
                    result.Add(wrapped);
                    break;
                }
            }
        }

        return result.Distinct().ToList();
    }

}
