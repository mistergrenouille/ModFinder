namespace ModFinder;

/// <summary>Controls how much stash UI is inspected during normal operation.</summary>
internal enum StashDiscoveryDepth
{
    MetadataOnly,
    Full
}

/// <summary>
/// Runtime discovery policy only. The catalogue still records every tab; ModFinder
/// separately decides which discovered sources can be selected for filtering.
/// </summary>
internal static class StashDiscoveryPolicy
{
    // Match detected internal type tokens, never user-editable tab display names.
    private static readonly HashSet<string> MetadataOnlyTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Currency",
        "Fragments",
        "Abyss",
        "Breach",
        "Expedition",
        "Essence",
        "Socketables",
        "Socketable",
        "Ritual",
        "Delirium",
        "Gems",
        "Gem",
        "Uniques",
        "Unique"
    };

    public static StashDiscoveryDepth GetPolicy(string? detectedType)
    {
        if (string.IsNullOrWhiteSpace(detectedType))
            return StashDiscoveryDepth.Full; // Unknown types remain inspectable by default.
        return MetadataOnlyTypes.Contains(detectedType.Trim())
            ? StashDiscoveryDepth.MetadataOnly
            : StashDiscoveryDepth.Full;
    }

    public static bool IsFilteringEligible(string? detectedType) =>
        !MetadataOnlyTypes.Contains(detectedType?.Trim() ?? string.Empty);
}
