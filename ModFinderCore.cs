namespace ModFinder;

using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteObjects.UiElement;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameHelper.RemoteObjects.Components;
using GameHelper.RemoteEnums.Entity;
using GameOffsets.Objects.UiElement;
using GameOffsets.Objects.Components;
using GameOffsets.Natives;
using ImGuiNET;
using System.Reflection;
using System.Text;
using System.Numerics;
using System.Collections;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using System.Threading.Tasks;

internal sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer OrdinalIgnoreCase = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var left = Regex.Split(x, @"(\d+)");
        var right = Regex.Split(y, @"(\d+)");
        var count = Math.Min(left.Length, right.Length);

        for (var i = 0; i < count; i++)
        {
            var leftPart = left[i];
            var rightPart = right[i];
            var leftDigits = leftPart.Length > 0 && leftPart.All(char.IsDigit);
            var rightDigits = rightPart.Length > 0 && rightPart.All(char.IsDigit);

            int comparison;
            if (leftDigits && rightDigits)
            {
                var normalizedLeft = leftPart.TrimStart('0');
                var normalizedRight = rightPart.TrimStart('0');
                comparison = normalizedLeft.Length.CompareTo(normalizedRight.Length);
                if (comparison == 0)
                    comparison = string.Compare(normalizedLeft, normalizedRight, StringComparison.Ordinal);
            }
            else
            {
                comparison = string.Compare(leftPart, rightPart, StringComparison.OrdinalIgnoreCase);
            }

            if (comparison != 0)
                return comparison;
        }

        return left.Length.CompareTo(right.Length);
    }
}

public sealed class ModFinderCore : PCore<ModFinderSettings>
{
    private object? handle;
    private readonly Dictionary<Type, MethodInfo> vectorMethods = new();
    private readonly List<string> report = new();
    private string status = "Waiting for game UI.";
    private string rootAddress = "—";
    private string selectedPath = "root/2/0/0/0/1/1/2/0/0/0";
    private string runtimeObjectPath = "Core.States.InGameStateObject.GameUi.LeftPanel.childrenCache[0]";
    private int nodesScanned;
    
    // ExileData import state. Import work runs asynchronously; the UI thread only
    // drains progress messages and reads the result after the task has completed.
    private readonly ExileDataImporter exileDataImporter = new();
    private readonly ConcurrentQueue<string> exileDataProgress = new();
    private CancellationTokenSource? exileDataCancellation;
    private Task<ExileDataSnapshot?>? exileDataImportTask;
    private ExileDataSnapshot? exileDataSnapshot;
    private string exileDataStatus = "Not imported yet.";

    // Mod browser selections and independent modifier filters.
    private string selectedItemClassName = string.Empty;
    private string selectedBaseId = string.Empty;
    private string baseSearchText = string.Empty;
    private string searchProfileName = "New filter";
    private int selectedSearchProfileIndex = -1;
    private string crossBaseModifierSearchText = string.Empty;
    private string crossBaseStatIdSearchText = string.Empty;
    private bool crossBaseRequireAllStatIds = true;
    private bool crossBaseIncludeExplicit = true;
    private bool crossBaseIncludeImplicit = true;
    private string crossBaseItemClassFilter = "All";
    private string crossBaseGroupSearchText = string.Empty;
    private string crossBaseGenerationFilter = "All";
    private string crossBaseDomainFilter = "All";
    private bool crossBaseIncludeDomainless;
    private int crossBaseMinimumRequiredLevel;
    private int crossBaseMaximumRequiredLevel;
    private bool crossBaseSearchHasRun;
    private string crossBaseLastSearchSummary = "Set filters and press Search.";
    private List<(ExileDataBase Base, ExileDataModifier? Modifier, string Id, bool Explicit, bool Implicit, int RequiredLevel, string PoolPath)> crossBaseCachedResults = [];
    private string combinationCriteriaText = "Adds # to maximum Life\\nIncreased rarity of items found";
    private bool combinationIncludeExplicit = true;
    private bool combinationIncludeImplicit;
    private List<string> combinationSearchResults = [];
    private int combinationSearchMatchCount;
    private int combinationSearchCandidateCount;
    private bool combinationSearchHasRun;
    private string explicitModifierSearchText = string.Empty;
    private string explicitStatIdSearchText = string.Empty;
    private string explicitGroupSearchText = string.Empty;
    private bool requireAllStatIds = true;
    private string comparisonBaseId = string.Empty;
    private string implicitModifierSearchText = string.Empty;
    private string implicitStatIdSearchText = string.Empty;
    private string implicitGroupSearchText = string.Empty;
    private bool implicitRequireAllStatIds = true;
    private string implicitGenerationFilter = "All";
    private string implicitDomainFilter = "All";
    private string explicitGenerationFilter = "All";
    private string explicitDomainFilter = "All";
    private bool includeDomainlessExplicitModifiers;
    private int explicitMinimumRequiredLevel;
    private int explicitMaximumRequiredLevel;
    private int explicitModifierPage;
    private int implicitModifierPage;
    private const int ModifierEntriesPerPage = 30;
    // Search Builder UI prototype state (preview only; matching engine not wired yet).
    private string builderCategory = "Waystones";
    private string builderBaseId = string.Empty;
    private string builderBaseSearch = string.Empty;
    private string builderPrefixSearch = string.Empty;
    private string builderSuffixSearch = string.Empty;
    private string builderSelectedPrefixId = string.Empty;
    private string builderSelectedSuffixId = string.Empty;
    private readonly List<string> builderSelectedPrefixIds = [];
    private readonly List<string> builderSelectedSuffixIds = [];
    private readonly Dictionary<string, double> builderModifierTargetValues = new(StringComparer.Ordinal);
    private readonly List<string> builderSelectedImplicitIds = [];
    private readonly Dictionary<string, double> builderImplicitTargetValues = new(StringComparer.Ordinal);
    private readonly HashSet<string> builderSelectedBaseIds = new(StringComparer.Ordinal);
    private string builderImplicitSearch = string.Empty;
    private string builderSelectedImplicitId = string.Empty;
    private string builderMatchMode = "AND";
    private int builderMinimumMatches = 1;
    private Vector4 builderFilterColor = new(0.27f, 0.55f, 0.95f, 1f);
    private readonly Dictionary<string, BuilderCategoryEditorState> builderCategoryStates = new(StringComparer.Ordinal);
    private sealed class BuilderCategoryEditorState
    {
        public string FilterName = "New filter";
        public Vector4 FilterColor = new(0.27f, 0.55f, 0.95f, 1f);
        public int SelectedFilterIndex = -1;
        public string BaseId = string.Empty;
        public List<string> PrefixIds = [];
        public List<string> SuffixIds = [];
        public Dictionary<string, double> ModifierTargets = new(StringComparer.Ordinal);
        public int MinimumMatches = 1;
        public int ItemRarity;
        public int MonsterRarity;
        public int PackSize;
        public int MonsterEffectiveness;
        public int WaystoneDropChance;
    }
    private int builderItemRarity = 0;
    private int builderMonsterRarity = 0;
    private int builderPackSize = 0;
    private int builderMonsterEffectiveness = 0;
    private int builderWaystoneDropChance = 0;
    private string? uiRenderError;

    // Stash tab discovery is cached; it is refreshed on demand and polled lightly
    // while filters are evaluated so category matching is gated by the active tab.
    private List<StashScanDiagnostic.StashTabInfo> availableStashTabs = [];
    private int cachedActiveStashTabIndex = -1;
    private DateTime nextActiveStashTabPollUtc = DateTime.MinValue;
    // Discovery results are computed off the UI thread and committed only after root validation.
    private string stashTabDiscoveryStatus = "Open the stash to discover its structure.";
    private IntPtr lastObservedStashRoot = IntPtr.Zero;
    private List<ModFinderStashTab> availableStashTree = [];
    private int lastDiscoveredActiveTabIndex = -1;
    private readonly List<string> stashSearchResults = [];
    private string stashSearchStatus = "Automatic live search is enabled; waiting for the stash.";
    // Matched stash items are rendered as colored outlines in DrawUI. Geometry is
    // refreshed at a low rate; drawing itself remains cheap and runs every frame.
    private readonly Dictionary<long, HashSet<uint>> matchedStashItemColors = new();
    private readonly List<(Vector2 Min, Vector2 Max, uint Color)> stashHighlightRects = [];
    private DateTime nextStashHighlightScanUtc = DateTime.MinValue;
    // Keep the selected search fresh while the stash is open. This catches moves
    // and item modifier changes caused by crafting without requiring a manual rescan.
    private bool stashSearchLiveEnabled;
    private bool stashSearchInProgress;
    private string liveStashSearchCategory = string.Empty;
    private DateTime nextAutomaticStashSearchUtc = DateTime.MinValue;
    private string stashHighlightDiagnostic = "No stash highlight search has run.";
    private sealed class LiveStashItemCacheEntry
    {
        public Item Item = null!;
        public string Signature = string.Empty;
        public string BaseName = string.Empty;
        public HashSet<uint> Colors = [];
        public List<string> MatchingProfiles = [];
    }
    private readonly Dictionary<long, LiveStashItemCacheEntry> liveStashItemCache = new();
    private const int LiveStashScanIntervalMs = 300;
    private double lastLiveStashScanMilliseconds;
    private string liveProfileConfigurationFingerprint = string.Empty;




    public override string GetDescription() =>
        "Search item bases and modifiers using ExileData.";

    public override void OnEnable(bool isGameOpened)
    {
        status = isGameOpened ? "Enabled." : "Enabled; waiting for game.";
        LoadSettings();
        Settings.CachedStashTabs ??= [];
        Settings.CategoryStashTabKeys ??= new(StringComparer.Ordinal);
        Settings.CategoryStashSourceKeys ??= new(StringComparer.Ordinal);
        availableStashTree = Settings.CachedStashTabs ?? [];
        foreach (var category in Settings.CategoryStashSourceKeys.Keys)
        {
            if (!Settings.CategoryStashTabKeys.TryGetValue(category, out var tabKeys) || tabKeys == null)
                Settings.CategoryStashTabKeys[category] = tabKeys = [];
            SyncSelectedMainTabs(category, Settings.CategoryStashSourceKeys[category], tabKeys);
        }
        Settings.CategoryStashTabIndices ??= new(StringComparer.Ordinal);
        availableStashTabs = Settings.CachedStashTabs
            .Select(tab => new StashScanDiagnostic.StashTabInfo(tab.Index, tab.Type, tab.Name, false, tab.InventoryId))
            .OrderBy(tab => tab.Index)
            .ToList();
        // Live search is the default. It remains idle until the stash is visible
        // and the active tab has selected sources plus enabled profiles.
        stashSearchLiveEnabled = true;
        liveStashSearchCategory = builderCategory;
        InitializeReader();
        StartLatestOrUpdateDataLoad();
    }

    public override void OnDisable()
    {
        exileDataCancellation?.Cancel();
    }

    public override void DrawSettings()
    {
        // Prevent a plugin rendering exception from escaping into GH2's settings
        // host. The host owns an ImGui child scope; an uncaught exception can
        // skip its EndChild() and trigger the native "Missing EndChild()" assert.
        if (!string.IsNullOrEmpty(uiRenderError))
        {
            ImGui.TextWrapped("ModFinder caught a UI exception:");
            ImGui.TextWrapped(uiRenderError);
            if (ImGui.Button("Retry ModFinder UI"))
                uiRenderError = null;
            return;
        }

        try
        {
            DrawSettingsContent();
        }
        catch (Exception ex)
        {
            uiRenderError = ex.ToString();
            ImGui.TextWrapped("ModFinder caught a UI exception:");
            ImGui.TextWrapped(uiRenderError);
            ImGui.TextUnformatted("The exception was contained to protect GameHelper2's ImGui state.");
        }
    }

    private void DrawSettingsContent()
    {
        UpdateExileDataImportState();

        ImGui.TextUnformatted("ModFinder");
        ImGui.TextWrapped(exileDataSnapshot == null
            ? exileDataStatus
            : $"ExileData {exileDataSnapshot.GameVersion} loaded — {exileDataSnapshot.Bases.Count:N0} bases, {exileDataSnapshot.Modifiers.Count:N0} modifiers.");

        if (ImGui.BeginTabBar("ModFinderMainTabs"))
        {
            if (ImGui.BeginTabItem("Search Builder"))
            {
                DrawSearchBuilderPreview();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
    }

    private static string GetBuilderCategory(ExileDataBase itemBase)
    {
        // Use the item's actual class and canonical base path. Avoid broad tag/name
        // substring matching: currency names or tags can contain unrelated keywords.
        var className = itemBase.ItemClassName.Trim();
        var classId = itemBase.ItemClassId.Trim();
        var id = itemBase.Id.Replace('\\', '/');

        if (className.Equals("Waystone", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("Waystones", StringComparison.OrdinalIgnoreCase) ||
            classId.Equals("Waystone", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("/Maps/MapKey", StringComparison.OrdinalIgnoreCase))
            return "Waystones";
        if (className.Equals("Jewel", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("Jewels", StringComparison.OrdinalIgnoreCase) ||
            classId.Equals("Jewel", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("/Jewels/", StringComparison.OrdinalIgnoreCase))
            return "Jewels";
        if (className.Equals("Relic", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("Relics", StringComparison.OrdinalIgnoreCase) ||
            classId.Equals("Relic", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("/Relics/", StringComparison.OrdinalIgnoreCase))
            return "Relics";
        if (className.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
            classId.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("/Tablets/", StringComparison.OrdinalIgnoreCase))
            return "Tablets";
        return string.Empty;
    }

    private void DrawSearchBuilderPreview()
    {
        ImGui.TextUnformatted("Search Builder");
        ImGui.TextWrapped("Create category-specific filters. An item matching any enabled filter qualifies.");
        if (exileDataSnapshot == null)
        {
            ImGui.TextUnformatted("Import ExileData before using the builder.");
            return;
        }

        var categories = new[] { "Waystones", "Jewels", "Relics", "Tablets" };
        if (!categories.Contains(builderCategory, StringComparer.Ordinal))
            builderCategory = "Waystones";

        ImGui.Separator();
        ImGui.TextUnformatted("1. Item type");
        if (ImGui.BeginTabBar("BuilderCategoryTabs"))
        {
            foreach (var category in categories)
            {
                if (ImGui.BeginTabItem(category))
                {
                    if (!string.Equals(builderCategory, category, StringComparison.Ordinal))
                    {
                        SaveBuilderCategoryState(builderCategory);
                        builderCategory = category;
                        RestoreBuilderCategoryState(category);
                        builderSelectedPrefixId = string.Empty;
                        builderSelectedSuffixId = string.Empty;
                        builderSelectedImplicitIds.Clear();
                        builderSelectedImplicitId = string.Empty;
                        builderSelectedBaseIds.Clear();
                        builderLastEvaluation = string.Empty;
                    }
                    ImGui.EndTabItem();
                }
            }
            ImGui.EndTabBar();
        }

        DrawCategoryStashTabSelector(builderCategory);

        DrawSearchFilters(builderCategory);

        // Several internal relic base records share one player-facing name.
        // Present one entry per name and merge their pools so none of the
        // available modifiers disappear behind an arbitrary duplicate record.
        var baseGroups = exileDataSnapshot.Bases.Values
            .Where(itemBase => GetBuilderCategory(itemBase) == builderCategory)
            .Where(itemBase => builderCategory != "Relics" ||
                (!itemBase.Name.Contains("Sanctified Relic", StringComparison.OrdinalIgnoreCase) &&
                 !itemBase.Id.Contains("SanctifiedRelic", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(itemBase => (itemBase.Name, itemBase.ItemClassId))
            .Select(group =>
            {
                var variants = group.ToArray();
                var representative = variants[0];
                var mergedPools = variants.SelectMany(itemBase => itemBase.ModifierPools)
                    .Distinct()
                    .ToArray();
                var mergedImplicits = variants.SelectMany(itemBase => itemBase.ImplicitModifierIds)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                return new
                {
                    Base = representative with
                    {
                        ModifierPools = mergedPools,
                        ImplicitModifierIds = mergedImplicits
                    },
                    VariantIds = variants.Select(itemBase => itemBase.Id)
                        .ToHashSet(StringComparer.Ordinal)
                };
            })
            .OrderBy(group => group.Base.Name, NaturalStringComparer.OrdinalIgnoreCase)
            .ToArray();
        var bases = baseGroups.Select(group => group.Base).ToArray();
        var baseVariantsById = baseGroups.ToDictionary(group => group.Base.Id, group => group.VariantIds, StringComparer.Ordinal);
        if (bases.Length == 0)
        {
            ImGui.TextWrapped($"No {builderCategory} bases were identified in the current ExileData dataset.");
            return;
        }

        var selectedBase = bases.FirstOrDefault(itemBase => itemBase.Id == builderBaseId);
        if (selectedBase == null)
        {
            selectedBase = bases[0];
            builderBaseId = selectedBase.Id;
            builderSelectedPrefixIds.Clear();
            builderSelectedSuffixIds.Clear();
            builderSelectedImplicitIds.Clear();
        }
        builderSelectedBaseIds.Clear();
        if (baseVariantsById.TryGetValue(selectedBase.Id, out var selectedVariants))
            builderSelectedBaseIds.UnionWith(selectedVariants);
        else
            builderSelectedBaseIds.Add(selectedBase.Id);

        ImGui.Separator();
        ImGui.TextUnformatted("2. Item base");
        ImGui.SetNextItemWidth(520);
        if (ImGui.BeginCombo("Base item##builder", selectedBase.Name))
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.IsWindowAppearing())
                ImGui.SetKeyboardFocusHere();
            ImGui.InputTextWithHint("##builder-base-filter", "Type to filter bases...", ref builderBaseSearch, 160);
            var baseFilter = builderBaseSearch;
            foreach (var itemBase in bases.Where(itemBase =>
                         string.IsNullOrWhiteSpace(baseFilter) ||
                         itemBase.Name.Contains(baseFilter, StringComparison.OrdinalIgnoreCase)))
            {
                var selected = itemBase.Id == builderBaseId;
                if (ImGui.Selectable($"{itemBase.Name}##builder-{itemBase.Id}", selected))
                {
                    builderBaseId = itemBase.Id;
                    selectedBase = itemBase;
                    builderBaseSearch = string.Empty;
                    builderSelectedPrefixIds.Clear();
                    builderSelectedSuffixIds.Clear();
                    builderSelectedPrefixId = string.Empty;
                    builderSelectedSuffixId = string.Empty;
                    builderSelectedImplicitIds.Clear();
                    builderSelectedImplicitId = string.Empty;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        builderSelectedBaseIds.Clear();
        if (baseVariantsById.TryGetValue(selectedBase.Id, out var activeVariants))
            builderSelectedBaseIds.UnionWith(activeVariants);
        else
            builderSelectedBaseIds.Add(selectedBase.Id);

        if (builderCategory == "Waystones")
        {
            ImGui.Separator();
            ImGui.TextUnformatted("3. Waystone implicits");
            DrawBuilderWaystoneTargets();
        }

        var options = ModFinderModifierCatalog.BuildOptions(exileDataSnapshot, selectedBase);
        var prefixes = options.Where(option => option.AffixType == "Prefix").ToArray();
        var suffixes = options.Where(option => option.AffixType == "Suffix").ToArray();

        ImGui.Separator();
        ImGui.TextUnformatted("4. Choose modifiers");
        DrawBuilderAffixSelector("Prefix", prefixes, ref builderPrefixSearch, ref builderSelectedPrefixId, builderSelectedPrefixIds);
        DrawBuilderAffixSelector("Suffix", suffixes, ref builderSuffixSearch, ref builderSelectedSuffixId, builderSelectedSuffixIds);

        ImGui.Separator();
        ImGui.TextUnformatted("5. Selected modifiers and target rolls");
        DrawBuilderSelectedAffixes(
            builderSelectedPrefixIds.Concat(builderSelectedSuffixIds).Distinct(StringComparer.Ordinal).ToList(),
            options);

        ImGui.Separator();
        var selectedCount = builderSelectedPrefixIds.Count + builderSelectedSuffixIds.Count;
        var minimum = Math.Clamp(builderMinimumMatches, 1, Math.Max(1, selectedCount));
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt("Minimum matching modifiers##builder", ref minimum, 1, 1))
            builderMinimumMatches = Math.Clamp(minimum, 1, Math.Max(1, selectedCount));
        ImGui.SameLine();
        ImGui.TextDisabled($"of {selectedCount} selected");

        ImGui.Separator();
        var capturedItem = GetHoveredItem();
        if (capturedItem == null)
        {
            ImGui.TextUnformatted("Hover an inventory or stash item to capture it, then return to this tab.");
        }
        else
        {
            var capturedBaseId = capturedItem.TryGetComponent<Base>(out var capturedBase)
                ? capturedBase.InternalName ?? string.Empty : string.Empty;
            ImGui.TextWrapped($"Last captured item: {capturedBase?.BaseItemName ?? capturedItem.Path} | {capturedBaseId}");
            if (!IsSameBaseId(selectedBase, capturedBaseId) &&
                !(baseVariantsById.TryGetValue(selectedBase.Id, out var diagnosticVariants) &&
                  diagnosticVariants.Any(id => string.Equals(
                      id.Replace('\\', '/').TrimEnd('/').Split('/').Last(),
                      capturedBaseId, StringComparison.Ordinal))))
                ImGui.TextWrapped("Captured item base does not match the selected base.");
        }

        if (capturedItem != null)
        {
            var enabledProfiles = Settings.SearchProfiles.Where(profile => profile.IsEnabled).ToArray();
            if (enabledProfiles.Length == 0)
                ImGui.TextDisabled("No saved searches are enabled.");
            else
            {
                var profileResults = enabledProfiles
                    .Select(profile =>
                    {
                        var matched = MatchesSearchProfile(capturedItem, profile, out var reason);
                        return (Profile: profile, Matched: matched, Reason: reason);
                    })
                    .ToArray();
                var matchingProfiles = profileResults.Where(result => result.Matched).ToArray();
                if (matchingProfiles.Length > 0)
                {
                    ImGui.TextUnformatted("FILTER MATCH:");
                    foreach (var result in matchingProfiles)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(UnpackFilterColor(result.Profile.ColorRgba), result.Profile.Name);
                    }
                }
                else
                {
                    ImGui.TextWrapped($"No enabled filter matched this captured item ({enabledProfiles.Length} enabled).");
                    foreach (var result in profileResults)
                    {
                        ImGui.BulletText($"{result.Profile.Name}: {result.Reason}");
                    }
                }
            }
        }

        var hasAreaTargets = builderItemRarity > 0 || builderMonsterRarity > 0 || builderPackSize > 0 || builderMonsterEffectiveness > 0 || builderWaystoneDropChance > 0;
        var canEvaluate = capturedItem != null && (selectedCount > 0 || hasAreaTargets);
        ImGui.BeginDisabled(!canEvaluate);
        if (ImGui.Button("Evaluate captured item##builder"))
        {
            builderLastEvaluation = EvaluateBuilderItem(capturedItem!, selectedBase);
        }
        ImGui.EndDisabled();
        if (!string.IsNullOrWhiteSpace(builderLastEvaluation))
            ImGui.TextWrapped(builderLastEvaluation);
        ImGui.TextWrapped("This evaluates one captured item only. It does not search the stash or inventory automatically.");

        ImGui.Separator();
        ImGui.TextUnformatted("6. Automatic live stash search");
        ImGui.TextDisabled("Enabled by default. Searches enabled profiles whenever their selected stash source is active.");
        liveStashSearchCategory = builderCategory;
        if (ImGui.Button("Clear results##builder"))
        {
            stashSearchResults.Clear();
            matchedStashItemColors.Clear();
            stashHighlightRects.Clear();
            liveStashItemCache.Clear();
            stashSearchStatus = "Results cleared; automatic live search remains enabled.";
            nextAutomaticStashSearchUtc = DateTime.UtcNow;
        }
        ImGui.TextDisabled("Live search pauses automatically when the stash is closed or the active tab is not selected.");
        ImGui.TextWrapped(stashSearchStatus);
        ImGui.TextWrapped($"Visual highlights: {stashHighlightDiagnostic}");
        foreach (var result in stashSearchResults)
            ImGui.BulletText(result);
    }

    // Until the game's actual custom tab-name metadata is decoded reliably,
    // use the tab's child index as its stable identity. This prevents type/name
    // guesses from changing checkbox state between refreshes.
    private static string BuildStashTabKey(string name, string type, int index, int duplicateOrdinal = 0) =>
        $"index:{index}";

    private static bool IsUsableCachedTabName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        var normalized = value.Trim();
        if (normalized.Trim('?').Trim().Length == 0 ||
            normalized.Equals("Tab", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Root", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) ||
            normalized.Any(char.IsControl))
            return false;
        return normalized.Length <= 80;
    }

    private void MergeDiscoveredStashTabs(List<StashScanDiagnostic.StashTabInfo> discovered)
    {
        if (discovered.Count == 0)
            return;

        var oldCache = Settings.CachedStashTabs ?? [];
        var oldByKey = oldCache.ToDictionary(tab => tab.Key, tab => tab, StringComparer.Ordinal);
        var oldByIndex = oldCache.GroupBy(tab => tab.Index).ToDictionary(group => group.Key, group => group.First());
        var updated = new List<ModFinderStashTab>();

        foreach (var tab in discovered.OrderBy(tab => tab.Index))
        {
            oldByIndex.TryGetValue(tab.Index, out var previous);

            // Never replace confirmed metadata with a transient unreadable value.
            // Types are learned as tabs become active; names remain cached until
            // a real, non-placeholder label is discovered.
            var discoveredName = IsUsableCachedTabName(tab.Name) ? tab.Name.Trim() : string.Empty;
            var previousName = IsUsableCachedTabName(previous?.Name) ? previous!.Name.Trim() : string.Empty;
            var name = string.IsNullOrWhiteSpace(discoveredName)
                ? previousName
                : discoveredName;
            var discoveredType = string.IsNullOrWhiteSpace(tab.Type) ? "Unknown" : tab.Type;
            var type = discoveredType.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
                       !string.IsNullOrWhiteSpace(previous?.Type) &&
                       !previous.Type.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
                ? previous.Type
                : discoveredType;

            var treeEntry = (Settings.CachedStashTabs ?? []).FirstOrDefault(x => x.Index == tab.Index);
            updated.Add(new ModFinderStashTab
            {
                Key = BuildStashTabKey(name, type, tab.Index),
                Index = tab.Index,
                Name = name,
                Type = type,
                InventoryId = tab.InventoryId >= 0 ? tab.InventoryId : previous?.InventoryId ?? -1,
                Panels = treeEntry?.Panels ?? previous?.Panels ?? []
            });
        }

        // One-time migration from both older formats to index-based identity.
        // Crucially, clear the legacy index dictionary afterwards: otherwise an
        // intentionally empty selection is mistaken for "not migrated" and
        // silently restored on the next refresh.
        foreach (var category in Settings.CategoryStashTabIndices.Keys.ToArray())
        {
            if (!Settings.CategoryStashTabKeys.TryGetValue(category, out var keys) || keys == null || keys.Count == 0)
                Settings.CategoryStashTabKeys[category] = Settings.CategoryStashTabIndices[category]
                    .Select(index => $"index:{index}")
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
        }

        foreach (var category in Settings.CategoryStashTabKeys.Keys.ToArray())
        {
            var keys = Settings.CategoryStashTabKeys[category] ?? [];
            var remapped = new List<string>();
            foreach (var key in keys)
            {
                if (key.StartsWith("index:", StringComparison.Ordinal))
                {
                    if (updated.Any(tab => tab.Index.ToString() == key["index:".Length..]))
                        remapped.Add(key);
                    continue;
                }

                // Convert previous name/type-based keys through the saved catalogue.
                if (oldByKey.TryGetValue(key, out var oldTab) &&
                    updated.Any(tab => tab.Index == oldTab.Index))
                    remapped.Add($"index:{oldTab.Index}");
            }
            Settings.CategoryStashTabKeys[category] = remapped
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        Settings.CategoryStashTabIndices.Clear();

        Settings.CachedStashTabs = updated;
        availableStashTree = updated;
        var activeIndex = discovered.FirstOrDefault(tab => tab.IsActive)?.Index ?? -1;
        availableStashTabs = updated
            .Select(tab => new StashScanDiagnostic.StashTabInfo(
                tab.Index, tab.Type, tab.Name, tab.Index == activeIndex, tab.InventoryId))
            .OrderBy(tab => tab.Index)
            .ToList();
        SaveSettings();
    }

    private void RemapSelectedSourcesByInventoryId(
        IReadOnlyList<ModFinderStashTab> previousTabs, IReadOnlyList<StashScanDiagnostic.StashTabInfo> discoveredTabs)
    {
        var oldGroups = previousTabs.Where(tab => tab.InventoryId >= 0)
            .GroupBy(tab => tab.InventoryId).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
        var newGroups = discoveredTabs.Where(tab => tab.InventoryId >= 0)
            .GroupBy(tab => tab.InventoryId).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
        if (oldGroups.Count == 0 || newGroups.Count == 0) return;

        var indexRemap = new Dictionary<int, int>();
        foreach (var pair in oldGroups)
            if (newGroups.TryGetValue(pair.Key, out var current))
                indexRemap[pair.Value.Index] = current.Index;
        if (indexRemap.Count == 0) return;

        static string RemapKey(string key, IReadOnlyDictionary<int, int> map)
        {
            if (!key.StartsWith("index:", StringComparison.Ordinal)) return key;
            var slash = key.IndexOf('/');
            var indexText = slash >= 0 ? key[6..slash] : key[6..];
            if (!int.TryParse(indexText, out var oldIndex) || !map.TryGetValue(oldIndex, out var newIndex)) return key;
            return "index:" + newIndex + (slash >= 0 ? key[slash..] : string.Empty);
        }

        foreach (var category in Settings.CategoryStashSourceKeys.Keys.ToArray())
        {
            var keys = Settings.CategoryStashSourceKeys[category];
            if (keys == null) continue;
            Settings.CategoryStashSourceKeys[category] = keys.Select(key => RemapKey(key, indexRemap))
                .Distinct(StringComparer.Ordinal).ToList();
        }
        foreach (var category in Settings.CategoryStashTabKeys.Keys.ToArray())
        {
            var keys = Settings.CategoryStashTabKeys[category];
            if (keys == null) continue;
            Settings.CategoryStashTabKeys[category] = keys.Select(key => RemapKey(key, indexRemap))
                .Distinct(StringComparer.Ordinal).ToList();
        }
    }
    private void DrawCategoryStashTabSelector(string category)
    {
        ImGui.Separator();
        ImGui.TextUnformatted("Stash sources");
        TryAutoDiscoverStashTree();
        if (!Settings.CategoryStashSourceKeys.TryGetValue(category, out var sourceKeys) || sourceKeys == null)
            Settings.CategoryStashSourceKeys[category] = sourceKeys = [];
        if (!Settings.CategoryStashTabKeys.TryGetValue(category, out var selectedTabKeys) || selectedTabKeys == null)
            Settings.CategoryStashTabKeys[category] = selectedTabKeys = [];

        // Legacy experimental source: keep its collection scanner in the catalogue
        // diagnostics, but never expose it as a ModFinder filtering source.
        if (sourceKeys.RemoveAll(key => key == "uniques:collection") > 0)
            SaveSettings();
        if (ImGui.Button($"Refresh stash structure##{category}")) RefreshAvailableStashTabs(clearEmptyPanelSnapshots: true);
        ImGui.SameLine();
        if (ImGui.Button($"Export stash UI diagnostic##{category}")) ExportStashUiDiagnostic();
        ImGui.SameLine();
        ImGui.TextDisabled(stashTabDiscoveryStatus);
        if (availableStashTree.Count == 0)
        {
            ImGui.TextDisabled("Open the stash to discover its main tabs and nested panels.");
            return;
        }

        var selectedTabCount = selectedTabKeys.Count;
        var selectedPanelCount = sourceKeys.Count(key => key.Contains("/path:", StringComparison.Ordinal) || key.Contains("/view:", StringComparison.Ordinal));
        var summary = selectedTabCount == 0
            ? "No sources selected"
            : selectedPanelCount == 0
                ? $"{selectedTabCount} tab(s) selected"
                : $"{selectedTabCount} tab(s), {selectedPanelCount} panel(s) selected";

        if (ImGui.BeginCombo($"##stash-sources-{category}", summary, ImGuiComboFlags.HeightLarge))
        {
            foreach (var tab in availableStashTree.OrderBy(x => x.Index))
            {
                var filteringEligible = StashDiscoveryPolicy.IsFilteringEligible(tab.Type);
                // Catalogue-only tabs must never remain selected as filtering sources.
                if (!filteringEligible)
                {
                    var removedSources = sourceKeys.RemoveAll(key => key == tab.Key ||
                        key.StartsWith(tab.Key + "/", StringComparison.Ordinal));
                    var removedTabKeys = selectedTabKeys.RemoveAll(key =>
                        string.Equals(key, tab.Key, StringComparison.Ordinal));
                    if (removedSources > 0 || removedTabKeys > 0)
                    {
                        SyncSelectedMainTabs(category, sourceKeys, selectedTabKeys);
                        SaveSettings();
                    }
                }
                var tabKey = tab.Key;
                var panels = tab.Panels ?? [];
                var childKeys = panels.Select(x => x.Key).ToArray();
                var allChildrenSelected = childKeys.Length > 0 &&
                    childKeys.All(key => sourceKeys.Contains(key, StringComparer.Ordinal));
                var parentSelected = sourceKeys.Contains(tabKey, StringComparer.Ordinal) || allChildrenSelected;

                if (panels.Count == 0)
                {
                    ImGui.BeginDisabled(!filteringEligible);
                    if (ImGui.Checkbox($"{tab.Name}##stash-source-{tab.Index}", ref parentSelected))
                    {
                        sourceKeys.RemoveAll(key => key == tabKey);
                        if (parentSelected) sourceKeys.Add(tabKey);
                        SyncSelectedMainTabs(category, sourceKeys, selectedTabKeys);
                        SaveSettings();
                    }
                    ImGui.EndDisabled();
                    continue;
                }

                // Single-panel tabs are presented as one source, without an unnecessary tree node.
                // Keep the panel key internally so scanner selection semantics stay unchanged.
                if (panels.Count == 1)
                {
                    var panel = panels[0];
                    var selected = sourceKeys.Contains(tabKey, StringComparer.Ordinal) ||
                                   sourceKeys.Contains(panel.Key, StringComparer.Ordinal);
                    var label = tab.Name;
                    ImGui.BeginDisabled(!filteringEligible);
                    if (ImGui.Checkbox($"{label}##stash-source-{tab.Index}", ref selected))
                    {
                        sourceKeys.RemoveAll(key => key == tabKey || key == panel.Key);
                        if (selected) sourceKeys.Add(panel.Key);
                        SyncSelectedMainTabs(category, sourceKeys, selectedTabKeys);
                        SaveSettings();
                    }
                    ImGui.EndDisabled();
                    continue;
                }

                // Disable the complete row/tree for catalogue-only tabs, not just
                // its checkboxes, so these entries cannot be interacted with.
                ImGui.BeginDisabled(!filteringEligible);
                if (ImGui.Checkbox($"##stash-parent-check-{tab.Index}", ref parentSelected))
                {
                    sourceKeys.RemoveAll(key => key == tabKey || childKeys.Contains(key, StringComparer.Ordinal));
                    if (parentSelected) sourceKeys.Add(tabKey);
                    SyncSelectedMainTabs(category, sourceKeys, selectedTabKeys);
                    SaveSettings();
                }
                ImGui.SameLine();
                if (ImGui.TreeNodeEx($"{tab.Name} ({panels.Count} panels)##stash-tree-{tab.Index}", ImGuiTreeNodeFlags.SpanAvailWidth))
                {
                    foreach (var panel in panels)
                    {
                        var selected = sourceKeys.Contains(tabKey, StringComparer.Ordinal) ||
                                       sourceKeys.Contains(panel.Key, StringComparer.Ordinal);
                        ImGui.PushID(panel.Key);
                        if (ImGui.Checkbox(panel.DisplayName, ref selected))
                        {
                            if (sourceKeys.Contains(tabKey, StringComparer.Ordinal))
                            {
                                sourceKeys.RemoveAll(key => key == tabKey);
                                foreach (var sibling in panels.Where(x => x.Key != panel.Key))
                                    if (!sourceKeys.Contains(sibling.Key, StringComparer.Ordinal)) sourceKeys.Add(sibling.Key);
                            }
                            else if (selected)
                            {
                                if (!sourceKeys.Contains(panel.Key, StringComparer.Ordinal)) sourceKeys.Add(panel.Key);
                            }
                            else sourceKeys.RemoveAll(key => key == panel.Key);

                            if (panels.All(x => sourceKeys.Contains(x.Key, StringComparer.Ordinal)))
                            {
                                sourceKeys.RemoveAll(key => childKeys.Contains(key, StringComparer.Ordinal));
                                if (!sourceKeys.Contains(tabKey, StringComparer.Ordinal)) sourceKeys.Add(tabKey);
                            }
                            SyncSelectedMainTabs(category, sourceKeys, selectedTabKeys);
                            SaveSettings();
                        }
                        ImGui.PopID();
                    }
                    ImGui.TreePop();
                }
                ImGui.EndDisabled();
            }
            ImGui.EndCombo();
        }
        if (sourceKeys.Count == 0)
            ImGui.TextColored(new Vector4(1f, 0.75f, 0.25f, 1f), $"No stash sources selected for {category}.");
    }

    private static void SyncSelectedMainTabs(string category, List<string> sourceKeys, List<string> selectedTabKeys)
    {
        selectedTabKeys.Clear();
        foreach (var key in sourceKeys)
        {
            var pathSlash = key.IndexOf("/path:", StringComparison.Ordinal);
            var viewSlash = key.IndexOf("/view:", StringComparison.Ordinal);
            var slash = pathSlash >= 0 ? pathSlash : viewSlash;
            var mainKey = slash >= 0 ? key[..slash] : key;
            if (!selectedTabKeys.Contains(mainKey, StringComparer.Ordinal)) selectedTabKeys.Add(mainKey);
        }
    }

    private void TryAutoDiscoverStashTree()
    {
        UpdateStashDiscoveryTask();
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) return;
            var root = GetStashRoot();
            if (root == IntPtr.Zero)
            {
                lastObservedStashRoot = IntPtr.Zero;
                lastDiscoveredActiveTabIndex = -1;
                return;
            }
            if (root != lastObservedStashRoot)
            {
                // Opening/closing the stash must not synchronously rebuild the full
                // recursive catalogue and correlate every server inventory on the
                // UI thread. Keep the persisted catalogue and use lightweight active
                // tab polling here; the user can request a full refresh explicitly.
                lastObservedStashRoot = root;
                lastDiscoveredActiveTabIndex = -1;
                cachedActiveStashTabIndex = -1;
                nextActiveStashTabPollUtc = DateTime.MinValue;
                liveStashItemCache.Clear();
                matchedStashItemColors.Clear();
                stashHighlightRects.Clear();
                stashSearchStatus = "Stash opened; live search is checking the active tab.";
                if (availableStashTree.Count == 0)
                    stashTabDiscoveryStatus = "Open stash structure not yet cached — use Refresh stash structure to discover tabs.";
            }

            // Poll the selected catalogue entry from the settings UI itself.
            // Previously tab-change refresh depended on an enabled search profile
            // calling GetActiveStashTabIndex; without one, users had to press Refresh.
            if (DateTime.UtcNow >= nextActiveStashTabPollUtc)
            {
                nextActiveStashTabPollUtc = DateTime.UtcNow.AddMilliseconds(750);
                var scanner = new StashScanDiagnostic(handle);
                var activeIndex = scanner.DiscoverActiveTabIndex(root);
                if (activeIndex >= 0 && activeIndex != lastDiscoveredActiveTabIndex)
                {
                    // Active-tab polling is deliberately metadata-only. A tab switch
                    // must not trigger recursive catalogue discovery and server-inventory
                    // correlation; those operations are reserved for explicit refreshes.
                    lastDiscoveredActiveTabIndex = activeIndex;
                    cachedActiveStashTabIndex = activeIndex;
                    availableStashTabs = availableStashTabs
                        .Select(tab => tab with { IsActive = tab.Index == activeIndex })
                        .ToList();
                }
            }
        }
        catch { }
    }

    private void ExportStashUiDiagnostic()
    {
        try
        {
            if (handle == null)
                InitializeReader();
            if (handle == null)
            {
                stashTabDiscoveryStatus = "Game memory reader unavailable.";
                return;
            }

            var root = GetStashRoot();
            if (root == IntPtr.Zero)
            {
                stashTabDiscoveryStatus = "Open the stash before exporting its UI diagnostic.";
                return;
            }

            var scanner = new StashScanDiagnostic(handle);
            var lines = scanner.RunTabMetadataDiagnostic(root);
            // Diagnostics deliberately override the runtime discovery policy so
            // catalogue-only tabs can still be deeply inspected when investigating
            // game updates or comparing internal tab structures.
            var forcedDeepTree = scanner.DiscoverStashTree(root, forceDeepDiscovery: true);
            lines.Add("");
            lines.Add("=== FORCED DEEP CATALOGUE DISCOVERY (DIAGNOSTIC OVERRIDE) ===");
            foreach (var tab in forcedDeepTree.OrderBy(tab => tab.Index))
                lines.Add($"  tab[{tab.Index}] type={tab.Type} name=[{tab.Name}] panels={tab.Panels.Count}");
            var tabs = scanner.DiscoverTabs(root);
            var activeTab = tabs.FirstOrDefault(tab => tab.IsActive);
            var activeUiItemEntities = scanner.DiscoverActiveTabItemEntities(root, out var activeEntityTabIndex);
            var activeInventoryId = scanner.DiscoverActiveTabInventoryId(
                root,
                Core.States.InGameStateObject.CurrentAreaInstance.Address,
                out var correlatedTabIndex,
                out var matchedEntityCount,
                out var completeMatchCount);
            var captureTime = DateTime.Now;
            var stcDiagnostic = scanner.RunStashTabContainerDiagnostic(root, Core.States.InGameStateObject.CurrentAreaInstance.Address);
            var serverDiagnostic = scanner.RunServerTabNameDiagnostic(
                Core.States.InGameStateObject.CurrentAreaInstance.Address,
                activeUiItemEntities);
            var consolidatedDiagnostic = scanner.RunConsolidatedInventoryDiagnostic(
                root,
                Core.States.InGameStateObject.CurrentAreaInstance.Address);

            lines.Add("");
            lines.Add("=== UI TAB CATALOGUE / ACTIVE SELECTION ===");
            lines.Add($"Active UI tab index: {(activeTab == null ? -1 : activeTab.Index)}");
            lines.Add($"Active UI item-scan tab index: {activeEntityTabIndex}");
            lines.Add($"Active UI item entities found: {activeUiItemEntities.Count}");
            lines.Add($"Best server-inventory entity match: {matchedEntityCount}/{activeUiItemEntities.Count}; complete candidate inventories: {completeMatchCount}");
            lines.Add($"Resolved server inventory ID: {(activeInventoryId >= 0 && correlatedTabIndex == activeEntityTabIndex ? activeInventoryId : -1)}");
            lines.Add($"Active UI tab type: {activeTab?.Type ?? "Unknown"}");
            lines.Add($"UI tab children discovered: {tabs.Count}");
            foreach (var tab in tabs.OrderBy(tab => tab.Index))
                lines.Add($"  UI tab[{tab.Index}] active={tab.IsActive} type={tab.Type} name=[{tab.Name}]");
            lines.Add("");
            lines.AddRange(stcDiagnostic);
            lines.Add("");
            lines.AddRange(serverDiagnostic);
            lines.Add("");
            lines.AddRange(consolidatedDiagnostic);

            var directory = Path.Combine(DllDirectory, "config");
            Directory.CreateDirectory(directory);
            var filePath = Path.Combine(directory, "stash_tab_ui_diagnostic.txt");
            File.WriteAllLines(filePath, lines, Encoding.UTF8);

            // Keep a compact sequence of captures across tab switches. The UI
            // diagnostic above remains a single latest snapshot; this log lets us
            // compare the active UI tab with server inventory IDs and loaded item
            // lists after the user selects different tabs and exports again.
            var correlationPath = Path.Combine(directory, "stash_tab_correlation.txt");
            var correlationLines = new List<string>
            {
                "",
                $"========== CAPTURE {captureTime:yyyy-MM-dd HH:mm:ss.fff} ==========",
                $"Active UI tab index: {(activeTab == null ? -1 : activeTab.Index)}",
                $"Active UI item-scan tab index: {activeEntityTabIndex}",
                $"Active UI item entities found: {activeUiItemEntities.Count}",
                $"Best server-inventory entity match: {matchedEntityCount}/{activeUiItemEntities.Count}; complete candidate inventories: {completeMatchCount}",
                $"Resolved server inventory ID: {(activeInventoryId >= 0 && correlatedTabIndex == activeEntityTabIndex ? activeInventoryId : -1)}",
                $"Active UI tab type: {activeTab?.Type ?? "Unknown"}",
                $"UI tab children discovered: {tabs.Count}"
            };
            foreach (var tab in tabs.OrderBy(tab => tab.Index))
                correlationLines.Add($"  UI tab[{tab.Index}] active={tab.IsActive} type={tab.Type} name=[{tab.Name}]");
            correlationLines.AddRange(stcDiagnostic);
            correlationLines.AddRange(serverDiagnostic);
            correlationLines.AddRange(consolidatedDiagnostic);
            File.AppendAllLines(correlationPath, correlationLines, Encoding.UTF8);

            var affinityPath = Path.Combine(directory, "stash_affinity_diagnostic.txt");
            File.WriteAllLines(affinityPath, consolidatedDiagnostic, Encoding.UTF8);

            stashTabDiscoveryStatus = $"Diagnostics saved: UI, correlation and affinity snapshots ({Path.GetFileName(affinityPath)}).";
        }
        catch (Exception ex)
        {
            stashTabDiscoveryStatus = $"Diagnostic export failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private sealed record StashDiscoveryResult(
        IntPtr Root,
        List<ModFinderStashTab> Tree,
        List<StashScanDiagnostic.StashTabInfo> Tabs,
        Dictionary<int, int> InventoryMappings,
        int ActiveInventoryId,
        int InventoryTabIndex,
        int MatchedEntityCount,
        double TreeMilliseconds,
        double TabMilliseconds,
        double InventoryMappingMilliseconds,
        double ActiveCorrelationMilliseconds,
        double WorkerMilliseconds);

    private Task<StashDiscoveryResult>? stashDiscoveryTask;
    private bool stashDiscoveryClearEmptyPanels;
    private DateTime stashDiscoveryStartedUtc;

    private void RefreshAvailableStashTabs(bool clearEmptyPanelSnapshots = false)
    {
        if (stashDiscoveryTask is { IsCompleted: false })
        {
            stashTabDiscoveryStatus = "Stash discovery is already running.";
            return;
        }

        try
        {
            if (handle == null)
                InitializeReader();
            if (handle == null)
            {
                stashTabDiscoveryStatus = "Game memory reader unavailable.";
                return;
            }

            var root = GetStashRoot();
            if (root == IntPtr.Zero)
            {
                availableStashTabs = (Settings.CachedStashTabs ?? [])
                    .Select(tab => new StashScanDiagnostic.StashTabInfo(tab.Index, tab.Type, tab.Name, false, tab.InventoryId))
                    .OrderBy(tab => tab.Index).ToList();
                cachedActiveStashTabIndex = -1;
                stashTabDiscoveryStatus = availableStashTabs.Count > 0
                    ? $"Stash closed — {availableStashTabs.Count} saved tab(s) available."
                    : "Stash is closed. Open it once to build the local tab list.";
                return;
            }

            var reader = handle;
            var areaAddress = Core.States.InGameStateObject.CurrentAreaInstance.Address;
            stashDiscoveryClearEmptyPanels = clearEmptyPanelSnapshots;
            stashDiscoveryStartedUtc = DateTime.UtcNow;
            stashTabDiscoveryStatus = "Discovering stash structure in background; cached catalogue remains available.";
            stashDiscoveryTask = Task.Run(() =>
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var scanner = new StashScanDiagnostic(reader);
                var stage = System.Diagnostics.Stopwatch.StartNew();
                var tree = scanner.DiscoverStashTree(root);
                var treeMs = stage.Elapsed.TotalMilliseconds;
                stage.Restart();
                var tabs = scanner.DiscoverTabs(root);
                var tabsMs = stage.Elapsed.TotalMilliseconds;
                stage.Restart();
                var mappings = tabs.Count > 0
                    ? scanner.DiscoverCatalogueInventoryMappings(root, areaAddress)
                    : new Dictionary<int, int>();
                var mappingsMs = stage.Elapsed.TotalMilliseconds;
                var activeInventoryId = -1;
                var inventoryTabIndex = -1;
                var matchedEntityCount = 0;
                stage.Restart();
                if (tabs.Count > 0)
                    activeInventoryId = scanner.DiscoverActiveTabInventoryId(
                        root, areaAddress, out inventoryTabIndex, out matchedEntityCount, out _);
                var activeMs = stage.Elapsed.TotalMilliseconds;
                timer.Stop();
                return new StashDiscoveryResult(root, tree, tabs, mappings,
                    activeInventoryId, inventoryTabIndex, matchedEntityCount,
                    treeMs, tabsMs, mappingsMs, activeMs, timer.Elapsed.TotalMilliseconds);
            });
        }
        catch (Exception ex)
        {
            stashDiscoveryTask = null;
            stashTabDiscoveryStatus = $"Could not start stash discovery: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private void UpdateStashDiscoveryTask()
    {
        var task = stashDiscoveryTask;
        if (task == null || !task.IsCompleted)
            return;

        stashDiscoveryTask = null;
        if (task.IsCanceled || task.IsFaulted)
        {
            var error = task.Exception?.GetBaseException();
            stashTabDiscoveryStatus = task.IsCanceled
                ? "Stash discovery was cancelled; cached catalogue retained."
                : $"Stash discovery failed: {error?.GetType().Name}: {error?.Message}. Cached catalogue retained.";
            return;
        }

        var result = task.Result;
        // Never apply a snapshot captured from an old UI instance after the stash
        // was closed/reopened or its root was replaced while the worker was running.
        if (GetStashRoot() != result.Root)
        {
            stashTabDiscoveryStatus = "Stash UI changed during discovery; discarded the stale snapshot and kept the cache.";
            return;
        }

        ApplyStashDiscoveryResult(result, stashDiscoveryClearEmptyPanels);
    }

    private void ApplyStashDiscoveryResult(StashDiscoveryResult result, bool clearEmptyPanelSnapshots)
    {
        try
        {
            var discoveredTree = result.Tree;
            var discovered = result.Tabs;
            var catalogueInventoryMappings = result.InventoryMappings;
            var activeInventoryId = result.ActiveInventoryId;
            var inventoryTabIndex = result.InventoryTabIndex;
            var matchedEntityCount = result.MatchedEntityCount;
            var workerMilliseconds = result.WorkerMilliseconds;
            if (discoveredTree.Count > 0)
            {
                var oldByIndex = (Settings.CachedStashTabs ?? []).ToDictionary(x => x.Index, x => x);
                foreach (var tab in discoveredTree)
                    if (oldByIndex.TryGetValue(tab.Index, out var previous))
                        tab.InventoryId = previous.InventoryId;
                // Preserve cached descendants only when the current snapshot is a
                // demonstrable partial rediscovery of the same panel collection.
                // A different non-empty collection is authoritative: blindly appending
                // old paths here caused stale selector/page candidates to appear beside
                // the newly discovered real panels (e.g. 16 panels plus 10 old controls).
                // Runtime pointers are never persisted; structural paths are the identity.
                var previousTree = Settings.CachedStashTabs ?? [];
                foreach (var tab in discoveredTree)
                {
                    var previous = previousTree.FirstOrDefault(x => x.Index == tab.Index);
                    if (previous?.Panels == null || previous.Panels.Count == 0)
                        continue;

                    var currentPanels = tab.Panels ?? [];
                    var isUniquesCollection =
                        tab.Name.Equals("Unq", StringComparison.OrdinalIgnoreCase) ||
                        tab.Name.Equals("Uniques", StringComparison.OrdinalIgnoreCase);
                    if (isUniquesCollection)
                    {
                        // This tab is handled by the dedicated collection scanner;
                        // never restore stale pseudo-panels from an older cache.
                        tab.Panels = [];
                        foreach (var category in Settings.CategoryStashSourceKeys.Keys.ToArray())
                        {
                            var keys = Settings.CategoryStashSourceKeys[category] ?? [];
                            keys.RemoveAll(key => key.StartsWith(tab.Key + "/", StringComparison.Ordinal));
                        }
                        continue;
                    }
                    if (currentPanels.Count == 0 && !clearEmptyPanelSnapshots)
                    {
                        // Automatic refreshes can happen while inactive tabs are lazily
                        // unbuilt. Preserve their last known panel snapshot in that case.
                        // An explicit user refresh is authoritative and can clear stale
                        // false-positive panels from the persisted tree.
                        tab.Panels = previous.Panels;
                        continue;
                    }

                    static string PanelIdentity(ModFinderStashPanel panel) =>
                        !string.IsNullOrWhiteSpace(panel.StructuralPath)
                            ? panel.StructuralPath
                            : panel.Key;

                    var currentIds = currentPanels
                        .Select(PanelIdentity)
                        .Where(key => !string.IsNullOrWhiteSpace(key))
                        .ToHashSet(StringComparer.Ordinal);
                    var previousIds = previous.Panels
                        .Select(PanelIdentity)
                        .Where(key => !string.IsNullOrWhiteSpace(key))
                        .ToHashSet(StringComparer.Ordinal);

                    // Keep user-selected panel sources across stash close/reopen.
                    // Rediscovery can be partial even when it returns some panels (for
                    // example, lazily-created tabs may expose only part of their panel
                    // tree on the first frame). Dropping every cached panel not present
                    // in that snapshot silently deletes the user's saved source selection.
                    // Retain only previously selected panels missing from this snapshot;
                    // unselected stale candidates are still discarded.
                    var retainedSelectedPanels = new List<ModFinderStashPanel>();
                    var previousTabKey = previous.Key;
                    foreach (var category in Settings.CategoryStashSourceKeys.Keys)
                    {
                        var selectedSources = Settings.CategoryStashSourceKeys[category] ?? [];
                        if (!selectedSources.Any(key =>
                                key.StartsWith(previousTabKey + "/path:", StringComparison.Ordinal) ||
                                key.StartsWith(previousTabKey + "/view:", StringComparison.Ordinal)))
                            continue;

                        foreach (var selectedPanel in previous.Panels)
                        {
                            if (!selectedSources.Contains(selectedPanel.Key, StringComparer.Ordinal))
                                continue;
                            if (currentPanels.Any(panel =>
                                    string.Equals(panel.Key, selectedPanel.Key, StringComparison.Ordinal)))
                                continue;
                            if (!retainedSelectedPanels.Any(panel =>
                                    string.Equals(panel.Key, selectedPanel.Key, StringComparison.Ordinal)))
                                retainedSelectedPanels.Add(selectedPanel);
                        }
                    }

                    tab.Panels = currentPanels
                        .Concat(retainedSelectedPanels)
                        .GroupBy(panel => panel.Key, StringComparer.Ordinal)
                        .Select(group => group.First())
                        .OrderBy(panel => panel.DisplayName, NaturalStringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                // Remove persisted child selections for panels no longer present in
                // the authoritative live tree. Main-tab selections remain untouched.
                foreach (var tab in discoveredTree)
                {
                    var validPanelKeys = tab.Panels.Select(panel => panel.Key).ToHashSet(StringComparer.Ordinal);
                    foreach (var category in Settings.CategoryStashSourceKeys.Keys.ToArray())
                    {
                        var keys = Settings.CategoryStashSourceKeys[category] ?? [];
                        keys.RemoveAll(key =>
                            key.StartsWith(tab.Key + "/", StringComparison.Ordinal) &&
                            !validPanelKeys.Contains(key));
                    }
                }

                Settings.CachedStashTabs = discoveredTree;
                availableStashTree = discoveredTree;
                SaveSettings();
            }
            if (discovered.Count > 0)
            {
                if (catalogueInventoryMappings.Count > 0)
                    discovered = discovered.Select(tab =>
                        catalogueInventoryMappings.TryGetValue(tab.Index, out var mappedInventoryId)
                            ? tab with { InventoryId = mappedInventoryId }
                            : tab).ToList();

                if (activeInventoryId >= 0)
                {
                    discovered = discovered
                        .Select(tab => tab.IsActive && tab.Index == inventoryTabIndex
                            ? tab with { InventoryId = activeInventoryId }
                            : tab)
                        .ToList();
                }

                RemapSelectedSourcesByInventoryId(Settings.CachedStashTabs ?? [], discovered);
                MergeDiscoveredStashTabs(discovered);
                cachedActiveStashTabIndex = discovered.FirstOrDefault(tab => tab.IsActive)?.Index ?? -1;
            }
            nextActiveStashTabPollUtc = DateTime.UtcNow.AddMilliseconds(100);
            stashTabDiscoveryStatus = discovered.Count == 0
                ? "No tabs found; the previous saved list was retained."
                : $"Discovery complete: {discovered.Count} tabs, {discoveredTree.Sum(tab => tab.Panels.Count)} panels; " +
                  $"worker {workerMilliseconds:0} ms (tree {result.TreeMilliseconds:0}, tabs {result.TabMilliseconds:0}, " +
                  $"inventory map {result.InventoryMappingMilliseconds:0}, active link {result.ActiveCorrelationMilliseconds:0} ms).";
        }
        catch (Exception ex)
        {
            stashTabDiscoveryStatus = $"Discovery apply failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    }

    private int GetActiveStashTabIndex()
    {
        if (DateTime.UtcNow < nextActiveStashTabPollUtc)
            return cachedActiveStashTabIndex;

        nextActiveStashTabPollUtc = DateTime.UtcNow.AddMilliseconds(1000);
        try
        {
            if (handle == null)
                InitializeReader();
            if (handle == null)
                return cachedActiveStashTabIndex = -1;

            var root = GetStashRoot();
            if (root == IntPtr.Zero)
            {
                cachedActiveStashTabIndex = -1;
                return cachedActiveStashTabIndex;
            }

            var scanner = new StashScanDiagnostic(handle);
            var activeIndex = scanner.DiscoverActiveTabIndex(root);
            if (activeIndex >= 0 && activeIndex != lastDiscoveredActiveTabIndex)
            {
                // Keep the active-tab cache current without rebuilding the complete
                // stash catalogue or re-correlating every server inventory.
                lastDiscoveredActiveTabIndex = activeIndex;
                availableStashTabs = availableStashTabs
                    .Select(tab => tab with { IsActive = tab.Index == activeIndex })
                    .ToList();
            }
            cachedActiveStashTabIndex = activeIndex;
            if (availableStashTabs.Count > 0)
            {
                availableStashTabs = availableStashTabs
                    .Select(tab => tab with { IsActive = tab.Index == cachedActiveStashTabIndex })
                    .ToList();
            }
        }
        catch
        {
            cachedActiveStashTabIndex = -1;
        }
        return cachedActiveStashTabIndex;
    }

    private bool IsProfileTabActive(ModFinderSearchProfile profile, out string rejectionReason)
    {
        rejectionReason = string.Empty;
        if (!Settings.CategoryStashTabKeys.TryGetValue(profile.BuilderCategory, out var selectedKeys) ||
            selectedKeys == null || selectedKeys.Count == 0)
        {
            rejectionReason = $"No stash tabs selected for {profile.BuilderCategory}.";
            return false;
        }

        var activeTab = GetActiveStashTabIndex();
        if (activeTab < 0)
        {
            rejectionReason = "No active stash tab detected; live evaluation is paused.";
            return false;
        }

        var activeInfo = availableStashTabs.FirstOrDefault(tab => tab.Index == activeTab);
        if (activeInfo == null)
        {
            rejectionReason = $"Active stash tab {activeTab + 1} is not in the saved tab catalogue.";
            return false;
        }

        var duplicateOrdinal = availableStashTabs
            .Where(tab => tab.Index < activeInfo.Index &&
                string.Equals(tab.Name, activeInfo.Name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(tab.Type, activeInfo.Type, StringComparison.OrdinalIgnoreCase))
            .Count();
        var activeKey = BuildStashTabKey(activeInfo.Name, activeInfo.Type, activeInfo.Index, duplicateOrdinal);
        if (!selectedKeys.Contains(activeKey, StringComparer.Ordinal))
        {
            rejectionReason = $"Active stash tab '{activeInfo.Name} ({activeInfo.Type})' is not selected for {profile.BuilderCategory}.";
            return false;
        }

        return true;
    }

    private static bool IsSameBaseId(ExileDataBase itemBase, string runtimeInternalName)
    {
        if (string.IsNullOrWhiteSpace(runtimeInternalName))
            return false;
        if (string.Equals(itemBase.Id, runtimeInternalName, StringComparison.Ordinal))
            return true;

        // ExileData stores the full metadata path, while GameHelper's Base
        // component exposes only the final internal base name.
        var normalizedId = itemBase.Id.Replace('\\', '/').TrimEnd('/');
        var separator = normalizedId.LastIndexOf('/');
        var metadataBaseName = separator >= 0 ? normalizedId[(separator + 1)..] : normalizedId;
        return string.Equals(metadataBaseName, runtimeInternalName, StringComparison.Ordinal);
    }

    private string builderLastEvaluation = string.Empty;

    private static string FormatBuilderModifierLabel(ModFinderModifierOption option) =>
        option.Tier > 0 ? $"{option.DisplayText} T{option.Tier}" : option.DisplayText;

    private void DrawBuilderAffixSelector(
        string label,
        IReadOnlyList<ModFinderModifierOption> options,
        ref string search,
        ref string selectedId,
        List<string> selectedIds)
    {
        // Snapshot the ref parameter before using it in LINQ lambdas.
        var selectedIdForAdd = selectedId;
        ImGui.TextUnformatted($"{label} selector ({options.Count:N0} options)");
        var current = options.FirstOrDefault(option => option.ModifierId == selectedIdForAdd);
        const float minimumPopupWidth = 520f;
        const float screenMargin = 16f;
        var longestEntryWidth = options
            .Select(option =>
            {
                var tierWidth = option.Tier > 0
                    ? ImGui.CalcTextSize($"T{option.Tier}").X + ImGui.GetStyle().ItemSpacing.X
                    : 0f;
                return ImGui.CalcTextSize(option.DisplayText).X + tierWidth;
            })
            .DefaultIfEmpty(0f)
            .Max();
        var comboScreenX = ImGui.GetCursorScreenPos().X;
        var availableScreenWidth = Math.Max(minimumPopupWidth,
            ImGui.GetIO().DisplaySize.X - comboScreenX - screenMargin);
        var popupWidth = Math.Min(
            Math.Max(minimumPopupWidth, longestEntryWidth + ImGui.GetStyle().WindowPadding.X * 2f + 12f),
            availableScreenWidth);

        ImGui.SetNextItemWidth(520);
        // Size the popup once from the longest complete entry (including its
        // right-aligned tier). Explicit constraints prevent ImGui from
        // auto-expanding it as rows are rendered.
        ImGui.SetNextWindowSizeConstraints(
            new Vector2(popupWidth, 0f),
            new Vector2(popupWidth, float.MaxValue));
        if (ImGui.BeginCombo($"{label}##builder-affix",
                current == null ? "Select a modifier" : FormatBuilderModifierLabel(current),
                ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.IsWindowAppearing())
                ImGui.SetKeyboardFocusHere();
            ImGui.InputTextWithHint($"##builder-{label.ToLowerInvariant()}-filter",
                "Type to filter modifiers...", ref search, 160);
            var searchTerm = search;
            var filtered = options.Where(option =>
                string.IsNullOrWhiteSpace(searchTerm) ||
                option.DisplayText.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var option in filtered)
            {
                var selected = option.ModifierId == selectedId;
                // Selectable receives a literal label; do not escape percent
                // characters as if this were a printf format string.
                ImGui.Selectable($"{option.DisplayText}##{label}-{option.ModifierId}", selected);
                var clicked = ImGui.IsItemClicked();
                if (option.Tier > 0)
                {
                    var tierLabel = $"T{option.Tier}";
                    ImGui.SameLine();
                    ImGui.SetCursorPosX(Math.Max(
                        ImGui.GetCursorPosX(),
                        popupWidth - ImGui.GetStyle().WindowPadding.X - ImGui.CalcTextSize(tierLabel).X));
                    ImGui.TextDisabled(tierLabel);
                }
                if (clicked)
                {
                    selectedId = option.ModifierId;
                    search = string.Empty;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.Button($"Add {label.ToLowerInvariant()}##builder-affix") &&
            !string.IsNullOrWhiteSpace(selectedId) &&
            !selectedIds.Contains(selectedId, StringComparer.Ordinal))
        {
            selectedIds.Add(selectedId);
            var selectedOption = options.FirstOrDefault(option => option.ModifierId == selectedIdForAdd);
            var firstRange = selectedOption != null && ModFinderModifierCatalog.HasVariableNumericRoll(selectedOption)
                ? selectedOption.StatRanges.FirstOrDefault(range => range.MinimumRoll.HasValue && range.MaximumRoll.HasValue &&
                                                                    range.MinimumRoll.Value != range.MaximumRoll.Value)
                : null;
            if (firstRange?.MinimumRoll is double min && firstRange.MaximumRoll is double max)
                builderModifierTargetValues.TryAdd(selectedId, (min + max) / 2d);
        }
    }

    private static int GetRelicTierForRoll(ModFinderModifierOption option, double value)
    {
        if (option.TierBands == null || option.TierBands.Count == 0)
            return 0;
        foreach (var band in option.TierBands)
        {
            var range = band.StatRanges.FirstOrDefault(candidate =>
                candidate.MinimumRoll.HasValue && candidate.MaximumRoll.HasValue);
            if (range == null) continue;
            var min = Math.Min(range.MinimumRoll!.Value, range.MaximumRoll!.Value);
            var max = Math.Max(range.MinimumRoll.Value, range.MaximumRoll.Value);
            if (value >= min && value <= max)
                return band.Tier;
        }
        return 0;
    }

    private void DrawBuilderSelectedAffixes(
        List<string> ids,
        IReadOnlyList<ModFinderModifierOption> options)
    {
        if (ids.Count == 0)
        {
            ImGui.TextUnformatted("No modifiers selected yet.");
            return;
        }

        // Fixed column sizing prevents captured-item status text and other
        // changing content elsewhere in the builder from resizing this table.
        if (!ImGui.BeginTable("builder-selected-modifiers", 4,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("Modifier", ImGuiTableColumnFlags.WidthFixed, 520);
        ImGui.TableSetupColumn("Target", ImGuiTableColumnFlags.WidthFixed, 250);
        ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthFixed, 125);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 72);
        ImGui.TableHeadersRow();

        foreach (var id in ids.ToArray())
        {
            var option = options.FirstOrDefault(candidate => candidate.ModifierId == id);
            if (option == null) continue;

            ImGui.PushID(id);
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TextUnformatted(FormatBuilderModifierLabel(option));

            var rangedStats = ModFinderModifierCatalog.HasVariableNumericRoll(option)
                ? option.StatRanges.Where(range => range.MinimumRoll.HasValue && range.MaximumRoll.HasValue &&
                                                    range.MinimumRoll.Value != range.MaximumRoll.Value).ToArray()
                : Array.Empty<ModFinderStatRange>();

            ImGui.TableSetColumnIndex(1);
            if (rangedStats.Length > 0)
            {
                var range = rangedStats[0];
                var min = (int)Math.Ceiling(Math.Min(range.MinimumRoll!.Value, range.MaximumRoll!.Value));
                var max = (int)Math.Floor(Math.Max(range.MinimumRoll.Value, range.MaximumRoll.Value));
                if (min > max)
                {
                    min = (int)Math.Round(Math.Min(range.MinimumRoll.Value, range.MaximumRoll.Value));
                    max = (int)Math.Round(Math.Max(range.MinimumRoll.Value, range.MaximumRoll.Value));
                }

                var target = builderModifierTargetValues.TryGetValue(id, out var value)
                    ? (int)Math.Round(value)
                    : (int)Math.Round((min + max) / 2d);
                target = Math.Clamp(target, min, max);
                ImGui.SetNextItemWidth(-1);
                if (min < max && ImGui.SliderInt("##builder-target-slider", ref target, min, max, ""))
                    builderModifierTargetValues[id] = target;

                ImGui.TableSetColumnIndex(2);
                ImGui.SetNextItemWidth(68);
                ImGui.InputInt("##builder-target-value", ref target, 0, 0);
                target = Math.Clamp(target, min, max);
                builderModifierTargetValues[id] = target;
                var tier = GetRelicTierForRoll(option, target);
                if (tier > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextDisabled($"T{tier}");
                }
            }
            else
            {
                ImGui.TableSetColumnIndex(2);
            }

            ImGui.TableSetColumnIndex(3);
            if (ImGui.SmallButton("Remove##builder"))
            {
                builderSelectedPrefixIds.Remove(id);
                builderSelectedSuffixIds.Remove(id);
                builderModifierTargetValues.Remove(id);
            }
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawBuilderWaystoneTargets()
    {
        ImGui.Spacing();
        if (!ImGui.BeginTable("builder-waystone-targets", 5, ImGuiTableFlags.SizingStretchSame))
            return;

        DrawWaystoneTarget("Item rarity", ref builderItemRarity);
        DrawWaystoneTarget("Monster rarity", ref builderMonsterRarity);
        DrawWaystoneTarget("Pack size", ref builderPackSize);
        DrawWaystoneTarget("Monster effectiveness", ref builderMonsterEffectiveness);
        DrawWaystoneTarget("Waystone drop chance", ref builderWaystoneDropChance);
        ImGui.EndTable();
    }

    private static void DrawWaystoneTarget(string label, ref int value)
    {
        ImGui.TableNextColumn();
        ImGui.PushID(label);
        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputInt("##target", ref value, 0, 0);
        value = Math.Clamp(value, 0, 300);
        ImGui.PopID();
    }

    private void DrawBuilderWaystoneImplicits(ExileDataBase selectedBase)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted($"Waystone implicits ({selectedBase.ImplicitModifierIds.Count:N0} available)");
        var available = selectedBase.ImplicitModifierIds
            .Where(id => exileDataSnapshot != null && exileDataSnapshot.Modifiers.ContainsKey(id))
            .Select(id => new
            {
                Id = id,
                Text = exileDataSnapshot!.FormatModifierStats(exileDataSnapshot.Modifiers[id])
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .ToArray()
            })
            .Select(entry => (Id: entry.Id, Display: entry.Text.Length > 0
                ? string.Join(" / ", entry.Text)
                : $"Untranslated implicit ({entry.Id})"))
            .OrderBy(entry => entry.Display, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var current = available.FirstOrDefault(entry => entry.Id == builderSelectedImplicitId);
        ImGui.SetNextItemWidth(520);
        if (ImGui.BeginCombo("Implicit##builder-waystone", current.Display ?? "Select a Waystone implicit"))
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.IsWindowAppearing())
                ImGui.SetKeyboardFocusHere();
            ImGui.InputTextWithHint("##builder-waystone-implicit-filter",
                "Type to filter implicits...", ref builderImplicitSearch, 160);
            foreach (var entry in available.Where(entry =>
                         string.IsNullOrWhiteSpace(builderImplicitSearch) ||
                         entry.Display.Contains(builderImplicitSearch, StringComparison.OrdinalIgnoreCase)))
            {
                var selected = entry.Id == builderSelectedImplicitId;
                if (ImGui.Selectable($"{entry.Display}##waystone-implicit-{entry.Id}", selected))
                {
                    builderSelectedImplicitId = entry.Id;
                    builderImplicitSearch = string.Empty;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.Button("Add implicit##builder-waystone") &&
            !string.IsNullOrWhiteSpace(builderSelectedImplicitId) &&
            !builderSelectedImplicitIds.Contains(builderSelectedImplicitId, StringComparer.Ordinal))
        {
            builderSelectedImplicitIds.Add(builderSelectedImplicitId);
            // Waystone implicit target values start at zero by design.
            builderImplicitTargetValues.TryAdd(builderSelectedImplicitId, 0d);
        }

        if (builderSelectedImplicitIds.Count == 0)
        {
            ImGui.TextUnformatted("No Waystone implicits selected.");
            return;
        }

        foreach (var id in builderSelectedImplicitIds.ToArray())
        {
            var option = available.FirstOrDefault(entry => entry.Id == id);
            ImGui.PushID(id);
            ImGui.TextUnformatted(option.Display ?? id);
            ImGui.SameLine();
            var target = builderImplicitTargetValues.TryGetValue(id, out var value)
                ? (int)Math.Round(value) : 0;
            ImGui.SetNextItemWidth(100);
            if (ImGui.InputInt("Target##waystone-implicit", ref target, 0, 0))
                builderImplicitTargetValues[id] = target;
            ImGui.SameLine();
            if (ImGui.SmallButton("Remove##waystone-implicit"))
            {
                builderSelectedImplicitIds.Remove(id);
                builderImplicitTargetValues.Remove(id);
            }
            ImGui.PopID();
        }
    }


    private void RunSelectedStashSearch(string category)
    {
        stashSearchResults.Clear();
        matchedStashItemColors.Clear();
        stashHighlightRects.Clear();
        nextStashHighlightScanUtc = DateTime.MinValue;
        stashHighlightDiagnostic = "Search running; waiting for UI slot scan.";
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) { stashSearchStatus = "Game memory reader unavailable."; return; }
            var root = GetStashRoot();
            if (root == IntPtr.Zero) { stashSearchStatus = "Open the stash before searching."; return; }
            if (!Settings.CategoryStashSourceKeys.TryGetValue(category, out var selectedSources) ||
                selectedSources == null || selectedSources.Count == 0)
            { stashSearchStatus = $"No stash sources selected for {category}."; return; }

            var profiles = Settings.SearchProfiles
                .Where(profile => profile.IsEnabled &&
                    string.Equals(profile.BuilderCategory, category, StringComparison.Ordinal))
                .ToArray();
            if (profiles.Length == 0)
            { stashSearchStatus = $"No enabled saved profiles for {category}."; return; }

            var scanner = new StashScanDiagnostic(handle);
            var allAddresses = new HashSet<long>();
            var sourceCount = 0;
            if (selectedSources.Contains("uniques:collection", StringComparer.Ordinal))
            {
                var uniqueEntities = scanner.DiscoverUniqueCollectionItemEntities(root, out var uniqueDetail);
                allAddresses.UnionWith(uniqueEntities);
                sourceCount++;
                stashSearchStatus = uniqueDetail;
            }
            foreach (var tabGroup in selectedSources.Where(key => key != "uniques:collection").GroupBy(key =>
            {
                var slash = key.IndexOf('/');
                var mainKey = slash >= 0 ? key[..slash] : key;
                return (Key: mainKey, Index: int.TryParse(mainKey.StartsWith("index:", StringComparison.Ordinal)
                    ? mainKey[6..] : string.Empty, out var index) ? index : -1);
            }))
            {
                if (tabGroup.Key.Index < 0) continue;
                var hasParent = tabGroup.Any(key => string.Equals(key, tabGroup.Key.Key, StringComparison.Ordinal));
                var paths = hasParent ? null : availableStashTree
                    .FirstOrDefault(tab => tab.Index == tabGroup.Key.Index)?.Panels
                    ?.Where(panel => tabGroup.Contains(panel.Key, StringComparer.Ordinal))
                    .Select(panel => panel.StructuralPath)
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (!hasParent && (paths == null || paths.Length == 0)) continue;
                var tabInfo = availableStashTree.FirstOrDefault(tab => tab.Index == tabGroup.Key.Index);
                HashSet<long> found;
                string scanDetail;
                if ((paths == null || paths.Length == 0) && tabInfo != null && tabInfo.InventoryId >= 0)
                {
                    // ServerData is authoritative for tab membership. Keep UI traversal
                    // for panel-specific sources and for tabs not yet correlated.
                    found = scanner.DiscoverServerInventoryItemEntities(
                        Core.States.InGameStateObject.CurrentAreaInstance.Address, tabInfo.InventoryId);
                    scanDetail = $"source=ServerData inventory={tabInfo.InventoryId}; uniqueEntities={found.Count}";
                    if (found.Count == 0)
                        found = scanner.DiscoverTabItemEntities(root, tabGroup.Key.Index, paths, out scanDetail);
                }
                else
                {
                    found = scanner.DiscoverTabItemEntities(root, tabGroup.Key.Index, paths, out scanDetail);
                }
                allAddresses.UnionWith(found);
                stashSearchStatus = $"source={string.Join(" | ", tabGroup)}; {scanDetail}";
                sourceCount++;
            }

            var matched = new Dictionary<long, (string BaseName, List<string> Profiles)>();
            var rejectionCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var evaluated = 0;
            var invalidEntities = 0;
            foreach (var addressValue in allAddresses)
            {
                var address = new IntPtr(addressValue);
                Item? item;
                try
                {
                    item = Activator.CreateInstance(typeof(Item),
                        BindingFlags.Instance | BindingFlags.NonPublic, null,
                        new object[] { address }, null) as Item;
                }
                catch { continue; }
                if (item == null || !item.IsValid)
                {
                    invalidEntities++;
                    continue;
                }
                evaluated++;
                var baseName = item.TryGetComponent<Base>(out var baseComponent)
                    ? (baseComponent.BaseItemName ?? baseComponent.InternalName ?? item.Path)
                    : item.Path;
                foreach (var profile in profiles)
                {
                    if (!MatchesSearchProfile(item, profile, out var rejection, requireActiveTab: false))
                    {
                        rejectionCounts[rejection] = rejectionCounts.TryGetValue(rejection, out var count) ? count + 1 : 1;
                        continue;
                    }
                    if (!matched.TryGetValue(addressValue, out var entry))
                        entry = (baseName, []);
                    entry.Profiles.Add(profile.Name);
                    matched[addressValue] = entry;
                    if (!matchedStashItemColors.TryGetValue(addressValue, out var colors))
                        matchedStashItemColors[addressValue] = colors = [];
                    colors.Add(profile.ColorRgba);
                }
            }

            foreach (var result in matched.Values.OrderBy(x => x.BaseName, StringComparer.OrdinalIgnoreCase))
                stashSearchResults.Add($"{result.BaseName} — {string.Join(", ", result.Profiles.Distinct(StringComparer.Ordinal))}");
            var rejectionSummary = string.Join(" | ", rejectionCounts
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Take(3)
                .Select(pair => $"{pair.Key} x{pair.Value}"));
            stashSearchStatus = $"Found {allAddresses.Count} UI item pointer(s); {evaluated} valid, {invalidEntities} invalid. Scanned {sourceCount} selected source group(s); {matched.Count} match(es) across {profiles.Length} enabled profile(s). " +
                (rejectionSummary.Length > 0 ? $"Top rejections: {rejectionSummary}. " : string.Empty) + stashSearchStatus;
            liveStashSearchCategory = category;
            stashSearchLiveEnabled = true;
            nextAutomaticStashSearchUtc = DateTime.UtcNow.AddSeconds(2);
        }
        catch (Exception ex)
        {
            stashSearchStatus = $"Stash search failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private bool MatchesSearchProfile(Entity itemEntity, ModFinderSearchProfile profile, out string rejectionReason, bool requireActiveTab = true)
    {
        rejectionReason = "Unknown rejection.";
        if (requireActiveTab && !IsProfileTabActive(profile, out rejectionReason))
            return false;
        if (exileDataSnapshot == null)
        {
            rejectionReason = "ExileData is not loaded.";
            return false;
        }
        if (!itemEntity.TryGetComponent<Base>(out var baseComponent))
        {
            rejectionReason = "GameHelper did not expose the item's base.";
            return false;
        }
        if (!itemEntity.TryGetComponent<Mods>(out var mods))
        {
            rejectionReason = "GameHelper did not expose modifier data.";
            return false;
        }
        if (!exileDataSnapshot.Bases.TryGetValue(profile.BuilderBaseId, out var profileBase))
        {
            rejectionReason = $"Saved base ID is missing from ExileData: {profile.BuilderBaseId}";
            return false;
        }

        // Some displayed bases (especially Relics) merge several ExileData
        // records with the same player-facing base name. Accept any variant.
        var runtimeBaseId = baseComponent.InternalName ?? string.Empty;
        var validBases = exileDataSnapshot.Bases.Values
            .Where(candidate => candidate.Name == profileBase.Name &&
                                candidate.ItemClassId == profileBase.ItemClassId);
        if (!validBases.Any(candidate => IsSameBaseId(candidate, runtimeBaseId)))
        {
            rejectionReason = $"Base mismatch (saved: {profileBase.Id}; item: {runtimeBaseId}; displayed base: {baseComponent.BaseItemName}).";
            return false;
        }

        var selectedIds = (profile.BuilderPrefixIds ?? [])
            .Concat(profile.BuilderSuffixIds ?? [])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var areaThresholds = CreateWaystoneAreaThresholds(
            profile.BuilderCategory, profile.BuilderItemRarity, profile.BuilderMonsterRarity,
            profile.BuilderPackSize, profile.BuilderMonsterEffectiveness, profile.BuilderWaystoneDropChance);
        if (selectedIds.Length == 0 && areaThresholds == null)
        {
            rejectionReason = "Saved filter has no modifier or Waystone aggregate targets.";
            return false;
        }

        var runtime = TryReadCompactRuntimeValues(mods);
        var modifierStatValues = BuildModifierStatValues(runtime, mods);
        var observed = new ModFinderObservedItem
        {
            BaseId = baseComponent.InternalName ?? string.Empty,
            ExplicitModifierIds = mods.ExplicitMods.Select(entry => entry.name).ToHashSet(StringComparer.Ordinal),
            ImplicitModifierIds = mods.ImplicitMods.Select(entry => entry.name).ToHashSet(StringComparer.Ordinal),
            ModifierStatValues = modifierStatValues,
            AreaValues = BuildWaystoneAreaValues(mods)
        };

        var profileOptions = ModFinderModifierCatalog.BuildOptions(exileDataSnapshot, profileBase, "All")
            .ToDictionary(option => option.ModifierId, StringComparer.Ordinal);
        var criteria = selectedIds.Select(id =>
        {
            if (profileOptions.TryGetValue(id, out var presenceOption) &&
                !ModFinderModifierCatalog.HasVariableNumericRoll(presenceOption))
                return new ModFinderModifierCriterion(id);

            if (profileOptions.TryGetValue(id, out var familyOption) &&
                familyOption.VariantModifierIds is { Count: > 1 })
            {
                var target = profile.BuilderTargetValues != null &&
                             profile.BuilderTargetValues.TryGetValue(id, out var configured)
                    ? configured
                    : familyOption.StatRanges.FirstOrDefault()?.MinimumRoll ?? 0d;
                var familyThresholds = familyOption.StatRanges
                    .Select(range => range.StatId)
                    .Distinct(StringComparer.Ordinal)
                    .ToDictionary(statId => statId, _ => target, StringComparer.Ordinal);
                return new ModFinderModifierCriterion(id, familyThresholds, familyOption.VariantModifierIds);
            }

            IReadOnlyDictionary<string, double>? thresholds = null;
            if (exileDataSnapshot.Modifiers.TryGetValue(id, out var modifier) &&
                modifier.Raw["stats"] is JsonArray stats)
            {
                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                var rangedStats = stats.OfType<JsonObject>()
                    .Where(stat => TryReadJsonNumber(stat["min"], out _) &&
                                   TryReadJsonNumber(stat["max"], out _))
                    .ToArray();
                var firstRange = rangedStats.FirstOrDefault();
                if (firstRange != null &&
                    TryReadJsonNumber(firstRange["min"], out var firstMin) &&
                    TryReadJsonNumber(firstRange["max"], out var firstMax))
                {
                    var target = profile.BuilderTargetValues != null &&
                                 profile.BuilderTargetValues.TryGetValue(id, out var configured)
                        ? configured
                        : (firstMin + firstMax) / 2d;
                    var normalized = firstMax == firstMin
                        ? 0.5d
                        : Math.Clamp((target - firstMin) / (firstMax - firstMin), 0d, 1d);

                    foreach (var stat in rangedStats)
                    {
                        var statId = stat["id"]?.ToString();
                        if (string.IsNullOrWhiteSpace(statId) ||
                            !TryReadJsonNumber(stat["min"], out var min) ||
                            !TryReadJsonNumber(stat["max"], out var max))
                            continue;
                        values[statId] = min + (max - min) * normalized;
                    }
                }
                if (values.Count > 0)
                    thresholds = values;
            }
            return new ModFinderModifierCriterion(id, thresholds);
        }).ToArray();

        var minimum = criteria.Length == 0 ? 1 : Math.Clamp(profile.BuilderMinimumMatches, 1, criteria.Length);
        var modifiersMatch = ModFinderMatcher.MatchesModifiers(
            observed, criteria, ModFinderMatchMode.AtLeast, minimum, includeImplicit: false);
        var areaMatches = areaThresholds == null ||
            ModFinderMatcher.MatchesAreaThresholds(observed.AreaValues, areaThresholds);
        if (!modifiersMatch)
        {
            rejectionReason = $"Selected modifier criteria failed ({criteria.Length} selected; minimum {minimum}).";
            return false;
        }
        if (!areaMatches)
        {
            var actual = observed.AreaValues;
            var required = areaThresholds!;
            var failures = new List<string>();
            AddAreaFailure("Item rarity", actual.ItemRarity, required.MinimumItemRarity);
            AddAreaFailure("Monster rarity", actual.MonsterRarity, required.MinimumMonsterRarity);
            AddAreaFailure("Pack size", actual.PackSize, required.MinimumPackSize);
            AddAreaFailure("Monster effectiveness", actual.MonsterEffectiveness, required.MinimumMonsterEffectiveness);
            AddAreaFailure("Waystone drop chance", actual.WaystoneDropChance, required.MinimumWaystoneDropChance);
            rejectionReason = string.Join("; ", failures);
            return false;

            void AddAreaFailure(string label, double? value, double? threshold)
            {
                if (threshold.HasValue && (!value.HasValue || value.Value < threshold.Value))
                    failures.Add($"{label}: {(value.HasValue ? value.Value.ToString("0.##") : "unavailable")}/{threshold.Value:0.##}");
            }
        }

        rejectionReason = $"Passed (item rarity {observed.AreaValues.ItemRarity:0.##}, pack size {observed.AreaValues.PackSize:0.##}; saved minimums {profile.BuilderItemRarity}/{profile.BuilderPackSize}).";
        return true;
    }

    private string EvaluateBuilderItem(Entity itemEntity, ExileDataBase selectedBase)
    {
        if (exileDataSnapshot == null ||
            !itemEntity.TryGetComponent<Base>(out var baseComponent) ||
            (!IsSameBaseId(selectedBase, baseComponent.InternalName ?? string.Empty) &&
             !builderSelectedBaseIds.Any(id => string.Equals(
                 id.Replace('\\', '/').TrimEnd('/').Split('/').Last(),
                 baseComponent.InternalName ?? string.Empty, StringComparison.Ordinal))))
            return "No match: captured item is not the selected base.";

        if (!itemEntity.TryGetComponent<Mods>(out var mods))
            return "Unable to evaluate: GameHelper did not expose modifier data for the captured item.";

        var runtime = TryReadCompactRuntimeValues(mods);
        var modifierStatValues = BuildModifierStatValues(runtime, mods);
        var observed = new ModFinderObservedItem
        {
            BaseId = baseComponent.InternalName ?? string.Empty,
            ExplicitModifierIds = mods.ExplicitMods.Select(entry => entry.name).ToHashSet(StringComparer.Ordinal),
            ImplicitModifierIds = mods.ImplicitMods.Select(entry => entry.name).ToHashSet(StringComparer.Ordinal),
            ModifierStatValues = modifierStatValues,
            AreaValues = BuildWaystoneAreaValues(mods)
        };

        var selectedIds = builderSelectedPrefixIds.Concat(builderSelectedSuffixIds).Distinct(StringComparer.Ordinal).ToArray();
        var areaThresholds = CreateWaystoneAreaThresholds(
            builderCategory, builderItemRarity, builderMonsterRarity, builderPackSize,
            builderMonsterEffectiveness, builderWaystoneDropChance);
        if (selectedIds.Length == 0 && areaThresholds == null)
            return "No match: select at least one modifier or set a Waystone implicit target.";
        var selectedOptions = ModFinderModifierCatalog.BuildOptions(exileDataSnapshot, selectedBase, "All")
            .ToDictionary(option => option.ModifierId, StringComparer.Ordinal);
        var criteria = selectedIds.Select(id =>
        {
            if (selectedOptions.TryGetValue(id, out var presenceOption) &&
                !ModFinderModifierCatalog.HasVariableNumericRoll(presenceOption))
                return new ModFinderModifierCriterion(id);

            if (selectedOptions.TryGetValue(id, out var familyOption) &&
                familyOption.VariantModifierIds is { Count: > 1 })
            {
                var target = builderModifierTargetValues.TryGetValue(id, out var configuredTarget)
                    ? configuredTarget
                    : familyOption.StatRanges.FirstOrDefault()?.MinimumRoll ?? 0d;
                var familyThresholds = familyOption.StatRanges
                    .Select(range => range.StatId)
                    .Distinct(StringComparer.Ordinal)
                    .ToDictionary(statId => statId, _ => target, StringComparer.Ordinal);
                return new ModFinderModifierCriterion(id, familyThresholds, familyOption.VariantModifierIds);
            }

            IReadOnlyDictionary<string, double>? thresholds = null;
            if (exileDataSnapshot.Modifiers.TryGetValue(id, out var modifier) &&
                modifier.Raw["stats"] is JsonArray stats)
            {
                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                var rangedStats = stats.OfType<JsonObject>()
                    .Where(stat => TryReadJsonNumber(stat["min"], out _) && TryReadJsonNumber(stat["max"], out _))
                    .ToArray();
                var firstRange = rangedStats.FirstOrDefault();
                var target = builderModifierTargetValues.TryGetValue(id, out var configuredTarget)
                    ? configuredTarget
                    : firstRange != null && TryReadJsonNumber(firstRange["min"], out var defaultMin) &&
                      TryReadJsonNumber(firstRange["max"], out var defaultMax)
                        ? (defaultMin + defaultMax) / 2d
                        : 0d;
                double normalized = 0.5d;
                if (firstRange != null &&
                    TryReadJsonNumber(firstRange["min"], out var firstMin) &&
                    TryReadJsonNumber(firstRange["max"], out var firstMax) &&
                    firstMax != firstMin)
                    normalized = Math.Clamp((target - firstMin) / (firstMax - firstMin), 0d, 1d);

                foreach (var stat in stats.OfType<JsonObject>())
                {
                    var statId = stat["id"]?.ToString();
                    if (string.IsNullOrWhiteSpace(statId)) continue;
                    if (!TryReadJsonNumber(stat["min"], out var min) ||
                        !TryReadJsonNumber(stat["max"], out var max)) continue;
                    values[statId] = min + (max - min) * normalized;
                }
                if (values.Count > 0) thresholds = values;
            }
            return new ModFinderModifierCriterion(id, thresholds);
        }).ToArray();

        var matches = ModFinderMatcher.Matches(
            observed, criteria, ModFinderMatchMode.AtLeast, builderMinimumMatches,
            includeImplicit: false, areaThresholds: areaThresholds);
        var criterionDetails = criteria.Select(criterion =>
        {
            var candidateIds = new[] { criterion.ModifierId }
                .Concat(criterion.AlternativeModifierIds ?? [])
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var presentId = candidateIds.FirstOrDefault(id => observed.ExplicitModifierIds.Contains(id));
            var satisfied = presentId != null &&
                (criterion.MinimumValues == null || criterion.MinimumValues.Count == 0 ||
                 observed.ModifierStatValues.TryGetValue(presentId, out var actualValues) &&
                 criterion.MinimumValues.All(target =>
                     actualValues.TryGetValue(target.Key, out var actual) && actual >= target.Value));
            var label = selectedOptions.TryGetValue(criterion.ModifierId, out var option)
                ? option.DisplayText : criterion.ModifierId;
            return $"{(satisfied ? "✓" : "✗")} {label}";
        });
        var actualArea = observed.AreaValues;
        var areaDetails = areaThresholds == null ? Array.Empty<string>() : new[]
        {
            areaThresholds.MinimumItemRarity.HasValue ? $"Item rarity {actualArea.ItemRarity ?? 0:0.##}/{areaThresholds.MinimumItemRarity:0.##}" : null,
            areaThresholds.MinimumMonsterRarity.HasValue ? $"Monster rarity {actualArea.MonsterRarity ?? 0:0.##}/{areaThresholds.MinimumMonsterRarity:0.##}" : null,
            areaThresholds.MinimumPackSize.HasValue ? $"Pack size {actualArea.PackSize ?? 0:0.##}/{areaThresholds.MinimumPackSize:0.##}" : null,
            areaThresholds.MinimumMonsterEffectiveness.HasValue ? $"Monster effectiveness {actualArea.MonsterEffectiveness ?? 0:0.##}/{areaThresholds.MinimumMonsterEffectiveness:0.##}" : null,
            areaThresholds.MinimumWaystoneDropChance.HasValue ? $"Waystone drop chance {actualArea.WaystoneDropChance ?? 0:0.##}/{areaThresholds.MinimumWaystoneDropChance:0.##}" : null
        }.Where(line => line != null).Cast<string>();
        var details = string.Join("\n", criterionDetails.Concat(areaDetails));
        return matches
            ? $"MATCH: selected criteria satisfied by {baseComponent.BaseItemName}.\n{details}"
            : $"NO MATCH: selected criteria are not satisfied by {baseComponent.BaseItemName}.\n{details}";
    }

    private static ModFinderAreaThresholds? CreateWaystoneAreaThresholds(
        string? category, int itemRarity, int monsterRarity, int packSize, int monsterEffectiveness, int waystoneDropChance)
    {
        if (!string.Equals(category, "Waystones", StringComparison.OrdinalIgnoreCase) ||
            itemRarity <= 0 && monsterRarity <= 0 && packSize <= 0 && monsterEffectiveness <= 0 && waystoneDropChance <= 0)
            return null;

        return new ModFinderAreaThresholds
        {
            MinimumItemRarity = itemRarity > 0 ? itemRarity : null,
            MinimumMonsterRarity = monsterRarity > 0 ? monsterRarity : null,
            MinimumPackSize = packSize > 0 ? packSize : null,
            MinimumMonsterEffectiveness = monsterEffectiveness > 0 ? monsterEffectiveness : null,
            MinimumWaystoneDropChance = waystoneDropChance > 0 ? waystoneDropChance : null
        };
    }

    private ModFinderAreaValues BuildWaystoneAreaValues(Mods modsComponent)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        try
        {
            if (handle == null)
                InitializeReader();
            if (handle == null)
                return new ModFinderAreaValues();

            var data = ReadMemory<ModsOffsets>(modsComponent.Address);
            AccumulateGroup(data.Details0.Mods.ExplicitMods, modsComponent.ExplicitMods);
            AccumulateGroup(data.Details0.Mods.ImplicitMods, modsComponent.ImplicitMods);
        }
        catch
        {
            // Do not fall back to a modifier-ID dictionary: duplicate instances
            // would be collapsed and recreate the original false-negative bug.
            return new ModFinderAreaValues();
        }

        return new ModFinderAreaValues
        {
            ItemRarity = totals.GetValueOrDefault("map_item_drop_rarity_+%_final_from_map"),
            MonsterRarity = totals.GetValueOrDefault("map_number_of_magic_and_rare_packs_+%_final_and_rare_monster_modifiers_chance_+%_final_from_map"),
            PackSize = totals.GetValueOrDefault("map_pack_size_+%_final_from_map"),
            MonsterEffectiveness = totals.GetValueOrDefault("map_monster_potency_+%_final_from_map"),
            WaystoneDropChance = totals.GetValueOrDefault("map_map_item_drop_chance_+%_final_from_map")
        };

        void AccumulateGroup(
            StdVector vector,
            List<(string name, (float value0, float value1) values)> displayedMods)
        {
            const int maxMods = 128;
            const int maxValuesPerMod = 16;
            var elementSize = System.Runtime.InteropServices.Marshal.SizeOf<ModArrayStruct>();
            var count = vector.TotalElements(elementSize);
            if (count <= 0 || count > maxMods)
                return;

            var allRawMods = ReadVector<ModArrayStruct>(vector);
            if (allRawMods.Length != count)
                return;
            var rawMods = allRawMods.Where(mod => mod.ModsPtr != IntPtr.Zero).ToArray();
            if (rawMods.Length != displayedMods.Count)
                return;

            for (var index = 0; index < rawMods.Length; index++)
            {
                var modName = displayedMods[index].name;
                if (exileDataSnapshot == null ||
                    !exileDataSnapshot.Modifiers.TryGetValue(modName, out var modifier) ||
                    modifier.Raw["stats"] is not JsonArray stats)
                    continue;

                var valueCount = rawMods[index].Values.TotalElements(sizeof(int));
                if (valueCount < 0 || valueCount > maxValuesPerMod ||
                    valueCount != stats.Count)
                    continue;

                var values = valueCount == 0 ? Array.Empty<int>() : ReadVector<int>(rawMods[index].Values);
                if (values.Length != stats.Count)
                    continue;

                // Pair by list position, not modifier ID: repeated instances of
                // the same modifier each contribute their own runtime values.
                AccumulateWaystoneAreaBonuses(modifier, values, totals);
            }
        }
    }

    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> BuildModifierStatValues(
        CompactRuntimeValues runtime,
        Mods modsComponent)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        Add(runtime.Explicit);
        Add(runtime.Implicit);
        AddPublicFallback(modsComponent.ExplicitMods);
        AddPublicFallback(modsComponent.ImplicitMods);
        return result;

        void AddPublicFallback(List<(string name, (float value0, float value1) values)> displayedMods)
        {
            foreach (var (name, publicValues) in displayedMods)
            {
                if (!exileDataSnapshot!.Modifiers.TryGetValue(name, out var modifier) ||
                    modifier.Raw["stats"] is not JsonArray statArray)
                    continue;

                var meaningfulStats = statArray.OfType<JsonObject>()
                    .Where(stat => !string.Equals(stat["id"]?.ToString(),
                        "dummy_stat_display_nothing", StringComparison.Ordinal))
                    .ToArray();
                if (meaningfulStats.Length < 1 || meaningfulStats.Length > 2)
                    continue;

                var fallbackValues = new[] { publicValues.value0, publicValues.value1 };
                var mapped = result.TryGetValue(name, out var existing)
                    ? existing.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
                    : new Dictionary<string, double>(StringComparer.Ordinal);
                for (var index = 0; index < meaningfulStats.Length; index++)
                {
                    if (meaningfulStats[index]["id"] is not JsonValue idNode ||
                        !idNode.TryGetValue<string>(out var statId))
                        continue;
                    var canonicalId = statId
                        .Replace("_+_", "_+%_", StringComparison.Ordinal)
                        .Replace("_-_", "_-%_", StringComparison.Ordinal);
                    var value = fallbackValues[index];
                    if (WaystoneAreaBonusLabels.ContainsKey(canonicalId) &&
                        !mapped.ContainsKey(statId) && float.IsFinite(value))
                        mapped[statId] = value;
                }

                if (mapped.Count > 0)
                    result[name] = mapped;
            }
        }

        void Add(Dictionary<string, int[]> group)
        {
            foreach (var entry in group)
            {
                if (!exileDataSnapshot!.Modifiers.TryGetValue(entry.Key, out var modifier) ||
                    modifier.Raw["stats"] is not JsonArray stats ||
                    stats.Count != entry.Value.Length)
                    continue;

                // Runtime Values preserves the complete ExileData stat order,
                // including dummy display slots. Never filter stats before
                // mapping: doing so shifts later values onto the wrong stat IDs.
                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                var valid = true;
                for (var index = 0; index < stats.Count; index++)
                {
                    if (stats[index] is not JsonObject stat ||
                        stat["id"] is not JsonValue idNode ||
                        !idNode.TryGetValue<string>(out var statId) ||
                        string.IsNullOrWhiteSpace(statId) ||
                        values.ContainsKey(statId))
                    {
                        valid = false;
                        break;
                    }

                    values[statId] = entry.Value[index];
                }

                if (valid)
                    result[entry.Key] = values;
            }
        }
    }

    private static bool TryReadJsonNumber(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value) return false;
        if (value.TryGetValue<double>(out number)) return true;
        if (value.TryGetValue<int>(out var integer)) { number = integer; return true; }
        if (value.TryGetValue<long>(out var longValue)) { number = longValue; return true; }
        return false;
    }

    private void DrawDataManagementPanel()
    {
        ImGui.TextUnformatted("ExileData");
        ImGui.TextWrapped(exileDataStatus);

        if (exileDataImportTask is { IsCompleted: false })
        {
            if (ImGui.Button("Cancel import"))
                exileDataCancellation?.Cancel();
        }
        else if (ImGui.Button("Import / update ExileData"))
        {
            StartLatestOrUpdateDataLoad();
        }

        if (exileDataSnapshot != null)
        {
            ImGui.Separator();
            ImGui.Text($"Dataset version: {exileDataSnapshot.GameVersion}");
            ImGui.Text($"Imported: {exileDataSnapshot.ImportedAt.LocalDateTime:g}");
            ImGui.Text($"Bases: {exileDataSnapshot.Bases.Count:N0}");
            ImGui.Text($"Modifiers: {exileDataSnapshot.Modifiers.Count:N0}");
            ImGui.Text($"Modifier pools: {exileDataSnapshot.ModifierPools.Count:N0}");
            ImGui.Text($"Stat translations: {exileDataSnapshot.StatTranslations.Count:N0}");

            if (ImGui.CollapsingHeader("Tablet coverage diagnostics"))
            {
                var tabletBases = exileDataSnapshot.Bases.Values
                    .Where(IsTabletBase)
                    .OrderBy(itemBase => itemBase.ItemClassName, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var tabletPoolReferences = tabletBases.Sum(itemBase => itemBase.ModifierPools.Count);
                var tabletImplicitReferences = tabletBases.Sum(itemBase => itemBase.ImplicitModifierIds.Count);
                var tabletBasesWithPools = tabletBases.Count(itemBase => itemBase.ModifierPools.Count > 0);
                var tabletBasesWithImplicits = tabletBases.Count(itemBase => itemBase.ImplicitModifierIds.Count > 0);
                var unresolvedTabletPools = tabletBases.Sum(itemBase =>
                    itemBase.ModifierPools.Count(pool => !exileDataSnapshot.Modifiers.ContainsKey(pool.ModifierId)));
                var unresolvedTabletImplicits = tabletBases.Sum(itemBase =>
                    itemBase.ImplicitModifierIds.Count(id => !exileDataSnapshot.Modifiers.ContainsKey(id)));
                var uniqueTabletModifierIds = tabletBases
                    .SelectMany(itemBase => itemBase.ModifierPools)
                    .Select(pool => pool.ModifierId)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
                var domainlessTabletPools = tabletBases.Sum(itemBase => itemBase.ModifierPools.Count(pool =>
                    exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier) &&
                    string.IsNullOrWhiteSpace(modifier.Domain)));
                var duplicateTabletPoolReferences = tabletBases.Sum(itemBase => itemBase.ModifierPools
                    .GroupBy(pool => (pool.ModifierId, pool.RequiredLevel, pool.GroupPath))
                    .Sum(group => Math.Max(0, group.Count() - 1)));

                ImGui.Text($"Tablet bases discovered: {tabletBases.Length:N0}");
                ImGui.Text($"Bases with explicit pools: {tabletBasesWithPools:N0}");
                ImGui.Text($"Explicit pool references: {tabletPoolReferences:N0} (unresolved: {unresolvedTabletPools:N0})");
                ImGui.Text($"Unique explicit modifier IDs: {uniqueTabletModifierIds:N0}");
                ImGui.Text($"Domainless explicit pool references: {domainlessTabletPools:N0}");
                ImGui.Text($"Exact duplicate pool references: {duplicateTabletPoolReferences:N0}");
                ImGui.Text($"Bases with implicits: {tabletBasesWithImplicits:N0}");
                ImGui.Text($"Implicit references: {tabletImplicitReferences:N0} (unresolved: {unresolvedTabletImplicits:N0})");

                foreach (var group in tabletBases.GroupBy(itemBase => itemBase.ItemClassName)
                             .OrderBy(group => group.Key, NaturalStringComparer.OrdinalIgnoreCase))
                {
                    ImGui.Text($"{group.Key}: {group.Count():N0} bases");
                    foreach (var itemBase in group)
                    {
                        var poolStatus = itemBase.PoolTagKeyFound ? "pool mapped" :
                            itemBase.PoolClassKeyFound ? "tag pool missing" : "class pool missing";
                        var uniqueModifiers = itemBase.ModifierPools.Select(pool => pool.ModifierId)
                            .Distinct(StringComparer.Ordinal).Count();
                        var domainless = itemBase.ModifierPools.Count(pool =>
                            exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier) &&
                            string.IsNullOrWhiteSpace(modifier.Domain));
                        var unresolved = itemBase.ModifierPools.Count(pool =>
                            !exileDataSnapshot.Modifiers.ContainsKey(pool.ModifierId));
                        ImGui.BulletText($"{itemBase.Name} | {poolStatus} | {itemBase.ModifierPools.Count:N0} pool refs / {uniqueModifiers:N0} mods | {domainless:N0} domainless | {unresolved:N0} unresolved | {itemBase.ImplicitModifierIds.Count:N0} implicit");
                    }
                }
            }
        }
    }

    private static bool IsTabletBase(ExileDataBase itemBase)
    {
        if (itemBase.ItemClassId.Contains("tablet", StringComparison.OrdinalIgnoreCase) ||
            itemBase.ItemClassName.Contains("tablet", StringComparison.OrdinalIgnoreCase) ||
            itemBase.Id.Contains("/Tablets/", StringComparison.OrdinalIgnoreCase))
            return true;

        return itemBase.Tags.Any(tag => tag.Contains("tablet", StringComparison.OrdinalIgnoreCase));
    }

    private static void TextWrappedLiteral(string text) =>
        ImGui.TextWrapped(text.Replace("%", "%%", StringComparison.Ordinal));


    private string SettingPathname => Path.Combine(DllDirectory, "config", "settings.json");

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingPathname))
                return;

            var loaded = System.Text.Json.JsonSerializer.Deserialize<ModFinderSettings>(
                File.ReadAllText(SettingPathname));
            if (loaded != null)
                Settings = loaded;
            Settings.SearchProfiles ??= [];
            Settings.SearchProfiles = Settings.SearchProfiles
                .Where(profile => profile != null && !string.IsNullOrWhiteSpace(profile.Name))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Text.Json.JsonException or NotSupportedException)
        {
            exileDataStatus = $"Settings could not be loaded: {ex.Message}";
        }
    }

    public override void SaveSettings()
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingPathname);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(SettingPathname, System.Text.Json.JsonSerializer.Serialize(
                Settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Text.Json.JsonException or NotSupportedException)
        {
            exileDataStatus = $"Settings could not be saved: {ex.Message}";
        }
    }

    private void SaveBuilderCategoryState(string category)
    {
        builderCategoryStates[category] = new BuilderCategoryEditorState
        {
            FilterName = searchProfileName,
            FilterColor = builderFilterColor,
            SelectedFilterIndex = selectedSearchProfileIndex,
            BaseId = builderBaseId,
            PrefixIds = builderSelectedPrefixIds.ToList(),
            SuffixIds = builderSelectedSuffixIds.ToList(),
            ModifierTargets = new Dictionary<string, double>(builderModifierTargetValues, StringComparer.Ordinal),
            MinimumMatches = builderMinimumMatches,
            ItemRarity = builderItemRarity,
            MonsterRarity = builderMonsterRarity,
            PackSize = builderPackSize,
            MonsterEffectiveness = builderMonsterEffectiveness,
            WaystoneDropChance = builderWaystoneDropChance
        };
    }

    private void RestoreBuilderCategoryState(string category)
    {
        if (!builderCategoryStates.TryGetValue(category, out var state))
        {
            searchProfileName = "New filter";
            builderFilterColor = new Vector4(0.27f, 0.55f, 0.95f, 1f);
            selectedSearchProfileIndex = -1;
            builderBaseId = string.Empty;
            builderSelectedPrefixIds.Clear();
            builderSelectedSuffixIds.Clear();
            builderModifierTargetValues.Clear();
            builderMinimumMatches = 1;
            builderItemRarity = builderMonsterRarity = builderPackSize = builderMonsterEffectiveness = builderWaystoneDropChance = 0;
            return;
        }

        searchProfileName = state.FilterName;
        builderFilterColor = state.FilterColor;
        selectedSearchProfileIndex = state.SelectedFilterIndex;
        builderBaseId = state.BaseId;
        builderSelectedPrefixIds.Clear();
        builderSelectedPrefixIds.AddRange(state.PrefixIds);
        builderSelectedSuffixIds.Clear();
        builderSelectedSuffixIds.AddRange(state.SuffixIds);
        builderModifierTargetValues.Clear();
        foreach (var pair in state.ModifierTargets)
            builderModifierTargetValues[pair.Key] = pair.Value;
        builderMinimumMatches = state.MinimumMatches;
        builderItemRarity = state.ItemRarity;
        builderMonsterRarity = state.MonsterRarity;
        builderPackSize = state.PackSize;
        builderMonsterEffectiveness = state.MonsterEffectiveness;
        builderWaystoneDropChance = state.WaystoneDropChance;
    }

    private ModFinderSearchProfile CaptureSearchProfile(string name) => new()
    {
        Name = name.Trim(),
        IsEnabled = Settings.SearchProfiles.FirstOrDefault(profile =>
            string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase))?.IsEnabled ?? false,
        ColorRgba = PackFilterColor(builderFilterColor),
        ItemClassName = selectedItemClassName,
        BaseId = selectedBaseId,
        ExplicitText = explicitModifierSearchText,
        ExplicitStatIds = explicitStatIdSearchText,
        ExplicitGroups = explicitGroupSearchText,
        ExplicitMatchAllStatIds = requireAllStatIds,
        ExplicitGeneration = explicitGenerationFilter,
        ExplicitDomain = explicitDomainFilter,
        IncludeDomainlessExplicitModifiers = includeDomainlessExplicitModifiers,
        ExplicitMinimumLevel = explicitMinimumRequiredLevel,
        ExplicitMaximumLevel = explicitMaximumRequiredLevel,
        ImplicitText = implicitModifierSearchText,
        ImplicitStatIds = implicitStatIdSearchText,
        ImplicitGroups = implicitGroupSearchText,
        ImplicitMatchAllStatIds = implicitRequireAllStatIds,
        ImplicitGeneration = implicitGenerationFilter,
        ImplicitDomain = implicitDomainFilter,
        CombinationCriteria = combinationCriteriaText,
        CombinationIncludeExplicit = combinationIncludeExplicit,
        CombinationIncludeImplicit = combinationIncludeImplicit,
        CrossBaseGroup = crossBaseGroupSearchText,
        CrossBaseGeneration = crossBaseGenerationFilter,
        CrossBaseDomain = crossBaseDomainFilter,
        CrossBaseIncludeDomainless = crossBaseIncludeDomainless,
        BuilderCategory = builderCategory,
        BuilderBaseId = builderBaseId,
        BuilderPrefixIds = builderSelectedPrefixIds.ToList(),
        BuilderSuffixIds = builderSelectedSuffixIds.ToList(),
        BuilderTargetValues = new Dictionary<string, double>(builderModifierTargetValues, StringComparer.Ordinal),
        BuilderMatchMode = "At least N modifiers",
        BuilderMinimumMatches = builderMinimumMatches,
        BuilderItemRarity = builderItemRarity,
        BuilderMonsterRarity = builderMonsterRarity,
        BuilderPackSize = builderPackSize,
        BuilderMonsterEffectiveness = builderMonsterEffectiveness,
        BuilderWaystoneDropChance = builderWaystoneDropChance
    };

    private void ApplySearchProfile(ModFinderSearchProfile profile)
    {
        selectedItemClassName = profile.ItemClassName ?? string.Empty;
        selectedBaseId = profile.BaseId ?? string.Empty;
        explicitModifierSearchText = profile.ExplicitText ?? string.Empty;
        explicitStatIdSearchText = profile.ExplicitStatIds ?? string.Empty;
        explicitGroupSearchText = profile.ExplicitGroups ?? string.Empty;
        requireAllStatIds = profile.ExplicitMatchAllStatIds;
        explicitGenerationFilter = profile.ExplicitGeneration ?? "All";
        explicitDomainFilter = profile.ExplicitDomain ?? "All";
        includeDomainlessExplicitModifiers = profile.IncludeDomainlessExplicitModifiers;
        explicitMinimumRequiredLevel = Math.Clamp(profile.ExplicitMinimumLevel, 0, 100);
        explicitMaximumRequiredLevel = Math.Clamp(profile.ExplicitMaximumLevel, 0, 100);
        implicitModifierSearchText = profile.ImplicitText ?? string.Empty;
        implicitStatIdSearchText = profile.ImplicitStatIds ?? string.Empty;
        implicitGroupSearchText = profile.ImplicitGroups ?? string.Empty;
        implicitRequireAllStatIds = profile.ImplicitMatchAllStatIds;
        implicitGenerationFilter = profile.ImplicitGeneration ?? "All";
        implicitDomainFilter = profile.ImplicitDomain ?? "All";
        combinationCriteriaText = profile.CombinationCriteria ?? string.Empty;
        combinationIncludeExplicit = profile.CombinationIncludeExplicit;
        combinationIncludeImplicit = profile.CombinationIncludeImplicit;
        crossBaseGroupSearchText = profile.CrossBaseGroup ?? string.Empty;
        crossBaseGenerationFilter = profile.CrossBaseGeneration ?? "All";
        crossBaseDomainFilter = profile.CrossBaseDomain ?? "All";
        crossBaseIncludeDomainless = profile.CrossBaseIncludeDomainless;
        builderCategory = profile.BuilderCategory ?? "Waystones";
        builderFilterColor = UnpackFilterColor(profile.ColorRgba);
        builderBaseId = profile.BuilderBaseId ?? string.Empty;
        builderSelectedPrefixIds.Clear();
        builderSelectedPrefixIds.AddRange(profile.BuilderPrefixIds ?? []);
        builderSelectedSuffixIds.Clear();
        builderSelectedSuffixIds.AddRange(profile.BuilderSuffixIds ?? []);
        builderModifierTargetValues.Clear();
        if (profile.BuilderTargetValues != null)
            foreach (var pair in profile.BuilderTargetValues)
                builderModifierTargetValues[pair.Key] = Math.Clamp(pair.Value, 0, 100);
        builderMatchMode = "At least N modifiers";
        builderMinimumMatches = Math.Max(1, profile.BuilderMinimumMatches);
        builderItemRarity = Math.Clamp(profile.BuilderItemRarity, 0, 300);
        builderMonsterRarity = Math.Clamp(profile.BuilderMonsterRarity, 0, 300);
        builderPackSize = Math.Clamp(profile.BuilderPackSize, 0, 300);
        builderMonsterEffectiveness = Math.Clamp(profile.BuilderMonsterEffectiveness, 0, 300);
        builderWaystoneDropChance = Math.Clamp(profile.BuilderWaystoneDropChance, 0, 300);
        combinationSearchHasRun = false;
        combinationSearchResults.Clear();
        explicitModifierPage = 0;
        implicitModifierPage = 0;
    }

    private static Vector4 UnpackFilterColor(uint packed) => new(
        (packed & 0xFF) / 255f,
        ((packed >> 8) & 0xFF) / 255f,
        ((packed >> 16) & 0xFF) / 255f,
        ((packed >> 24) & 0xFF) / 255f);

    private static uint PackFilterColor(Vector4 color)
    {
        static uint Byte(float value) => (uint)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
        return Byte(color.X) | (Byte(color.Y) << 8) | (Byte(color.Z) << 16) | (Byte(color.W) << 24);
    }

    private void DrawSearchFilters(string category)
    {
        ImGui.Separator();
        ImGui.TextUnformatted($"{category} filters");
        ImGui.TextWrapped("Filters are saved per category. Enable any combination; an item matching at least one enabled filter qualifies.");

        var categoryFilters = Settings.SearchProfiles
            .Select((filter, index) => (Filter: filter, Index: index))
            .Where(entry => string.Equals(entry.Filter.BuilderCategory, category, StringComparison.Ordinal))
            .ToArray();

        if (categoryFilters.Length == 0)
            ImGui.TextDisabled("No filters saved for this category yet.");

        foreach (var entry in categoryFilters)
        {
            var filter = entry.Filter;
            ImGui.PushID($"filter-row-{entry.Index}");
            var enabled = filter.IsEnabled;
            if (ImGui.Checkbox("##enabled", ref enabled))
            {
                filter.IsEnabled = enabled;
                SaveSettings();
            }
            ImGui.SameLine();
            ImGui.ColorButton("##filter-color",
                UnpackFilterColor(filter.ColorRgba),
                ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop,
                new Vector2(22, 18));
            ImGui.SameLine();
            ImGui.TextUnformatted(filter.Name);
            ImGui.SameLine();
            if (ImGui.SmallButton("Edit"))
            {
                selectedSearchProfileIndex = entry.Index;
                searchProfileName = filter.Name;
                ApplySearchProfile(filter);
                SaveBuilderCategoryState(category);
            }
            ImGui.PopID();
        }

        ImGui.Separator();
        ImGui.SetNextItemWidth(240);
        ImGui.InputText("Filter name", ref searchProfileName, 100);
        ImGui.SameLine();
        ImGui.ColorEdit4("Highlight color", ref builderFilterColor,
            ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha);

        if (ImGui.Button("Save filter"))
        {
            var name = searchProfileName.Trim();
            if (name.Length > 0)
            {
                // The name is the key within this category. Saving an existing
                // name replaces that filter; a different name creates another,
                // regardless of which filter was last loaded into the editor.
                var existingIndex = Settings.SearchProfiles.FindIndex(filter =>
                    string.Equals(filter.BuilderCategory, category, StringComparison.Ordinal) &&
                    string.Equals(filter.Name, name, StringComparison.OrdinalIgnoreCase));

                var filter = CaptureSearchProfile(name);
                filter.BuilderCategory = category;
                filter.IsEnabled = existingIndex >= 0 &&
                    Settings.SearchProfiles[existingIndex].IsEnabled;

                if (existingIndex >= 0)
                {
                    Settings.SearchProfiles[existingIndex] = filter;
                    selectedSearchProfileIndex = existingIndex;
                }
                else
                {
                    Settings.SearchProfiles.Add(filter);
                    selectedSearchProfileIndex = Settings.SearchProfiles.Count - 1;
                }

                SaveSettings();
                SaveBuilderCategoryState(category);
            }
        }

        var canDeleteSelected =
            selectedSearchProfileIndex >= 0 &&
            selectedSearchProfileIndex < Settings.SearchProfiles.Count &&
            string.Equals(Settings.SearchProfiles[selectedSearchProfileIndex].BuilderCategory, category, StringComparison.Ordinal);

        ImGui.SameLine();
        ImGui.BeginDisabled(!canDeleteSelected);
        if (ImGui.Button("Delete filter"))
        {
            Settings.SearchProfiles.RemoveAt(selectedSearchProfileIndex);
            selectedSearchProfileIndex = -1;
            searchProfileName = "New filter";
            SaveSettings();
            SaveBuilderCategoryState(category);
        }
        ImGui.EndDisabled();
    }

    private void DrawModBrowser()
    {
        if (exileDataSnapshot == null)
            return;

        ImGui.Separator();
        ImGui.TextUnformatted("Mod Finder — Item and modifier browser");
        ImGui.TextWrapped("Choose an item category and base. Explicit modifier pools and base implicits are displayed separately.");

        var categories = exileDataSnapshot.Bases.Values
            .GroupBy(itemBase => itemBase.ItemClassName)
            .OrderBy(group => group.Key, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

        if (categories.Count == 0)
        {
            ImGui.TextUnformatted("No item bases are available in the imported dataset.");
            return;
        }

        if (string.IsNullOrEmpty(selectedItemClassName) ||
            categories.All(group => !string.Equals(group.Key, selectedItemClassName, StringComparison.Ordinal)))
        {
            selectedItemClassName = categories
                .FirstOrDefault(group => group.Any(itemBase =>
                    itemBase.ModifierPools.Count > 0 || itemBase.ImplicitModifierIds.Count > 0))
                ?.Key ?? categories[0].Key;
            selectedBaseId = string.Empty;
        }

        var selectedCategory = categories.First(group =>
            string.Equals(group.Key, selectedItemClassName, StringComparison.Ordinal));

        ImGui.SetNextItemWidth(360);
        if (ImGui.BeginCombo("Item category", selectedItemClassName))
        {
            foreach (var category in categories)
            {
                var count = category.Count();
                var label = $"{category.Key} ({count:N0})";
                var isSelected = string.Equals(category.Key, selectedItemClassName, StringComparison.Ordinal);
                if (ImGui.Selectable(label, isSelected))
                {
                    selectedItemClassName = category.Key;
                    selectedBaseId = string.Empty;
                    selectedCategory = category;
                }

                if (isSelected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Find base", ref baseSearchText, 160);

        var matchingBases = selectedCategory
            .Where(itemBase => string.IsNullOrWhiteSpace(baseSearchText) ||
                itemBase.Name.Contains(baseSearchText, StringComparison.OrdinalIgnoreCase) ||
                itemBase.Id.Contains(baseSearchText, StringComparison.OrdinalIgnoreCase))
            .OrderBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase)
            .ThenBy(itemBase => itemBase.Id, StringComparer.Ordinal)
            .ToList();

        var selectedBase = matchingBases.FirstOrDefault(itemBase =>
            string.Equals(itemBase.Id, selectedBaseId, StringComparison.Ordinal));

        if (selectedBase == null && matchingBases.Count > 0)
        {
            selectedBase = matchingBases[0];
            selectedBaseId = selectedBase.Id;
        }

        var basePreview = selectedBase?.Name ?? (matchingBases.Count == 0 ? "No matching bases" : "Select a base");
        ImGui.SetNextItemWidth(520);
        if (matchingBases.Count > 0 && ImGui.BeginCombo("Base item", basePreview))
        {
            foreach (var itemBase in matchingBases)
            {
                var isSelected = string.Equals(itemBase.Id, selectedBaseId, StringComparison.Ordinal);
                var label = $"{itemBase.Name}##{itemBase.Id}";
                if (ImGui.Selectable(label, isSelected))
                {
                    selectedBaseId = itemBase.Id;
                    selectedBase = itemBase;
                }

                if (isSelected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        if (selectedBase == null)
        {
            ImGui.TextUnformatted("No bases match this search.");
            return;
        }

        ImGui.TextWrapped($"Base ID: {selectedBase.Id} | Item class: {selectedBase.ItemClassId}");
        ImGui.TextWrapped($"Tags: {string.Join(", ", selectedBase.Tags)}");

        if (ImGui.CollapsingHeader("Find bases matching a combination of modifiers"))
        {
            ImGui.TextWrapped("Enter one requirement per line (up to 12). A line containing semicolon-separated stat IDs requires all those IDs on one modifier; any other line searches modifier text, name, and ID. Each requirement must be satisfied by a different modifier definition. Results show the assigned modifier for each requirement. This checks database availability, not roll weights, affix-slot limits, or mutual-exclusion rules.");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextMultiline("Modifier requirements##combination", ref combinationCriteriaText, 4000, new Vector2(0, 100));
            ImGui.Checkbox("Include explicit modifier pools##combination", ref combinationIncludeExplicit);
            ImGui.SameLine();
            ImGui.Checkbox("Include base implicits##combination", ref combinationIncludeImplicit);

            if (ImGui.Button("Evaluate all bases##combination"))
            {
                var allCriteria = combinationCriteriaText
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .ToArray();
                var criteria = allCriteria.Take(12).ToArray();

                combinationSearchResults = [];
                combinationSearchMatchCount = 0;
                combinationSearchCandidateCount = criteria.Length;
                combinationSearchHasRun = true;

                if (allCriteria.Length > 12)
                    combinationSearchResults.Add("Only the first 12 requirements were evaluated.");

                if (criteria.Length > 0 && (combinationIncludeExplicit || combinationIncludeImplicit))
                {
                    bool MatchesCriterion(ExileDataModifier modifier, string criterion)
                    {
                        return criterion.Contains(';')
                            ? ModifierMatchesStatIds(modifier, criterion, true)
                            : ModifierMatches(exileDataSnapshot, modifier, criterion);
                    }

                    ExileDataModifier[]? FindDistinctAssignment(
                        IReadOnlyList<ExileDataModifier> modifiers,
                        IReadOnlyList<string> requirements)
                    {
                        var candidatesByRequirement = requirements
                            .Select(requirement => modifiers
                                .Where(modifier => MatchesCriterion(modifier, requirement))
                                .DistinctBy(modifier => modifier.Id, StringComparer.Ordinal)
                                .ToArray())
                            .ToArray();

                        if (candidatesByRequirement.Any(candidates => candidates.Length == 0))
                            return null;

                        var order = Enumerable.Range(0, requirements.Count)
                            .OrderBy(index => candidatesByRequirement[index].Length)
                            .ToArray();
                        var used = new HashSet<string>(StringComparer.Ordinal);
                        var assignment = new ExileDataModifier[requirements.Count];

                        bool Assign(int depth)
                        {
                            if (depth == order.Length)
                                return true;

                            var requirementIndex = order[depth];
                            foreach (var modifier in candidatesByRequirement[requirementIndex])
                            {
                                if (!used.Add(modifier.Id))
                                    continue;

                                assignment[requirementIndex] = modifier;
                                if (Assign(depth + 1))
                                    return true;

                                assignment[requirementIndex] = null!;
                                used.Remove(modifier.Id);
                            }
                            return false;
                        }

                        return Assign(0) ? assignment : null;
                    }

                    foreach (var candidateBase in exileDataSnapshot.Bases.Values
                                 .OrderBy(itemBase => itemBase.ItemClassName, NaturalStringComparer.OrdinalIgnoreCase)
                                 .ThenBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase))
                    {
                        var explicitIds = combinationIncludeExplicit
                            ? candidateBase.ModifierPools.Select(pool => pool.ModifierId).ToHashSet(StringComparer.Ordinal)
                            : new HashSet<string>(StringComparer.Ordinal);
                        var implicitIds = combinationIncludeImplicit
                            ? candidateBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal)
                            : new HashSet<string>(StringComparer.Ordinal);
                        var modifierIds = explicitIds.Concat(implicitIds).ToHashSet(StringComparer.Ordinal);

                        var availableModifiers = modifierIds
                            .Where(id => exileDataSnapshot.Modifiers.ContainsKey(id))
                            .Select(id => exileDataSnapshot.Modifiers[id])
                            .ToArray();

                        var assignment = FindDistinctAssignment(availableModifiers, criteria);
                        if (assignment == null)
                            continue;

                        combinationSearchMatchCount++;
                        combinationSearchResults.Add(
                            $"{candidateBase.ItemClassName} | {candidateBase.Name} | {candidateBase.Id} | " +
                            $"explicit pools: {candidateBase.ModifierPools.Count:N0} | implicits: {candidateBase.ImplicitModifierIds.Count:N0}");

                        for (var index = 0; index < assignment.Length; index++)
                        {
                            var modifier = assignment[index];
                            var source = explicitIds.Contains(modifier.Id) && implicitIds.Contains(modifier.Id)
                                ? "explicit + implicit"
                                : explicitIds.Contains(modifier.Id) ? "explicit" : "implicit";
                            combinationSearchResults.Add($"    Requirement {index + 1}: {criteria[index]} → {modifier.Name} [{source}] ({modifier.Id})");
                        }
                        combinationSearchResults.Add(string.Empty);
                    }
                }
            }

            if (combinationSearchHasRun)
            {
                ImGui.Text($"Requirements: {combinationSearchCandidateCount} | Matching bases: {combinationSearchMatchCount:N0}");
                if (combinationSearchCandidateCount == 0)
                    ImGui.TextUnformatted("Enter at least one requirement.");
                else if (!combinationIncludeExplicit && !combinationIncludeImplicit)
                    ImGui.TextUnformatted("Enable at least one modifier source and evaluate again.");
                else
                {
                    if (ImGui.BeginChild("ModFinderCombinationResults", new Vector2(0, 260), ImGuiChildFlags.Borders))
                    {
                        foreach (var result in combinationSearchResults.Take(600))
                            ImGui.TextWrapped(result);
                        if (combinationSearchResults.Count > 600)
                            ImGui.Text($"Showing first 600 lines of {combinationSearchResults.Count:N0} result lines.");
                    }
                    ImGui.EndChild();
                }
            }
        }

        if (ImGui.CollapsingHeader("Search modifiers across all bases"))
        {
            ImGui.TextWrapped("Search across all item bases. Choose a category, modifier text or stat IDs, source, and required-level range. Results are calculated only when you press Search, so editing filters does not repeatedly scan the full dataset.");
            var crossBaseCategories = new[] { "All" }.Concat(exileDataSnapshot.Bases.Values
                .Select(itemBase => itemBase.ItemClassName)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, NaturalStringComparer.OrdinalIgnoreCase)).ToArray();
            if (!crossBaseCategories.Contains(crossBaseItemClassFilter, StringComparer.Ordinal))
                crossBaseItemClassFilter = "All";
            ImGui.SetNextItemWidth(260);
            if (ImGui.BeginCombo("Item category##crossbase", crossBaseItemClassFilter))
            {
                foreach (var category in crossBaseCategories)
                {
                    var selected = string.Equals(category, crossBaseItemClassFilter, StringComparison.Ordinal);
                    if (ImGui.Selectable(category, selected))
                        crossBaseItemClassFilter = category;
                    if (selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            ImGui.SetNextItemWidth(420);
            ImGui.InputText("Cross-base modifier text / ID", ref crossBaseModifierSearchText, 200);
            ImGui.SetNextItemWidth(420);
            ImGui.InputText("Cross-base stat IDs (; separated)", ref crossBaseStatIdSearchText, 300);
            ImGui.SameLine();
            ImGui.Checkbox("Match all##crossbase", ref crossBaseRequireAllStatIds);
            ImGui.Checkbox("Include explicit pools", ref crossBaseIncludeExplicit);
            ImGui.SameLine();
            ImGui.Checkbox("Include base implicits", ref crossBaseIncludeImplicit);
            ImGui.SetNextItemWidth(420);
            ImGui.InputText("Cross-base modifier group", ref crossBaseGroupSearchText, 160);

            var crossBaseModifiers = exileDataSnapshot.Modifiers.Values.ToArray();
            var crossBaseGenerations = new[] { "All" }.Concat(crossBaseModifiers
                .Select(modifier => modifier.GenerationType)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (!crossBaseGenerations.Contains(crossBaseGenerationFilter, StringComparer.OrdinalIgnoreCase))
                crossBaseGenerationFilter = "All";
            ImGui.SetNextItemWidth(180);
            if (ImGui.BeginCombo("Cross-base generation type", crossBaseGenerationFilter))
            {
                foreach (var option in crossBaseGenerations)
                {
                    var selected = string.Equals(option, crossBaseGenerationFilter, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(option, selected)) crossBaseGenerationFilter = option;
                    if (selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            ImGui.SameLine();

            var crossBaseDomains = new[] { "All" }.Concat(crossBaseModifiers
                .Select(modifier => modifier.Domain)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (!crossBaseDomains.Contains(crossBaseDomainFilter, StringComparer.OrdinalIgnoreCase))
                crossBaseDomainFilter = "All";
            ImGui.SetNextItemWidth(180);
            if (ImGui.BeginCombo("Cross-base domain", crossBaseDomainFilter))
            {
                foreach (var option in crossBaseDomains)
                {
                    var selected = string.Equals(option, crossBaseDomainFilter, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(option, selected)) crossBaseDomainFilter = option;
                    if (selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            ImGui.Checkbox("Include domainless explicit entries", ref crossBaseIncludeDomainless);
            DrawRequiredLevelFilter("Min required level##crossbase", "##CrossBaseMinSlider", "##CrossBaseMinInput",
                ref crossBaseMinimumRequiredLevel);
            ImGui.SameLine();
            DrawRequiredLevelFilter("Max required level##crossbase", "##CrossBaseMaxSlider", "##CrossBaseMaxInput",
                ref crossBaseMaximumRequiredLevel);

            if (crossBaseMaximumRequiredLevel > 0 &&
                crossBaseMinimumRequiredLevel > crossBaseMaximumRequiredLevel)
                ImGui.TextUnformatted("Minimum required level exceeds maximum.");

            if (ImGui.Button("Search all bases##crossbase"))
            {
                crossBaseCachedResults = [];
                crossBaseSearchHasRun = true;
                if (!crossBaseIncludeExplicit && !crossBaseIncludeImplicit)
                    crossBaseLastSearchSummary = "Enable at least one modifier source.";
                else if (crossBaseMaximumRequiredLevel > 0 &&
                         crossBaseMinimumRequiredLevel > crossBaseMaximumRequiredLevel)
                    crossBaseLastSearchSummary = "Minimum required level exceeds maximum.";
                else
                {
                    foreach (var candidateBase in exileDataSnapshot.Bases.Values)
                    {
                        if (crossBaseItemClassFilter != "All" &&
                            !string.Equals(candidateBase.ItemClassName, crossBaseItemClassFilter, StringComparison.Ordinal))
                            continue;

                        var explicitPools = crossBaseIncludeExplicit
                            ? candidateBase.ModifierPools
                                .Where(pool =>
                                {
                                    if (crossBaseMinimumRequiredLevel > 0 && pool.RequiredLevel < crossBaseMinimumRequiredLevel)
                                        return false;
                                    if (crossBaseMaximumRequiredLevel > 0 && pool.RequiredLevel > crossBaseMaximumRequiredLevel)
                                        return false;
                                    if (!exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var poolModifier))
                                        return crossBaseIncludeDomainless && crossBaseGenerationFilter == "All" &&
                                               crossBaseDomainFilter == "All" && string.IsNullOrWhiteSpace(crossBaseGroupSearchText);
                                    if (!crossBaseIncludeDomainless && string.IsNullOrWhiteSpace(poolModifier.Domain))
                                        return false;
                                    if (crossBaseGenerationFilter != "All" &&
                                        !string.Equals(poolModifier.GenerationType, crossBaseGenerationFilter, StringComparison.OrdinalIgnoreCase))
                                        return false;
                                    if (crossBaseDomainFilter != "All" &&
                                        !string.Equals(poolModifier.Domain, crossBaseDomainFilter, StringComparison.OrdinalIgnoreCase))
                                        return false;
                                    if (!string.IsNullOrWhiteSpace(crossBaseGroupSearchText) &&
                                        !pool.GroupPath.Contains(crossBaseGroupSearchText, StringComparison.OrdinalIgnoreCase) &&
                                        !poolModifier.Groups.Any(group => group.Contains(crossBaseGroupSearchText, StringComparison.OrdinalIgnoreCase)))
                                        return false;
                                    return true;
                                })
                                .ToArray()
                            : [];
                        var implicitIds = crossBaseIncludeImplicit
                            ? candidateBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal)
                            : new HashSet<string>(StringComparer.Ordinal);
                        var candidateIds = explicitPools.Select(pool => pool.ModifierId)
                            .Concat(implicitIds)
                            .Distinct(StringComparer.Ordinal);
                        foreach (var id in candidateIds)
                        {
                            exileDataSnapshot.Modifiers.TryGetValue(id, out var modifier);
                            if (!string.IsNullOrWhiteSpace(crossBaseModifierSearchText) &&
                                (modifier == null
                                    ? !id.Contains(crossBaseModifierSearchText, StringComparison.OrdinalIgnoreCase)
                                    : !ModifierMatches(exileDataSnapshot, modifier, crossBaseModifierSearchText)) &&
                                !id.Contains(crossBaseModifierSearchText, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (!string.IsNullOrWhiteSpace(crossBaseStatIdSearchText) &&
                                (modifier == null || !ModifierMatchesStatIds(modifier, crossBaseStatIdSearchText, crossBaseRequireAllStatIds)))
                                continue;

                            var matchingPools = explicitPools
                                .Where(pool => string.Equals(pool.ModifierId, id, StringComparison.Ordinal))
                                .ToArray();
                            var isImplicit = implicitIds.Contains(id);
                            if (matchingPools.Length == 0)
                            {
                                crossBaseCachedResults.Add((candidateBase, modifier, id, false, isImplicit, 0, string.Empty));
                            }
                            else
                            {
                                // Preserve each pool reference. The same modifier ID can appear
                                // in multiple groups or at different required levels for one base.
                                foreach (var pool in matchingPools)
                                    crossBaseCachedResults.Add((candidateBase, modifier, id, true, isImplicit,
                                        pool.RequiredLevel, pool.GroupPath));
                            }
                        }
                    }

                    crossBaseCachedResults = crossBaseCachedResults
                        .OrderBy(result => result.Base.ItemClassName, NaturalStringComparer.OrdinalIgnoreCase)
                        .ThenBy(result => result.Base.Name, NaturalStringComparer.OrdinalIgnoreCase)
                        .ThenBy(result => result.Modifier?.Name ?? result.Id, NaturalStringComparer.OrdinalIgnoreCase)
                        .ThenBy(result => result.RequiredLevel)
                        .ThenBy(result => result.PoolPath, NaturalStringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var uniqueBaseModifierPairs = crossBaseCachedResults
                        .Select(result => (result.Base.Id, result.Id))
                        .Distinct()
                        .Count();
                    crossBaseLastSearchSummary =
                        $"References: {crossBaseCachedResults.Count:N0} pool/implicit entries | " +
                        $"Unique base/modifier pairs: {uniqueBaseModifierPairs:N0} | " +
                        $"Bases: {crossBaseCachedResults.Select(result => result.Base.Id).Distinct(StringComparer.Ordinal).Count():N0}.";
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Clear results##crossbase"))
            {
                crossBaseCachedResults.Clear();
                crossBaseSearchHasRun = false;
                crossBaseLastSearchSummary = "Set filters and press Search.";
            }

            if (crossBaseSearchHasRun)
            {
                ImGui.TextUnformatted(crossBaseLastSearchSummary);
                if (ImGui.BeginChild("ModFinderCrossBaseResults", new Vector2(0, 300), ImGuiChildFlags.Borders))
                {
                    foreach (var result in crossBaseCachedResults.Take(250))
                    {
                        var source = result.Explicit && result.Implicit ? $"EXPLICIT + IMPLICIT (required level {result.RequiredLevel})" :
                            result.Explicit ? $"EXPLICIT (required level {result.RequiredLevel})" : "IMPLICIT";
                        if (result.Explicit && !string.IsNullOrWhiteSpace(result.PoolPath))
                            source += $" | {result.PoolPath}";
                        ImGui.TextWrapped($"{result.Base.ItemClassName} | {result.Base.Name} | {result.Modifier?.Name ?? result.Id} | {source} | {result.Id}");
                    }
                    if (crossBaseCachedResults.Count > 250)
                        ImGui.Text($"Showing first 250 of {crossBaseCachedResults.Count:N0} matches.");
                }
                ImGui.EndChild();
            }
        }

        if (ImGui.CollapsingHeader("Compare with another base"))
        {
            var comparisonBases = selectedCategory
                .Where(itemBase => !string.Equals(itemBase.Id, selectedBase.Id, StringComparison.Ordinal))
                .OrderBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase)
                .ToList();
            var comparisonBase = comparisonBases.FirstOrDefault(itemBase =>
                string.Equals(itemBase.Id, comparisonBaseId, StringComparison.Ordinal));
            if (comparisonBase == null && comparisonBases.Count > 0)
            {
                comparisonBase = comparisonBases[0];
                comparisonBaseId = comparisonBase.Id;
            }

            ImGui.SetNextItemWidth(520);
            if (ImGui.BeginCombo("Comparison base", comparisonBase?.Name ?? "No other bases"))
            {
                foreach (var candidate in comparisonBases)
                {
                    var selected = string.Equals(candidate.Id, comparisonBaseId, StringComparison.Ordinal);
                    if (ImGui.Selectable($"{candidate.Name}##compare-{candidate.Id}", selected))
                    {
                        comparisonBaseId = candidate.Id;
                        comparisonBase = candidate;
                    }
                    if (selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }

            if (comparisonBase != null)
            {
                var currentIds = selectedBase.ModifierPools.Select(pool => pool.ModifierId).ToHashSet(StringComparer.Ordinal);
                var otherIds = comparisonBase.ModifierPools.Select(pool => pool.ModifierId).ToHashSet(StringComparer.Ordinal);
                var shared = currentIds.Intersect(otherIds, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                var currentOnly = currentIds.Except(otherIds, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                var otherOnly = otherIds.Except(currentIds, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                var currentPoolKeys = selectedBase.ModifierPools
                    .Select(pool => (pool.ModifierId, pool.RequiredLevel))
                    .ToHashSet();
                var otherPoolKeys = comparisonBase.ModifierPools
                    .Select(pool => (pool.ModifierId, pool.RequiredLevel))
                    .ToHashSet();
                var sharedPoolKeys = currentPoolKeys.Intersect(otherPoolKeys).Count();
                ImGui.Text($"Modifier IDs — shared: {shared.Count:N0} | only {selectedBase.Name}: {currentOnly.Count:N0} | only {comparisonBase.Name}: {otherOnly.Count:N0}");
                ImGui.Text($"Pool entries — {selectedBase.Name}: {selectedBase.ModifierPools.Count:N0} | {comparisonBase.Name}: {comparisonBase.ModifierPools.Count:N0} | shared ID + level pairs: {sharedPoolKeys:N0}");

                var currentImplicitIds = selectedBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal);
                var otherImplicitIds = comparisonBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal);
                var sharedImplicit = currentImplicitIds.Intersect(otherImplicitIds, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                var currentOnlyImplicit = currentImplicitIds.Except(otherImplicitIds, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                var otherOnlyImplicit = otherImplicitIds.Except(currentImplicitIds, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                ImGui.Text($"Implicit IDs — shared: {sharedImplicit.Count:N0} | only {selectedBase.Name}: {currentOnlyImplicit.Count:N0} | only {comparisonBase.Name}: {otherOnlyImplicit.Count:N0}");
                if (ImGui.TreeNode("Implicit comparison details"))
                {
                    DrawModifierIdGroup("Shared implicits", sharedImplicit, exileDataSnapshot);
                    DrawModifierIdGroup($"Only {selectedBase.Name}", currentOnlyImplicit, exileDataSnapshot);
                    DrawModifierIdGroup($"Only {comparisonBase.Name}", otherOnlyImplicit, exileDataSnapshot);
                    ImGui.TreePop();
                }
                if (ImGui.TreeNode("Comparison details"))
                {
                    DrawModifierIdGroup("Shared", shared, exileDataSnapshot);
                    DrawModifierIdGroup($"Only {selectedBase.Name}", currentOnly, exileDataSnapshot);
                    DrawModifierIdGroup($"Only {comparisonBase.Name}", otherOnly, exileDataSnapshot);
                    ImGui.TreePop();
                }
            }
        }

        ImGui.Separator();

        ImGui.TextUnformatted($"Explicit modifiers ({selectedBase.ModifierPools.Count:N0} pool entries)");
        ImGui.SetNextItemWidth(420);
        ImGui.InputText("Search explicit modifiers", ref explicitModifierSearchText, 200);
        ImGui.SetNextItemWidth(420);
        ImGui.InputText("Stat IDs (; separated)", ref explicitStatIdSearchText, 300);
        ImGui.SameLine();
        ImGui.Checkbox("Match all", ref requireAllStatIds);
        ImGui.SetNextItemWidth(420);
        ImGui.InputText("Modifier group", ref explicitGroupSearchText, 160);

        var availableGenerationTypes = selectedBase.ModifierPools
            .Select(pool => exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier) ? modifier.GenerationType : null)
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(type => type, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var generationOptions = new[] { "All", "Prefix", "Suffix", "Corrupted", "Other" }
            .Concat(availableGenerationTypes.Where(type =>
                !new[] { "prefix", "suffix", "corrupted" }.Contains(type, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (explicitGenerationFilter != "All" &&
            explicitGenerationFilter != "Other" &&
            !generationOptions.Contains(explicitGenerationFilter, StringComparer.OrdinalIgnoreCase))
        {
            explicitGenerationFilter = "All";
            explicitModifierPage = 0;
        }

        ImGui.SetNextItemWidth(180);
        if (ImGui.BeginCombo("Generation type", explicitGenerationFilter))
        {
            foreach (var option in generationOptions)
            {
                var selected = string.Equals(option, explicitGenerationFilter, StringComparison.OrdinalIgnoreCase);
                var count = option switch
                {
                    "All" => selectedBase.ModifierPools.Count,
                    "Other" => selectedBase.ModifierPools.Count(pool =>
                        exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier) &&
                        !new[] { "prefix", "suffix", "corrupted" }.Contains(modifier.GenerationType, StringComparer.OrdinalIgnoreCase)),
                    _ => selectedBase.ModifierPools.Count(pool =>
                        exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier) &&
                        string.Equals(modifier.GenerationType, option, StringComparison.OrdinalIgnoreCase))
                };
                if (ImGui.Selectable($"{option} ({count:N0})", selected))
                {
                    explicitGenerationFilter = option;
                    explicitModifierPage = 0;
                }
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        var availableDomains = selectedBase.ModifierPools
            .Select(pool => exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier) ? modifier.Domain : null)
            .Where(domain => !string.IsNullOrWhiteSpace(domain))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(domain => domain, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (explicitDomainFilter != "All" &&
            !availableDomains.Contains(explicitDomainFilter, StringComparer.OrdinalIgnoreCase))
        {
            explicitDomainFilter = "All";
            explicitModifierPage = 0;
        }
        ImGui.SetNextItemWidth(130);
        if (ImGui.BeginCombo("Domain", explicitDomainFilter))
        {
            foreach (var option in new[] { "All" }.Concat(availableDomains))
            {
                var selected = string.Equals(option, explicitDomainFilter, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(option, selected))
                {
                    explicitDomainFilter = option;
                    explicitModifierPage = 0;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.Checkbox("Include entries without a domain", ref includeDomainlessExplicitModifiers);
        DrawRequiredLevelFilter("Min required level", "##MinRequiredLevelSlider", "##MinRequiredLevelInput",
            ref explicitMinimumRequiredLevel);
        ImGui.SameLine();
        DrawRequiredLevelFilter("Max required level", "##MaxRequiredLevelSlider", "##MaxRequiredLevelInput",
            ref explicitMaximumRequiredLevel);

        var explicitEntries = selectedBase.ModifierPools
            .Select(pool =>
            {
                exileDataSnapshot.Modifiers.TryGetValue(pool.ModifierId, out var modifier);
                return (Pool: pool, Modifier: modifier);
            })
            .Where(entry =>
                (string.IsNullOrWhiteSpace(explicitModifierSearchText) ||
                    entry.Pool.ModifierId.Contains(explicitModifierSearchText, StringComparison.OrdinalIgnoreCase) ||
                    entry.Pool.GroupPath.Contains(explicitModifierSearchText, StringComparison.OrdinalIgnoreCase) ||
                    (entry.Modifier != null && ModifierMatches(exileDataSnapshot, entry.Modifier, explicitModifierSearchText))) &&
                (string.IsNullOrWhiteSpace(explicitGroupSearchText) ||
                    entry.Pool.GroupPath.Contains(explicitGroupSearchText, StringComparison.OrdinalIgnoreCase) ||
                    (entry.Modifier != null && entry.Modifier.Groups.Any(group => group.Contains(explicitGroupSearchText, StringComparison.OrdinalIgnoreCase)))) &&
                (string.IsNullOrWhiteSpace(explicitStatIdSearchText) ||
                    (entry.Modifier != null && ModifierMatchesStatIds(entry.Modifier, explicitStatIdSearchText, requireAllStatIds))) &&
                (explicitGenerationFilter == "All" ||
                    (entry.Modifier != null && (explicitGenerationFilter == "Other"
                        ? !string.Equals(entry.Modifier.GenerationType, "prefix", StringComparison.OrdinalIgnoreCase) &&
                          !string.Equals(entry.Modifier.GenerationType, "suffix", StringComparison.OrdinalIgnoreCase) &&
                          !string.Equals(entry.Modifier.GenerationType, "corrupted", StringComparison.OrdinalIgnoreCase)
                        : string.Equals(entry.Modifier.GenerationType, explicitGenerationFilter, StringComparison.OrdinalIgnoreCase)))) &&
                (explicitDomainFilter == "All" ||
                    (entry.Modifier != null && string.Equals(entry.Modifier.Domain, explicitDomainFilter, StringComparison.OrdinalIgnoreCase))) &&
                (includeDomainlessExplicitModifiers ||
                    (entry.Modifier != null && !string.IsNullOrWhiteSpace(entry.Modifier.Domain))) &&
                (explicitMinimumRequiredLevel == 0 || entry.Pool.RequiredLevel >= explicitMinimumRequiredLevel) &&
                (explicitMaximumRequiredLevel == 0 || entry.Pool.RequiredLevel <= explicitMaximumRequiredLevel))
            .OrderBy(entry => entry.Pool.RequiredLevel)
            .ThenBy(entry => entry.Modifier?.Name ?? entry.Pool.ModifierId, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

        var explicitPageCount = Math.Max(1, (int)Math.Ceiling(explicitEntries.Count / (double)ModifierEntriesPerPage));
        explicitModifierPage = Math.Clamp(explicitModifierPage, 0, explicitPageCount - 1);
        ImGui.Text($"Showing {explicitEntries.Count:N0} of {selectedBase.ModifierPools.Count:N0} entries.");
        if (ImGui.Button("Previous##explicit") && explicitModifierPage > 0) explicitModifierPage--;
        ImGui.SameLine();
        ImGui.Text($"Page {explicitModifierPage + 1} / {explicitPageCount}");
        ImGui.SameLine();
        if (ImGui.Button("Next##explicit") && explicitModifierPage + 1 < explicitPageCount) explicitModifierPage++;
        var visibleExplicitEntries = explicitEntries.Skip(explicitModifierPage * ModifierEntriesPerPage).Take(ModifierEntriesPerPage);
        var ModFinderExplicitListVisible = ImGui.BeginChild("ModFinderExplicitList", new Vector2(0, 260), ImGuiChildFlags.Borders);
        
        try
        {
            if (ModFinderExplicitListVisible)
            {
            foreach (var entry in visibleExplicitEntries)
            {
                if (entry.Modifier == null)
                {
                    ImGui.TextWrapped($"UNRESOLVED: {entry.Pool.ModifierId} | required level {entry.Pool.RequiredLevel} | {entry.Pool.GroupPath}");
                    continue;
                }

                ImGui.TextWrapped($"{entry.Modifier.Name} | required level {entry.Pool.RequiredLevel} | {entry.Modifier.GenerationType}");
                var renderedLines = exileDataSnapshot.FormatModifierStats(entry.Modifier);
                if (renderedLines.Count > 0)
                {
                    foreach (var line in renderedLines)
                        TextWrappedLiteral($"  {line}");
                }
                else if (entry.Modifier.Text.Count > 0)
                {
                    foreach (var line in exileDataSnapshot.FormatModifierText(entry.Modifier))
                        TextWrappedLiteral($"  {line}");
                }
                else
                {
                    ImGui.TextWrapped($"  Modifier ID: {entry.Modifier.Id} (no renderable stat data)");
                }
            }
        
            }
        }
        finally
        {
            ImGui.EndChild();
        }

        ImGui.Separator();
        ImGui.TextUnformatted($"Base implicits ({selectedBase.ImplicitModifierIds.Count:N0} references)");
        ImGui.SetNextItemWidth(420);
        ImGui.InputText("Search implicit modifiers", ref implicitModifierSearchText, 200);
        ImGui.SetNextItemWidth(420);
        ImGui.InputText("Implicit stat IDs (; separated)", ref implicitStatIdSearchText, 300);
        ImGui.SameLine();
        ImGui.Checkbox("Match all##implicit", ref implicitRequireAllStatIds);
        ImGui.SetNextItemWidth(420);
        ImGui.InputText("Implicit modifier group", ref implicitGroupSearchText, 160);

        var availableImplicitGenerationTypes = selectedBase.ImplicitModifierIds
            .Select(id => exileDataSnapshot.Modifiers.TryGetValue(id, out var modifier) ? modifier.GenerationType : null)
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(type => type, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var implicitGenerationOptions = new[] { "All" }
            .Concat(availableImplicitGenerationTypes)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (implicitGenerationFilter != "All" &&
            !implicitGenerationOptions.Contains(implicitGenerationFilter, StringComparer.OrdinalIgnoreCase))
        {
            implicitGenerationFilter = "All";
            implicitModifierPage = 0;
        }

        ImGui.SetNextItemWidth(180);
        if (ImGui.BeginCombo("Implicit generation type", implicitGenerationFilter))
        {
            foreach (var option in implicitGenerationOptions)
            {
                var selected = string.Equals(option, implicitGenerationFilter, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(option, selected))
                {
                    implicitGenerationFilter = option;
                    implicitModifierPage = 0;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();

        var availableImplicitDomains = selectedBase.ImplicitModifierIds
            .Select(id => exileDataSnapshot.Modifiers.TryGetValue(id, out var modifier) ? modifier.Domain : null)
            .Where(domain => !string.IsNullOrWhiteSpace(domain))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(domain => domain, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (implicitDomainFilter != "All" &&
            !availableImplicitDomains.Contains(implicitDomainFilter, StringComparer.OrdinalIgnoreCase))
        {
            implicitDomainFilter = "All";
            implicitModifierPage = 0;
        }

        ImGui.SetNextItemWidth(180);
        if (ImGui.BeginCombo("Implicit domain", implicitDomainFilter))
        {
            foreach (var option in new[] { "All" }.Concat(availableImplicitDomains))
            {
                var selected = string.Equals(option, implicitDomainFilter, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(option, selected))
                {
                    implicitDomainFilter = option;
                    implicitModifierPage = 0;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        var implicitEntries = selectedBase.ImplicitModifierIds
            .Distinct(StringComparer.Ordinal)
            .Select(id =>
            {
                exileDataSnapshot.Modifiers.TryGetValue(id, out var modifier);
                return (Id: id, Modifier: modifier);
            })
            .Where(entry =>
                (string.IsNullOrWhiteSpace(implicitModifierSearchText) ||
                    entry.Id.Contains(implicitModifierSearchText, StringComparison.OrdinalIgnoreCase) ||
                    (entry.Modifier != null && ModifierMatches(exileDataSnapshot, entry.Modifier, implicitModifierSearchText))) &&
                (string.IsNullOrWhiteSpace(implicitStatIdSearchText) ||
                    (entry.Modifier != null && ModifierMatchesStatIds(entry.Modifier, implicitStatIdSearchText, implicitRequireAllStatIds))) &&
                (string.IsNullOrWhiteSpace(implicitGroupSearchText) ||
                    (entry.Modifier != null && entry.Modifier.Groups.Any(group => group.Contains(implicitGroupSearchText, StringComparison.OrdinalIgnoreCase)))) &&
                (implicitGenerationFilter == "All" ||
                    (entry.Modifier != null && string.Equals(entry.Modifier.GenerationType, implicitGenerationFilter, StringComparison.OrdinalIgnoreCase))) &&
                (implicitDomainFilter == "All" ||
                    (entry.Modifier != null && string.Equals(entry.Modifier.Domain, implicitDomainFilter, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(entry => entry.Modifier?.Name ?? entry.Id, NaturalStringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            .ToList();

        var implicitPageCount = Math.Max(1, (int)Math.Ceiling(implicitEntries.Count / (double)ModifierEntriesPerPage));
        implicitModifierPage = Math.Clamp(implicitModifierPage, 0, implicitPageCount - 1);
        ImGui.Text($"Showing {implicitEntries.Count:N0} of {selectedBase.ImplicitModifierIds.Count:N0} references.");
        if (ImGui.Button("Previous##implicit") && implicitModifierPage > 0) implicitModifierPage--;
        ImGui.SameLine();
        ImGui.Text($"Page {implicitModifierPage + 1} / {implicitPageCount}");
        ImGui.SameLine();
        if (ImGui.Button("Next##implicit") && implicitModifierPage + 1 < implicitPageCount) implicitModifierPage++;
        var visibleImplicitEntries = implicitEntries.Skip(implicitModifierPage * ModifierEntriesPerPage).Take(ModifierEntriesPerPage);
        var ModFinderImplicitListVisible = ImGui.BeginChild("ModFinderImplicitList", new Vector2(0, 180), ImGuiChildFlags.Borders);
        
        try
        {
            if (ModFinderImplicitListVisible)
            {
            foreach (var entry in visibleImplicitEntries)
            {
                if (entry.Modifier == null)
                {
                    ImGui.TextWrapped($"UNRESOLVED: {entry.Id}");
                    continue;
                }

                ImGui.TextWrapped($"{entry.Modifier.Name} | {entry.Modifier.GenerationType} | {entry.Modifier.Domain}");
                var renderedLines = exileDataSnapshot.FormatModifierStats(entry.Modifier);
                if (renderedLines.Count > 0)
                {
                    foreach (var line in renderedLines)
                        TextWrappedLiteral($"  {line}");
                }
                else if (entry.Modifier.Text.Count > 0)
                {
                    foreach (var line in exileDataSnapshot.FormatModifierText(entry.Modifier))
                        TextWrappedLiteral($"  {line}");
                }
                else
                {
                    ImGui.TextWrapped($"  Modifier ID: {entry.Modifier.Id} (no renderable stat data)");
                }
            }
        
            }
        }
        finally
        {
            ImGui.EndChild();
        }
    }

    private static bool ModifierMatchesStatIds(ExileDataModifier modifier, string query, bool requireAll)
    {
        var requestedIds = query.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (requestedIds.Length == 0)
            return true;

        var availableIds = modifier.StatIds;
        return requireAll
            ? requestedIds.All(requested => availableIds.Any(actual => actual.Contains(requested, StringComparison.OrdinalIgnoreCase)))
            : requestedIds.Any(requested => availableIds.Any(actual => actual.Contains(requested, StringComparison.OrdinalIgnoreCase)));
    }

    private static void DrawBaseCoverageGroup(IReadOnlyList<ExileDataBase> bases)
    {
        foreach (var itemBase in bases)
        {
            ImGui.TextWrapped(
                $"{itemBase.Name} | explicit pools: {itemBase.ModifierPools.Count:N0} | implicits: {itemBase.ImplicitModifierIds.Count:N0} | class key: {itemBase.PoolClassKeyFound} | tags key: {itemBase.PoolTagKeyFound}");
        }
    }

    private static void DrawModifierIdGroup(string label, IReadOnlyList<string> ids, ExileDataSnapshot snapshot)
    {
        if (!ImGui.TreeNode($"{label} ({ids.Count:N0})"))
            return;

        foreach (var id in ids)
        {
            if (snapshot.Modifiers.TryGetValue(id, out var modifier))
                ImGui.TextWrapped($"{modifier.Name} | {id}");
            else
                ImGui.TextWrapped($"UNRESOLVED: {id}");
        }
        ImGui.TreePop();
    }

    private static void DrawRequiredLevelFilter(
        string label,
        string sliderId,
        string inputId,
        ref int value)
    {
        ImGui.TextUnformatted(label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(115);
        ImGui.SliderInt(sliderId, ref value, 0, 100, value == 0 ? "Any" : "%d");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(65);
        ImGui.InputInt(inputId, ref value, 0, 0);
        value = Math.Clamp(value, 0, 100);
    }

    private static bool ModifierMatches(ExileDataSnapshot snapshot, ExileDataModifier modifier, string search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return true;

        return modifier.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               modifier.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               modifier.GenerationType.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               modifier.Domain.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               modifier.Text.Any(line => line.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
               snapshot.FormatModifierText(modifier).Any(line => line.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
               modifier.StatSummaries.Any(line => line.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
               snapshot.FormatModifierStats(modifier).Any(line => line.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
               modifier.Tags.Any(tag => tag.Contains(search, StringComparison.OrdinalIgnoreCase));
    }

    private void StartLatestOrUpdateDataLoad()
    {
        if (exileDataImportTask != null)
            return;

        while (exileDataProgress.TryDequeue(out _)) { }
        exileDataCancellation?.Dispose();
        exileDataCancellation = new CancellationTokenSource();
        exileDataStatus = "Checking for ExileData updates…";

        try
        {
            exileDataImportTask = exileDataImporter.LoadLatestOrUpdateAsync(
                new QueueProgress(exileDataProgress),
                exileDataCancellation.Token);
        }
        catch (Exception ex)
        {
            exileDataStatus = $"ExileData update check could not start: {ex.GetType().Name}: {ex.Message}";
            exileDataCancellation.Dispose();
            exileDataCancellation = null;
        }
    }

    private async Task<ExileDataSnapshot?> ImportLatestForUiAsync(
        IProgress<string> progress,
        CancellationToken cancellationToken)
    {
        return await exileDataImporter.ImportLatestAsync(progress, cancellationToken)
            .ConfigureAwait(false);
    }

    private void StartExileDataImport()
    {
        if (exileDataImportTask != null)
            return;

        while (exileDataProgress.TryDequeue(out _)) { }
        exileDataCancellation?.Dispose();
        exileDataCancellation = new CancellationTokenSource();
        exileDataStatus = "Starting ExileData import…";

        try
        {
            exileDataImportTask = ImportLatestForUiAsync(
                new QueueProgress(exileDataProgress),
                exileDataCancellation.Token);
        }
        catch (Exception ex)
        {
            exileDataStatus = $"Import could not start: {ex.GetType().Name}: {ex.Message}";
            exileDataCancellation.Dispose();
            exileDataCancellation = null;
        }
    }

    private void UpdateExileDataImportState()
    {
        while (exileDataProgress.TryDequeue(out var message))
            exileDataStatus = message;

        if (exileDataImportTask == null || !exileDataImportTask.IsCompleted)
            return;

        try
        {
            exileDataSnapshot = exileDataImportTask.GetAwaiter().GetResult();
            exileDataStatus = exileDataSnapshot == null
                ? "No cached ExileData dataset found. Use Import / update ExileData."
                : $"Loaded ExileData {exileDataSnapshot.GameVersion} successfully.";
        }
        catch (OperationCanceledException)
        {
            exileDataStatus = "ExileData import cancelled.";
        }
        catch (Exception ex)
        {
            exileDataStatus = $"ExileData import failed: {ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            exileDataImportTask = null;
            exileDataCancellation?.Dispose();
            exileDataCancellation = null;
        }
    }

    private sealed class QueueProgress : IProgress<string>
    {
        private readonly ConcurrentQueue<string> queue;

        public QueueProgress(ConcurrentQueue<string> queue) => this.queue = queue;

        public void Report(string value) => queue.Enqueue(value);
    }


    private void UpdateLiveStashSearch()
    {
        if (!stashSearchLiveEnabled || stashSearchInProgress || DateTime.UtcNow < nextAutomaticStashSearchUtc) return;
        nextAutomaticStashSearchUtc = DateTime.UtcNow.AddMilliseconds(LiveStashScanIntervalMs);
        stashSearchInProgress = true;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (handle == null) InitializeReader();
            var gameUi = Core.States.InGameStateObject?.GameUi;
            var panel = gameUi?.LeftPanel;
            if (handle == null || panel == null || panel.Address == IntPtr.Zero || !panel.IsVisible)
            {
                liveStashItemCache.Clear();
                matchedStashItemColors.Clear(); stashHighlightRects.Clear();
                stashHighlightDiagnostic = "Visible stash panel unavailable; scanner paused.";
                return;
            }

            var activeIndex = GetActiveStashTabIndex();
            var tabKey = "index:" + activeIndex;
            if (activeIndex < 0 || !Settings.CategoryStashSourceKeys.TryGetValue(liveStashSearchCategory, out var sources) ||
                sources == null || !sources.Any(key => key == tabKey || key.StartsWith(tabKey + "/", StringComparison.Ordinal)))
            {
                liveStashItemCache.Clear();
                matchedStashItemColors.Clear(); stashHighlightRects.Clear();
                stashHighlightDiagnostic = "Active stash tab is not selected; scanner paused.";
                return;
            }

            var profiles = Settings.SearchProfiles.Where(p => p.IsEnabled &&
                string.Equals(p.BuilderCategory, liveStashSearchCategory, StringComparison.Ordinal)).ToArray();
            if (profiles.Length == 0)
            {
                liveStashItemCache.Clear();
                matchedStashItemColors.Clear(); stashHighlightRects.Clear();
                stashSearchStatus = "No enabled saved profiles for " + liveStashSearchCategory + ".";
                return;
            }

            // Profile edits do not change item signatures; invalidate cached matches when
            // the effective enabled profile set (criteria or colours) changes.
            var profileFingerprint = System.Text.Json.JsonSerializer.Serialize(profiles);
            if (!string.Equals(profileFingerprint, liveProfileConfigurationFingerprint, StringComparison.Ordinal))
            {
                liveProfileConfigurationFingerprint = profileFingerprint;
                liveStashItemCache.Clear();
                matchedStashItemColors.Clear();
                stashHighlightRects.Clear();
            }

            var rects = new List<(Vector2 Min, Vector2 Max, uint Color)>();
            var visited = new HashSet<long>();
            var seen = new HashSet<long>();
            var valid = 0; var matches = 0; var evaluated = 0; var changed = 0;
            ScanVisibleStashNode(panel, 0, visited, seen, profiles, rects,
                ref valid, ref matches, ref evaluated, ref changed);

            foreach (var stale in liveStashItemCache.Keys.Where(key => !seen.Contains(key)).ToArray())
                liveStashItemCache.Remove(stale);

            matchedStashItemColors.Clear();
            foreach (var pair in liveStashItemCache)
                if (pair.Value.Colors.Count > 0)
                    matchedStashItemColors[pair.Key] = pair.Value.Colors;

            stashHighlightRects.Clear(); stashHighlightRects.AddRange(rects);
            stashSearchResults.Clear();
            foreach (var entry in liveStashItemCache.Values.Where(x => x.MatchingProfiles.Count > 0)
                         .OrderBy(x => x.BaseName, StringComparer.OrdinalIgnoreCase))
                stashSearchResults.Add(entry.BaseName + " — " + string.Join(", ", entry.MatchingProfiles));

            stashSearchStatus = "Visible tab " + (activeIndex + 1) + ": " + visited.Count + " UI nodes, " +
                seen.Count + " item slots, " + valid + " valid items, " + matches + " matches.";
            timer.Stop();
            lastLiveStashScanMilliseconds = timer.Elapsed.TotalMilliseconds;
            stashHighlightDiagnostic = "Live scan: " + visited.Count + " nodes; " + seen.Count +
                " slots; " + matches + " matches; " + evaluated + " evaluated; " + changed +
                " changed/new; " + lastLiveStashScanMilliseconds.ToString("0.0") + " ms; " +
                LiveStashScanIntervalMs + " ms interval.";
        }
        catch (Exception ex) { stashSearchStatus = "Live stash scan failed: " + ex.GetType().Name + ": " + ex.Message; }
        finally { stashSearchInProgress = false; }
    }

    private void ScanVisibleStashNode(
        UiElementBase? node, int depth, HashSet<long> visited, HashSet<long> seen,
        ModFinderSearchProfile[] profiles, List<(Vector2 Min, Vector2 Max, uint Color)> rects,
        ref int valid, ref int matches, ref int evaluated, ref int changed)
    {
        if (node == null || node.Address == IntPtr.Zero || depth > 28 || visited.Count >= 5000 ||
            !visited.Add(node.Address.ToInt64())) return;
        try
        {
            if (!node.IsVisible) return;
            var pos = node.Position; var size = node.Size;
            if (size.X >= 12 && size.Y >= 12 &&
                TryReadUiItemPointer(node.Address, out var address) && seen.Add(address.ToInt64()))
            {
                var key = address.ToInt64();
                if (!liveStashItemCache.TryGetValue(key, out var cached))
                {
                    Item? item = null;
                    try { item = Activator.CreateInstance(typeof(Item), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { address }, null) as Item; }
                    catch { }
                    if (item != null && item.IsValid)
                    {
                        cached = new LiveStashItemCacheEntry { Item = item };
                        liveStashItemCache[key] = cached;
                    }
                }

                if (cached != null && cached.Item.IsValid)
                {
                    valid++;
                    var signature = BuildLiveItemSignature(cached.Item);
                    if (!string.Equals(signature, cached.Signature, StringComparison.Ordinal))
                    {
                        cached.Signature = signature;
                        cached.BaseName = cached.Item.TryGetComponent<Base>(out var baseComponent)
                            ? (baseComponent.BaseItemName ?? baseComponent.InternalName ?? cached.Item.Path)
                            : cached.Item.Path;
                        cached.Colors.Clear();
                        cached.MatchingProfiles.Clear();
                        evaluated++;
                        changed++;
                        foreach (var profile in profiles)
                        {
                            if (!MatchesSearchProfile(cached.Item, profile, out _, requireActiveTab: false)) continue;
                            cached.MatchingProfiles.Add(profile.Name);
                            cached.Colors.Add(profile.ColorRgba);
                        }
                    }
                    if (cached.Colors.Count > 0)
                    {
                        matches++;
                        var ordered = cached.Colors.OrderBy(x => x).ToArray();
                        for (var i = 0; i < ordered.Length; i++)
                        {
                            var inset = i * 2f;
                            var min = new Vector2(pos.X + inset, pos.Y + inset);
                            var max = new Vector2(pos.X + size.X - inset, pos.Y + size.Y - inset);
                            if (max.X > min.X && max.Y > min.Y) rects.Add((min, max, ordered[i]));
                        }
                    }
                }
            }
            for (var i = 0; i < node.TotalChildrens; i++)
                ScanVisibleStashNode(node[i], depth + 1, visited, seen, profiles, rects,
                    ref valid, ref matches, ref evaluated, ref changed);
        }
        catch { /* UI nodes may be rebuilt while the stash changes. */ }
    }

    private static string BuildLiveItemSignature(Item item)
    {
        var builder = new StringBuilder(256);
        builder.Append(item.Path).Append('|');
        if (item.TryGetComponent<Base>(out var baseComponent))
            builder.Append(baseComponent.InternalName).Append('|').Append(baseComponent.BaseItemName).Append('|');
        if (item.TryGetComponent<Mods>(out var mods))
        {
            AppendMods(mods.ExplicitMods);
            builder.Append("#");
            AppendMods(mods.ImplicitMods);
        }
        return builder.ToString();

        void AppendMods(List<(string name, (float value0, float value1) values)> entries)
        {
            foreach (var entry in entries)
                builder.Append(entry.name).Append(':')
                    .Append(entry.values.value0.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                    .Append(entry.values.value1.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
        }
    }

    public override void DrawUI()
    {
        UpdateLiveStashSearch();
        var drawList = ImGui.GetBackgroundDrawList();
        foreach (var rect in stashHighlightRects)
            drawList.AddRect(rect.Min, rect.Max, rect.Color, 0f, ImDrawFlags.None, 2f);
    }

    private void CollectMatchedStashItemRects(
        UiElementBase? node,
        HashSet<long> visited,
        HashSet<(long Address, int X, int Y, int W, int H)> matchedRects,
        int depth)
    {
        if (node == null || node.Address == IntPtr.Zero || depth > 28 ||
            visited.Count >= 12000 || !visited.Add(node.Address.ToInt64()))
            return;

        try
        {
            if (!node.IsVisible)
                return;

            var position = node.Position;
            var size = node.Size;

            // Match the exact item pointer stored by the same UI slot offset used
            // by the live-item inspector. Only item-bearing UI nodes are outlined.
            if (size.X >= 12 && size.Y >= 12 &&
                TryReadUiItemPointer(node.Address, out var itemAddress) &&
                matchedStashItemColors.TryGetValue(itemAddress.ToInt64(), out var colors))
            {
                var key = (itemAddress.ToInt64(),
                    (int)MathF.Round(position.X), (int)MathF.Round(position.Y),
                    (int)MathF.Round(size.X), (int)MathF.Round(size.Y));
                if (matchedRects.Add(key))
                {
                    var orderedColors = colors.OrderBy(color => color).ToArray();
                    for (var index = 0; index < orderedColors.Length; index++)
                    {
                        var inset = index * 2f;
                        var min = new Vector2(position.X + inset, position.Y + inset);
                        var max = new Vector2(position.X + size.X - inset, position.Y + size.Y - inset);
                        if (max.X > min.X && max.Y > min.Y)
                            stashHighlightRects.Add((min, max, orderedColors[index]));
                    }
                }
            }

            for (var i = 0; i < node.TotalChildrens; i++)
                CollectMatchedStashItemRects(node[i], visited, matchedRects, depth + 1);
        }
        catch
        {
            // UI nodes may be rebuilt between frames; skip stale nodes safely.
        }
    }

    private void ExportReport()
    {
        try
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var folder = Path.Combine(documents, "ModFinder");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "UI-Node-Report.txt");
            var lines = new List<string>
            {
                "Mod Finder — UI Node Inspector",
                $"Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                $"Status: {status}",
                $"LeftPanel address: {rootAddress}",
                $"Selected path: {selectedPath}",
                $"Nodes inspected: {nodesScanned}",
                "",
            };
            lines.AddRange(report);
            File.WriteAllLines(file, lines, Encoding.UTF8);
            status = $"Report exported: {file}";
        }
        catch (Exception ex)
        {
            status = $"Export failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private const int UiElementItemAddressOffset = 0x4E0; // GameHelper2 v1.5.11 / PoE 0.5.5 slot layout.
    private DateTime nextHoveredItemScanUtc = DateTime.MinValue;
    private Entity? cachedHoveredItem;
    private MethodInfo? tryReadPointerMethod;

    private void DrawHoveredItemInspector()
    {
        ImGui.Separator();
        ImGui.TextUnformatted("Live item inspection");
        ImGui.TextWrapped("Hover an inventory or stash item. Compare the modifier names and GameHelper values with the complete raw runtime Values vectors below.");

        var hovered = GetHoveredItem();
        if (hovered == null)
        {
            ImGui.TextUnformatted("No item captured yet. Hover an inventory or stash item.");
            return;
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Clear captured item"))
        {
            cachedHoveredItem = null;
            hovered = null;
            ImGui.TextUnformatted("Captured item cleared.");
            return;
        }

        ImGui.TextWrapped("Captured item stays selected while you move the cursor into ModFinder. Hover another item to replace it.");
        ImGui.Text($"Item path: {hovered.Path}");
        ImGui.Text($"Entity address: 0x{hovered.Address.ToInt64():X}");

        string baseId = string.Empty;
        if (hovered.TryGetComponent<Base>(out var baseComponent))
        {
            baseId = baseComponent.InternalName ?? string.Empty;
            ImGui.Text($"Base: {baseComponent.BaseItemName}");
            ImGui.Text($"Base item ID: {(string.IsNullOrWhiteSpace(baseId) ? "(unavailable)" : baseId)}");


        }

        var displayedGroups = 0;
        if (hovered.TryGetComponent<Mods>(out var modsComponent))
        {
            ImGui.Text($"Rarity: {modsComponent.Rarity}");
            // Read the complete runtime vectors once. The compact view uses translated
            // descriptions only when ExileData's stat count exactly matches the vector.
            var runtimeValuesByGroup = TryReadCompactRuntimeValues(modsComponent);
            displayedGroups += DrawLiveModGroup("Implicit mods", modsComponent.ImplicitMods, runtimeValuesByGroup.Implicit);
            displayedGroups += DrawLiveModGroup("Explicit mods", modsComponent.ExplicitMods, runtimeValuesByGroup.Explicit);
            displayedGroups += DrawLiveModGroup("Enchant mods", modsComponent.EnchantMods, runtimeValuesByGroup.Enchant);
            displayedGroups += DrawLiveModGroup("Hellscape / Crucible mods", modsComponent.HellscapeMods, runtimeValuesByGroup.Hellscape);

            // Keep full vectors, stat definitions and aggregate Waystone totals in the
            // expandable developer diagnostics section.
            DrawCompleteRuntimeModifierValues(modsComponent);
        }


        if (displayedGroups == 0)
            ImGui.TextUnformatted("GameHelper2 did not expose any modifier groups for this item.");
    }

    private Entity? GetHoveredItem()
    {
        if (DateTime.UtcNow < nextHoveredItemScanUtc)
            return cachedHoveredItem;

        nextHoveredItemScanUtc = DateTime.UtcNow.AddMilliseconds(100);
        Entity? newlyHoveredItem = FindHoveredUiItem();

        // MouseOverEntity covers ground-world entities; inventory and stash slots
        // are separate UI item entities and are found by the UI-slot scan above.
        if (newlyHoveredItem == null)
        {
            var mouseOverEntity = Core.States.InGameStateObject?.MouseOverEntity;
            if (mouseOverEntity != null &&
                mouseOverEntity.IsValid &&
                mouseOverEntity.EntityType == EntityTypes.Item)
                newlyHoveredItem = mouseOverEntity;
        }

        // Preserve the last successfully captured item when the cursor moves onto
        // ModFinder, so the user can expand and read its modifier details.
        if (newlyHoveredItem != null)
            cachedHoveredItem = newlyHoveredItem;
        else if (cachedHoveredItem != null && !cachedHoveredItem.IsValid)
            cachedHoveredItem = null;

        return cachedHoveredItem;
    }

    private Item? FindHoveredUiItem()
    {
        var gameUi = Core.States.InGameStateObject?.GameUi;
        if (gameUi == null)
            return null;

        var mouse = ImGui.GetMousePos();
        var visited = new HashSet<long>();
        return FindHoveredUiItem(gameUi.LeftPanel, mouse, 0, visited)
            ?? FindHoveredUiItem(gameUi.RightPanel, mouse, 0, visited);
    }

    private Item? FindHoveredUiItem(
        UiElementBase? node,
        Vector2 mouse,
        int depth,
        HashSet<long> visited)
    {
        if (node == null || node.Address == IntPtr.Zero || depth > 14 || visited.Count >= 1800)
            return null;
        if (!visited.Add(node.Address.ToInt64()))
            return null;

        try
        {
            if (!node.IsVisible)
                return null;

            var position = node.Position;
            var size = node.Size;
            var containsMouse =
                size.X > 0 && size.Y > 0 &&
                mouse.X >= position.X && mouse.X <= position.X + size.X &&
                mouse.Y >= position.Y && mouse.Y <= position.Y + size.Y;

            // Prefer the deepest matching UI node: its item pointer is less likely
            // to be confused with a parent container's unrelated data.
            for (var i = node.TotalChildrens - 1; i >= 0; i--)
            {
                var found = FindHoveredUiItem(node[i], mouse, depth + 1, visited);
                if (found != null)
                    return found;
            }

            if (!containsMouse || !TryReadUiItemPointer(node.Address, out var itemAddress))
                return null;

            var item = Activator.CreateInstance(
                typeof(Item),
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new object[] { itemAddress },
                null) as Item;

            if (item == null || !item.IsValid ||
                !item.Path.StartsWith("Metadata/Items", StringComparison.Ordinal))
                return null;

            return item;
        }
        catch
        {
            // UI trees can be rebuilt while panels open/close; skip stale nodes.
            return null;
        }
    }

    private bool TryReadUiItemPointer(IntPtr uiElementAddress, out IntPtr itemAddress)
    {
        itemAddress = IntPtr.Zero;
        if (handle == null)
            InitializeReader();
        if (handle == null)
            return false;

        try
        {
            tryReadPointerMethod ??= handle.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(method => method.Name == "TryReadMemory" &&
                                 method.IsGenericMethod &&
                                 method.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(IntPtr));

            object?[] arguments = { uiElementAddress + UiElementItemAddressOffset, IntPtr.Zero };
            var success = tryReadPointerMethod.Invoke(handle, arguments) is true;
            if (success && arguments[1] is IntPtr candidate &&
                candidate != IntPtr.Zero &&
                (ulong)candidate.ToInt64() >= 0x10000 &&
                (ulong)candidate.ToInt64() <= 0x7FFFFFFFFFFF)
            {
                itemAddress = candidate;
                return true;
            }
        }
        catch
        {
            // The slot may not contain an item pointer; this is normal for empty slots.
        }

        return false;
    }

    private void DrawCompleteRuntimeModifierValues(Mods modsComponent)
    {
        if (handle == null)
            InitializeReader();
        if (handle == null)
        {
            ImGui.TextUnformatted("Full modifier-value diagnostics unavailable: memory reader is not initialized.");
            return;
        }

        try
        {
            var data = ReadMemory<ModsOffsets>(modsComponent.Address);
            ImGui.Separator();
            if (!ImGui.TreeNode("Advanced diagnostics — complete raw modifier values"))
                return;

            ImGui.TextWrapped("Compares each complete runtime Values vector with the matching ExileData stat definitions. The counts and ordering are diagnostic only; no value-to-stat mapping is assumed.");

            DrawRawModifierValueGroup("Implicit", data.Details0.Mods.ImplicitMods, modsComponent.ImplicitMods);

            // Waystone area bonuses are hidden contributions on both explicit
            // and implicit modifiers. Sum both groups independently of GameHelper's
            // aggregate-stat API; this is the same model used by Search Builder.
            var aggregateWaystoneBonuses = new Dictionary<string, long>(StringComparer.Ordinal);
            DrawRawModifierValueGroup("Explicit", data.Details0.Mods.ExplicitMods, modsComponent.ExplicitMods, aggregateTotals: aggregateWaystoneBonuses);
            DrawRawModifierValueGroup("Implicit", data.Details0.Mods.ImplicitMods, modsComponent.ImplicitMods, aggregateTotals: aggregateWaystoneBonuses);
            DrawAggregateWaystoneBonuses(aggregateWaystoneBonuses);
            ImGui.TreePop();
        }
        catch (Exception ex)
        {
            ImGui.TextWrapped($"Full modifier-value diagnostics failed safely: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void DrawRawModifierValueGroup(
        string label,
        StdVector vector,
        List<(string name, (float value0, float value1) values)> displayedMods,
        StdVector additionalVector = default,
        Dictionary<string, long>? aggregateTotals = null)
    {
        const int maxMods = 128;
        const int maxValuesPerMod = 16;
        var elementSize = System.Runtime.InteropServices.Marshal.SizeOf<ModArrayStruct>();
        var count = vector.TotalElements(elementSize) + additionalVector.TotalElements(elementSize);
        if (count < 0 || count > maxMods)
        {
            ImGui.Text($"{label}: rejected unexpected modifier count ({count}).");
            return;
        }

        if (count == 0)
        {
            ImGui.Text($"{label}: no raw modifiers.");
            return;
        }

        var rawMods = ReadVector<ModArrayStruct>(vector)
            .Concat(additionalVector.TotalElements(elementSize) > 0
                ? ReadVector<ModArrayStruct>(additionalVector)
                : Array.Empty<ModArrayStruct>())
            .ToArray();
        if (rawMods.Length != count)
        {
            ImGui.Text($"{label}: raw read incomplete ({rawMods.Length}/{count}).");
            return;
        }

        var visible = rawMods.Where(mod => mod.ModsPtr != IntPtr.Zero).ToArray();
        if (visible.Length != displayedMods.Count)
        {
            ImGui.Text($"{label}: count mismatch; raw={visible.Length}, GameHelper={displayedMods.Count}. Names were not paired.");
            return;
        }

        if (!ImGui.TreeNode($"{label} raw values ({visible.Length})"))
            return;

        for (var i = 0; i < visible.Length; i++)
        {
            var raw = visible[i];
            var valuesCount = raw.Values.TotalElements(sizeof(int));
            if (valuesCount < 0 || valuesCount > maxValuesPerMod)
            {
                ImGui.BulletText($"{displayedMods[i].name}: rejected unexpected value count ({valuesCount}).");
                continue;
            }

            var values = valuesCount == 0 ? Array.Empty<int>() : ReadVector<int>(raw.Values);
            if (values.Length != valuesCount)
            {
                ImGui.BulletText($"{displayedMods[i].name}: raw value read incomplete ({values.Length}/{valuesCount}).");
                continue;
            }

            var modName = displayedMods[i].name;
            if (aggregateTotals != null &&
                exileDataSnapshot != null &&
                exileDataSnapshot.Modifiers.TryGetValue(modName, out var aggregateModifier))
            {
                AccumulateWaystoneAreaBonuses(aggregateModifier, values, aggregateTotals);
            }

            var fullValues = values.Length == 0
                ? $"Value0={raw.Value0}; Values=[]"
                : $"Value0={raw.Value0}; Values=[{string.Join(", ", values)}]";
            ImGui.BulletText($"{modName}: {fullValues}");

            if (exileDataSnapshot != null &&
                exileDataSnapshot.Modifiers.TryGetValue(modName, out var exileModifier) &&
                exileModifier.Raw["stats"] is JsonArray statArray)
            {
                ImGui.Indent();
                ImGui.Text($"ExileData stat definitions: {statArray.Count} | runtime Values: {values.Length}");
                for (var statIndex = 0; statIndex < statArray.Count; statIndex++)
                {
                    if (statArray[statIndex] is not JsonObject stat)
                        continue;

                    var statId = stat["id"]?.ToString() ?? "(missing stat ID)";
                    var min = stat["min"]?.ToString() ?? "?";
                    var max = stat["max"]?.ToString() ?? "?";
                    ImGui.BulletText($"Stat {statIndex + 1}: {statId} [{min}–{max}]");
                }

                ImGui.TextUnformatted("Translated modifier text using runtime values:");
                foreach (var line in exileDataSnapshot.FormatModifierStats(exileModifier, values))
                {
                    ImGui.Bullet();
                    ImGui.SameLine();
                    ImGui.TextUnformatted(line);
                }

                ImGui.Unindent();
            }
            else
            {
                ImGui.Indent();
                ImGui.TextUnformatted("No exact ExileData stat-definition match for this runtime modifier ID.");
                ImGui.Unindent();
            }
        }

        ImGui.TreePop();
    }

    private static readonly IReadOnlyDictionary<string, string> WaystoneAreaBonusLabels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["map_map_item_drop_chance_+%_final_from_map"] = "Waystone Drop Chance",
            ["map_pack_size_+%_final_from_map"] = "Pack Size",
            ["map_monster_potency_+%_final_from_map"] = "Monster Effectiveness",
            ["map_item_drop_rarity_+%_final_from_map"] = "Item Rarity",
            ["map_number_of_magic_and_rare_packs_+%_final_and_rare_monster_modifiers_chance_+%_final_from_map"] = "Monster Rarity"
        };

    private static bool IsWaystoneAggregateBonusLine(string line) =>
        line.Contains("Waystones found in Area", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Pack size", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Effectiveness", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Rarity of Items found in this Area", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Monster Rarity", StringComparison.OrdinalIgnoreCase);

    private static void AccumulateWaystoneAreaBonuses(
        ExileDataModifier modifier,
        IReadOnlyList<int> runtimeValues,
        Dictionary<string, long> totals)
    {
        if (modifier.Raw["stats"] is not JsonArray stats ||
            stats.Count != runtimeValues.Count)
            return;

        // Keep dummy slots in the index mapping. They are ignored only as
        // aggregate contributions, after each runtime value has its stat ID.
        for (var index = 0; index < stats.Count; index++)
        {
            if (stats[index] is not JsonObject stat)
                continue;
            if (stat["id"] is not JsonValue idNode ||
                !idNode.TryGetValue<string>(out var statId))
                continue;

            var canonicalId = statId
                .Replace("_+_", "_+%_", StringComparison.Ordinal)
                .Replace("_-_", "_-%_", StringComparison.Ordinal);

            if (!WaystoneAreaBonusLabels.ContainsKey(canonicalId))
                continue;

            totals.TryGetValue(canonicalId, out var current);
            totals[canonicalId] = current + runtimeValues[index];
        }
    }

    private static void DrawAggregateWaystoneBonuses(IReadOnlyDictionary<string, long> totals)
    {
        if (totals.Count == 0)
            return;

        if (!ImGui.TreeNode("Aggregate Waystone area bonuses (experimental)"))
            return;

        ImGui.TextWrapped("Totals are summed from matching stat IDs across explicit and implicit modifiers. Enchant and Hellscape/Crucible groups are intentionally excluded. A contribution is included only when its runtime values can be mapped unambiguously to the ExileData stat definitions.");
        foreach (var entry in WaystoneAreaBonusLabels)
        {
            if (totals.TryGetValue(entry.Key, out var value))
                ImGui.BulletText($"{entry.Value}: {value}%");
        }

        ImGui.TreePop();
    }

    private sealed record CompactRuntimeValues(
        Dictionary<string, int[]> Implicit,
        Dictionary<string, int[]> Explicit,
        Dictionary<string, int[]> Enchant,
        Dictionary<string, int[]> Hellscape);

    private CompactRuntimeValues TryReadCompactRuntimeValues(Mods modsComponent)
    {
        var empty = new CompactRuntimeValues(
            new(StringComparer.Ordinal), new(StringComparer.Ordinal),
            new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        try
        {
            if (handle == null)
                InitializeReader();
            if (handle == null)
                return empty;

            var data = ReadMemory<ModsOffsets>(modsComponent.Address);
            return new CompactRuntimeValues(
                ReadCompactRuntimeGroup(data.Details0.Mods.ImplicitMods, modsComponent.ImplicitMods),
                ReadCompactRuntimeGroup(data.Details0.Mods.ExplicitMods, modsComponent.ExplicitMods),
                ReadCompactRuntimeGroup(data.Details0.Mods.EnchantMods, modsComponent.EnchantMods),
                ReadCompactRuntimeGroup(data.Details0.Mods.HellscapeMods, modsComponent.HellscapeMods,
                    data.Details0.Mods.CrucibleMods));
        }
        catch
        {
            // The compact list falls back to GameHelper's public values; diagnostics
            // below still report their own detailed read errors.
            return empty;
        }
    }

    private Dictionary<string, int[]> ReadCompactRuntimeGroup(
        StdVector vector,
        List<(string name, (float value0, float value1) values)> displayedMods,
        StdVector additionalVector = default)
    {
        var result = new Dictionary<string, int[]>(StringComparer.Ordinal);
        const int maxMods = 128;
        const int maxValuesPerMod = 16;
        var elementSize = System.Runtime.InteropServices.Marshal.SizeOf<ModArrayStruct>();
        var additionalCount = additionalVector.TotalElements(elementSize);
        var count = vector.TotalElements(elementSize) + additionalCount;
        if (count <= 0 || count > maxMods)
            return result;

        var rawMods = ReadVector<ModArrayStruct>(vector)
            .Concat(additionalCount > 0
                ? ReadVector<ModArrayStruct>(additionalVector)
                : Array.Empty<ModArrayStruct>())
            .Where(mod => mod.ModsPtr != IntPtr.Zero)
            .ToArray();
        if (rawMods.Length != displayedMods.Count)
            return result;

        for (var index = 0; index < rawMods.Length; index++)
        {
            var valueCount = rawMods[index].Values.TotalElements(sizeof(int));
            if (valueCount < 0 || valueCount > maxValuesPerMod)
                continue;
            var values = valueCount == 0 ? Array.Empty<int>() : ReadVector<int>(rawMods[index].Values);
            if (values.Length == valueCount)
                result[displayedMods[index].name] = values;
        }

        return result;
    }

    private int DrawLiveModGroup(
        string label,
        List<(string name, (float value0, float value1) values)> mods,
        IReadOnlyDictionary<string, int[]>? runtimeValues = null)
    {
        if (mods == null || mods.Count == 0)
            return 0;

        if (ImGui.TreeNode($"{label} ({mods.Count})"))
        {
            foreach (var (name, values) in mods)
            {
                if (exileDataSnapshot != null &&
                    runtimeValues != null &&
                    runtimeValues.TryGetValue(name, out var fullValues) &&
                    exileDataSnapshot.Modifiers.TryGetValue(name, out var modifier))
                {
                    var translatedLines = exileDataSnapshot.FormatModifierStats(modifier, fullValues);
                    if (translatedLines.Count > 0 &&
                        !translatedLines.Any(line => line.StartsWith("Runtime/stat count mismatch", StringComparison.Ordinal)))
                    {
                        // Waystone area-wide bonuses are already represented by the
                        // map's aggregate totals. Keep their individual contributions
                        // in Advanced diagnostics, but avoid repeating them under each
                        // explicit modifier in this compact view.
                        var compactLines = translatedLines
                            .Where(line => !IsWaystoneAggregateBonusLine(line))
                            .ToArray();

                        foreach (var line in compactLines)
                        {
                            ImGui.Bullet();
                            ImGui.SameLine();
                            ImGui.TextUnformatted(line);
                        }
                        if (compactLines.Length == 0)
                            ImGui.TextUnformatted("(Area bonus contribution shown in map totals)");
                        continue;
                    }
                }

                // Safe fallback when the raw vector or an exact ExileData mapping is
                // unavailable. Do not infer hidden values from the two public floats.
                var valueText = FormatLiveModValues(values);
                ImGui.Bullet();
                ImGui.SameLine();
                ImGui.TextUnformatted(string.IsNullOrWhiteSpace(valueText)
                    ? name
                    : $"{name} — {valueText}");
            }

            ImGui.TreePop();
        }

        return mods.Count;
    }

    private static string FormatLiveModValues((float value0, float value1) values)
    {
        static string Format(float value) =>
            float.IsNaN(value)
                ? string.Empty
                : Math.Abs(value - MathF.Round(value)) < 0.001f
                    ? ((int)MathF.Round(value)).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        var first = Format(values.value0);
        var second = Format(values.value1);
        if (string.IsNullOrEmpty(first))
            return second;
        return string.IsNullOrEmpty(second) ? first : $"{first}, {second}";
    }

    private void InitializeReader()
    {
        try
        {
            var property = Core.Process.GetType().GetProperty(
                "Handle", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            handle = property?.GetValue(Core.Process);
            status = handle == null ? "Could not obtain process memory handle." : "Memory reader initialized.";
        }
        catch (Exception ex)
        {
            handle = null;
            status = $"Reader initialization failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    // The stash UI is absent while the stash is closed. Treat that as a normal
    // state for stash-tab discovery rather than surfacing GetRoot's diagnostic exception.
    private IntPtr GetStashRoot()
    {
        var gameUi = Core.States.InGameStateObject.GameUi;
        if (gameUi == null || gameUi.Address == IntPtr.Zero)
            return IntPtr.Zero;

        var leftPanel = gameUi.LeftPanel;
        if (leftPanel == null || leftPanel.Address == IntPtr.Zero)
            return IntPtr.Zero;

        return leftPanel.Address;
    }

    private IntPtr GetRoot()
    {
        var gameUi = Core.States.InGameStateObject.GameUi;
        if (gameUi == null || gameUi.Address == IntPtr.Zero)
            throw new InvalidOperationException("Game UI unavailable. Open the game UI and try again.");

        var root = gameUi.LeftPanel.Address;
        if (root == IntPtr.Zero)
            throw new InvalidOperationException("GameUi.LeftPanel has a null address.");

        rootAddress = $"0x{root.ToInt64():X}";
        return root;
    }


    private void ScanActiveStash()
    {
        report.Clear();
        nodesScanned = 0;
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) return;

            var root = GetRoot();
            var scanner = new StashScanDiagnostic(handle);
            var scanLines = scanner.Run(root);
            report.AddRange(scanLines);
            nodesScanned = scanner.NodesScanned;
            status = scanner.Status;
        }
        catch (Exception ex)
        {
            status = $"Stash scan failed: {ex.GetType().Name}: {ex.Message}";
            report.Add(status);
        }
    }

    private void InspectSelectedNode(bool includeChildren)
    {
        report.Clear();
        nodesScanned = 0;
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) return;

            var address = GetRoot();
            var parts = ParsePath(selectedPath);
            foreach (var index in parts)
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                if (index < 0 || index >= children.Length)
                    throw new IndexOutOfRangeException(
                        $"Path segment {index} is invalid. Node has {children.Length} children.");
                address = children[index];
                if (address == IntPtr.Zero)
                    throw new InvalidOperationException($"Path segment {index} resolved to a null address.");
            }

            report.Add($"Selected path: {selectedPath}");
            report.Add("Fields are read from GameOffsets.Objects.UiElement.UiElementBaseOffset (v1.5.11).");
            report.Add("");
            DumpNode(address, selectedPath);

            if (includeChildren)
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                report.Add("");
                report.Add($"Immediate children ({children.Length}):");
                for (var i = 0; i < children.Length; i++)
                {
                    if (children[i] != IntPtr.Zero)
                        DumpNode(children[i], $"{selectedPath}/{i}");
                    else
                        report.Add($"{selectedPath}/{i} | NULL");
                }
            }

            status = $"Node inspection complete. {nodesScanned} node(s) inspected.";
        }
        catch (Exception ex)
        {
            status = $"Node inspection failed: {ex.GetType().Name}: {ex.Message}";
            report.Add(status);
        }
    }

    private void ScanSubtree()
    {
        report.Clear();
        nodesScanned = 0;
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) return;

            var root = GetRoot();
            var address = root;
            var parts = ParsePath(selectedPath);
            foreach (var index in parts)
            {
                var parentData = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(parentData.ChildrensPtr);
                if (index < 0 || index >= children.Length)
                    throw new IndexOutOfRangeException(
                        $"Path segment {index} is invalid. Node has {children.Length} children.");
                address = children[index];
                if (address == IntPtr.Zero)
                    throw new InvalidOperationException($"Path segment {index} resolved to a null address.");
            }

            report.Add("Mod Finder — UI subtree scan");
            report.Add($"Root path: {selectedPath}");
            report.Add("Each node includes its UI metadata and immediate child count.");
            report.Add("Scan limits: maximum depth 8, maximum 500 nodes.");
            report.Add("");
            WalkSubtree(address, selectedPath, 0, new HashSet<long>());
            status = $"Subtree scan complete. {nodesScanned} node(s) inspected.";
        }
        catch (Exception ex)
        {
            status = $"Subtree scan failed: {ex.GetType().Name}: {ex.Message}";
            report.Add(status);
        }
    }

    private void WalkSubtree(IntPtr address, string path, int depth, HashSet<long> visited)
    {
        if (address == IntPtr.Zero || depth > 8 || nodesScanned >= 500)
            return;

        if (!visited.Add(address.ToInt64()))
        {
            report.Add($"[{path}] SKIPPED: repeated node address 0x{address.ToInt64():X}");
            return;
        }

        try
        {
            DumpNode(address, path);
            report.Add("");
            var data = ReadMemory<UiElementBaseOffset>(address);
            var children = ReadVector<IntPtr>(data.ChildrensPtr);
            for (var i = 0; i < children.Length && nodesScanned < 500; i++)
            {
                if (children[i] == IntPtr.Zero)
                {
                    report.Add($"[{path}/{i}] NULL");
                    continue;
                }

                WalkSubtree(children[i], $"{path}/{i}", depth + 1, visited);
            }
        }
        catch (Exception ex)
        {
            report.Add($"[{path}] READ ERROR: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ScanStringIds()
    {
        report.Clear();
        nodesScanned = 0;
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) return;

            report.Add("Nodes with non-empty StringIdPtr metadata");
            report.Add("Note: this reports the StdWString header only, not decoded text.");
            report.Add("");
            WalkForStringIds(GetRoot(), "root", 0);
            status = $"StringId metadata scan complete. {nodesScanned} node(s) visited.";
        }
        catch (Exception ex)
        {
            status = $"StringId scan failed: {ex.GetType().Name}: {ex.Message}";
            report.Add(status);
        }
    }

    private void WalkForStringIds(IntPtr address, string path, int depth)
    {
        if (address == IntPtr.Zero || depth > 12 || nodesScanned >= 1000)
            return;

        try
        {
            var data = ReadMemory<UiElementBaseOffset>(address);
            var children = ReadVector<IntPtr>(data.ChildrensPtr);
            var visible = UiElementBaseFuncs.IsVisibleChecker(data.Flags);
            if (data.StringIdPtr.Length > 0 || data.StringIdPtr.Buffer != IntPtr.Zero)
            {
                report.Add($"{path} | length={data.StringIdPtr.Length} | capacity={data.StringIdPtr.Capacity} | buffer=0x{data.StringIdPtr.Buffer.ToInt64():X} | visible={visible} | children={children.Length} | address=0x{address.ToInt64():X}");
            }
            nodesScanned++;
            for (var i = 0; i < children.Length && nodesScanned < 1000; i++)
                WalkForStringIds(children[i], $"{path}/{i}", depth + 1);
        }
        catch (Exception ex)
        {
            report.Add($"{path} | READ ERROR: {ex.GetType().Name}: {ex.Message}");
            nodesScanned++;
        }
    }


    private void InspectRuntimeObject()
    {
        report.Clear();
        nodesScanned = 0;
        try
        {
            object? current = null;
            Type currentType = typeof(Core);
            var segments = runtimeObjectPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (segments.Length == 0 || !string.Equals(segments[0], "Core", StringComparison.Ordinal))
                throw new FormatException("Path must start with Core, e.g. Core.States.InGameStateObject.GameUi.LeftPanel.childrenCache[0].");

            report.Add("Mod Finder — Runtime Object Explorer");
            report.Add($"Object path: {runtimeObjectPath}");
            report.Add("Supports member paths and indexed arrays/lists/indexers, e.g. LeftPanel.childrenCache[0] or LeftPanel.Item[0].");
            report.Add("");

            for (var i = 1; i < segments.Length; i++)
            {
                var match = Regex.Match(segments[i], @"^(?<name>[^\[]+)(?:\[(?<index>\d+)\])?$");
                if (!match.Success)
                    throw new FormatException($"Invalid path segment '{segments[i]}'. Use MemberName or MemberName[index].");

                var name = match.Groups["name"].Value;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static |
                                           BindingFlags.Public | BindingFlags.NonPublic;
                object? next = null;
                var property = currentType.GetProperty(name, flags);
                if (property != null)
                {
                    var getter = property.GetMethod;
                    if (getter == null)
                        throw new InvalidOperationException($"Property '{name}' has no getter.");
                    if (!getter.IsStatic && current == null)
                        throw new InvalidOperationException($"'{string.Join(".", segments.Take(i))}' resolved to null.");
                    if (match.Groups["index"].Success)
                    {
                        var index = int.Parse(match.Groups["index"].Value);
                        if (property.GetIndexParameters().Length == 1)
                            next = property.GetValue(getter.IsStatic ? null : current, new object[] { index });
                        else
                        {
                            var container = property.GetValue(getter.IsStatic ? null : current);
                            next = GetIndexedValue(container, index, name);
                        }
                    }
                    else
                    {
                        if (property.GetIndexParameters().Length != 0)
                            throw new InvalidOperationException($"Property '{name}' is an indexer; specify [index].");
                        next = property.GetValue(getter.IsStatic ? null : current);
                    }
                }
                else
                {
                    var field = currentType.GetField(name, flags);
                    if (field == null)
                        throw new MissingMemberException(currentType.FullName, name);
                    if (!field.IsStatic && current == null)
                        throw new InvalidOperationException($"'{string.Join(".", segments.Take(i))}' resolved to null.");
                    next = field.GetValue(field.IsStatic ? null : current);
                    if (match.Groups["index"].Success)
                        next = GetIndexedValue(next, int.Parse(match.Groups["index"].Value), name);
                }

                if (next == null)
                    throw new InvalidOperationException($"'{string.Join(".", segments.Take(i + 1))}' resolved to null.");
                current = next;
                currentType = current.GetType();
            }

            if (current == null)
                throw new InvalidOperationException("The selected path resolved to null.");

            DumpManagedObject(current);
            status = $"Runtime object inspected: {current.GetType().FullName}";
        }
        catch (Exception ex)
        {
            status = $"Runtime object inspection failed: {ex.GetType().Name}: {ex.Message}";
            report.Add(status);
        }
    }

    private static object? GetIndexedValue(object? container, int index, string memberName)
    {
        if (container == null)
            throw new InvalidOperationException($"'{memberName}' resolved to null before indexing.");
        if (container is Array array)
        {
            if (index < 0 || index >= array.Length)
                throw new IndexOutOfRangeException($"{memberName}[{index}] is outside array length {array.Length}.");
            return array.GetValue(index);
        }
        if (container is IList list)
        {
            if (index < 0 || index >= list.Count)
                throw new IndexOutOfRangeException($"{memberName}[{index}] is outside collection count {list.Count}.");
            return list[index];
        }
        var indexer = container.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(p => p.GetIndexParameters().Length == 1 &&
                                 p.GetIndexParameters()[0].ParameterType == typeof(int));
        if (indexer != null)
            return indexer.GetValue(container, new object[] { index });
        throw new InvalidOperationException($"'{memberName}' is {container.GetType().FullName}, not an indexable array/list/indexer.");
    }

    private void DumpManagedObject(object instance)
    {
        var type = instance.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static |
                                   BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        report.Add($"Resolved type: {type.FullName}");
        report.Add($"Assembly: {type.Assembly.GetName().Name}");
        report.Add($"Base type: {type.BaseType?.FullName ?? "(none)"}");
        report.Add("");

        var hierarchy = new List<Type>();
        for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            hierarchy.Add(t);

        foreach (var declaringType in hierarchy)
        {
            report.Add($"--- Declared members: {declaringType.FullName} ---");

            foreach (var field in declaringType.GetFields(flags).OrderBy(f => f.Name))
            {
                string valueText = "";
                try
                {
                    var value = field.GetValue(field.IsStatic ? null : instance);
                    valueText = FormatMemberValue(value);
                }
                catch (Exception ex)
                {
                    valueText = $" = <read failed: {ex.GetType().Name}>";
                }
                report.Add($"FIELD {(field.IsPublic ? "public" : "nonpublic")} {field.FieldType.FullName} {field.Name}{valueText}");
            }

            foreach (var property in declaringType.GetProperties(flags).OrderBy(p => p.Name))
            {
                var getter = property.GetMethod;
                var access = getter == null ? "no-getter" : getter.IsPublic ? "public" : "nonpublic";
                var indexer = property.GetIndexParameters().Length > 0;
                var valueText = "";
                if (!indexer && getter != null)
                {
                    try
                    {
                        var value = property.GetValue(getter.IsStatic ? null : instance);
                        valueText = FormatMemberValue(value);
                    }
                    catch (Exception ex)
                    {
                        valueText = $" = <read failed: {ex.GetType().Name}>";
                    }
                }
                report.Add($"PROPERTY {access} {property.PropertyType.FullName} {property.Name}{(indexer ? " [indexer]" : "")}{valueText}");
            }
            report.Add("");
        }
    }

    private static string FormatMemberValue(object? value)
    {
        if (value == null) return " = null";
        if (IsSimpleDiagnosticType(value.GetType())) return $" = {FormatDiagnosticValue(value)}";
        if (value is Array array)
        {
            var parts = new List<string>();
            var limit = Math.Min(array.Length, 24);
            for (var i = 0; i < limit; i++)
            {
                var element = array.GetValue(i);
                parts.Add($"[{i}]={(element == null ? "null" : IsSimpleDiagnosticType(element.GetType()) ? FormatDiagnosticValue(element) : element.GetType().Name)}");
            }
            var suffix = array.Length > limit ? $", … ({array.Length - limit} more)" : "";
            return $" = Array[{array.Length}] {{ {string.Join(", ", parts)}{suffix} }}";
        }
        if (value is ICollection collection)
            return $" = {value.GetType().Name}[Count={collection.Count}]";
        return $" = <{value.GetType().FullName}>";
    }

    private static bool IsSimpleDiagnosticType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsPrimitive || underlying.IsEnum ||
               underlying == typeof(string) || underlying == typeof(IntPtr) ||
               underlying == typeof(UIntPtr) || underlying == typeof(decimal) ||
               underlying == typeof(Guid);
    }

    private static string FormatDiagnosticValue(object? value)
    {
        if (value == null) return "null";
        if (value is IntPtr ptr) return $"0x{ptr.ToInt64():X}";
        if (value is UIntPtr uptr) return $"0x{uptr.ToUInt64():X}";
        return value.ToString() ?? "(no value)";
    }

    private void DumpNode(IntPtr address, string path)
    {
        var data = ReadMemory<UiElementBaseOffset>(address);
        var children = ReadVector<IntPtr>(data.ChildrensPtr);
        var visible = UiElementBaseFuncs.IsVisibleChecker(data.Flags);
        report.Add($"[{path}]");
        report.Add($"  Address: 0x{address.ToInt64():X}");
        report.Add($"  Self: 0x{data.Self.ToInt64():X}");
        report.Add($"  Vtable: 0x{data.Vtable.ToInt64():X}");
        report.Add($"  Parent: 0x{data.ParentPtr.ToInt64():X}");
        report.Add($"  Children: {children.Length}");
        report.Add($"  Visible flag: {visible}");
        report.Add($"  Flags: 0x{data.Flags:X8}");
        report.Add($"  RelativePosition: ({data.RelativePosition.X}, {data.RelativePosition.Y})");
        report.Add($"  PositionModifier: ({data.PositionModifier.X}, {data.PositionModifier.Y})");
        report.Add($"  UnscaledSize: ({data.UnscaledSize.X}, {data.UnscaledSize.Y})");
        report.Add($"  ScaleIndex: {data.ScaleIndex}");
        report.Add($"  LocalScaleMultiplier: {data.LocalScaleMultiplier}");
        report.Add($"  BackgroundColor: 0x{data.BackgroundColor:X8}");
        report.Add($"  StringIdPtr: buffer=0x{data.StringIdPtr.Buffer.ToInt64():X}, length={data.StringIdPtr.Length}, capacity={data.StringIdPtr.Capacity}");
        nodesScanned++;
    }

    private static int[] ParsePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Trim() == "root")
            return Array.Empty<int>();

        var normalized = path.Trim();
        if (normalized.StartsWith("root/", StringComparison.OrdinalIgnoreCase))
            normalized = normalized[5..];

        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Select(p => int.TryParse(p, out var value)
            ? value
            : throw new FormatException($"Invalid path segment '{p}'. Use numeric child indexes, e.g. root/2/0/1.")).ToArray();
    }

    private T ReadMemory<T>(IntPtr address) where T : unmanaged
    {
        var method = handle!.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .First(m => m.Name == "ReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 1)
            .MakeGenericMethod(typeof(T));
        return (T)method.Invoke(handle, new object[] { address })!;
    }

    private T[] ReadVector<T>(StdVector vector) where T : unmanaged
    {
        if (!vectorMethods.TryGetValue(typeof(T), out var method))
        {
            method = handle!.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(m => m.Name == "ReadStdVector" && m.IsGenericMethod)
                .MakeGenericMethod(typeof(T));
            vectorMethods[typeof(T)] = method;
        }
        return (T[])method.Invoke(handle, new object[] { vector })!;
    }
}
