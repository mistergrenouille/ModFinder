namespace ModFinder;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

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

        // These four area-wide map stats have dedicated target controls in
        // Search Builder. Keep the underlying Waystone modifier selectable,
        // but omit those extra area-stat lines from its displayed affix text.
        var waystoneAreaStatIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "map_item_drop_rarity_+%_final_from_map",
            "map_pack_size_+%_final_from_map",
            "map_monster_potency_+%_final_from_map",
            "map_map_item_drop_chance_+%_final_from_map"
        };
        var implicitIds = itemBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal);
        var isWaystone =
            itemBase.ItemClassName.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
            itemBase.ItemClassId.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
            itemBase.Id.Contains("/Maps/MapKey", StringComparison.OrdinalIgnoreCase) ||
            itemBase.Tags.Contains("map_key_low", StringComparer.OrdinalIgnoreCase);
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

            var formattedStats = isWaystone
                ? snapshot.FormatModifierStats(modifier, waystoneAreaStatIds)
                : snapshot.FormatModifierStats(modifier);
            var effects = formattedStats
                .Where(IsPlayerFacingEffect)
                // Waystone mods carry additional map-wide bonuses which are
                // real effects but are deliberately hidden by the game in the
                // item's affix text. Do not mix those into the selectable
                // monster/player modifier label.
                .Where(line => !isWaystone || !IsHiddenWaystoneEffect(line))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            // Some item classes (notably relics) have valid pool entries whose
            // stat IDs are absent from the translation files bundled by ExileData.
            // Keep those choices available instead of silently dropping most of
            // the class. Prefer the exported mod text; use stat IDs only as a
            // clearly labelled last-resort diagnostic.
            var exportedText = snapshot.FormatModifierText(modifier)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.Ordinal).ToArray();
            // Prefer rendered stat descriptions, including our stat-ID keyed
            // fallback translations. ExileData's modifier.Text can be empty or
            // incomplete for Tablet records, so it must not override those lines.
            var displayEffects = effects.Length > 0 ? effects : exportedText;
            if (displayEffects.Length == 0)
            {
                displayEffects = modifier.StatSummaries
                    .Where(summary => !summary.EndsWith("(0–0)", StringComparison.Ordinal) &&
                                      !summary.EndsWith("(0-0)", StringComparison.Ordinal) &&
                                      !summary.Contains("dummy_stat_display_nothing", StringComparison.OrdinalIgnoreCase))
                    .Select(FormatFallbackStatSummary)
                    .Where(text => !string.IsNullOrWhiteSpace(text))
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

        // Merge Relic tiers into one selectable family. The range is the
        // union of all tiers, while TierBands preserve the tier for each roll.
        var isRelic = itemBase.ItemClassName.Equals("Relic", StringComparison.OrdinalIgnoreCase) ||
                      itemBase.ItemClassId.Equals("Relic", StringComparison.OrdinalIgnoreCase);
        if (isRelic)
        {
            options = options
                .GroupBy(GetRelicStatGroup, StringComparer.Ordinal)
                .Select(group =>
                {
                    var variants = group.OrderByDescending(GetRelicRollStrength)
                        .ThenBy(option => option.DisplayText, StringComparer.OrdinalIgnoreCase).ToArray();
                    var strongest = variants[0];
                    var mergedRanges = strongest.StatRanges.Select(range =>
                    {
                        var related = variants.SelectMany(option => option.StatRanges)
                            .Where(candidate => candidate.StatId == range.StatId &&
                                                candidate.MinimumRoll.HasValue && candidate.MaximumRoll.HasValue)
                            .ToArray();
                        return related.Length == 0 ? range : range with
                        {
                            MinimumRoll = related.Min(candidate => candidate.MinimumRoll!.Value),
                            MaximumRoll = related.Max(candidate => candidate.MaximumRoll!.Value)
                        };
                    }).ToArray();
                    var mergedDisplayText = MergeDisplayRanges(
                        strongest.DisplayText, strongest.StatRanges, mergedRanges);
                    return strongest with
                    {
                        DisplayText = mergedDisplayText,
                        StatRanges = mergedRanges,
                        Tier = 0,
                        VariantModifierIds = variants.Select(option => option.ModifierId).ToArray(),
                        TierBands = variants.Select((option, index) =>
                            new ModFinderTierBand(index + 1, option.StatRanges)).ToArray()
                    };
                })
                .OrderBy(option => GetRelicStatGroup(option), StringComparer.Ordinal)
                .ToList();
        }

        return options
            .OrderBy(option => isRelic ? GetRelicStatGroup(option) : option.DisplayText,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(option => option.DisplayText, StringComparer.OrdinalIgnoreCase)
            .ThenBy(option => option.ModifierId, StringComparer.Ordinal)
            .ToArray();
    }

    private static string MergeDisplayRanges(
        string displayText,
        IReadOnlyList<ModFinderStatRange> originalRanges,
        IReadOnlyList<ModFinderStatRange> mergedRanges)
    {
        var replacements = originalRanges.Zip(mergedRanges)
            .Where(pair => pair.First.MinimumRoll.HasValue && pair.First.MaximumRoll.HasValue &&
                           pair.Second.MinimumRoll.HasValue && pair.Second.MaximumRoll.HasValue)
            .Select(pair => (
                OldMin: pair.First.MinimumRoll!.Value,
                OldMax: pair.First.MaximumRoll!.Value,
                NewMin: pair.Second.MinimumRoll!.Value,
                NewMax: pair.Second.MaximumRoll!.Value))
            .Where(pair => pair.OldMin != pair.NewMin || pair.OldMax != pair.NewMax)
            .ToArray();

        foreach (var replacement in replacements)
        {
            var oldRange = $"{FormatRoll(replacement.OldMin)}-{FormatRoll(replacement.OldMax)}";
            var newRange = $"{FormatRoll(replacement.NewMin)}-{FormatRoll(replacement.NewMax)}";
            displayText = displayText.Replace(oldRange, newRange, StringComparison.Ordinal);
        }
        return displayText;
    }

    private static string FormatRoll(double value) =>
        value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string GetRelicStatGroup(ModFinderModifierOption option) =>
        option.StatIds.Count == 0
            ? option.DisplayText
            : string.Join("|", option.StatIds.OrderBy(id => id, StringComparer.Ordinal));

    private static double GetRelicRollStrength(ModFinderModifierOption option)
    {
        if (option.StatRanges.Count == 0)
            return double.MinValue;

        // Compare the maximum absolute roll for each stat, in stat-ID order.
        // This is stable for multi-stat modifiers and treats larger roll bands
        // as stronger tiers without relying on item-level requirements.
        var values = option.StatRanges
            .OrderBy(range => range.StatId, StringComparer.Ordinal)
            .Select(range => Math.Max(
                Math.Abs(range.MinimumRoll ?? 0),
                Math.Abs(range.MaximumRoll ?? 0)))
            .ToArray();

        return values.Length == 0 ? double.MinValue : values.Average();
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

        // This Expedition Tablet suffix has a grouped ExileData translation
        // that does not render for this modifier record. Its stat summary still
        // carries the actual roll range, so render this one known stat directly
        // rather than exposing the internal stat ID in the modifier selector.
        if (statId.Equals(
                "map_expedition_first_X_unearth_runic_monsters_are_rare",
                StringComparison.Ordinal))
        {
            var value = string.IsNullOrWhiteSpace(range) ? "1-2" : range;
            return $"The first {value} unearthed Runic Monsters will be Rare Monsters in Map";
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

    private static bool IsHiddenWaystoneEffect(string line)
    {
        // These are hidden map-wide bonuses bundled into Waystone modifier
        // records, not part of the affix text shown on the item.
        return line.Contains("more Magic and Rare Monsters", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("more chance of Monster Modifiers", StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasVariableNumericRoll(ModFinderModifierOption option) =>
        option.StatRanges.Any(range => range.MinimumRoll.HasValue && range.MaximumRoll.HasValue &&
                                       range.MinimumRoll.Value != range.MaximumRoll.Value) &&
        Regex.IsMatch(option.DisplayText, @"\d");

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
    int Tier = 0,
    IReadOnlyList<string>? VariantModifierIds = null,
    IReadOnlyList<ModFinderTierBand>? TierBands = null);

public sealed record ModFinderTierBand(int Tier, IReadOnlyList<ModFinderStatRange> StatRanges);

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
    IReadOnlyDictionary<string, double>? MinimumValues = null,
    IReadOnlyList<string>? AlternativeModifierIds = null);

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
    public double? MonsterRarity { get; init; }
    public double? PackSize { get; init; }
    public double? MonsterEffectiveness { get; init; }
    public double? WaystoneDropChance { get; init; }
}

public sealed class ModFinderAreaThresholds
{
    public double? MinimumItemRarity { get; init; }
    public double? MinimumMonsterRarity { get; init; }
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

        IReadOnlyList<string> SatisfiedCandidateIds(ModFinderModifierCriterion criterion)
        {
            var satisfied = new List<string>();
            var candidateIds = new[] { criterion.ModifierId }
                .Concat(criterion.AlternativeModifierIds ?? [])
                .Distinct(StringComparer.Ordinal);
            foreach (var candidateId in candidateIds)
            {
                var present = item.ExplicitModifierIds.Contains(candidateId) ||
                    (includeImplicit && item.ImplicitModifierIds.Contains(candidateId));
                if (!present) continue;
                if (criterion.MinimumValues == null || criterion.MinimumValues.Count == 0)
                {
                    satisfied.Add(candidateId);
                    continue;
                }
                if (item.ModifierStatValues.TryGetValue(candidateId, out var modifierValues) &&
                    criterion.MinimumValues.All(threshold =>
                        modifierValues.TryGetValue(threshold.Key, out var actual) && actual >= threshold.Value))
                    satisfied.Add(candidateId);
            }
            return satisfied;
        }

        var satisfiedByCriterion = criteria.Select(SatisfiedCandidateIds).ToArray();
        if (mode == ModFinderMatchMode.Any)
            return satisfiedByCriterion.Any(ids => ids.Count > 0);

        var required = mode == ModFinderMatchMode.All
            ? criteria.Count
            : Math.Clamp(minimumMatches, 1, criteria.Count);
        if (required == 0)
            return true;

        var assignedCriterionByModifier = new Dictionary<string, int>(StringComparer.Ordinal);
        bool TryAssign(int criterionIndex, HashSet<string> visited)
        {
            foreach (var modifierId in satisfiedByCriterion[criterionIndex])
            {
                if (!visited.Add(modifierId))
                    continue;
                if (!assignedCriterionByModifier.TryGetValue(modifierId, out var previousCriterion) ||
                    TryAssign(previousCriterion, visited))
                {
                    assignedCriterionByModifier[modifierId] = criterionIndex;
                    return true;
                }
            }
            return false;
        }

        var matched = 0;
        for (var index = 0; index < criteria.Count; index++)
            if (TryAssign(index, new HashSet<string>(StringComparer.Ordinal)))
                matched++;

        return matched >= required;
    }

    public static bool MatchesAreaThresholds(
        ModFinderAreaValues actual,
        ModFinderAreaThresholds required)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(required);

        return Meets(actual.ItemRarity, required.MinimumItemRarity) &&
               Meets(actual.MonsterRarity, required.MinimumMonsterRarity) &&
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
