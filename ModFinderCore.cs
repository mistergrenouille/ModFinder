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
using System.Collections.Concurrent;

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
    private string searchProfileName = "New profile";
    private int selectedSearchProfileIndex = -1;
    private string crossBaseModifierSearchText = string.Empty;
    private string crossBaseStatIdSearchText = string.Empty;
    private bool crossBaseRequireAllStatIds = true;
    private bool crossBaseIncludeExplicit = true;
    private bool crossBaseIncludeImplicit = true;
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
    private int explicitMinimumRequiredLevel;
    private int explicitMaximumRequiredLevel;
    private int explicitModifierPage;
    private int implicitModifierPage;
    private const int ModifierEntriesPerPage = 30;
    private string? uiRenderError;

    public override string GetDescription() =>
        "Mod Finder diagnostic: inspect UI nodes and GameHelper runtime object wrappers.";

    public override void OnEnable(bool isGameOpened)
    {
        status = isGameOpened ? "Enabled; ready to inspect UI nodes." : "Enabled; waiting for game.";
        LoadSettings();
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
        DrawHoveredItemInspector();
        ImGui.TextUnformatted("Mod Finder — Runtime & UI Inspector");
        ImGui.Separator();
        ImGui.TextWrapped("Inspect a node by its path from GameUi.LeftPanel. The inspector reads the v1.5.11 UiElementBaseOffset fields and its child addresses. It does not modify game memory.");
        ImGui.Text($"Status: {status}");
        ImGui.Text($"LeftPanel address: {rootAddress}");
        ImGui.Text($"Nodes inspected: {nodesScanned}");

        ImGui.Separator();
        ImGui.TextUnformatted("ExileData — PoE2 item and modifier database");
        ImGui.TextWrapped("Import the latest published PoE2 dataset. Base implicits and explicit modifier pools are indexed separately.");
        ImGui.Text($"Import status: {exileDataStatus}");

        if (exileDataImportTask == null)
        {
            if (ImGui.Button("Import / update ExileData"))
                StartExileDataImport();
        }
        else
        {
            ImGui.TextUnformatted("Import is running; the UI remains responsive.");
            if (ImGui.Button("Cancel ExileData import"))
                exileDataCancellation?.Cancel();
        }

        if (exileDataSnapshot != null)
        {
            var tabletMatches = exileDataSnapshot.Bases.Values.Count(b =>
                b.ItemClassId.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                b.ItemClassName.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                b.Tags.Any(tag => tag.Contains("tablet", StringComparison.OrdinalIgnoreCase)));
            var waystoneMatches = exileDataSnapshot.Bases.Values.Count(b =>
                b.ItemClassId.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                b.ItemClassName.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                b.Tags.Any(tag => tag.Contains("waystone", StringComparison.OrdinalIgnoreCase)));
            var implicitCount = exileDataSnapshot.ImplicitReferenceCount;
            var basesWithPools = exileDataSnapshot.BasesWithModifierPools;
            var basesWithoutPools = exileDataSnapshot.BasesWithoutModifierPools;

            ImGui.Text($"Dataset: PoE2 {exileDataSnapshot.GameVersion} (imported {exileDataSnapshot.ImportedAt.LocalDateTime:g})");
            ImGui.Text($"Bases: {exileDataSnapshot.Bases.Count:N0} | Modifiers: {exileDataSnapshot.Modifiers.Count:N0}");
            ImGui.Text($"Stat translations: {exileDataSnapshot.StatTranslations.Count:N0} | Value handlers: {exileDataSnapshot.StatValueHandlers.Count:N0}");
            ImGui.Text($"Explicit modifier-pool entries: {exileDataSnapshot.ModifierPools.Count:N0} | Implicit references: {implicitCount:N0}");
            ImGui.Text($"Bases matched to pools: {basesWithPools:N0} | Bases without pools: {basesWithoutPools:N0}");
            ImGui.Text($"Unresolved explicit modifier IDs: {exileDataSnapshot.UnresolvedExplicitModifierReferences:N0} | Unresolved implicit IDs: {exileDataSnapshot.UnresolvedImplicitModifierReferences:N0}");
            ImGui.Text($"Tablet-like base matches: {tabletMatches:N0} | Waystone-like base matches: {waystoneMatches:N0}");

            if (ImGui.CollapsingHeader("Tablet-like base candidates (heuristic)"))
            {
                foreach (var itemBase in exileDataSnapshot.Bases.Values
                    .Where(b => b.ItemClassId.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                                b.ItemClassName.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                                b.Tags.Any(tag => tag.Contains("tablet", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(b => b.ItemClassName).ThenBy(b => b.Name))
                {
                    ImGui.TextWrapped($"{itemBase.Name} | class={itemBase.ItemClassId} | tags={string.Join(", ", itemBase.Tags)}");
                }
            }

            if (ImGui.CollapsingHeader("Waystone-like base candidates (heuristic)"))
            {
                foreach (var itemBase in exileDataSnapshot.Bases.Values
                    .Where(b => b.ItemClassId.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                                b.ItemClassName.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                                b.Tags.Any(tag => tag.Contains("waystone", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(b => b.Name))
                {
                    ImGui.TextWrapped($"{itemBase.Name} | class={itemBase.ItemClassId} | tags={string.Join(", ", itemBase.Tags)}");
                }
            }

            if (ImGui.CollapsingHeader("Base counts by item class"))
            {
                foreach (var group in exileDataSnapshot.Bases.Values
                    .GroupBy(b => b.ItemClassName)
                    .OrderByDescending(g => g.Count())
                    .ThenBy(g => g.Key))
                {
                    ImGui.Text($"{group.Key}: {group.Count():N0}");
                }
            }

            var basesWithPoolKeys = exileDataSnapshot.Bases.Values.Count(itemBase => itemBase.PoolTagKeyFound);
            var basesMissingClassKeys = exileDataSnapshot.Bases.Values.Count(itemBase => !itemBase.PoolClassKeyFound);
            var basesMissingTagKeys = exileDataSnapshot.Bases.Values.Count(itemBase => itemBase.PoolClassKeyFound && !itemBase.PoolTagKeyFound);
            var basesWithEmptyPools = exileDataSnapshot.Bases.Values.Count(itemBase => itemBase.PoolTagKeyFound && itemBase.ModifierPools.Count == 0);
            ImGui.Text($"Exact mods_by_base joins: {basesWithPoolKeys:N0}/{exileDataSnapshot.Bases.Count:N0} | missing class keys: {basesMissingClassKeys:N0} | missing tag keys: {basesMissingTagKeys:N0} | matched empty pools: {basesWithEmptyPools:N0}");

            if (ImGui.CollapsingHeader("Unmatched base diagnostics"))
            {
                var unmatchedBases = exileDataSnapshot.Bases.Values
                    .Where(itemBase => !itemBase.PoolTagKeyFound)
                    .OrderBy(itemBase => itemBase.ItemClassName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList();

                ImGui.Text($"Bases without an exact class + tags pool key: {unmatchedBases.Count:N0}");
                foreach (var group in unmatchedBases
                    .GroupBy(itemBase => new { itemBase.ItemClassId, itemBase.ItemClassName, itemBase.PoolClassKeyFound, itemBase.PoolClassKey })
                    .OrderByDescending(group => group.Count())
                    .ThenBy(group => group.Key.ItemClassId)
                    .Take(30))
                {
                    var reason = group.Key.PoolClassKeyFound
                        ? $"tag key missing under '{group.Key.PoolClassKey}'"
                        : $"class key missing (tried '{group.Key.ItemClassName}')";
                    ImGui.TextWrapped($"{group.Key.ItemClassId} -> '{group.Key.ItemClassName}': {group.Count():N0} | {reason}");

                    foreach (var itemBase in group.Take(3))
                        ImGui.TextWrapped($"  {itemBase.Name} | tags key: '{string.Join(",", itemBase.Tags)}'");
                }
            }

            if (ImGui.CollapsingHeader("Modifier and data integrity audit"))
            {
                var generationCounts = exileDataSnapshot.Modifiers.Values
                    .GroupBy(modifier => string.IsNullOrWhiteSpace(modifier.GenerationType) ? "(none)" : modifier.GenerationType,
                        StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(group => group.Count())
                    .ToList();
                ImGui.TextUnformatted("Modifier generation types:");
                foreach (var group in generationCounts)
                    ImGui.Text($"  {group.Key}: {group.Count():N0}");

                var allStatIds = exileDataSnapshot.Modifiers.Values
                    .SelectMany(modifier => modifier.StatIds)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                var translatedStatCount = allStatIds.Count(id => exileDataSnapshot.StatTranslations.ContainsKey(id));
                ImGui.Text($"Distinct modifier stat IDs: {allStatIds.Count:N0} | translated: {translatedStatCount:N0} | untranslated: {allStatIds.Count - translatedStatCount:N0}");
                var untranslatedStatIds = allStatIds
                    .Where(id => !exileDataSnapshot.StatTranslations.ContainsKey(id))
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList();
                if (ImGui.TreeNode($"Untranslated stat IDs ({untranslatedStatIds.Count:N0})"))
                {
                    foreach (var id in untranslatedStatIds)
                        ImGui.TextUnformatted(id);
                    ImGui.TreePop();
                }
                ImGui.Text($"Modifiers with no stat IDs: {exileDataSnapshot.Modifiers.Values.Count(modifier => modifier.StatIds.Count == 0):N0}");
                ImGui.Text($"Modifiers with no text: {exileDataSnapshot.Modifiers.Values.Count(modifier => modifier.Text.Count == 0):N0}");
                ImGui.Text($"Explicit pool references: {exileDataSnapshot.ModifierPools.Count:N0} | unresolved: {exileDataSnapshot.UnresolvedExplicitModifierReferences:N0}");
                ImGui.Text($"Implicit references: {exileDataSnapshot.ImplicitReferenceCount:N0} | unresolved: {exileDataSnapshot.UnresolvedImplicitModifierReferences:N0}");
                var duplicatePoolReferences = exileDataSnapshot.ModifierPools
                    .GroupBy(pool => (pool.ItemClass, pool.BaseTagsKey, pool.ModifierId, pool.RequiredLevel))
                    .Where(group => group.Count() > 1)
                    .ToList();
                ImGui.Text($"Duplicate identical pool references: {duplicatePoolReferences.Sum(group => group.Count() - 1):N0} across {duplicatePoolReferences.Count:N0} keys");
                ImGui.Text($"Keyword definitions loaded: {exileDataSnapshot.Keywords.Count:N0}");

                var unresolvedExplicitIds = exileDataSnapshot.ModifierPools
                    .Where(pool => !exileDataSnapshot.Modifiers.ContainsKey(pool.ModifierId))
                    .Select(pool => pool.ModifierId)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList();
                if (ImGui.TreeNode($"Unresolved explicit modifier IDs ({unresolvedExplicitIds.Count:N0})"))
                {
                    foreach (var id in unresolvedExplicitIds)
                        ImGui.TextUnformatted(id);
                    ImGui.TreePop();
                }

                var unresolvedImplicitIds = exileDataSnapshot.Bases.Values
                    .SelectMany(itemBase => itemBase.ImplicitModifierIds)
                    .Where(id => !exileDataSnapshot.Modifiers.ContainsKey(id))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList();
                if (ImGui.TreeNode($"Unresolved implicit modifier IDs ({unresolvedImplicitIds.Count:N0})"))
                {
                    foreach (var id in unresolvedImplicitIds)
                        ImGui.TextUnformatted(id);
                    ImGui.TreePop();
                }

                if (ImGui.TreeNode($"Duplicate pool reference details ({duplicatePoolReferences.Count:N0})"))
                {
                    foreach (var duplicate in duplicatePoolReferences)
                        ImGui.TextWrapped($"{duplicate.Key.Item1} | {duplicate.Key.Item2} | {duplicate.Key.Item3} | level {duplicate.Key.RequiredLevel}: {duplicate.Count()} references");
                    ImGui.TreePop();
                }

                var tabletBases = exileDataSnapshot.Bases.Values
                    .Where(itemBase => itemBase.ItemClassId.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                                       itemBase.ItemClassName.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                                       itemBase.Tags.Any(tag => tag.Contains("tablet", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList();
                var waystoneBases = exileDataSnapshot.Bases.Values
                    .Where(itemBase => itemBase.ItemClassId.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                                       itemBase.ItemClassName.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                                       itemBase.Tags.Any(tag => tag.Contains("waystone", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(itemBase => itemBase.Name, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList();

                ImGui.Text($"Tablet bases: {tabletBases.Count:N0} | with explicit pools: {tabletBases.Count(itemBase => itemBase.ModifierPools.Count > 0):N0} | with implicits: {tabletBases.Count(itemBase => itemBase.ImplicitModifierIds.Count > 0):N0}");
                ImGui.Text($"Waystone bases: {waystoneBases.Count:N0} | with explicit pools: {waystoneBases.Count(itemBase => itemBase.ModifierPools.Count > 0):N0} | with implicits: {waystoneBases.Count(itemBase => itemBase.ImplicitModifierIds.Count > 0):N0}");

                if (ImGui.TreeNode($"Tablet base coverage ({tabletBases.Count:N0})"))
                {
                    DrawBaseCoverageGroup(tabletBases);
                    ImGui.TreePop();
                }
                if (ImGui.TreeNode($"Waystone base coverage ({waystoneBases.Count:N0})"))
                {
                    DrawBaseCoverageGroup(waystoneBases);
                    ImGui.TreePop();
                }
            }

            DrawModBrowser();
        }

        // Keep the low-level UI/runtime inspection tools available for troubleshooting,
        // but collapsed by default while the plugin focuses on live item modifier data.
        if (ImGui.CollapsingHeader("Advanced diagnostics — UI/runtime inspector"))
        {
            ImGui.SetNextItemWidth(360);
            ImGui.InputText("Node path", ref selectedPath, 256);
            if (ImGui.Button("Inspect node"))
                InspectSelectedNode(false);
            ImGui.SameLine();
            if (ImGui.Button("Inspect node + children"))
                InspectSelectedNode(true);
            ImGui.SameLine();
            if (ImGui.Button("Scan StringId metadata"))
                ScanStringIds();
            ImGui.SameLine();
            if (ImGui.Button("Scan subtree"))
                ScanSubtree();
            ImGui.SameLine();
            if (ImGui.Button("Scan active stash + items"))
                ScanActiveStash();

            ImGui.Separator();
            ImGui.TextUnformatted("Runtime object explorer (managed wrapper metadata)");
            ImGui.SetNextItemWidth(520);
            ImGui.InputText("Object path", ref runtimeObjectPath, 512);
            if (ImGui.Button("Inspect runtime object"))
                InspectRuntimeObject();

            if (ImGui.Button("Export report"))
                ExportReport();
            ImGui.SameLine();
            if (ImGui.Button("Clear"))
            {
                report.Clear();
                nodesScanned = 0;
            }

            ImGui.Separator();
            var uiNodeReportVisible = ImGui.BeginChild("UINodeReport", new Vector2(0, 420), ImGuiChildFlags.Borders);
            try
            {
                if (uiNodeReportVisible)
                {
                    foreach (var line in report)
                        ImGui.TextUnformatted(line);
                }
            }
            finally
            {
                ImGui.EndChild();
            }
        }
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

    private ModFinderSearchProfile CaptureSearchProfile(string name) => new()
    {
        Name = name.Trim(),
        ItemClassName = selectedItemClassName,
        BaseId = selectedBaseId,
        ExplicitText = explicitModifierSearchText,
        ExplicitStatIds = explicitStatIdSearchText,
        ExplicitGroups = explicitGroupSearchText,
        ExplicitMatchAllStatIds = requireAllStatIds,
        ExplicitGeneration = explicitGenerationFilter,
        ExplicitDomain = explicitDomainFilter,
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
        CombinationIncludeImplicit = combinationIncludeImplicit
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
        combinationSearchHasRun = false;
        combinationSearchResults.Clear();
        explicitModifierPage = 0;
        implicitModifierPage = 0;
    }

    private void DrawSearchProfiles()
    {
        ImGui.Separator();
        ImGui.TextUnformatted("Saved search profiles");
        ImGui.TextWrapped("Save the current base selection and explicit/implicit modifier criteria. Profiles are stored in ModFinder/config/settings.json.");
        ImGui.SetNextItemWidth(260);
        ImGui.InputText("Profile name", ref searchProfileName, 100);

        if (ImGui.Button("Save as new profile"))
        {
            var name = searchProfileName.Trim();
            if (name.Length > 0)
            {
                var existing = Settings.SearchProfiles.FindIndex(profile =>
                    string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing >= 0)
                    Settings.SearchProfiles[existing] = CaptureSearchProfile(name);
                else
                    Settings.SearchProfiles.Add(CaptureSearchProfile(name));
                selectedSearchProfileIndex = Settings.SearchProfiles.FindIndex(profile => profile.Name == name);
                SaveSettings();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Update selected") &&
            selectedSearchProfileIndex >= 0 &&
            selectedSearchProfileIndex < Settings.SearchProfiles.Count)
        {
            var existing = Settings.SearchProfiles[selectedSearchProfileIndex];
            var name = string.IsNullOrWhiteSpace(searchProfileName) ? existing.Name : searchProfileName.Trim();
            var duplicate = Settings.SearchProfiles.FindIndex(profile =>
                !ReferenceEquals(profile, existing) &&
                string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));
            if (duplicate < 0)
            {
                existing = CaptureSearchProfile(name);
                Settings.SearchProfiles[selectedSearchProfileIndex] = existing;
                SaveSettings();
            }
        }

        ImGui.SetNextItemWidth(320);
        var preview = selectedSearchProfileIndex >= 0 && selectedSearchProfileIndex < Settings.SearchProfiles.Count
            ? Settings.SearchProfiles[selectedSearchProfileIndex].Name
            : "Select a saved profile";
        if (ImGui.BeginCombo("Saved profile", preview))
        {
            for (var index = 0; index < Settings.SearchProfiles.Count; index++)
            {
                var profile = Settings.SearchProfiles[index];
                var selected = index == selectedSearchProfileIndex;
                if (ImGui.Selectable($"{profile.Name}##profile-{index}", selected))
                {
                    selectedSearchProfileIndex = index;
                    searchProfileName = profile.Name;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button("Load profile") &&
            selectedSearchProfileIndex >= 0 &&
            selectedSearchProfileIndex < Settings.SearchProfiles.Count)
        {
            ApplySearchProfile(Settings.SearchProfiles[selectedSearchProfileIndex]);
        }
        ImGui.SameLine();
        if (ImGui.Button("Delete profile") &&
            selectedSearchProfileIndex >= 0 &&
            selectedSearchProfileIndex < Settings.SearchProfiles.Count)
        {
            Settings.SearchProfiles.RemoveAt(selectedSearchProfileIndex);
            selectedSearchProfileIndex = -1;
            SaveSettings();
        }
        ImGui.Text($"Saved profiles: {Settings.SearchProfiles.Count:N0}");
    }

    private void DrawModBrowser()
    {
        if (exileDataSnapshot == null)
            return;

        ImGui.Separator();
        ImGui.TextUnformatted("Mod Finder — Item and modifier browser");
        ImGui.TextWrapped("Choose an item category and base. Explicit modifier pools and base implicits are displayed separately.");
        DrawSearchProfiles();

        var categories = exileDataSnapshot.Bases.Values
            .GroupBy(itemBase => itemBase.ItemClassName)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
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
                                 .OrderBy(itemBase => itemBase.ItemClassName, StringComparer.OrdinalIgnoreCase)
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
            ImGui.TextWrapped("Search every imported base, regardless of item class. Results identify whether a modifier is available as an explicit pool entry, a base implicit, or both.");
            ImGui.SetNextItemWidth(420);
            ImGui.InputText("Cross-base modifier text / ID", ref crossBaseModifierSearchText, 200);
            ImGui.SetNextItemWidth(420);
            ImGui.InputText("Cross-base stat IDs (; separated)", ref crossBaseStatIdSearchText, 300);
            ImGui.SameLine();
            ImGui.Checkbox("Match all##crossbase", ref crossBaseRequireAllStatIds);
            ImGui.Checkbox("Include explicit pools", ref crossBaseIncludeExplicit);
            ImGui.SameLine();
            ImGui.Checkbox("Include base implicits", ref crossBaseIncludeImplicit);

            if (!crossBaseIncludeExplicit && !crossBaseIncludeImplicit)
                ImGui.TextUnformatted("Enable at least one modifier source.");
            else
            {
                var crossBaseResults = new List<(ExileDataBase Base, ExileDataModifier? Modifier, string Id, bool Explicit, bool Implicit, int RequiredLevel)>();
                foreach (var candidateBase in exileDataSnapshot.Bases.Values)
                {
                    var explicitById = crossBaseIncludeExplicit
                        ? candidateBase.ModifierPools.GroupBy(pool => pool.ModifierId, StringComparer.Ordinal)
                            .ToDictionary(group => group.Key, group => group.Min(pool => pool.RequiredLevel), StringComparer.Ordinal)
                        : new Dictionary<string, int>(StringComparer.Ordinal);
                    var implicitIds = crossBaseIncludeImplicit
                        ? candidateBase.ImplicitModifierIds.ToHashSet(StringComparer.Ordinal)
                        : new HashSet<string>(StringComparer.Ordinal);
                    var candidateIds = explicitById.Keys.Concat(implicitIds).Distinct(StringComparer.Ordinal);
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

                        var isExplicit = explicitById.TryGetValue(id, out var requiredLevel);
                        crossBaseResults.Add((candidateBase, modifier, id, isExplicit, implicitIds.Contains(id), isExplicit ? requiredLevel : 0));
                    }
                }

                crossBaseResults = crossBaseResults
                    .OrderBy(result => result.Base.ItemClassName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(result => result.Base.Name, NaturalStringComparer.OrdinalIgnoreCase)
                    .ThenBy(result => result.Modifier?.Name ?? result.Id, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                ImGui.Text($"Matches: {crossBaseResults.Count:N0} base/modifier combinations across {crossBaseResults.Select(result => result.Base.Id).Distinct(StringComparer.Ordinal).Count():N0} bases.");
                if (ImGui.BeginChild("ModFinderCrossBaseResults", new Vector2(0, 260), ImGuiChildFlags.Borders))
                {
                    foreach (var result in crossBaseResults.Take(150))
                    {
                        var source = result.Explicit && result.Implicit ? "EXPLICIT + IMPLICIT" :
                            result.Explicit ? $"EXPLICIT (required level {result.RequiredLevel})" : "IMPLICIT";
                        ImGui.TextWrapped($"{result.Base.ItemClassName} | {result.Base.Name} | {result.Modifier?.Name ?? result.Id} | {source} | {result.Id}");
                    }
                    if (crossBaseResults.Count > 150)
                        ImGui.Text($"Showing first 150 of {crossBaseResults.Count:N0} matches.");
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
                (explicitMinimumRequiredLevel == 0 || entry.Pool.RequiredLevel >= explicitMinimumRequiredLevel) &&
                (explicitMaximumRequiredLevel == 0 || entry.Pool.RequiredLevel <= explicitMaximumRequiredLevel))
            .OrderBy(entry => entry.Pool.RequiredLevel)
            .ThenBy(entry => entry.Modifier?.Name ?? entry.Pool.ModifierId, StringComparer.OrdinalIgnoreCase)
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

    public override void DrawUI() { }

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
        ImGui.TextWrapped("Hover an item in your inventory or stash to inspect its actual modifier names and rolled values read by GameHelper2. Exact ExileData matches are shown when available.");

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

            if (exileDataSnapshot != null && !string.IsNullOrWhiteSpace(baseId))
            {
                var baseMatch = exileDataSnapshot.Bases.TryGetValue(baseId, out var exactBase)
                    ? exactBase
                    : exileDataSnapshot.Bases.Values.FirstOrDefault(candidate =>
                        string.Equals(candidate.Id, baseId, StringComparison.OrdinalIgnoreCase));
                if (baseMatch != null)
                    ImGui.Text($"ExileData base: {baseMatch.Name} [{baseMatch.Id}]");
                else
                    ImGui.TextUnformatted("ExileData base: no exact base ID match.");
            }
        }

        var displayedGroups = 0;
        if (hovered.TryGetComponent<Mods>(out var modsComponent))
        {
            ImGui.Text($"Rarity: {modsComponent.Rarity}");
            displayedGroups += DrawLiveModGroup("Implicit mods", modsComponent.ImplicitMods);
            displayedGroups += DrawLiveModGroup("Explicit mods", modsComponent.ExplicitMods);
            displayedGroups += DrawLiveModGroup("Enchant mods", modsComponent.EnchantMods);
            displayedGroups += DrawLiveModGroup("Hellscape / Crucible mods", modsComponent.HellscapeMods);

            // GameHelper's public modifier tuples expose at most two values. Read the
            // same component's underlying ModArrayStruct vectors for a diagnostic view
            // of every stored value, without guessing how ExileData stat IDs map to them.
            DrawCompleteRuntimeModifierValues(modsComponent);
        }

        if (hovered.TryGetComponent<ObjectMagicProperties>(out var magicProperties))
        {
            displayedGroups += DrawLiveModGroup("Object magic properties", magicProperties.Mods);

            // GameHelper's ObjectMagicProperties.ModStats is populated from the
            // item's StatsFromMods vector. These are item-level aggregate stat
            // values, not a per-modifier breakdown; keep them separate from the
            // modifier tuples and ExileData stat ranges above.
            if (magicProperties.ModStats.Count > 0 &&
                ImGui.TreeNode($"Runtime stats from this item's mods ({magicProperties.ModStats.Count})"))
            {
                ImGui.TextWrapped("Raw GameHelper2 stat keys and values read from this item's StatsFromMods data. These values are not attributed to individual modifiers.");
                foreach (var stat in magicProperties.ModStats.OrderBy(entry => entry.Key.ToString(), StringComparer.Ordinal))
                    ImGui.BulletText($"{stat.Key} = {stat.Value}");
                ImGui.TreePop();
            }
            else if (magicProperties.ModStats.Count == 0)
            {
                ImGui.TextUnformatted("No item-level StatsFromMods entries exposed by ObjectMagicProperties.");
            }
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

            ImGui.TextWrapped("Reads each modifier's complete underlying integer Values vector from the Mods component. These are raw runtime values; their relationship to individual ExileData stats is not inferred here.");

            DrawRawModifierValueGroup("Implicit", data.Details0.Mods.ImplicitMods, modsComponent.ImplicitMods);
            DrawRawModifierValueGroup("Explicit", data.Details0.Mods.ExplicitMods, modsComponent.ExplicitMods);
            DrawRawModifierValueGroup("Enchant", data.Details0.Mods.EnchantMods, modsComponent.EnchantMods);
            DrawRawModifierValueGroup("Hellscape / Crucible", data.Details0.Mods.HellscapeMods, modsComponent.HellscapeMods, data.Details0.Mods.CrucibleMods);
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
        StdVector additionalVector = default)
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

            var fullValues = values.Length == 0
                ? $"Value0={raw.Value0}; Values=[]"
                : $"Value0={raw.Value0}; Values=[{string.Join(", ", values)}]";
            ImGui.BulletText($"{displayedMods[i].name}: {fullValues}");
        }

        ImGui.TreePop();
    }

    private int DrawLiveModGroup(
        string label,
        List<(string name, (float value0, float value1) values)> mods)
    {
        if (mods == null || mods.Count == 0)
            return 0;

        if (ImGui.TreeNode($"{label} ({mods.Count})"))
        {
            foreach (var (name, values) in mods)
            {
                var valueText = FormatLiveModValues(values);
                ImGui.BulletText(string.IsNullOrWhiteSpace(valueText) ? name : $"{name} — {valueText}");

                if (exileDataSnapshot == null || string.IsNullOrWhiteSpace(name))
                    continue;

                var matches = exileDataSnapshot.Modifiers.Values
                    .Where(modifier =>
                        string.Equals(modifier.Id, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(modifier.Name, name, StringComparison.OrdinalIgnoreCase))
                    .Take(5)
                    .ToList();

                if (matches.Count == 1)
                {
                    var match = matches[0];
                    ImGui.Indent();
                    ImGui.Text($"ExileData: {match.Name} [{match.Id}] | {match.GenerationType} | {match.Domain}");
                    foreach (var line in exileDataSnapshot.FormatModifierText(match))
                        ImGui.BulletText(line);

                    var statLines = exileDataSnapshot.FormatModifierStats(match);
                    if (statLines.Count > 0)
                    {
                        ImGui.TextWrapped("ExileData stat descriptions and database ranges (not confirmed rolled values):");
                        foreach (var line in statLines)
                            ImGui.BulletText(line);
                    }
                    ImGui.Unindent();
                }
                else if (matches.Count > 1)
                {
                    ImGui.Indent();
                    ImGui.Text($"ExileData exact-name matches: {matches.Count} (ambiguous)");
                    foreach (var match in matches)
                        ImGui.BulletText($"{match.Name} [{match.Id}]");
                    ImGui.Unindent();
                }
                else
                {
                    ImGui.Indent();
                    ImGui.TextUnformatted("No exact ExileData modifier ID/name match; raw GameHelper2 name retained.");
                    ImGui.Unindent();
                }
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
