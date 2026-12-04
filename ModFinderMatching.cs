namespace ModFinder;

using System.Text.Json.Nodes;

/// <summary>
/// Builds player-facing modifier choices from the imported ExileData definitions.
/// Internal affix names and IDs remain identifiers only; the display label is made
/// exclusively from translated stat effects and their database roll ranges.
/// </summary>
public static class ModFinderModifierCatalog
{
    public static IReadOnlyList<ModFinderModifierOption> BuildOptions(
        ExileDataSnapshot snapshot,
        ExileDataBase itemBase,
        string affixType = "All")
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(itemBase);

        // The base's implicit modifiers are displayed in their own section.
        // Never leak them into the explicit Prefix/Suffix selectors.
        var implicitIds = itemBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal);
        var pools = itemBase.ModifierPools
            .Where(pool => snapshot.Modifiers.ContainsKey(pool.ModifierId) &&
                           !implicitIds.Contains(pool.ModifierId))
            .GroupBy(pool => pool.ModifierId, StringComparer.Ordinal)
            .Select(group => group.OrderBy(pool => pool.RequiredLevel).First());

        var options = new List<ModFinderModifierOption>();
        foreach (var pool in pools)
        {
            var modifier = snapshot.Modifiers[pool.ModifierId];
            var generation = NormalizeAffix(modifier.GenerationType);
            if (!string.Equals(affixType, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(affixType, generation, StringComparison.OrdinalIgnoreCase))
                continue;

            var effects = snapshot.FormatModifierStats(modifier)
                .Where(IsPlayerFacingEffect)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            // Some item classes (notably relics) have valid pool entries whose
            // stat IDs are absent from the translation files bundled by ExileData.
            // Keep those choices available instead of silently dropping most of
            // the class. Prefer the exported mod text; use stat IDs only as a
            // clearly labelled last-resort diagnostic.
            var displayEffects = effects.Length > 0
                ? effects
                : modifier.Text.Where(text => !string.IsNullOrWhiteSpace(text))
                    .Distinct(StringComparer.Ordinal).ToArray();
            if (displayEffects.Length == 0)
            {
                displayEffects = modifier.StatSummaries
                    .Select(FormatFallbackStatSummary)
                    .ToArray();
            }
            if (displayEffects.Length == 0)
                continue;

            var stats = ReadStatRanges(modifier);
            options.Add(new ModFinderModifierOption(
                modifier.Id,
                string.Join(" / ", displayEffects),
                generation,
                pool.RequiredLevel,
                modifier.StatIds,
                stats,
                pool.GroupPath));
        }

        // Relic tier labels are derived from the game's modifier ladder:
        // modifiers in the same mod-type group are ranked by required item level,
        // with the highest requirement as T1. Equal-level entries share a tier.
        // ExileData does not publish an explicit tier field.
        var isRelic = itemBase.ItemClassName.Equals("Relic", StringComparison.OrdinalIgnoreCase) ||
                      itemBase.ItemClassId.Equals("Relic", StringComparison.OrdinalIgnoreCase);
        if (isRelic)
        {
            var levelsByGroup = options
                .Select(option => (Option: option, Group: GetTierGroup(option.PoolPath)))
                .Where(entry => !string.IsNullOrWhiteSpace(entry.Group))
                .GroupBy(entry => entry.Group, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(entry => entry.Option.RequiredItemLevel)
                        .Distinct()
                        .OrderByDescending(level => level)
                        .ToArray(),
                    StringComparer.Ordinal);

            options = options.Select(option =>
            {
                var group = GetTierGroup(option.PoolPath);
                if (string.IsNullOrWhiteSpace(group) ||
                    !levelsByGroup.TryGetValue(group, out var levels) ||
                    levels.Length < 2)
                    return option;

                var tier = Array.IndexOf(levels, option.RequiredItemLevel) + 1;
                return option with { Tier = tier > 0 ? tier : 0 };
            }).ToList();
        }

        // Relic options are reviewed by tier: show the highest tier first,
        // then keep names alphabetically stable within each tier. Other item
        // classes retain the normal alphabetical ordering.
        return (isRelic
                ? options.OrderBy(option => option.Tier == 0 ? int.MaxValue : option.Tier)
                    .ThenBy(option => option.DisplayText, StringComparer.OrdinalIgnoreCase)
                : options.OrderBy(option => option.DisplayText, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(option => option.Tier))
            .ThenBy(option => option.ModifierId, StringComparer.Ordinal)
            .ToArray();
    }

    private static string GetTierGroup(string poolPath)
    {
        var segments = poolPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 ? segments[1] : string.Empty;
    }

    private static string FormatFallbackStatSummary(string summary)
    {
        const string relicDefenceStat = "map_player_armour_evasion_energy_shield_+%";
        const string relicDefenceStatWithoutPercent = "map_player_armour_evasion_energy_shield_+";
        var separator = summary.IndexOf(" (", StringComparison.Ordinal);
        var statId = separator >= 0 ? summary[..separator] : summary;
        var range = separator >= 0 && summary.EndsWith(')')
            ? summary[(separator + 2)..^1]
            : string.Empty;

        if (statId.Equals(relicDefenceStat, StringComparison.Ordinal) ||
            statId.Equals(relicDefenceStatWithoutPercent, StringComparison.Ordinal))
        {
            var value = string.IsNullOrWhiteSpace(range) ? "#%" : $"{range}%";
            return $"Players have {value} increased Armour, Evasion and Energy Shield";
        }

        return $"Untranslated: {summary}";
    }

    public static string NormalizeAffix(string? generationType)
    {
        if (string.Equals(generationType, "prefix", StringComparison.OrdinalIgnoreCase))
            return "Prefix";
        if (string.Equals(generationType, "suffix", StringComparison.OrdinalIgnoreCase))
            return "Suffix";
        return "Other";
    }

    private static bool IsPlayerFacingEffect(string line) =>
        !string.IsNullOrWhiteSpace(line) &&
        !line.StartsWith("Untranslated stat:", StringComparison.OrdinalIgnoreCase) &&
        !line.StartsWith("Grouped stat translation unavailable:", StringComparison.OrdinalIgnoreCase) &&
        !line.StartsWith("Runtime/stat count mismatch", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("dummy_stat_display_nothing", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<ModFinderStatRange> ReadStatRanges(ExileDataModifier modifier)
    {
        if (modifier.Raw["stats"] is not JsonArray stats)
            return [];

        var result = new List<ModFinderStatRange>();
        foreach (var node in stats.OfType<JsonObject>())
        {
            var id = ReadString(node, "id");
            if (string.IsNullOrWhiteSpace(id) ||
                string.Equals(id, "dummy_stat_display_nothing", StringComparison.Ordinal))
                continue;

            result.Add(new ModFinderStatRange(
                id,
                ReadNumber(node["min"]),
                ReadNumber(node["max"])));
        }
        return result;
    }

    private static string? ReadString(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static double? ReadNumber(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        if (value.TryGetValue<double>(out var number))
            return number;
        if (value.TryGetValue<int>(out var integer))
            return integer;
        if (value.TryGetValue<long>(out var longValue))
            return longValue;
        return null;
    }
}

public sealed record ModFinderStatRange(string StatId, double? MinimumRoll, double? MaximumRoll);

/// <summary>
/// One selectable modifier effect. DisplayText is the translated stat effect,
/// never the game's internal affix name.
/// </summary>
public sealed record ModFinderModifierOption(
    string ModifierId,
    string DisplayText,
    string AffixType,
    int RequiredItemLevel,
    IReadOnlyList<string> StatIds,
    IReadOnlyList<ModFinderStatRange> StatRanges,
    string PoolPath,
    int Tier = 0);

public enum ModFinderMatchMode
{
    All,
    Any,
    AtLeast
}

/// <summary>
/// A saved criterion for one actual modifier effect. A null minimum value means
/// presence-only matching; numeric thresholds are evaluated only against a
/// runtime stat value mapped to the exact ExileData stat ID.
/// </summary>
public sealed record ModFinderModifierCriterion(
    string ModifierId,
    IReadOnlyDictionary<string, double>? MinimumValues = null);

/// <summary>
/// Runtime item facts supplied by the GameHelper adapter. Values are keyed by
/// exact stat ID; unknown or unmapped values stay absent rather than being guessed.
/// </summary>
public sealed class ModFinderObservedItem
{
    public string BaseId { get; init; } = string.Empty;
    public IReadOnlySet<string> ExplicitModifierIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    public IReadOnlySet<string> ImplicitModifierIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> ModifierStatValues { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
    public ModFinderAreaValues AreaValues { get; init; } = new();
}

public sealed class ModFinderAreaValues
{
    public double? ItemRarity { get; init; }
    public double? PackSize { get; init; }
    public double? MonsterEffectiveness { get; init; }
    public double? WaystoneDropChance { get; init; }
}

public sealed class ModFinderAreaThresholds
{
    public double? MinimumItemRarity { get; init; }
    public double? MinimumPackSize { get; init; }
    public double? MinimumMonsterEffectiveness { get; init; }
    public double? MinimumWaystoneDropChance { get; init; }
}

/// <summary>
/// Pure matching logic, independent from ImGui and memory access. This keeps
/// evaluation testable and prevents UI code from silently inventing runtime values.
/// </summary>
public static class ModFinderMatcher
{
    public static bool MatchesModifiers(
        ModFinderObservedItem item,
        IReadOnlyList<ModFinderModifierCriterion> criteria,
        ModFinderMatchMode mode = ModFinderMatchMode.All,
        int minimumMatches = 1,
        bool includeImplicit = true)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(criteria);
        if (criteria.Count == 0)
            return true;

        bool IsSatisfied(ModFinderModifierCriterion criterion)
        {
            var present = item.ExplicitModifierIds.Contains(criterion.ModifierId) ||
                (includeImplicit && item.ImplicitModifierIds.Contains(criterion.ModifierId));
            if (!present)
                return false;

            if (criterion.MinimumValues == null || criterion.MinimumValues.Count == 0)
                return true;

            if (!item.ModifierStatValues.TryGetValue(criterion.ModifierId, out var modifierValues))
                return false;

            return criterion.MinimumValues.All(threshold =>
                modifierValues.TryGetValue(threshold.Key, out var actual) &&
                actual >= threshold.Value);
        }

        if (mode == ModFinderMatchMode.Any)
            return criteria.Any(IsSatisfied);

        var required = mode == ModFinderMatchMode.All
            ? criteria.Count
            : Math.Clamp(minimumMatches, 1, criteria.Count);
        if (required == 0)
            return true;

        // A physical affix may satisfy only one selected criterion. Use a
        // distinct assignment rather than counting repeated matches to the same ID.
        var candidates = criteria
            .Select((criterion, index) => (criterion, index))
            .Where(entry => IsSatisfied(entry.criterion))
            .GroupBy(entry => entry.criterion.ModifierId, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();

        // For All, every criterion must be satisfied and duplicate IDs cannot
        // masquerade as multiple independent affixes.
        if (mode == ModFinderMatchMode.All)
            return candidates.Length == criteria.Count;

        return candidates.Length >= required;
    }

    public static bool MatchesAreaThresholds(
        ModFinderAreaValues actual,
        ModFinderAreaThresholds required)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(required);

        return Meets(actual.ItemRarity, required.MinimumItemRarity) &&
               Meets(actual.PackSize, required.MinimumPackSize) &&
               Meets(actual.MonsterEffectiveness, required.MinimumMonsterEffectiveness) &&
               Meets(actual.WaystoneDropChance, required.MinimumWaystoneDropChance);
    }

    public static bool Matches(
        ModFinderObservedItem item,
        IReadOnlyList<ModFinderModifierCriterion> criteria,
        ModFinderMatchMode mode,
        int minimumMatches,
        bool includeImplicit,
        ModFinderAreaThresholds? areaThresholds)
    {
        return MatchesModifiers(item, criteria, mode, minimumMatches, includeImplicit) &&
            (areaThresholds == null || MatchesAreaThresholds(item.AreaValues, areaThresholds));
    }

    private static bool Meets(double? actual, double? minimum) =>
        minimum is null || (actual is not null && actual.Value >= minimum.Value);
}
