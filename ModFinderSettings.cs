namespace ModFinder;

using GameHelper.Plugin;

/// <summary>
/// Persistent settings and reusable modifier-search presets.
/// </summary>
public sealed class ModFinderSettings : IPSettings
{
    public List<ModFinderSearchProfile> SearchProfiles { get; set; } = [];

    /// <summary>
    /// Selected stash-tab child indices per Search Builder category.
    /// Empty/missing selections intentionally disable that category's live scan.
    /// </summary>
    public Dictionary<string, List<int>> CategoryStashTabIndices { get; set; } =
        new(StringComparer.Ordinal);

    /// <summary>Last discovered stash-tab catalogue, retained while the stash UI is closed.</summary>
    public List<ModFinderStashTab> CachedStashTabs { get; set; } = [];
    public Dictionary<string, List<string>> CategoryStashSourceKeys { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Stable tab keys selected for each Search Builder category.</summary>
    public Dictionary<string, List<string>> CategoryStashTabKeys { get; set; } =
        new(StringComparer.Ordinal);
}

/// <summary>
/// A named snapshot of the browser's current category, base, and search criteria.
/// </summary>
public sealed class ModFinderSearchProfile
{
    public string Name { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public uint ColorRgba { get; set; } = 0xFFCC8844;
    public string ItemClassName { get; set; } = string.Empty;
    public string BaseId { get; set; } = string.Empty;

    public string ExplicitText { get; set; } = string.Empty;
    public string ExplicitStatIds { get; set; } = string.Empty;
    public string ExplicitGroups { get; set; } = string.Empty;
    public bool ExplicitMatchAllStatIds { get; set; } = true;
    public string ExplicitGeneration { get; set; } = "All";
    public string ExplicitDomain { get; set; } = "All";
    public bool IncludeDomainlessExplicitModifiers { get; set; }
    public int ExplicitMinimumLevel { get; set; }
    public int ExplicitMaximumLevel { get; set; }

    public string ImplicitText { get; set; } = string.Empty;
    public string ImplicitStatIds { get; set; } = string.Empty;
    public string ImplicitGroups { get; set; } = string.Empty;
    public bool ImplicitMatchAllStatIds { get; set; } = true;
    public string ImplicitGeneration { get; set; } = "All";
    public string ImplicitDomain { get; set; } = "All";

    public string CombinationCriteria { get; set; } = string.Empty;
    public bool CombinationIncludeExplicit { get; set; } = true;
    public bool CombinationIncludeImplicit { get; set; }

    public string CrossBaseGroup { get; set; } = string.Empty;
    public string CrossBaseGeneration { get; set; } = "All";
    public string CrossBaseDomain { get; set; } = "All";
    public bool CrossBaseIncludeDomainless { get; set; }

    public string BuilderCategory { get; set; } = "Waystones";
    public string BuilderBaseId { get; set; } = string.Empty;
    public List<string> BuilderPrefixIds { get; set; } = [];
    public List<string> BuilderSuffixIds { get; set; } = [];
    public Dictionary<string, double> BuilderTargetValues { get; set; } = new(StringComparer.Ordinal);
    public string BuilderMatchMode { get; set; } = "AND";
    public int BuilderMinimumMatches { get; set; } = 1;
    public int BuilderItemRarity { get; set; }
    public int BuilderMonsterRarity { get; set; }
    public int BuilderMonsterEffectiveness { get; set; }
    public int BuilderWaystoneDropChance { get; set; }
    public int BuilderPackSize { get; set; }
}


/// <summary>Persisted stash-tab identity and display metadata.</summary>
public sealed class ModFinderStashTab
{
    public string Key { get; set; } = string.Empty;
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "Unknown";
    public string TypeIdentification { get; set; } = "Unknown";
    public int ExpectedPanelCount { get; set; } = -1;
    public string CatalogNotes { get; set; } = string.Empty;
    /// <summary>Server-side PlayerInventories ID, learned by exact active-tab item correlation.</summary>
    public int InventoryId { get; set; } = -1;
    public List<ModFinderStashPanel> Panels { get; set; } = [];
}

public sealed class ModFinderStashPanel
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string StructuralPath { get; set; } = string.Empty;
    public float Width { get; set; }
    public float Height { get; set; }
    public int SlotCount { get; set; }
    public int ItemCount { get; set; }
}
