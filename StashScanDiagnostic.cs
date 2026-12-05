namespace ModFinder;

using GameHelper.RemoteObjects.Components;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameHelper.RemoteObjects.UiElement;
using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;
using System.Reflection;
using System.Text;

/// <summary>
/// Diagnostic-only stash scanner adapted from the relevant scanning approach in StashUtility.
/// It reads UI nodes and item entities but does not write to game memory or draw highlights.
/// </summary>
internal sealed class StashScanDiagnostic
{
    private const int ScanStartOffset = 0x20;
    private const int ScanEndOffset = 0x600;
    private const int MaxDepth = 14;
    private const int MaxNodes = 1800;

    private readonly object handle;
    private readonly List<string> lines = new();
    private readonly Dictionary<Type, MethodInfo> readMemoryMethods = new();
    private readonly Dictionary<Type, MethodInfo> tryReadMemoryMethods = new();
    private readonly Dictionary<Type, MethodInfo> readVectorMethods = new();
    private readonly MethodInfo readStdWStringMethod;
    private readonly HashSet<long> visitedNodes = new();
    private readonly HashSet<long> visitedItems = new();

    public int NodesScanned { get; private set; }
    public string Status { get; private set; } = "Not run.";

    public sealed record StashTabInfo(int Index, string Type, string Name, bool IsActive, int InventoryId = -1);

    /// <summary>
    /// Enumerates stash-tab slots using the same UI paths and active-tab structure
    /// detection as StashUtility (GameHelper v1.5.11). Tab names are not exposed
    /// by GameHelper's stash UI wrapper, so the stable UI child index is retained.
    /// </summary>
    public List<StashTabInfo> DiscoverTabs(IntPtr leftPanel)
    {
        var candidatePaths = new[]
        {
            new[] { 3, 0, 0, 0, 2 },       // Current StashUtility single-player path
            new[] { 2, 0, 0, 0, 1, 1 },    // Existing ModFinder diagnostic path
            new[] { 2, 0, 0, 0, 0, 1, 1 }  // Fragment stash layout
        };

        IntPtr container = IntPtr.Zero;
        foreach (var path in candidatePaths)
        {
            try
            {
                var candidate = ResolvePath(leftPanel, path);
                if (candidate != IntPtr.Zero && IsElementVisible(candidate))
                {
                    container = candidate;
                    break;
                }
            }
            catch { }
        }

        if (container == IntPtr.Zero)
            return new List<StashTabInfo>();

        var containerData = ReadMemory<UiElementBaseOffset>(container);
        var tabs = ReadVector<IntPtr>(containerData.ChildrensPtr);
        // Inactive tab content trees are not reliable classification targets:
        // their hidden child vectors can retain stale layouts from another tab.
        // Only classify the currently visible tab; other tabs remain explicitly
        // Unknown until the user activates them and refreshes the catalogue.
        var activeIndex = -1;
        for (var i = 0; i < tabs.Length; i++)
        {
            if (tabs[i] != IntPtr.Zero && IsElementVisible(tabs[i]))
            {
                activeIndex = i;
                break;
            }
        }

        var result = new List<StashTabInfo>();
        for (var i = 0; i < tabs.Length; i++)
        {
            if (tabs[i] == IntPtr.Zero) continue;
            var type = i == activeIndex ? DetectTabType(tabs[i]) : "Unknown";
            var name = ReadTabName(tabs[i]);
            result.Add(new StashTabInfo(i, type, name, i == activeIndex));
        }
        return result;
    }

    // GameHelper's UI text nodes store their displayed std::wstring at +0x390.
    // Read text from the tab node and its descendants because the custom label is
    // commonly owned by a nested header/text element rather than the content root.
    private const int UiElementNameWStringOffset = 0x390;
    private const int MaxTabLabelDepth = 5;
    private const int MaxTabLabelNodes = 180;

    private string ReadTabName(IntPtr tab)
    {
        if (tab == IntPtr.Zero)
            return string.Empty;

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((tab, 0));
        var candidates = new List<string>();

        while (queue.Count > 0 && visited.Count < MaxTabLabelNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (address == IntPtr.Zero || !visited.Add(address.ToInt64()))
                continue;

            try
            {
                if (TryReadMemory(address + UiElementNameWStringOffset, out StdWString nativeName))
                {
                    var value = ReadStdWString(nativeName).Trim();
                    if (IsUsefulTabName(value))
                        candidates.Add(value);
                }

                // Internal StringIds are intentionally excluded from the custom
                // tab name; they are examined separately for stash-family hints.
                var data = ReadMemory<UiElementBaseOffset>(address);
                if (depth >= MaxTabLabelDepth)
                    continue;

                foreach (var child in ReadVector<IntPtr>(data.ChildrensPtr))
                    if (child != IntPtr.Zero)
                        queue.Enqueue((child, depth + 1));
            }
            catch { }
        }

        // Prefer short, human-facing labels over long internal identifiers.
        return candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(value => value.Length)
            .FirstOrDefault() ?? string.Empty;
    }

    private static bool IsUsefulTabName(string value)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value) || value.Length > 80)
            return false;

        // Game UI placeholders can contain whitespace around the question mark.
        var withoutPlaceholderMarks = value.Trim().Trim('?').Trim();
        if (withoutPlaceholderMarks.Length == 0 ||
            value.Equals("Root", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Tab", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return false;

        // Reject internal resource paths and non-display identifiers.
        if (value.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase))
            return false;

        return !value.Any(char.IsControl);
    }

    private string ReadTabTypeHint(IntPtr tab)
    {
        if (tab == IntPtr.Zero)
            return string.Empty;

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((tab, 0));
        while (queue.Count > 0 && visited.Count < MaxTabLabelNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (address == IntPtr.Zero || !visited.Add(address.ToInt64()))
                continue;
            try
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var id = ReadStdWString(data.StringIdPtr);
                var label = TryReadMemory(address + UiElementNameWStringOffset, out StdWString text)
                    ? ReadStdWString(text) : string.Empty;
                var combined = $"{id} {label}";
                var type = TypeFromText(combined);
                if (!string.IsNullOrEmpty(type))
                    return type;
                if (depth >= MaxTabLabelDepth)
                    continue;
                foreach (var child in ReadVector<IntPtr>(data.ChildrensPtr))
                    if (child != IntPtr.Zero)
                        queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        return string.Empty;
    }

    /// <summary>
    /// Finds item entity pointers actually referenced by the currently active stash-tab UI
    /// subtree. These are compared against InventoryItem.Item pointers in server inventories.
    /// </summary>
    public HashSet<long> DiscoverActiveTabItemEntities(IntPtr leftPanel, out int activeIndex)
    {
        activeIndex = -1;
        var result = new HashSet<long>();
        var candidatePaths = new[]
        {
            new[] { 3, 0, 0, 0, 2 },
            new[] { 2, 0, 0, 0, 1, 1 },
            new[] { 2, 0, 0, 0, 0, 1, 1 }
        };

        IntPtr container = IntPtr.Zero;
        foreach (var path in candidatePaths)
        {
            try
            {
                var candidate = ResolvePath(leftPanel, path);
                if (candidate != IntPtr.Zero && IsElementVisible(candidate))
                {
                    container = candidate;
                    break;
                }
            }
            catch { }
        }
        if (container == IntPtr.Zero)
            return result;

        IntPtr activeRoot = IntPtr.Zero;
        try
        {
            var tabs = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(container).ChildrensPtr);
            for (var i = 0; i < tabs.Length; i++)
            {
                if (tabs[i] == IntPtr.Zero || !IsElementVisible(tabs[i]))
                    continue;
                activeIndex = i;
                activeRoot = tabs[i];
                break;
            }
        }
        catch { return result; }

        if (activeRoot == IntPtr.Zero)
            return result;

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((activeRoot, 0));
        while (queue.Count > 0 && visited.Count < MaxNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (address == IntPtr.Zero || !visited.Add(address.ToInt64()))
                continue;
            try
            {
                var entity = FindItemAddress(address);
                if (entity != IntPtr.Zero)
                    result.Add(entity.ToInt64());

                if (depth >= MaxDepth)
                    continue;
                var children = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(address).ChildrensPtr);
                foreach (var child in children)
                    if (child != IntPtr.Zero)
                        queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        return result;
    }

    /// <summary>
    /// Resolves the active UI tab to its server-side PlayerInventories ID by
    /// matching every item entity in the active tab subtree against InventoryItem.Item.
    /// Returns an ID only when one inventory contains every discovered UI entity
    /// and no second inventory satisfies the same complete match.
    /// </summary>
    public int DiscoverActiveTabInventoryId(
        IntPtr leftPanel,
        IntPtr areaInstance,
        out int activeIndex,
        out int matchedEntityCount)
    {
        activeIndex = -1;
        matchedEntityCount = 0;
        var uiEntities = DiscoverActiveTabItemEntities(leftPanel, out activeIndex);
        if (uiEntities.Count == 0 || !IsUserPointer(areaInstance))
            return -1;

        // GameHelper2's current 0.5.5 AreaInstance layout: inline PlayerInfo
        // at +0x5B8, whose first qword is the outer ServerData pointer.
        if (!TryReadMemory(areaInstance + 0x5B8, out IntPtr serverData) ||
            !IsUserPointer(serverData) ||
            !TryReadMemory(serverData + 0x48, out StdVector playerServerData))
            return -1;

        long vectorFirst = playerServerData.First.ToInt64();
        long vectorLast = playerServerData.Last.ToInt64();
        long vectorCapacity = playerServerData.End.ToInt64();
        long vectorBytes = vectorLast - vectorFirst;
        long vectorCapacityBytes = vectorCapacity - vectorFirst;
        long vectorCount = vectorBytes >= 0 && vectorBytes % IntPtr.Size == 0
            ? vectorBytes / IntPtr.Size : -1;
        long vectorCapacityCount = vectorCapacityBytes >= 0 && vectorCapacityBytes % IntPtr.Size == 0
            ? vectorCapacityBytes / IntPtr.Size : -1;
        if (!IsUserPointer(playerServerData.First) || vectorLast < vectorFirst ||
            vectorCapacity < vectorLast || vectorCount < 1 || vectorCount > 64 ||
            vectorCapacityCount < vectorCount || vectorCapacityCount > 128 ||
            !TryReadMemory(playerServerData.First, out IntPtr localServerData) ||
            !IsUserPointer(localServerData))
            return -1;

        const int inventoriesOffset = 0x320;
        const int entrySize = 0x18;
        if (!TryReadMemory(localServerData + inventoriesOffset, out StdVector inventories))
            return -1;

        long first = inventories.First.ToInt64();
        long last = inventories.Last.ToInt64();
        long capacityEnd = inventories.End.ToInt64();
        long bytes = last - first;
        long capacityBytes = capacityEnd - first;
        long count = bytes >= 0 && bytes % entrySize == 0 ? bytes / entrySize : -1;
        long capacity = capacityBytes >= 0 && capacityBytes % entrySize == 0
            ? capacityBytes / entrySize : -1;
        if (!IsUserPointer(inventories.First) || last < first || capacityEnd < last ||
            count < 1 || count > 256 || capacity < count || capacity > 256)
            return -1;

        var completeMatches = new List<(int Id, int Matches)>();
        for (var i = 0; i < count; i++)
        {
            var entry = new IntPtr(first + i * entrySize);
            if (!TryReadMemory(entry, out int id) ||
                !TryReadMemory(entry + 0x08, out IntPtr inventory) ||
                !IsUserPointer(inventory))
                continue;

            if (!TryReadMemory(inventory + 0x150, out int columns) ||
                !TryReadMemory(inventory + 0x154, out int rows) ||
                columns is < 1 or > 64 || rows is < 1 or > 64 ||
                !TryReadMemory(inventory + 0x170, out IntPtr itemFirst) ||
                !TryReadMemory(inventory + 0x178, out IntPtr itemLast))
                continue;

            long itemBytes = itemLast.ToInt64() - itemFirst.ToInt64();
            if (!IsUserPointer(itemFirst) || itemBytes < 0 ||
                itemBytes % IntPtr.Size != 0)
                continue;

            var cells = Math.Min(itemBytes / IntPtr.Size, 1024);
            var matches = new HashSet<long>();
            for (var cellIndex = 0; cellIndex < cells; cellIndex++)
            {
                var cellAddress = new IntPtr(itemFirst.ToInt64() + cellIndex * IntPtr.Size);
                if (!TryReadMemory(cellAddress, out IntPtr cell) || !IsUserPointer(cell) ||
                    !TryReadMemory(cell, out IntPtr entity) || !IsUserPointer(entity))
                    continue;
                var entityValue = entity.ToInt64();
                if (uiEntities.Contains(entityValue))
                    matches.Add(entityValue);
            }

            if (matches.Count == uiEntities.Count)
                completeMatches.Add((id, matches.Count));
        }

        matchedEntityCount = uiEntities.Count;
        return completeMatches.Count == 1 ? completeMatches[0].Id : -1;
    }

    public int DiscoverActiveTabIndex(IntPtr leftPanel)
    {
        var candidatePaths = new[]
        {
            new[] { 3, 0, 0, 0, 2 },
            new[] { 2, 0, 0, 0, 1, 1 },
            new[] { 2, 0, 0, 0, 0, 1, 1 }
        };

        foreach (var path in candidatePaths)
        {
            try
            {
                var container = ResolvePath(leftPanel, path);
                if (container == IntPtr.Zero || !IsElementVisible(container))
                    continue;

                var data = ReadMemory<UiElementBaseOffset>(container);
                var tabs = ReadVector<IntPtr>(data.ChildrensPtr);
                for (var i = 0; i < tabs.Length; i++)
                    if (tabs[i] != IntPtr.Zero && IsElementVisible(tabs[i]))
                        return i;
            }
            catch { }
        }
        return -1;
    }

    private static string TypeFromText(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var normalized = value.Replace("_", " ").Replace("-", " ");
        string[] types =
        [
            "Essence", "Currency", "Fragment", "Waystone", "Delirium", "Gem",
            "Flask", "Rune", "Charm", "Unique", "Map", "Quad", "Premium",
            "Divination", "Expedition", "Breach", "Ritual", "Abyss", "Ultimatum"
        ];
        return types.FirstOrDefault(type =>
            normalized.Contains(type, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
    }

    private string DetectTabType(IntPtr tab)
    {
        if (tab == IntPtr.Zero)
            return "Unknown";

        // First use explicit tab-family identifiers/text if the UI exposes them.
        var hintedType = ReadTabTypeHint(tab);
        if (!string.IsNullOrEmpty(hintedType))
            return hintedType;

        // Inactive tab contents are hidden, but their UI tree and child vectors
        // remain allocated. Do not require visibility when classifying them.
        bool HasSize(IntPtr address)
        {
            if (address == IntPtr.Zero) return false;
            var data = ReadMemory<UiElementBaseOffset>(address);
            return data.UnscaledSize.X > 0f;
        }

        var waystoneRoot = ResolvePath(tab, new[] { 0, 1 });
        if (waystoneRoot != IntPtr.Zero && HasSize(waystoneRoot) &&
            ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(waystoneRoot).ChildrensPtr).Length == 16)
            return "Waystone";

        var fragmentRoot = ResolvePath(tab, new[] { 0, 0, 0, 1 });
        if (fragmentRoot != IntPtr.Zero && HasSize(fragmentRoot) &&
            ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(fragmentRoot).ChildrensPtr).Length == 6)
            return "Fragment";

        var normalRoot = ResolvePath(tab, new[] { 0, 0 });
        if (normalRoot != IntPtr.Zero && HasSize(normalRoot))
        {
            var slots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(normalRoot).ChildrensPtr);
            if (slots.Length > 0 && slots.Length <= 500 &&
                (slots.Any(slot => slot != IntPtr.Zero && FindItemAddress(slot) != IntPtr.Zero) ||
                 slots.Length >= 60))
                return "Normal/Quad";
        }

        var flatRoot = ResolvePath(tab, new[] { 0 });
        if (flatRoot != IntPtr.Zero && HasSize(flatRoot))
        {
            var slots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(flatRoot).ChildrensPtr);
            if (slots.Length > 0 && slots.Length <= 500 &&
                (slots.Any(slot => slot != IntPtr.Zero && FindItemAddress(slot) != IntPtr.Zero) ||
                 slots.Length >= 60))
                return "Normal/Quad";
        }

        var selfSlots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(tab).ChildrensPtr);
        if (selfSlots.Length > 0 && selfSlots.Length <= 500 &&
            selfSlots.Any(slot => slot != IntPtr.Zero && FindItemAddress(slot) != IntPtr.Zero))
            return "Normal/Quad";

        return "Unknown";
    }

    public StashScanDiagnostic(object handle)
    {
        this.handle = handle;
        var method = handle.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "ReadStdWString" && m.GetParameters().Length == 1);
        readStdWStringMethod = method ?? throw new MissingMethodException("GameHelper memory reader has no ReadStdWString method.");
    }


    /// <summary>
    /// Diagnostic probe for the independent STC layout. GH2 supplies the UI tree,
    /// StdVector and StdWString readers; only the STC-specific field offsets are
    /// external candidates and are deliberately isolated here.
    /// </summary>
    public List<string> RunStashTabContainerDiagnostic(IntPtr leftPanel)
    {
        const int entryStride = 0x90;
        const int nameOffset = 0x00;
        const int inventoryPanelOffset = 0x80;
        const int tabButtonOffset = 0x88;
        const int maxNodes = 5000;
        const int maxDepth = 40;
        const int minVectorOffset = 0x200;
        const int maxVectorOffset = 0x600;
        const int vectorOffsetStep = 0x08;
        // A std::vector occupies three pointers (0x18 bytes). The selected
        // index may be adjacent with small padding, so test a bounded set of
        // aligned positions after each candidate vector rather than assuming
        // one exact STC layout.
        int[] selectedRelativeOffsets = { 0x18, 0x1C, 0x20, 0x24, 0x28, 0x2C, 0x30, 0x34, 0x38 };
        var output = new List<string>
        {
            "ModFinder — Recursive Stash Tab Container (STC) Diagnostic",
            $"Captured: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            "Search strategy: one bounded traversal of the LeftPanel subtree plus its ParentPtr ancestor chain.",
            $"Candidate entry stride=0x{entryStride:X}, name +0x{nameOffset:X}, inventory panel +0x{inventoryPanelOffset:X}, tab button +0x{tabButtonOffset:X}.",
            $"Each visited object is tested for vector headers at +0x{minVectorOffset:X}..+0x{maxVectorOffset:X} (step 0x{vectorOffsetStep:X}) and nearby selected-index fields.",
            "These are discovery candidates only; a structurally plausible match is not confirmation.",
            ""
        };
        if (!IsUserPointer(leftPanel))
        {
            output.Add("ERROR: LeftPanel pointer is invalid.");
            return output;
        }

        var nodes = new Dictionary<long, (IntPtr Address, string Path, int Depth)>();
        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        queue.Enqueue((leftPanel, "LeftPanel", 0));
        var truncated = false;

        // Include ancestors because the stash-tab controller may own the tab
        // catalogue while the supplied LeftPanel is only a child panel.
        var ancestor = leftPanel;
        var ancestorVisited = new HashSet<long> { leftPanel.ToInt64() };
        for (var level = 1; level <= 32; level++)
        {
            if (!TryReadMemory(ancestor, out UiElementBaseOffset ancestorData))
                break;
            var parent = ancestorData.ParentPtr;
            if (!IsUserPointer(parent) || !ancestorVisited.Add(parent.ToInt64()))
                break;
            ancestor = parent;
            nodes[parent.ToInt64()] = (parent, $"Ancestor/{level}", -level);
        }

        while (queue.Count > 0)
        {
            var (address, path, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || nodes.ContainsKey(address.ToInt64()))
                continue;
            if (nodes.Count >= maxNodes)
            {
                truncated = true;
                break;
            }

            nodes[address.ToInt64()] = (address, path, depth);
            if (depth >= maxDepth)
                continue;

            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i]))
                        queue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }
            catch { }
        }

        var candidates = new List<(IntPtr Address, string Path, int Depth, int VectorOffset, int SelectedOffset, int Count, int Selected, StdVector Vector, int Score, int NameCount, int PanelCount, int ButtonCount)>();
        var testedLayouts = 0;
        foreach (var node in nodes.Values)
        {
            for (var vectorOffset = minVectorOffset; vectorOffset <= maxVectorOffset; vectorOffset += vectorOffsetStep)
            {
                if (!TryReadMemory(node.Address + vectorOffset, out StdVector vector))
                    continue;

                long first = vector.First.ToInt64();
                long last = vector.Last.ToInt64();
                long capacityEnd = vector.End.ToInt64();
                long bytes = last - first;
                long capacityBytes = capacityEnd - first;
                long count = bytes >= 0 && bytes % entryStride == 0 ? bytes / entryStride : -1;
                long capacity = capacityBytes >= 0 && capacityBytes % entryStride == 0 ? capacityBytes / entryStride : -1;
                if (!IsUserPointer(vector.First) || last < first || capacityEnd < last ||
                    count < 2 || count > 400 || capacity < count || capacity > 400)
                    continue;

                foreach (var selectedRelativeOffset in selectedRelativeOffsets)
                {
                    testedLayouts++;
                    var selectedOffset = vectorOffset + selectedRelativeOffset;
                    if (!TryReadMemory(node.Address + selectedOffset, out int selected) ||
                        selected < -1 || selected >= count)
                        continue;

                    var nameCount = 0;
                    var panelCount = 0;
                    var buttonCount = 0;
                    var inspected = Math.Min((int)count, 24);
                    for (var i = 0; i < inspected; i++)
                    {
                        var entry = vector.First + i * entryStride;
                        if (TryReadMemory(entry + nameOffset, out StdWString nameHeader))
                        {
                            var name = ReadStdWString(nameHeader).Trim();
                            if (!string.IsNullOrWhiteSpace(name) && name.Length <= 80 && !name.Any(char.IsControl))
                                nameCount++;
                        }
                        if (TryReadMemory(entry + inventoryPanelOffset, out IntPtr panel) && IsUserPointer(panel))
                            panelCount++;
                        if (TryReadMemory(entry + tabButtonOffset, out IntPtr button) && IsUserPointer(button))
                            buttonCount++;
                    }

                    // Score corroborating fields, not just a plausible vector
                    // header. Keep weak candidates in the report for diagnosis.
                    var score = (nameCount * 3) + (panelCount * 2) + buttonCount +
                        (selected >= 0 ? 2 : 0) + (count >= 2 ? 1 : 0);
                    if (nameCount > 0 || panelCount > 0 || buttonCount > 0)
                        candidates.Add((node.Address, node.Path, node.Depth, vectorOffset, selectedOffset,
                            (int)count, selected, vector, score, nameCount, panelCount, buttonCount));
                }
            }
        }

        output.Add($"Unique UI/ancestor objects inspected: {nodes.Count} (limit {maxNodes}; traversal truncated={truncated})");
        output.Add($"Candidate vector/index combinations tested: {testedLayouts}");
        output.Add($"Candidates with at least one corroborating entry field: {candidates.Count}");

        foreach (var candidate in candidates
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Count)
            .Take(40))
        {
            output.Add($"Candidate score={candidate.Score} object=0x{candidate.Address.ToInt64():X} path={candidate.Path} depth={candidate.Depth} vector=+0x{candidate.VectorOffset:X} selectedIndexField=+0x{candidate.SelectedOffset:X} entries={candidate.Count} selected={candidate.Selected}");
            output.Add($"  Sampled first {Math.Min(candidate.Count, 24)} entries: readableNames={candidate.NameCount}, plausiblePanels={candidate.PanelCount}, plausibleButtons={candidate.ButtonCount}");
            for (var i = 0; i < Math.Min(candidate.Count, 24); i++)
            {
                var entry = candidate.Vector.First + i * entryStride;
                TryReadMemory(entry + nameOffset, out StdWString nameHeader);
                var name = ReadStdWString(nameHeader).Trim();
                TryReadMemory(entry + inventoryPanelOffset, out IntPtr panel);
                TryReadMemory(entry + tabButtonOffset, out IntPtr button);
                output.Add($"    Entry[{i}] selected={i == candidate.Selected} name=[{name}] panel={(IsUserPointer(panel) ? $"0x{panel.ToInt64():X}" : "invalid")} button={(IsUserPointer(button) ? $"0x{button.ToInt64():X}" : "invalid")}");
            }
        }

        if (candidates.Count == 0)
            output.Add("No candidate had both a plausible vector/index pair and corroborating entry fields. This does not disprove the STC; its object may not be a UiElementBase, the stride/fields may differ, or the candidate may sit outside this bounded hierarchy.");
        else
            output.Add("Candidate ranking is diagnostic only. Validate repeated names, selected-index behavior, and panel/button pointers before using any candidate in production.");
        return output;
    }

    /// <summary>
    /// Reads the server-side stash-tab name records independently of the UI tree.
    /// The two candidate LocalPlayerStruct offsets are deliberately tested because
    /// the 0.5.5 reference schema says +0x5B0 while GameHelper2's current
    /// AreaInstanceOffsets says +0x5B8. Both are inline structures: the qword at
    /// the candidate offset is ServerDataPtr itself, not a pointer to LocalPlayerStruct.
    /// TabRecords is on the OUTER ServerData object at +0x38.
    /// </summary>
    public List<string> RunServerTabNameDiagnostic(IntPtr areaInstance, HashSet<long>? activeUiItemEntities = null)
    {
        const int serverDataVectorOffset = 0x48;
        const int tabRecordsOffset = 0x38;
        const int recordNameOffset = 0x08;
        const int blockWindow = 0x8000;
        var maxTabRecordCandidates = blockWindow / IntPtr.Size;
        var output = new List<string>
        {
            "ModFinder — Server-side Stash Tab Name Diagnostic",
            $"Captured: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"AreaInstance: 0x{areaInstance.ToInt64():X}",
            "Reference layout: PoE2 0.5.5. Candidate PlayerInfo offsets +0x5B0 (PoEformance2) and +0x5B8 (GameHelper2 main).",
            "Both PlayerInfo candidates are inline LocalPlayerStruct bases; the qword at +0x00 is ServerDataPtr.",
            "TabRecords is read from OUTER ServerData+0x38. PlayerServerData vector at outer+0x48 is reported as an independent cross-check.",
            "TabRecords is treated as an arena: every pointer-sized slot is tested; no array stride is assumed. Offsets are NOT inventory tab indices.",
            ""
        };

        if (!IsUserPointer(areaInstance))
        {
            output.Add("ERROR: AreaInstance pointer is invalid.");
            return output;
        }

        try
        {
            var successfulCandidates = 0;
            foreach (var playerInfoOffset in new[] { 0x5B0, 0x5B8 })
            {
                output.Add($"--- PlayerInfo candidate AreaInstance+0x{playerInfoOffset:X} ---");
                if (!TryReadMemory(areaInstance + playerInfoOffset, out IntPtr serverData) ||
                    !IsUserPointer(serverData))
                {
                    output.Add("ServerDataPtr: unreadable or implausible.");
                    continue;
                }

                output.Add($"ServerDataPtr: 0x{serverData.ToInt64():X}");

                // This vector is not the source of TabRecords. It verifies the
                // outer ServerData candidate and exposes the local player's inner
                // ServerDataStructure pointer without confusing the two objects.
                var vectorValid = false;
                if (TryReadMemory(serverData + serverDataVectorOffset, out StdVector playerServerData))
                {
                    var first = playerServerData.First.ToInt64();
                    var last = playerServerData.Last.ToInt64();
                    var capacity = playerServerData.End.ToInt64();
                    var bytes = last - first;
                    var capacityBytes = capacity - first;
                    var count = bytes >= 0 && bytes % IntPtr.Size == 0 ? bytes / IntPtr.Size : -1;
                    var capacityCount = capacityBytes >= 0 && capacityBytes % IntPtr.Size == 0
                        ? capacityBytes / IntPtr.Size : -1;
                    vectorValid = IsUserPointer(playerServerData.First) &&
                        last >= first && capacity >= last &&
                        count >= 1 && count <= 64 &&
                        capacityCount >= count && capacityCount <= 128;
                    output.Add($"PlayerServerData vector: begin=0x{first:X}, end=0x{last:X}, capacityEnd=0x{capacity:X}, count={count}, capacity={capacityCount}, sane={vectorValid}");
                    if (vectorValid && TryReadMemory(playerServerData.First, out IntPtr firstStructure))
                    {
                        output.Add($"First ServerDataStructure (local player per reference): 0x{firstStructure.ToInt64():X}, plausible={IsUserPointer(firstStructure)}");
                        if (IsUserPointer(firstStructure))
                            AppendPlayerInventorySnapshot(output, firstStructure, activeUiItemEntities);
                    }
                    else if (vectorValid)
                    {
                        output.Add("First ServerDataStructure pointer: unreadable.");
                    }
                }
                else
                {
                    output.Add("PlayerServerData vector header: unreadable.");
                }

                if (!TryReadMemory(serverData + tabRecordsOffset, out IntPtr block) ||
                    !IsUserPointer(block))
                {
                    output.Add($"TabRecords at outer+0x{tabRecordsOffset:X}: unreadable or implausible.");
                    output.Add("");
                    continue;
                }

                successfulCandidates++;
                output.Add($"TabRecords block: 0x{block.ToInt64():X}");
                output.Add($"Outer candidate cross-check: PlayerServerData vector sane={vectorValid}");

                // TabRecords points to an arena, not a proven 0x18-stride array.
                // Scan every pointer-sized slot and test only the documented
                // StashTabRecord.Name field (+0x08). Do not classify by English
                // capitalization or by strings found elsewhere in the record.
                var found = new List<(int Offset, IntPtr Record, string Name)>();
                var seenRecords = new HashSet<long>();
                var followed = 0;
                for (var offset = 0; offset + IntPtr.Size <= blockWindow; offset += IntPtr.Size)
                {
                    if (!TryReadMemory(block + offset, out IntPtr record) || !IsUserPointer(record))
                        continue;
                    if (!seenRecords.Add(record.ToInt64()))
                        continue;

                    followed++;
                    if (followed > 4096)
                        break;

                    var name = TryReadRecordString(record, recordNameOffset, out var header);
                    if (name.Length > 0)
                        found.Add((offset, record, name));
                }

                output.Add($"Pointer-sized slots inspected: {blockWindow / IntPtr.Size}");
                output.Add($"Distinct plausible record pointers followed: {followed}");
                output.Add($"Records with a valid StashTabRecord.Name at +0x08: {found.Count}");
                output.Add("Raw name-field hits (NOT yet mapped to inventory IDs):");
                foreach (var entry in found.OrderBy(x => x.Offset))
                {
                    TryReadMemory(entry.Record + recordNameOffset, out StdWString header);
                    output.Add($"  TabRecords+0x{entry.Offset:X4} -> record 0x{entry.Record.ToInt64():X} -> \"{entry.Name}\" | header={header}");
                }

                if (found.Count > 1)
                {
                    var gaps = new Dictionary<int, int>();
                    for (var i = 1; i < found.Count; i++)
                    {
                        var gap = found[i].Offset - found[i - 1].Offset;
                        gaps[gap] = gaps.GetValueOrDefault(gap) + 1;
                    }
                    output.Add("Gaps between consecutive name hits (evidence only; no assumed stride):");
                    foreach (var gap in gaps.OrderByDescending(x => x.Value).Take(12))
                        output.Add($"  0x{gap.Key:X}: {gap.Value} occurrence(s)");
                }

                output.Add("Interpretation: a readable string at this field is a candidate record, not proof by itself. Confirmed names must be supplied by the user; no text-shape heuristic is used.");
                output.Add("Inventory ID mapping is resolved separately by exact active-UI item-entity correlation when a unique complete match exists.");
                output.Add("");
            }

            output.Add($"Candidate offsets with readable ServerDataPtr and TabRecords pointer: {successfulCandidates}/2");
            if (successfulCandidates == 0)
                output.Add("Neither candidate resolved. Do not infer the stash-name chain is absent; capture again in a loaded area and re-check the live layout.");
        }
        catch (Exception ex)
        {
            output.Add($"ERROR: {ex.GetType().Name}: {ex.Message}");
        }

        return output;
    }

    /// <summary>
    /// Reads the PlayerInventories vector from the INNER ServerDataStructure.
    /// This gives us the game's inventory IDs and their order, independently of
    /// the TabRecords arena. It deliberately does not infer a tab-name mapping.
    /// </summary>
    private void AppendPlayerInventorySnapshot(List<string> output, IntPtr holder, HashSet<long>? activeUiItemEntities)
    {
        const int playerInventoriesOffset = 0x320;
        const int inventoryEntrySize = 0x18;
        const int inventoryIdOffset = 0x00;
        const int inventoryPointerOffset = 0x08;
        const int columnsOffset = 0x150;
        const int rowsOffset = 0x154;
        const int itemListFirstOffset = 0x170;
        const int itemListLastOffset = 0x178;
        const int maxInventories = 256;
        const int maxCells = 1024;

        output.Add($"PlayerInventories vector at inner+0x{playerInventoriesOffset:X}:");
        if (!TryReadMemory(holder + playerInventoriesOffset, out StdVector inventories))
        {
            output.Add("  Vector header: unreadable.");
            return;
        }

        long first = inventories.First.ToInt64();
        long last = inventories.Last.ToInt64();
        long capacityEnd = inventories.End.ToInt64();
        long bytes = last - first;
        long capacityBytes = capacityEnd - first;
        long count = bytes >= 0 && bytes % inventoryEntrySize == 0
            ? bytes / inventoryEntrySize : -1;
        long capacity = capacityBytes >= 0 && capacityBytes % inventoryEntrySize == 0
            ? capacityBytes / inventoryEntrySize : -1;
        bool sane = IsUserPointer(inventories.First) && last >= first &&
            capacityEnd >= last && count >= 1 && count <= maxInventories &&
            capacity >= count && capacity <= maxInventories;

        output.Add($"  begin=0x{first:X}, end=0x{last:X}, capacityEnd=0x{capacityEnd:X}, count={count}, capacity={capacity}, sane={sane}");
        if (!sane)
        {
            output.Add("  Inventory entries not read because the vector failed validation.");
            return;
        }

        output.Add("  Entries (array order; IDs are game IDs, not tab-name indices):");
        var validEntries = 0;
        var stashEntries = 0;
        var loadedEntries = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = new IntPtr(first + i * inventoryEntrySize);
            if (!TryReadMemory(entry + inventoryIdOffset, out int id) ||
                !TryReadMemory(entry + inventoryPointerOffset, out IntPtr inventory) ||
                !IsUserPointer(inventory))
            {
                output.Add($"    [{i}] unreadable or invalid entry.");
                continue;
            }

            var columns = 0;
            var rows = 0;
            if (!TryReadMemory(inventory + columnsOffset, out columns) ||
                !TryReadMemory(inventory + rowsOffset, out rows) ||
                columns is < 1 or > 64 || rows is < 1 or > 64)
            {
                output.Add($"    [{i}] id={id} inventory=0x{inventory.ToInt64():X} invalid grid ({columns}x{rows}).");
                continue;
            }

            validEntries++;
            bool isShop = id < 0;
            bool isPlayerInventory = id == 1 || id is >= 2 and <= 12 || id is 15 or 16;
            if (!isPlayerInventory) stashEntries++;

            var itemFirst = IntPtr.Zero;
            var itemLast = IntPtr.Zero;
            TryReadMemory(inventory + itemListFirstOffset, out itemFirst);
            TryReadMemory(inventory + itemListLastOffset, out itemLast);
            long itemBytes = itemLast.ToInt64() - itemFirst.ToInt64();
            long cells = IsUserPointer(itemFirst) && itemBytes >= 0 &&
                itemBytes % IntPtr.Size == 0
                ? Math.Min(itemBytes / IntPtr.Size, maxCells) : -1;
            if (cells > 0) loadedEntries++;

            var category = isShop ? "shop-page" : isPlayerInventory ? "player" : "stash-candidate";
            var loadState = cells < 0 ? "not-loaded/invalid" : cells == 0 ? "loaded-empty" : $"loaded-cells={cells}";
            var matchedEntities = new List<(long Entity, int Left, int Top)>();
            if (cells > 0 && activeUiItemEntities != null)
            {
                var seen = new HashSet<long>();
                var cellCount = (int)Math.Min(cells, maxCells);
                for (var cellIndex = 0; cellIndex < cellCount; cellIndex++)
                {
                    var cellAddress = new IntPtr(itemFirst.ToInt64() + cellIndex * IntPtr.Size);
                    if (!TryReadMemory(cellAddress, out IntPtr cell) || !IsUserPointer(cell))
                        continue;
                    if (!TryReadMemory(cell, out IntPtr entity) || !IsUserPointer(entity))
                        continue;
                    var entityValue = entity.ToInt64();
                    if (!seen.Add(entityValue) || !activeUiItemEntities.Contains(entityValue))
                        continue;
                    var left = 0;
                    var top = 0;
                    TryReadMemory(cell + 0x08, out left);
                    TryReadMemory(cell + 0x0C, out top);
                    matchedEntities.Add((entityValue, left, top));
                }
            }

            output.Add($"    [{i}] id={id} ({category}) inventory=0x{inventory.ToInt64():X} grid={columns}x{rows} itemList={loadState}" +
                (activeUiItemEntities == null ? string.Empty : $" active-UI-matches={matchedEntities.Count}"));
            foreach (var match in matchedEntities)
                output.Add($"        UI entity match: 0x{match.Entity:X} at ({match.Left},{match.Top})");
        }

        output.Add($"  Summary: valid inventories={validEntries}/{count}; stash candidates={stashEntries}; inventories with non-empty item lists={loadedEntries}.");
        if (activeUiItemEntities != null)
            output.Add($"  Active UI item entities: {activeUiItemEntities.Count}; total server inventory matches: {output.Count(line => line.Contains("UI entity match:", StringComparison.Ordinal))}.");
        output.Add("  Note: item matches compare InventoryItem.Item entity pointers with item entities found in the active UI tab subtree.");
        output.Add("  Note: an unallocated item list is not proof that the inventory does not exist; unopened tabs may not have their contents loaded.");
    }

    /// <summary>
    /// Captures the actual UI tree around the stash panel, including both the
    /// internal StringId and the rendered text string at +0x390. This is a
    /// diagnostic capture only; it does not guess tab names or mutate memory.
    /// </summary>
    public List<string> RunTabMetadataDiagnostic(IntPtr leftPanel)
    {
        var output = new List<string>
        {
            "ModFinder — Stash Tab Metadata UI Diagnostic",
            $"Captured: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"LeftPanel: 0x{leftPanel.ToInt64():X}",
            "Each row includes UI path, visibility, child count, StringId and rendered text (+0x390).",
            "The rendered text field is only considered evidence when it appears on the actual tab-header subtree.",
            ""
        };

        if (leftPanel == IntPtr.Zero)
        {
            output.Add("ERROR: LeftPanel pointer is null.");
            return output;
        }

        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, "LeftPanel", 0));
        var scanned = 0;
        const int maxNodes = 12000;
        const int maxDepth = 20;

        while (queue.Count > 0 && scanned < maxNodes)
        {
            var (address, path, depth) = queue.Dequeue();
            if (address == IntPtr.Zero || !visited.Add(address.ToInt64()))
                continue;

            try
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                var stringId = ReadStdWString(data.StringIdPtr).Trim();
                var renderedText = string.Empty;
                if (TryReadMemory(address + UiElementNameWStringOffset, out StdWString nativeName))
                    renderedText = ReadStdWString(nativeName).Trim();

                var visible = UiElementBaseFuncs.IsVisibleChecker(data.Flags);
                if (!string.IsNullOrWhiteSpace(stringId) || !string.IsNullOrWhiteSpace(renderedText))
                {
                    output.Add($"{path} | addr=0x{address.ToInt64():X} | visible={visible} | flags=0x{data.Flags:X8} | size=({data.UnscaledSize.X:0.##},{data.UnscaledSize.Y:0.##}) | children={children.Length} | StringId=[{stringId}] | Text390=[{renderedText}]");
                }

                scanned++;
                if (depth >= maxDepth)
                    continue;

                for (var i = 0; i < children.Length; i++)
                    if (children[i] != IntPtr.Zero)
                        queue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }
            catch (Exception ex)
            {
                output.Add($"{path} | addr=0x{address.ToInt64():X} | READ ERROR: {ex.GetType().Name}: {ex.Message}");
                scanned++;
            }
        }

        output.Insert(4, $"Nodes scanned: {scanned}; unique addresses: {visited.Count}; queue remaining: {queue.Count}.");
        output.Add("");
        output.Add("END OF CAPTURE");
        return output;
    }

    public List<string> Run(IntPtr leftPanel)
    {
        lines.Clear();
        lines.Add("Mod Finder — Active Stash / Item Entity Diagnostic");
        lines.Add($"Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        lines.Add($"LeftPanel: 0x{leftPanel.ToInt64():X}");
        lines.Add("Method: StashUtility-style stash container discovery + item entity pointer validation.");
        lines.Add($"Limits: depth {MaxDepth}, nodes {MaxNodes}, item pointer scan 0x{ScanStartOffset:X}..0x{ScanEndOffset:X}.");
        lines.Add("Hidden descendants are traversed too; page visibility is not used to exclude stored items.");
        lines.Add("");

        var candidatePaths = new[]
        {
            new[] { 2, 0, 0, 0, 1, 1 },
            new[] { 2, 0, 0, 0, 0, 1, 1 },
        };
        var foundAnyContainer = false;
        var scannedRoots = new HashSet<long>();

        foreach (var path in candidatePaths)
        {
            var pathText = string.Join("/", path);
            IntPtr container;
            try
            {
                container = ResolvePath(leftPanel, path);
            }
            catch (Exception ex)
            {
                lines.Add($"Candidate path {pathText}: READ ERROR {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            if (container == IntPtr.Zero)
            {
                lines.Add($"Candidate path {pathText}: unresolved.");
                continue;
            }

            foundAnyContainer = true;
            var containerData = ReadMemory<UiElementBaseOffset>(container);
            var tabs = ReadVector<IntPtr>(containerData.ChildrensPtr);
            lines.Add($"Candidate container LeftPanel/{pathText}: 0x{container.ToInt64():X}, children={tabs.Length}, visible={IsElementVisible(container)}, size=({containerData.UnscaledSize.X:0.##},{containerData.UnscaledSize.Y:0.##})");

            var activeTabs = new List<(int Index, IntPtr Address)>();
            for (var i = 0; i < tabs.Length; i++)
            {
                if (tabs[i] == IntPtr.Zero) continue;
                var tabData = ReadMemory<UiElementBaseOffset>(tabs[i]);
                var tabChildren = ReadVector<IntPtr>(tabData.ChildrensPtr);
                var visible = IsElementVisible(tabs[i]);
                lines.Add($"  Tab[{i}] addr=0x{tabs[i].ToInt64():X} visible={visible} localVisible={UiElementBaseFuncs.IsVisibleChecker(tabData.Flags)} children={tabChildren.Length} size=({tabData.UnscaledSize.X:0.##},{tabData.UnscaledSize.Y:0.##})");
                if (visible) activeTabs.Add((i, tabs[i]));
            }

            if (activeTabs.Count == 0)
            {
                lines.Add("  No fully visible tab child found under this candidate container.");
                lines.Add("");
                continue;
            }

            foreach (var active in activeTabs)
            {
                if (!scannedRoots.Add(active.Address.ToInt64())) continue;
                lines.Add($"\nScanning visible tab[{active.Index}] at 0x{active.Address.ToInt64():X} (including hidden descendants)");
                var beforeItems = visitedItems.Count;
                Walk(active.Address, $"LeftPanel/{pathText}/Tab[{active.Index}]", 0);
                lines.Add($"Tab[{active.Index}] scan result: {visitedItems.Count - beforeItems} item entity/entities found.");
            }
            lines.Add("");
        }

        if (!foundAnyContainer)
        {
            lines.Add("Neither known stash-tab container path resolved. No item scan was attempted.");
            lines.Add("Known paths came from StashUtility: LeftPanel/2/0/0/0/1/1 and LeftPanel/2/0/0/0/0/1/1.");
        }

        lines.Add("");
        lines.Add($"TOTAL UI nodes inspected: {NodesScanned}");
        lines.Add($"TOTAL unique item entities found: {visitedItems.Count}");
        Status = foundAnyContainer
            ? $"Stash diagnostic complete: {NodesScanned} UI nodes, {visitedItems.Count} item entities. Export the report."
            : "Stash diagnostic complete: known stash containers did not resolve. Export the report.";
        lines.Add($"Status: {Status}");
        return lines;
    }

    private void Walk(IntPtr address, string path, int depth)
    {
        if (address == IntPtr.Zero || depth > MaxDepth || NodesScanned >= MaxNodes) return;
        if (!visitedNodes.Add(address.ToInt64())) return;

        UiElementBaseOffset data;
        IntPtr[] children;
        try
        {
            data = ReadMemory<UiElementBaseOffset>(address);
            children = ReadVector<IntPtr>(data.ChildrensPtr);
        }
        catch (Exception ex)
        {
            lines.Add($"{path}: node read failed ({ex.GetType().Name}: {ex.Message})");
            NodesScanned++;
            return;
        }

        NodesScanned++;
        var itemAddress = FindItemAddress(address);
        if (itemAddress != IntPtr.Zero && visitedItems.Add(itemAddress.ToInt64()))
        {
            DumpItem(itemAddress, address, path, data);
        }

        for (var i = 0; i < children.Length && NodesScanned < MaxNodes; i++)
        {
            if (children[i] != IntPtr.Zero)
                Walk(children[i], $"{path}/{i}", depth + 1);
        }
    }

    private void DumpItem(IntPtr itemAddress, IntPtr uiNodeAddress, string uiPath, UiElementBaseOffset node)
    {
        lines.Add("");
        lines.Add($"ITEM FOUND at UI node: {uiPath}");
        lines.Add($"  UI node: 0x{uiNodeAddress.ToInt64():X} | localVisible={UiElementBaseFuncs.IsVisibleChecker(node.Flags)} | size=({node.UnscaledSize.X:0.##},{node.UnscaledSize.Y:0.##})");
        lines.Add($"  Entity address: 0x{itemAddress.ToInt64():X}");
        try
        {
            var item = Activator.CreateInstance(
                typeof(Item), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { itemAddress }, null) as Item;
            if (item == null)
            {
                lines.Add("  Item wrapper creation failed.");
                return;
            }
            lines.Add($"  Valid: {item.IsValid}");
            lines.Add($"  Entity path: {item.Path}");
            if (item.TryGetComponent<GameHelper.RemoteObjects.Components.Base>(out var baseComponent))
            {
                lines.Add($"  Base display name: {baseComponent.BaseItemName}");
                lines.Add($"  Base internal name: {baseComponent.InternalName}");
            }
            if (item.TryGetComponent<Mods>(out var mods))
            {
                lines.Add($"  Rarity: {mods.Rarity}");
                AddMods("Implicit", mods.ImplicitMods);
                AddMods("Explicit", mods.ExplicitMods);
                AddMods("Enchant", mods.EnchantMods);
                AddMods("Hellscape/Crucible", mods.HellscapeMods);
            }
            else
            {
                lines.Add("  Mods component: absent");
            }
            if (item.TryGetComponent<ObjectMagicProperties>(out var magic))
                AddMods("ObjectMagicProperties", magic.Mods);
        }
        catch (Exception ex)
        {
            lines.Add($"  Item read failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void AddMods(string label, List<(string name, (float value0, float value1) values)> mods)
    {
        if (mods == null || mods.Count == 0) return;
        lines.Add($"  {label} mods ({mods.Count}):");
        foreach (var mod in mods)
            lines.Add($"    - {mod.name} | values=({FormatFloat(mod.values.value0)}, {FormatFloat(mod.values.value1)})");
    }

    private static string FormatFloat(float value) => float.IsNaN(value) ? "NaN" : value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private IntPtr FindItemAddress(IntPtr elementAddress)
    {
        for (var offset = ScanStartOffset; offset + IntPtr.Size <= ScanEndOffset; offset += IntPtr.Size)
        {
            if (!TryReadMemory(elementAddress + offset, out IntPtr candidate)) continue;
            if (IsValidItemEntity(candidate)) return candidate;
        }
        return IntPtr.Zero;
    }

    private bool IsValidItemEntity(IntPtr address)
    {
        if (!IsUserPointer(address)) return false;
        try
        {
            if (!TryReadMemory(address + 0x08, out IntPtr details) || !IsUserPointer(details)) return false;
            if (!TryReadMemory(details + 0x08, out StdWString name)) return false;
            var path = ReadStdWString(name);
            return path.StartsWith("Metadata/Items", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private bool IsElementVisible(IntPtr address)
    {
        var current = address;
        for (var depth = 0; current != IntPtr.Zero && depth < 20; depth++)
        {
            if (!TryReadMemory(current, out UiElementBaseOffset data)) return false;
            if (data.Self != IntPtr.Zero && data.Self != current) return false;
            if (!UiElementBaseFuncs.IsVisibleChecker(data.Flags)) return false;
            current = data.ParentPtr;
        }
        return current == IntPtr.Zero;
    }

    private IntPtr ResolvePath(IntPtr root, int[] path)
    {
        var current = root;
        foreach (var index in path)
        {
            if (current == IntPtr.Zero) return IntPtr.Zero;
            var data = ReadMemory<UiElementBaseOffset>(current);
            var children = ReadVector<IntPtr>(data.ChildrensPtr);
            if (index < 0 || index >= children.Length) return IntPtr.Zero;
            current = children[index];
        }
        return current;
    }

    private T ReadMemory<T>(IntPtr address) where T : unmanaged
    {
        if (!readMemoryMethods.TryGetValue(typeof(T), out var method))
        {
            method = handle.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .First(m => m.Name == "ReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 1)
                .MakeGenericMethod(typeof(T));
            readMemoryMethods[typeof(T)] = method;
        }
        return (T)method.Invoke(handle, new object[] { address })!;
    }

    private bool TryReadMemory<T>(IntPtr address, out T value) where T : unmanaged
    {
        value = default;
        try
        {
            if (!tryReadMemoryMethods.TryGetValue(typeof(T), out var method))
            {
                method = handle.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .First(m => m.Name == "TryReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 2)
                    .MakeGenericMethod(typeof(T));
                tryReadMemoryMethods[typeof(T)] = method;
            }
            var args = new object[] { address, default(T) };
            var ok = (bool)method.Invoke(handle, args)!;
            value = (T)args[1];
            return ok;
        }
        catch { return false; }
    }

    private T[] ReadVector<T>(StdVector vector) where T : unmanaged
    {
        if (!readVectorMethods.TryGetValue(typeof(T), out var method))
        {
            method = handle.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .First(m => m.Name == "ReadStdVector" && m.IsGenericMethod)
                .MakeGenericMethod(typeof(T));
            readVectorMethods[typeof(T)] = method;
        }
        return (T[])method.Invoke(handle, new object[] { vector })!;
    }

    private string TryReadRecordString(IntPtr record, int fieldOffset, out StdWString header)
    {
        header = default;
        if (!TryReadMemory(record + fieldOffset, out header))
            return string.Empty;

        // MSVC std::wstring: inline storage for capacity <= 7; otherwise Buffer
        // must be a plausible user pointer. Reject malformed headers before asking
        // GameHelper to decode them, since these probes intentionally overlap fields.
        if (header.Length <= 0 || header.Length > 80 ||
            header.Capacity < header.Length || header.Capacity > 256)
            return string.Empty;
        if (header.Capacity > 7 && !IsUserPointer(header.Buffer))
            return string.Empty;

        var value = ReadStdWString(header).Trim();
        if (value.Length == 0 || value.Length > 80 || value.Any(char.IsControl))
            return string.Empty;
        return value;
    }

    // A conservative text-shape heuristic helps separate human-facing labels
    // (for example "Map roll", "Gems", "Shop") from internal resource names
    // (for example "stash_control" or "WorldScreen"). It is diagnostic evidence,
    // not proof that a string is a stash-tab label.
    private static bool IsLikelyDisplayLabel(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 40 ||
            value.Any(char.IsControl) || value.Contains('_') ||
            value.Contains('/') || value.Contains('\\'))
            return false;

        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words.Any(word => word.Any(char.IsLetter)))
            return false;

        // Accept both title-case labels ("Forbidden Rites") and sentence-case
        // labels ("Map roll"). The first word must be capitalized; later words
        // may be lowercase or title-case. Still reject camelCase/PascalCase
        // identifiers such as "WorldScreen" and "EshopMainPage".
        for (var i = 0; i < words.Length; i++)
        {
            var letters = words[i].Where(char.IsLetter).ToArray();
            if (letters.Length == 0)
                return false;

            var titleCase = char.IsUpper(letters[0]) &&
                letters.Skip(1).All(char.IsLower);
            var sentenceCaseContinuation = i > 0 &&
                letters.All(char.IsLower);

            if (!titleCase && !sentenceCaseContinuation)
                return false;
        }

        return true;
    }

    private string ReadStdWString(StdWString value)
    {
        try { return readStdWStringMethod.Invoke(handle, new object[] { value }) as string ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static bool IsUserPointer(IntPtr ptr)
    {
        var value = unchecked((ulong)ptr.ToInt64());
        return value >= 0x10000 && value <= 0x00007FFFFFFFFFFF;
    }
}
