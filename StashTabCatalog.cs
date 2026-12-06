namespace ModFinder;

internal sealed record StashTabCatalogEntry(string TypeId, string[] Aliases,
    int ExpectedTopLevelPanels, string Affinity, string Notes, string[]? NestedGroups = null);

/// <summary>Reference catalogue keyed only by detected structural/internal type tokens; aliases are not native IDs.</summary>
internal static class StashTabCatalog
{
    private static readonly StashTabCatalogEntry[] Entries =
    [
        new("Regular", ["Regular"], 1, "None / any", "Original family; nine variants/types reported; 12x12; cannot be made public."),
        new("Premium", ["Premium"], 1, "Any", "Custom name and colour; 12x12."),
        new("Quad", ["Quad"], 1, "Any", "Premium-like; 24x24."),
        new("Currency", ["Currency"], 1, "Any", "Central crafting slot and 14 fixed unassigned bottom slots."),
        new("Waystone", ["Waystone", "Waystones"], 16, "Waystone", "Tiers 1-16; six inventory pages per panel."),
        new("Fragments", ["Fragment", "Fragments"], 3, "Fragments / Tablets / Trials", "Three affinity-specific panels."),
        new("Abyss", ["Abyss"], 1, "Abyss", "Single logical panel."),
        new("Breach", ["Breach"], 2, "Catalyst / Wombgifts", "Two top-level panels; Wombgifts has five nested groups.", ["Lavish", "Ornate", "Banded", "Signet", "Revelatory"]),
        new("Expedition", ["Expedition"], 1, "Expedition", "Single logical panel."),
        new("Essence", ["Essence"], 1, "Essence", "Single panel with central crafting slot."),
        new("Socketables", ["Socketables", "Socketable"], 5, "Runes / Kalguuran Runes / Soul Cores / Idols / Ancient Augments", "Five affinity-specific panels."),
        new("Ritual", ["Ritual"], 1, "Ritual", "Single logical panel."),
        new("Delirium", ["Delirium"], 1, "Delirium", "Single logical panel."),
        new("Gems", ["Gem", "Gems"], 1, "Gems", "One logical storage area; Skill, Support, Persistent Buff and Uncut are filters, not panels."),
        new("Uniques", ["Unique", "Uniques"], 22, "Uniques", "Twenty-two panels organised by item type."),
        new("Relics", ["Relic", "Relics"], 9, "Relic", "Locker, Urn, Amphora, Vase, Seal, Coffer, Tapestry, Incense and Uniques (Relic)."),
        new("Flask", ["Flask", "Flasks"], 1, "Flask", "One logical storage area; Life Flasks, Mana Flasks and Charms are filters, not panels.")
    ];

    public static IReadOnlyList<StashTabCatalogEntry> All => Entries;
    /// <summary>
    /// Resolves only a detected structural/internal type token. This method must
    /// never receive the user-editable catalogue display name.
    /// </summary>
    public static StashTabCatalogEntry? ResolveType(string? typeId)
    {
        if (string.IsNullOrWhiteSpace(typeId)) return null;
        var normalized = Normalize(typeId);
        return Entries.FirstOrDefault(e =>
            Normalize(e.TypeId) == normalized ||
            e.Aliases.Any(a => Normalize(a) == normalized));
    }
    private static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
