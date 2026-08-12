using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace Bannerlord.PartyAI.Compat;

/// <summary>
/// Owns all reflection against the optional IHM assembly.
/// </summary>
internal static class IhmApiBinding
{
    private const string IhmAssemblyName = "IHM";
    private const string TroopLookupMethodName = "GetTroopsForSettlement";

    private static bool _initialized;
    private static MethodInfo? _getTroopsForSettlement;
    private static object? _troopLookupTarget;
    private static MethodInfo? _canHire;
    private static MethodInfo? _markCooldown;
    private static MethodInfo? _getCooldownDays;
    private static Type? _campaignBehaviorType;
    private static Type? _settingsType;

    internal static bool IsAvailable => EnsureInitialized();

    internal static bool PurchaseApisAvailable
    {
        get
        {
            EnsureInitialized();
            return _canHire is not null
                && _markCooldown is not null
                && _getCooldownDays is not null
                && ResolveCampaignBehavior() is not null;
        }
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
            object? raw = _getTroopsForSettlement.Invoke(_troopLookupTarget, args);
            return ExtractCharacterObjects(raw);
        }
        catch (Exception ex)
        {
            IhmRecruitmentDiagnostics.LogTroopLookupFailure(settlement, ex);
            return Array.Empty<CharacterObject>();
        }
    }

    internal static int GetCooldownDays(Settlement settlement)
    {
        object? behavior = ResolveCampaignBehavior();
        return behavior is null || _getCooldownDays is null
            ? 0
            : (int)(_getCooldownDays.Invoke(
                behavior,
                new object?[] { settlement }) ?? 0);
    }

    internal static bool CanHire(
        Settlement settlement,
        string key,
        int cooldownDays)
    {
        object? behavior = ResolveCampaignBehavior();
        return behavior is not null
            && _canHire is not null
            && (bool)(_canHire.Invoke(
                behavior,
                new object?[] { settlement, key, cooldownDays }) ?? false);
    }

    internal static void MarkCooldown(Settlement settlement, string key)
    {
        object? behavior = ResolveCampaignBehavior();
        _markCooldown?.Invoke(behavior, new object?[] { settlement, key });
    }

    internal static T GetSetting<T>(string propertyName, T fallback)
    {
        try
        {
            EnsureInitialized();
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
                .FirstOrDefault(a => string.Equals(
                    a.GetName().Name,
                    IhmAssemblyName,
                    StringComparison.OrdinalIgnoreCase));

            if (ihmAssembly is null)
            {
                IhmRecruitmentDiagnostics.LogAssemblyUnavailable();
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
                IhmRecruitmentDiagnostics.LogTroopProviderMissing();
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
                _troopLookupTarget = target;
                IhmRecruitmentDiagnostics.LogProviderBound(candidate);
                BindPurchaseApis(ihmAssembly);
                return true;
            }

            IhmRecruitmentDiagnostics.LogProviderTargetUnavailable();
            return false;
        }
        catch (ReflectionTypeLoadException ex)
        {
            IhmRecruitmentDiagnostics.LogReflectionLoadFailure(ex);
            return false;
        }
        catch (Exception ex)
        {
            IhmRecruitmentDiagnostics.LogInitializationFailure(ex);
            return false;
        }
    }

    private static void BindPurchaseApis(Assembly ihmAssembly)
    {
        const BindingFlags allMethods = BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;

        _campaignBehaviorType = ihmAssembly.GetType(
            "Routiers.RoutiersCampaignBehavior");
        _settingsType = ihmAssembly.GetType("Routiers.RoutiersSettings");
        _canHire = _campaignBehaviorType?.GetMethod("CanHire", allMethods);
        _markCooldown = _campaignBehaviorType?.GetMethod("MarkCooldown", allMethods);
        _getCooldownDays = _campaignBehaviorType?.GetMethod("GetCooldownDays", allMethods);

        IhmRecruitmentDiagnostics.LogPurchaseApisBound(
            _canHire is not null
            && _markCooldown is not null
            && _getCooldownDays is not null);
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
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.Instance)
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

        PropertyInfo? instanceProperty = declaringType.GetProperty(
            "Instance",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (instanceProperty?.GetValue(null) is object propertyInstance)
        {
            return propertyInstance;
        }

        FieldInfo? instanceField = declaringType.GetField(
            "Instance",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (instanceField?.GetValue(null) is object fieldInstance)
        {
            return fieldInstance;
        }

        ConstructorInfo? ctor = declaringType.GetConstructor(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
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
            ParameterInfo parameter = parameters[i];
            Type type = parameter.ParameterType;

            if (typeof(Settlement).IsAssignableFrom(type))
                args[i] = settlement;
            else if (typeof(CultureObject).IsAssignableFrom(type))
                args[i] = settlement.Culture;
            else if (typeof(Hero).IsAssignableFrom(type))
                args[i] = Hero.MainHero;
            else if (parameter.HasDefaultValue)
                args[i] = parameter.DefaultValue;
            else if (type == typeof(bool))
                args[i] = false;
            else if (type.IsEnum || type.IsValueType)
                args[i] = Activator.CreateInstance(type);
            else
                args[i] = null;
        }

        return args;
    }

    private static IReadOnlyList<CharacterObject> ExtractCharacterObjects(
        object? raw)
    {
        if (raw is null)
            return Array.Empty<CharacterObject>();
        if (raw is CharacterObject single)
            return new[] { single };
        if (raw is not IEnumerable enumerable)
            return Array.Empty<CharacterObject>();

        List<CharacterObject> result = new();
        foreach (object? item in enumerable)
        {
            if (item is CharacterObject troop)
            {
                result.Add(troop);
                continue;
            }

            if (item is null)
                continue;

            Type itemType = item.GetType();
            CharacterObject? wrapped = itemType
                .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(p => typeof(CharacterObject).IsAssignableFrom(p.PropertyType))
                .Select(p => p.GetValue(item) as CharacterObject)
                .FirstOrDefault(c => c is not null);

            wrapped ??= itemType
                .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => typeof(CharacterObject).IsAssignableFrom(f.FieldType))
                .Select(f => f.GetValue(item) as CharacterObject)
                .FirstOrDefault(c => c is not null);

            if (wrapped is not null)
                result.Add(wrapped);
        }

        return result.Distinct().ToList();
    }
}
