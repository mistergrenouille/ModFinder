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
internal sealed partial class StashScanDiagnostic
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
    /// Enumerates all item entities exposed by the specialised Uniques collection.
    /// The collection is located through the validated STC catalogue entry named
    /// Unq/Uniques; all content pages are traversed, including hidden pages.
    /// </summary>
    public HashSet<long> DiscoverUniqueCollectionItemEntities(IntPtr leftPanel, out string scanDetail)
    {
        const int entriesVectorOffset = 0x340;
        const int selectedIndexOffset = 0x358;
        const int entryStride = 0x90;
        var result = new HashSet<long>();
        scanDetail = "Uniques collection not found.";
        if (!IsUserPointer(leftPanel))
        {
            scanDetail = "Invalid LeftPanel root.";
            return result;
        }

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));
        IntPtr catalogue = IntPtr.Zero;
        StdVector entries = default;
        while (queue.Count > 0 && visited.Count < 5000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;
            try
            {
                if (TryReadMemory(address + entriesVectorOffset, out StdVector candidate))
                {
                    long first = candidate.First.ToInt64();
                    long last = candidate.Last.ToInt64();
                    long end = candidate.End.ToInt64();
                    long bytes = last - first;
                    long count = bytes >= 0 && bytes % entryStride == 0 ? bytes / entryStride : -1;
                    long capacity = end >= first && (end - first) % entryStride == 0
                        ? (end - first) / entryStride : -1;
                    if (IsUserPointer(candidate.First) && count is >= 1 and <= 400 &&
                        end >= last && capacity >= count && capacity <= 400 &&
                        TryReadMemory(address + selectedIndexOffset, out int selected) &&
                        selected >= -1 && selected < count)
                    {
                        var validNames = 0;
                        for (var index = 0; index < Math.Min((int)count, 24); index++)
                        {
                            if (!TryReadMemory(candidate.First + index * entryStride, out StdWString header))
                                continue;
                            var name = ReadStdWString(header).Trim();
                            if (name.Length > 0 && name.Length <= 80 && !name.Any(char.IsControl))
                                validNames++;
                        }
                        if (validNames >= Math.Min(2, (int)count))
                        {
                            catalogue = address;
                            entries = candidate;
                            break;
                        }
                    }
                }

                if (depth >= 40) continue;
                var data = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(data.ChildrensPtr))
                    if (IsUserPointer(child))
                        queue.Enqueue((child, depth + 1));
            }
            catch { }
        }

        if (catalogue == IntPtr.Zero)
        {
            scanDetail = $"Validated stash catalogue not found (visited {visited.Count} nodes).";
            return result;
        }

        var countEntries = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / entryStride);
        IntPtr uniquePanel = IntPtr.Zero;
        string matchedName = string.Empty;
        for (var index = 0; index < countEntries; index++)
        {
            var entry = entries.First + index * entryStride;
            if (!TryReadMemory(entry, out StdWString header))
                continue;
            var name = ReadStdWString(header).Trim();
            if (!name.Equals("Unq", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("Uniques", StringComparison.OrdinalIgnoreCase))
                continue;
            if (TryReadMemory(entry + 0x80, out IntPtr panel) && IsUserPointer(panel))
            {
                uniquePanel = panel;
                matchedName = name;
                break;
            }
        }

        if (!IsUserPointer(uniquePanel))
        {
            scanDetail = "Catalogue found, but no Unq/Uniques panel entry was available.";
            return result;
        }

        IntPtr pageRoot;
        try { pageRoot = ResolvePath(uniquePanel, new[] { 0, 1 }); }
        catch { pageRoot = IntPtr.Zero; }
        if (!IsUserPointer(pageRoot))
        {
            scanDetail = $"Uniques tab '{matchedName}' found, but its content-page root was invalid.";
            return result;
        }

        var pages = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(pageRoot).ChildrensPtr);
        var scannedNodes = 0;
        var entityReferences = 0;
        for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
        {
            if (!IsUserPointer(pages[pageIndex])) continue;
            var pageQueue = new Queue<(IntPtr Address, int Depth)>();
            var pageVisited = new HashSet<long>();
            pageQueue.Enqueue((pages[pageIndex], 0));
            while (pageQueue.Count > 0 && pageVisited.Count < 3000)
            {
                var (address, depth) = pageQueue.Dequeue();
                if (!IsUserPointer(address) || !pageVisited.Add(address.ToInt64()))
                    continue;
                scannedNodes++;
                // Collection cards reference their item entity at +0x4E0; the
                // wider range also accommodates nested card wrappers seen in captures.
                for (var offset = 0x20; offset <= 0xA00; offset += IntPtr.Size)
                {
                    if (!TryReadMemory(address + offset, out IntPtr candidate) ||
                        !IsValidItemEntity(candidate))
                        continue;
                    entityReferences++;
                    result.Add(candidate.ToInt64());
                }

                if (depth >= 28) continue;
                try
                {
                    var data = ReadMemory<UiElementBaseOffset>(address);
                    foreach (var child in ReadVector<IntPtr>(data.ChildrensPtr))
                        if (IsUserPointer(child))
                            pageQueue.Enqueue((child, depth + 1));
                }
                catch { }
            }
        }

        scanDetail = $"source=Uniques collection; tab='{matchedName}'; pages={pages.Length}; nodes={scannedNodes}; validEntityReferences={entityReferences}; uniqueEntities={result.Count}";
        return result;
    }

    /// <summary>
    /// Enumerates stash-tab slots using the same UI paths and active-tab structure
    /// detection as StashUtility (GameHelper v1.5.11). Tab names are not exposed
    /// by GameHelper's stash UI wrapper, so the stable UI child index is retained.
    /// </summary>
    public List<StashTabInfo> DiscoverTabs(IntPtr leftPanel)
    {
        // The live STC catalogue is the authoritative source for tab order and
        // display names. GameHelper's generic tab-child tree does not expose them.
        const int entriesVectorOffset = 0x340;
        const int selectedIndexOffset = 0x358;
        const int entryStride = 0x90;
        const int nameOffset = 0x00;

        var result = new List<StashTabInfo>();
        if (!IsUserPointer(leftPanel))
            return result;

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));
        IntPtr catalogue = IntPtr.Zero;
        StdVector entries = default;
        var selectedIndex = -1;

        while (queue.Count > 0 && visited.Count < 5000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;

            try
            {
                if (TryReadMemory(address + entriesVectorOffset, out StdVector candidate))
                {
                    long first = candidate.First.ToInt64();
                    long last = candidate.Last.ToInt64();
                    long capacityEnd = candidate.End.ToInt64();
                    long bytes = last - first;
                    long capacityBytes = capacityEnd - first;
                    long count = bytes >= 0 && bytes % entryStride == 0 ? bytes / entryStride : -1;
                    long capacity = capacityBytes >= 0 && capacityBytes % entryStride == 0
                        ? capacityBytes / entryStride : -1;

                    if (IsUserPointer(candidate.First) && last >= first && capacityEnd >= last &&
                        count is >= 1 and <= 400 && capacity >= count && capacity <= 400 &&
                        TryReadMemory(address + selectedIndexOffset, out int selected) &&
                        selected >= -1 && selected < count)
                    {
                        var validEntries = 0;
                        for (var i = 0; i < Math.Min((int)count, 24); i++)
                        {
                            var entry = candidate.First + i * entryStride;
                            if (TryReadMemory(entry + nameOffset, out StdWString header))
                            {
                                var name = ReadStdWString(header).Trim();
                                if (name.Length > 0 && name.Length <= 80 && !name.Any(char.IsControl))
                                    validEntries++;
                            }
                        }

                        if (validEntries >= Math.Min(2, (int)count))
                        {
                            catalogue = address;
                            entries = candidate;
                            selectedIndex = selected;
                            break;
                        }
                    }
                }

                if (depth >= 40)
                    continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child))
                        queue.Enqueue((child, depth + 1));
            }
            catch { }
        }

        if (catalogue == IntPtr.Zero)
            return result;

        var entryCount = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / entryStride);
        for (var i = 0; i < entryCount; i++)
        {
            var entry = entries.First + i * entryStride;
            if (!TryReadMemory(entry + nameOffset, out StdWString header))
                continue;

            var name = ReadStdWString(header).Trim();
            if (name.Length > 80 || name.Any(char.IsControl))
                name = string.Empty;

            // Prefer the tab panel's own structure/type hints. Display labels
            // are frequently abbreviated or custom-renamed (for example "Cur",
            // "Mp", or "Skt"), so text matching is only a fallback.
            var type = string.Empty;
            if (TryReadMemory(entry + 0x80, out IntPtr panel) && IsUserPointer(panel))
            {
                try { type = DetectTabType(panel); }
                catch { type = string.Empty; }
            }
            // The catalogue name is user-editable. Never use it as a type fallback.
            if (string.IsNullOrWhiteSpace(type))
                type = "Unknown";
            result.Add(new StashTabInfo(i, type, name, i == selectedIndex));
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
                // StringIdPtr is engine-owned metadata. The visible text at +0x390
                // is a user-editable tab label and must never influence classification.
                var type = TypeFromText(id);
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
    /// Collects item entity pointers from one stash tab. When panel paths are
    /// supplied, only those structural branches are scanned; an empty list scans
    /// the complete tab. Addresses are deduplicated because multiple panel views
    /// can reference the same underlying inventory.
    /// </summary>
    public HashSet<long> DiscoverTabItemEntities(
        IntPtr leftPanel, int tabIndex, IReadOnlyCollection<string>? selectedPanelPaths, out string scanDetail)
    {
        const int vectorOffset = 0x340, selectedIndexOffset = 0x358, stride = 0x90;
        var result = new HashSet<long>();
        scanDetail = "start";
        if (!IsUserPointer(leftPanel) || tabIndex < 0) { scanDetail = "invalid root or tab index"; return result; }

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));
        StdVector entries = default;
        var catalogueSelectedIndex = -1;
        var catalogueSelectedName = "unknown";
        var found = false;
        while (queue.Count > 0 && visited.Count < 5000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                if (TryReadMemory(address + vectorOffset, out StdVector candidate))
                {
                    long first = candidate.First.ToInt64(), last = candidate.Last.ToInt64(), end = candidate.End.ToInt64();
                    long bytes = last - first;
                    long count = bytes >= 0 && bytes % stride == 0 ? bytes / stride : -1;
                    if (IsUserPointer(candidate.First) && count is >= 1 and <= 400 &&
                        end >= last && (end - first) % stride == 0 &&
                        TryReadMemory(address + selectedIndexOffset, out int selectedIndex) &&
                        selectedIndex >= -1 && selectedIndex < count)
                    {
                        var validNames = 0;
                        for (var i = 0; i < Math.Min((int)count, 24); i++)
                            if (TryReadMemory(candidate.First + i * stride, out StdWString header))
                            {
                                var name = ReadStdWString(header).Trim();
                                if (name.Length > 0 && name.Length <= 80 && !name.Any(char.IsControl)) validNames++;
                            }
                        if (validNames >= Math.Min(2, (int)count))
                        {
                            entries = candidate;
                            catalogueSelectedIndex = selectedIndex;
                            if (selectedIndex >= 0 && selectedIndex < count &&
                                TryReadMemory(candidate.First + selectedIndex * stride, out StdWString selectedHeader))
                                catalogueSelectedName = ReadStdWString(selectedHeader).Trim();
                            found = true;
                            break;
                        }
                    }
                }
                if (depth >= 40) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        if (!found) { scanDetail = $"catalogue not found; visited {visited.Count} nodes"; return result; }

        var tabCount = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / stride);
        if (tabIndex >= tabCount) { scanDetail = $"catalogue found ({tabCount} tabs), requested index out of range"; return result; }
        var entry = entries.First + tabIndex * stride;
        var requestedTabName = "unknown";
        if (TryReadMemory(entry, out StdWString requestedHeader))
            requestedTabName = ReadStdWString(requestedHeader).Trim();
        if (!TryReadMemory(entry + 0x80, out IntPtr tabRoot) || !IsUserPointer(tabRoot))
        { scanDetail = $"catalogue found ({tabCount} tabs), tab root invalid"; return result; }

        // Prefer the tab-content subtree: panel paths are discovered from this
        // exact tree, and its descendants reference the item entities shown in the
        // corresponding inventory view. The catalogue entry root is only a fallback
        // for stash layouts where the tab-content tree is unavailable.
        var contentItems = DiscoverTabContentItemEntities(
            leftPanel, tabIndex, selectedPanelPaths,
            out var contentChildCount, out var contentPathsResolved, out var contentDetail);
        // Panel discovery deliberately compares both UI representations and may
        // select the richer catalogue branch. If the chosen structural path does
        // not exist in the tab-content branch, continue below and resolve that same
        // path against the catalogue root instead of returning an empty scan.
        var hasPanelSelection = selectedPanelPaths != null && selectedPanelPaths.Count > 0;
        if (contentDetail.StartsWith("tabContentChild=", StringComparison.Ordinal))
        {
            if (!hasPanelSelection || contentPathsResolved > 0)
            {
                scanDetail = $"requestedIndex={tabIndex} ({requestedTabName}); catalogue={tabCount} tabs; catalogueSelectedIndex={catalogueSelectedIndex} ({catalogueSelectedName}); sourceTree=tab-content; {contentDetail}";
                return contentItems;
            }
        }

        var roots = new List<IntPtr>();
        var pathsResolved = 0;
        if (selectedPanelPaths == null || selectedPanelPaths.Count == 0)
        {
            roots.Add(tabRoot);
        }
        else
        {
            var pathQueue = new Queue<(IntPtr Address, string Path, int Depth)>();
            var pathVisited = new HashSet<long>();
            pathQueue.Enqueue((tabRoot, "panel", 0));
            while (pathQueue.Count > 0 && pathVisited.Count < 3200)
            {
                var (address, path, depth) = pathQueue.Dequeue();
                if (!IsUserPointer(address) || !pathVisited.Add(address.ToInt64())) continue;
                if (selectedPanelPaths.Contains(path, StringComparer.Ordinal))
                { roots.Add(address); pathsResolved++; }
                if (depth >= 28) continue;
                try
                {
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                    for (var i = 0; i < children.Length; i++)
                        if (IsUserPointer(children[i]))
                            pathQueue.Enqueue((children[i], $"{path}/{i}", depth + 1));
                }
                catch { }
            }
        }

        // A selected structural path can become stale when the game lazily
        // rebuilds a tab's UI tree. Do not silently report an empty scan: if none
        // of the saved paths resolved, scan the tab root and let the caller's
        // address de-duplication keep overlapping panel views safe.
        var usedTabRootFallback = roots.Count == 0;
        if (usedTabRootFallback)
            roots.Add(tabRoot);

        foreach (var root in roots)
        {
            var itemQueue = new Queue<(IntPtr Address, int Depth)>();
            var itemVisited = new HashSet<long>();
            itemQueue.Enqueue((root, 0));
            while (itemQueue.Count > 0 && itemVisited.Count < 3200)
            {
                var (address, depth) = itemQueue.Dequeue();
                if (!IsUserPointer(address) || !itemVisited.Add(address.ToInt64())) continue;
                try
                {
                    var entity = FindItemAddress(address);
                    if (IsUserPointer(entity)) result.Add(entity.ToInt64());
                    if (depth >= 28) continue;
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                        if (IsUserPointer(child)) itemQueue.Enqueue((child, depth + 1));
                }
                catch { }
            }
        }
        scanDetail = $"requestedIndex={tabIndex} ({requestedTabName}); catalogue={tabCount} tabs; catalogueSelectedIndex={catalogueSelectedIndex} ({catalogueSelectedName}); sourceTree=catalogue-root; paths={selectedPanelPaths?.Count ?? 0}/{pathsResolved}; roots={roots.Count}; tabRootFallback={usedTabRootFallback}; contentFallback=[{contentDetail}; children={contentChildCount}; paths={contentPathsResolved}; items={contentItems.Count}]";
        return result;
    }

    /// <summary>
    /// Finds item entity pointers actually referenced by the currently active stash-tab UI
    /// subtree. These are compared against InventoryItem.Item pointers in server inventories.
    /// </summary>
    /// <summary>
    /// Enumerates item entities from the stash UI's tab-content container by
    /// catalogue index. Unlike the legacy active-only scanner, this does not
    /// require the requested tab to be visible. The tab-content container uses
    /// the same ordered child slots as the stash catalogue.
    /// </summary>
    public HashSet<long> DiscoverTabContentItemEntities(
        IntPtr leftPanel, int tabIndex, IReadOnlyCollection<string>? selectedPanelPaths,
        out int childCount, out int resolvedPaths, out string scanDetail)
    {
        childCount = 0;
        resolvedPaths = 0;
        scanDetail = "tab content container not found";
        var result = new HashSet<long>();
        if (!IsUserPointer(leftPanel) || tabIndex < 0)
        {
            scanDetail = "invalid root or tab index";
            return result;
        }

        var container = FindTabContentContainer(leftPanel, out childCount);
        if (container == IntPtr.Zero)
        {
            scanDetail = "tab content container not found";
            return result;
        }

        var tabRoots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(container).ChildrensPtr);
        if (tabIndex >= tabRoots.Length || !IsUserPointer(tabRoots[tabIndex]))
        {
            scanDetail = $"tab content child unavailable; children={tabRoots.Length}; requested={tabIndex}";
            return result;
        }

        var tabRoot = tabRoots[tabIndex];
        var roots = new List<IntPtr>();
        if (selectedPanelPaths == null || selectedPanelPaths.Count == 0)
        {
            roots.Add(tabRoot);
        }
        else
        {
            var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
            var visited = new HashSet<long>();
            queue.Enqueue((tabRoot, "panel", 0));
            while (queue.Count > 0 && visited.Count < 3200)
            {
                var (address, path, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
                if (selectedPanelPaths.Contains(path, StringComparer.Ordinal))
                {
                    roots.Add(address);
                    resolvedPaths++;
                }
                if (depth >= 28) continue;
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
            // Do not silently widen a panel-only selection to the entire tab.
            // If paths don't resolve, return no items and surface the mismatch.
        }

        foreach (var root in roots)
        {
            var queue = new Queue<(IntPtr Address, int Depth)>();
            var visited = new HashSet<long>();
            queue.Enqueue((root, 0));
            while (queue.Count > 0 && visited.Count < MaxNodes)
            {
                var (address, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
                try
                {
                    var entity = FindItemAddress(address);
                    if (IsUserPointer(entity)) result.Add(entity.ToInt64());
                    if (depth >= MaxDepth) continue;
                    var children = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(address).ChildrensPtr);
                    foreach (var child in children)
                        if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
                }
                catch { }
            }
        }
        scanDetail = $"tabContentChild={tabIndex}/{childCount}; paths={selectedPanelPaths?.Count ?? 0}/{resolvedPaths}; roots={roots.Count}; items={result.Count}";
        return result;
    }

    /// <summary>
    /// Finds item entity pointers actually referenced by the currently active stash-tab UI subtree.
    /// Retained for diagnostics and inventory correlation.
    /// </summary>

    /// <summary>
    /// Finds the catalogue-indexed stash content container from the live UI tree.
    /// No child-index paths are assumed; candidates are validated by their ordered
    /// child vector and by the number of visible, valid tab roots.
    /// </summary>
    private IntPtr FindTabContentContainer(IntPtr leftPanel, out int childCount)
    {
        childCount = 0;
        if (!IsUserPointer(leftPanel)) return IntPtr.Zero;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        var ranked = new List<(IntPtr Address, int Count, int VisibleChildren, int Depth, bool Visible)>();
        queue.Enqueue((leftPanel, 0));
        while (queue.Count > 0 && visited.Count < 5000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                if (children.Length >= 2 && children.Length <= 400)
                {
                    var valid = 0;
                    var visible = 0;
                    foreach (var child in children)
                    {
                        if (!IsUserPointer(child)) continue;
                        valid++;
                        if (IsElementVisible(child)) visible++;
                    }
                    if (valid == children.Length && visible > 0)
                        ranked.Add((address, children.Length, visible, depth, IsElementVisible(address)));
                }
                if (depth >= 40) continue;
                foreach (var child in children)
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        if (ranked.Count == 0) return IntPtr.Zero;
        var best = ranked.OrderByDescending(x => x.Visible)
            .ThenByDescending(x => x.VisibleChildren)
            .ThenBy(x => x.Depth).ThenByDescending(x => x.Count).ToArray();
        if (best.Length > 1 && best[0].Visible == best[1].Visible &&
            best[0].VisibleChildren == best[1].VisibleChildren &&
            best[0].Depth == best[1].Depth && best[0].Count == best[1].Count)
            return IntPtr.Zero;
        childCount = best[0].Count;
        return best[0].Address;
    }

    public HashSet<long> DiscoverActiveTabItemEntities(IntPtr leftPanel, out int activeIndex)
    {
        activeIndex = -1;
        var result = new HashSet<long>();
        var container = FindTabContentContainer(leftPanel, out _);
        if (container == IntPtr.Zero) return result;
        try
        {
            var tabs = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(container).ChildrensPtr);
            for (var i = 0; i < tabs.Length; i++)
                if (tabs[i] != IntPtr.Zero && IsElementVisible(tabs[i]))
                {
                    activeIndex = i;
                    break;
                }
        }
        catch { return result; }
        if (activeIndex >= 0)
            result = DiscoverTabContentItemEntities(leftPanel, activeIndex, null, out _, out _, out _);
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
        out int matchedEntityCount,
        out int completeMatchCount)
    {
        activeIndex = -1;
        matchedEntityCount = 0;
        completeMatchCount = 0;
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
        var bestMatchCount = 0;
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

            bestMatchCount = Math.Max(bestMatchCount, matches.Count);
            if (matches.Count == uiEntities.Count)
                completeMatches.Add((id, matches.Count));
        }

        matchedEntityCount = bestMatchCount;
        completeMatchCount = completeMatches.Count;
        return completeMatches.Count == 1 ? completeMatches[0].Id : -1;
    }

    public int DiscoverActiveTabIndex(IntPtr leftPanel)
    {
        // The tab-content children are not a reliable selection indicator: more
        // than one child can be visible, and the first visible child is not
        // necessarily the selected stash tab. The STC catalogue's selectedIndex
        // field (+0x358) is the same index used by DiscoverTabs for IsActive.
        const int entriesVectorOffset = 0x340;
        const int selectedIndexOffset = 0x358;
        const int entryStride = 0x90;

        if (!IsUserPointer(leftPanel))
            return -1;

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));

        while (queue.Count > 0 && visited.Count < 5000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;

            try
            {
                if (TryReadMemory(address + entriesVectorOffset, out StdVector candidate))
                {
                    long first = candidate.First.ToInt64();
                    long last = candidate.Last.ToInt64();
                    long end = candidate.End.ToInt64();
                    long bytes = last - first;
                    long count = bytes >= 0 && bytes % entryStride == 0 ? bytes / entryStride : -1;
                    long capacity = end >= first && (end - first) % entryStride == 0
                        ? (end - first) / entryStride : -1;

                    if (IsUserPointer(candidate.First) && count is >= 1 and <= 400 &&
                        end >= last && capacity >= count && capacity <= 400 &&
                        TryReadMemory(address + selectedIndexOffset, out int selectedIndex) &&
                        selectedIndex >= -1 && selectedIndex < count)
                    {
                        var validNames = 0;
                        for (var i = 0; i < Math.Min((int)count, 24); i++)
                        {
                            if (!TryReadMemory(candidate.First + i * entryStride, out StdWString header))
                                continue;
                            var name = ReadStdWString(header).Trim();
                            if (name.Length > 0 && name.Length <= 80 && !name.Any(char.IsControl))
                                validNames++;
                        }

                        if (validNames >= Math.Min(2, (int)count))
                            return selectedIndex;
                    }
                }

                if (depth >= 40)
                    continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child))
                        queue.Enqueue((child, depth + 1));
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
            "Divination", "Expedition", "Socketable", "Breach", "Ritual", "Abyss", "Ultimatum"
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
                 false))
                return "Normal/Quad";
        }

        var flatRoot = ResolvePath(tab, new[] { 0 });
        if (flatRoot != IntPtr.Zero && HasSize(flatRoot))
        {
            var slots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(flatRoot).ChildrensPtr);
            if (slots.Length > 0 && slots.Length <= 500 &&
                (slots.Any(slot => slot != IntPtr.Zero && FindItemAddress(slot) != IntPtr.Zero) ||
                 false))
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
    public List<string> RunStashTabContainerDiagnostic(IntPtr leftPanel, IntPtr areaInstance)
    {
        const int entriesVectorOffset = 0x340;
        const int selectedIndexOffset = 0x358;
        const int entryStride = 0x90;
        const int nameOffset = 0x00;
        const int inventoryPanelOffset = 0x80;
        const int tabButtonOffset = 0x88;
        var output = new List<string>
        {
            "ModFinder — Stash Tab Catalogue / Inventory Correlation Diagnostic",
            $"Captured: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            "Catalogue candidate confirmed structurally in live capture: vector +0x340, selected index +0x358, entry stride 0x90.",
            "Entry fields: name +0x00, inventory panel +0x80, tab button +0x88.",
            "The panel-to-server inventory link is tested by collecting item entity pointers under each panel and matching them against PlayerInventories.",
            "Only unique complete entity matches are reported as confirmed; empty/unloaded panels remain unresolved.",
            ""
        };
        if (!IsUserPointer(leftPanel))
        {
            output.Add("ERROR: LeftPanel pointer is invalid.");
            return output;
        }

        // Re-use the recursive hierarchy walk to find the owning catalogue.
        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, "LeftPanel", 0));
        IntPtr catalogue = IntPtr.Zero;
        StdVector entries = default;
        int selectedIndex = -1;
        string cataloguePath = string.Empty;
        while (queue.Count > 0 && visited.Count < 5000)
        {
            var (address, path, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;
            try
            {
                if (TryReadMemory(address + entriesVectorOffset, out StdVector candidate))
                {
                    long first = candidate.First.ToInt64();
                    long last = candidate.Last.ToInt64();
                    long end = candidate.End.ToInt64();
                    long bytes = last - first;
                    long capacityBytes = end - first;
                    long count = bytes >= 0 && bytes % entryStride == 0 ? bytes / entryStride : -1;
                    long capacity = capacityBytes >= 0 && capacityBytes % entryStride == 0 ? capacityBytes / entryStride : -1;
                    if (IsUserPointer(candidate.First) && last >= first && end >= last &&
                        count >= 2 && count <= 400 && capacity >= count && capacity <= 400 &&
                        TryReadMemory(address + selectedIndexOffset, out int selected) &&
                        selected >= -1 && selected < count)
                    {
                        var names = 0;
                        var panels = 0;
                        var buttons = 0;
                        for (var n = 0; n < Math.Min((int)count, 24); n++)
                        {
                            var entry = candidate.First + n * entryStride;
                            if (TryReadMemory(entry + nameOffset, out StdWString nameHeader))
                            {
                                var name = ReadStdWString(nameHeader).Trim();
                                if (!string.IsNullOrWhiteSpace(name) && name.Length <= 80 && !name.Any(char.IsControl))
                                    names++;
                            }
                            if (TryReadMemory(entry + inventoryPanelOffset, out IntPtr panel) && IsUserPointer(panel)) panels++;
                            if (TryReadMemory(entry + tabButtonOffset, out IntPtr button) && IsUserPointer(button)) buttons++;
                        }
                        if (names >= 12 && panels >= 12 && buttons >= 12)
                        {
                            catalogue = address;
                            entries = candidate;
                            selectedIndex = selected;
                            cataloguePath = path;
                            break;
                        }
                    }
                }

                if (depth < 40)
                {
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                    for (var n = 0; n < children.Length; n++)
                        if (IsUserPointer(children[n]))
                            queue.Enqueue((children[n], $"{path}/{n}", depth + 1));
                }
            }
            catch { }
        }

        output.Add($"UI objects visited: {visited.Count}; catalogue={(catalogue == IntPtr.Zero ? "not found" : $"0x{catalogue.ToInt64():X}")}; path={cataloguePath}");
        if (catalogue == IntPtr.Zero)
        {
            output.Add("No catalogue passed the exact +0x340/+0x358 layout and entry-field checks.");
            return output;
        }

        var inventoryEntities = ReadServerInventoryEntitySets(areaInstance, output);
        var inventoryPointerIds = ReadServerInventoryPointerIds(areaInstance, output);
        AppendReverseReferenceProbes(leftPanel, areaInstance, output);
        AppendNestedTabControlProbe(entries, countEntries: (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / entryStride), selectedIndex, output);
        AppendNestedInventoryCorrelationProbe(entries, countEntries: (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / entryStride), areaInstance, output);
        var countEntries = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / entryStride);
        output.Add($"Catalogue entries: {countEntries}; selected index: {selectedIndex}");
        output.Add("Per-tab results:");
        var resolved = 0;
        for (var i = 0; i < countEntries; i++)
        {
            var entry = entries.First + i * entryStride;
            TryReadMemory(entry + nameOffset, out StdWString nameHeader);
            var name = ReadStdWString(nameHeader).Trim();
            TryReadMemory(entry + inventoryPanelOffset, out IntPtr panel);
            TryReadMemory(entry + tabButtonOffset, out IntPtr button);
            var entities = CollectPanelItemEntities(panel, 1600, 28);
            var viewContainers = CollectPanelInventoryViewContainers(panel, 1600, 28);
            var viewLinks = viewContainers.Keys
                .Where(pointer => inventoryPointerIds.ContainsKey(pointer))
                .Select(pointer => (Pointer: pointer, Id: inventoryPointerIds[pointer], Views: viewContainers[pointer].Count))
                .ToList();
            var matches = new List<(int Id, int Count)>();
            if (viewLinks.Count == 1)
            {
                // InventoryItemView.ContainerBacklink (+0x758) is the direct
                // InventoryStruct pointer. This is stronger than matching item
                // entities and also works when the tab panel itself is inactive.
                matches.Add((viewLinks[0].Id, viewLinks[0].Views));
            }
            else if (viewLinks.Count == 0 && entities.Count > 0)
            {
                // Keep the older exact entity-set correlation as a fallback.
                foreach (var inventory in inventoryEntities)
                {
                    var overlap = entities.Count(inventory.Value.Contains);
                    if (overlap == entities.Count)
                        matches.Add((inventory.Key, overlap));
                }
            }
            var inventoryText = viewLinks.Count > 1
                ? "AMBIGUOUS-VIEW-CONTAINERS:" + string.Join(",", viewLinks.Select(x => x.Id))
                : matches.Count == 1 ? matches[0].Id.ToString()
                : matches.Count > 1 ? "AMBIGUOUS:" + string.Join(",", matches.Select(x => x.Id))
                : "unresolved";
            if (matches.Count == 1) resolved++;
            var viewText = viewContainers.Count == 0 ? "none" :
                string.Join(",", viewContainers.Select(x =>
                    $"0x{x.Key:X}:{x.Value.Count}=>{(inventoryPointerIds.TryGetValue(x.Key, out var id) ? id.ToString() : "not-in-server-vector")}"));
            output.Add($"  Tab[{i}] selected={i == selectedIndex} name=[{name}] panel={(IsUserPointer(panel) ? $"0x{panel.ToInt64():X}" : "invalid")} button={(IsUserPointer(button) ? $"0x{button.ToInt64():X}" : "invalid")} uiItemEntities={entities.Count} uiItemViews={viewContainers.Sum(x => x.Value.Count)} viewContainers=[{viewText}] inventoryId={inventoryText}");
        }
        output.Add($"Unique complete tab-to-inventory links: {resolved}/{countEntries}");
        output.Add("A panel with zero visible item entities may be empty, unloaded, or use a different subtree; it is not assigned an ID by guesswork.");

        AppendTabIdentityMetadataProbe(entries, countEntries, output);
        AppendActiveSelectionConsistencyProbe(leftPanel, catalogue, entries, countEntries, selectedIndex, output);
        for (var tabIndex = 0; tabIndex < countEntries; tabIndex++)
        {
            var tabEntry = entries.First + tabIndex * entryStride;
            if (!TryReadMemory(tabEntry + nameOffset, out StdWString tabNameHeader)) continue;
            var tabName = ReadStdWString(tabNameHeader).Trim();
            if (tabName.Equals("Unq", StringComparison.OrdinalIgnoreCase) ||
                tabName.Equals("Uniques", StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadMemory(tabEntry + inventoryPanelOffset, out IntPtr uniquePanel) && IsUserPointer(uniquePanel))
                    AppendUniqueTabStructureProbe(leftPanel, uniquePanel, areaInstance, output);
            }
        }
        return output;
    }

    /// <summary>
    /// Captures engine-owned StringId values and the exact structural signature
    /// used by DetectTabType. Display names are printed only as labels for locating
    /// the corresponding entries; they are never used to classify a tab.
    /// </summary>

    /// <summary>
    /// Read-only structural probe for the specialised Uniques collection UI (Build 320).
    /// Geometry is reported as evidence only; no category-to-inventory mapping is inferred.
    /// </summary>
    private void AppendUniqueTabStructureProbe(IntPtr leftPanel, IntPtr uniquePanel, IntPtr areaInstance, List<string> output)
    {
        output.Add("");
        output.Add("=== UNIQUES CATEGORY / COLLECTION COUNTER STRUCTURE PROBE ===");
        output.Add("Read-only: captures category-control candidates, rendered text and hierarchy paths.");
        static bool PlausibleTextHeader(StdWString value) =>
            value.Length > 0 && value.Length <= 80 && value.Capacity >= value.Length &&
            value.Capacity <= 256 && (value.Capacity <= 7 || IsUserPointer(value.Buffer));
        string ReadNodeText(IntPtr address)
        {
            if (!TryReadMemory(address + UiElementNameWStringOffset, out StdWString header) || !PlausibleTextHeader(header)) return string.Empty;
            var value = ReadStdWString(header).Trim();
            return value.Length <= 80 && !value.Any(char.IsControl) ? value : string.Empty;
        }
        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((uniquePanel, "Unq", 0));
        var nodeCount = 0; var textCount = 0; var squareCandidates = 0;
        while (queue.Count > 0 && visited.Count < 1800)
        {
            var (address, path, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                var text = ReadNodeText(address);
                var width = data.UnscaledSize.X; var height = data.UnscaledSize.Y;
                var square = width is >= 42 and <= 125 && height is >= 42 and <= 125 && Math.Abs(width - height) <= 18;
                nodeCount++;
                if (text.Length > 0)
                {
                    textCount++;
                    output.Add($"UNIQUES-TEXT path={path} addr=0x{address.ToInt64():X} text=[{text}] size={width:0.##}x{height:0.##} children={children.Length} visible={IsElementVisible(address)} flags=0x{data.Flags:X8}");
                }
                if (square)
                {
                    squareCandidates++;
                    output.Add($"UNIQUES-SQUARE path={path} addr=0x{address.ToInt64():X} size={width:0.##}x{height:0.##} children={children.Length} visible={IsElementVisible(address)} flags=0x{data.Flags:X8} text=[{text}]");
                }
                if (children.Length >= 8 && depth <= 8)
                    output.Add($"UNIQUES-BRANCH path={path} addr=0x{address.ToInt64():X} depth={depth} children={children.Length} size={width:0.##}x{height:0.##} visible={IsElementVisible(address)} flags=0x{data.Flags:X8}");
                if (depth >= 20) continue;
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i])) queue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }
            catch { }
        }

        output.Add($"UNIQUES-PANEL-SUMMARY nodes={nodeCount} textNodes={textCount} squareControlCandidates={squareCandidates} truncated={(queue.Count > 0)}");

        // The current captures show two distinct children below the Uniques panel:
        // /0/1 contains 11 content-page roots and /0/2 contains 22 category controls.
        // Record both sides independently; do not assume a one-to-one mapping.
        AppendUniqueCategoryAndPageProbe(uniquePanel, areaInstance, output);
        AppendUniqueEntityInventoryCorrelationProbe(uniquePanel, areaInstance, output);
        AppendUniqueDeepReferenceProbe(uniquePanel, output);
        AppendUniqueEntityIdentityProbe(uniquePanel, output);

        output.Add("--- UNIQUES GLOBAL COUNTER TEXT SEARCH (LEFT PANEL) ---");
        var globalQueue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var globalVisited = new HashSet<long>();
        globalQueue.Enqueue((leftPanel, "LeftPanel", 0));
        var globalNodes = 0;
        while (globalQueue.Count > 0 && globalVisited.Count < 7000)
        {
            var (address, path, depth) = globalQueue.Dequeue();
            if (!IsUserPointer(address) || !globalVisited.Add(address.ToInt64())) continue;
            try
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                var text = ReadNodeText(address);
                if (text.Length > 0 && (text.Contains('/') || text.Contains('%') || (text.Any(char.IsDigit) && text.Length <= 16)))
                    output.Add($"UNIQUES-COUNTER-CANDIDATE path={path} addr=0x{address.ToInt64():X} text=[{text}] size={data.UnscaledSize.X:0.##}x{data.UnscaledSize.Y:0.##} visible={IsElementVisible(address)} flags=0x{data.Flags:X8}");
                globalNodes++;
                if (depth >= 32) continue;
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i])) globalQueue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }
            catch { }
        }
        output.Add($"UNIQUES-LEFT-PANEL-SUMMARY nodes={globalNodes} truncated={(globalQueue.Count > 0)}");
    }


    /// <summary>
    /// Correlates the specialised Uniques category controls, content pages and
    /// the inventory pointer exposed by the collection panel. All reads are
    /// observational; no category/page relationship is inferred from index alone.
    /// </summary>
    private void AppendUniqueCategoryAndPageProbe(IntPtr uniquePanel, IntPtr areaInstance, List<string> output)
    {
        output.Add("--- UNIQUES CATEGORY / PAGE / INVENTORY LINK PROBE ---");
        var categoryRoot = ResolvePath(uniquePanel, new[] { 0, 2 });
        var pageRoot = ResolvePath(uniquePanel, new[] { 0, 1 });

        var categoryChildren = IsUserPointer(categoryRoot)
            ? ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(categoryRoot).ChildrensPtr)
            : Array.Empty<IntPtr>();
        output.Add($"UNIQUES-CATEGORY-ROOT valid={IsUserPointer(categoryRoot)} children={categoryChildren.Length}");
        for (var index = 0; index < categoryChildren.Length; index++)
        {
            var address = categoryChildren[index];
            if (!IsUserPointer(address)) continue;
            try
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                output.Add($"UNIQUES-CATEGORY index={index} addr=0x{address.ToInt64():X} size={data.UnscaledSize.X:0.##}x{data.UnscaledSize.Y:0.##} children={children.Length} visible={IsElementVisible(address)} flags=0x{data.Flags:X8}");
                for (var childIndex = 0; childIndex < children.Length; childIndex++)
                {
                    var child = children[childIndex];
                    if (!IsUserPointer(child)) continue;
                    var childData = ReadMemory<UiElementBaseOffset>(child);
                    output.Add($"  CATEGORY-CHILD index={childIndex} addr=0x{child.ToInt64():X} size={childData.UnscaledSize.X:0.##}x{childData.UnscaledSize.Y:0.##} children={ReadVector<IntPtr>(childData.ChildrensPtr).Length} visible={IsElementVisible(child)} flags=0x{childData.Flags:X8}");
                }
            }
            catch { output.Add($"UNIQUES-CATEGORY index={index} unreadable"); }
        }

        var pageChildren = IsUserPointer(pageRoot)
            ? ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(pageRoot).ChildrensPtr)
            : Array.Empty<IntPtr>();
        output.Add($"UNIQUES-PAGE-ROOT valid={IsUserPointer(pageRoot)} children={pageChildren.Length}");
        var inventoryIds = ReadServerInventoryPointerIds(areaInstance, output);
        for (var index = 0; index < pageChildren.Length; index++)
        {
            var page = pageChildren[index];
            if (!IsUserPointer(page)) continue;
            try
            {
                var pageData = ReadMemory<UiElementBaseOffset>(page);
                var pageViews = CollectPanelInventoryViewContainers(page, 1800, 24);
                var backlinks = pageViews.Keys
                    .Select(pointer => inventoryIds.TryGetValue(pointer, out var id) ? id.ToString() : "not-in-server-vector")
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .ToArray();
                var entityCount = DiscoverEntitiesInSubtree(page, 1800, 24);
                output.Add($"UNIQUES-PAGE index={index} addr=0x{page.ToInt64():X} size={pageData.UnscaledSize.X:0.##}x{pageData.UnscaledSize.Y:0.##} children={ReadVector<IntPtr>(pageData.ChildrensPtr).Length} visible={IsElementVisible(page)} viewContainers={pageViews.Count} backlinks=[{(backlinks.Length == 0 ? "none" : string.Join(",", backlinks))}] uniqueEntities={entityCount}");
            }
            catch { output.Add($"UNIQUES-PAGE index={index} unreadable"); }
        }

        // A separate inventory reference was observed at Unq/0/2/0/0 +0x3D8.
        // Validate its pointer and inventory layout before enumerating its entities.
        var linkOwner = ResolvePath(uniquePanel, new[] { 0, 2, 0, 0 });
        if (IsUserPointer(linkOwner) && TryReadMemory(linkOwner + 0x3D8, out IntPtr linkedInventory) && IsUserPointer(linkedInventory))
        {
            var linkedId = inventoryIds.TryGetValue(linkedInventory.ToInt64(), out var id) ? id.ToString() : "not-in-server-vector";
            if (TryReadMemory(linkedInventory + 0x150, out int columns) &&
                TryReadMemory(linkedInventory + 0x154, out int rows) &&
                TryReadMemory(linkedInventory + 0x170, out IntPtr first) &&
                TryReadMemory(linkedInventory + 0x178, out IntPtr last))
            {
                long bytes = last.ToInt64() - first.ToInt64();
                bool valid = columns is >= 1 and <= 64 && rows is >= 1 and <= 64 &&
                    IsUserPointer(first) && bytes >= 0 && bytes % IntPtr.Size == 0 &&
                    bytes / IntPtr.Size <= 1024;
                var entities = new HashSet<long>();
                var cells = valid ? (int)(bytes / IntPtr.Size) : 0;
                for (var cellIndex = 0; cellIndex < cells; cellIndex++)
                {
                    var cellAddress = new IntPtr(first.ToInt64() + cellIndex * IntPtr.Size);
                    if (TryReadMemory(cellAddress, out IntPtr cell) && IsUserPointer(cell) &&
                        TryReadMemory(cell, out IntPtr entity) && IsUserPointer(entity))
                        entities.Add(entity.ToInt64());
                }
                output.Add($"UNIQUES-LINKED-INVENTORY owner=Unq/0/2/0/0 offset=0x3D8 ptr=0x{linkedInventory.ToInt64():X} id={linkedId} grid={columns}x{rows} cells={cells} valid={valid} uniqueEntities={entities.Count}");
                foreach (var entity in entities.OrderBy(value => value))
                    output.Add($"  UNIQUES-INVENTORY-ENTITY ptr=0x{entity:X}");
            }
            else output.Add($"UNIQUES-LINKED-INVENTORY ptr=0x{linkedInventory.ToInt64():X} id={linkedId} layout=unreadable");
        }
        else output.Add("UNIQUES-LINKED-INVENTORY reference at Unq/0/2/0/0 +0x3D8 unavailable or invalid");
    }

    /// <summary>
    /// Correlates every unique item entity found beneath each collection page with
    /// the server inventory entity sets. Also records category child labels and
    /// raw InventoryItemView backlinks even when their container is not in the
    /// PlayerInventories vector. This is diagnostic-only.
    /// </summary>
    private void AppendUniqueEntityInventoryCorrelationProbe(IntPtr uniquePanel, IntPtr areaInstance, List<string> output)
    {
        output.Add("--- UNIQUES CATEGORY LABELS / PAGE ENTITY CORRELATION ---");
        var categoryRoot = ResolvePath(uniquePanel, new[] { 0, 2 });
        var categories = IsUserPointer(categoryRoot)
            ? ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(categoryRoot).ChildrensPtr)
            : Array.Empty<IntPtr>();

        string ReadSafeText(IntPtr address)
        {
            if (!IsUserPointer(address) ||
                !TryReadMemory(address + UiElementNameWStringOffset, out StdWString header) ||
                header.Length <= 0 || header.Length > 80 || header.Capacity < header.Length ||
                header.Capacity > 256 || (header.Capacity > 7 && !IsUserPointer(header.Buffer)))
                return string.Empty;
            var value = ReadStdWString(header).Trim();
            return value.Length <= 80 && !value.Any(char.IsControl) ? value : string.Empty;
        }

        for (var i = 0; i < categories.Length; i++)
        {
            var category = categories[i];
            if (!IsUserPointer(category)) continue;
            var children = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(category).ChildrensPtr);
            var childDetails = new List<string>();
            for (var j = 0; j < children.Length; j++)
            {
                var child = children[j];
                if (!IsUserPointer(child)) continue;
                var data = ReadMemory<UiElementBaseOffset>(child);
                var text = ReadSafeText(child);
                var stringId = ReadStdWString(data.StringIdPtr).Trim();
                childDetails.Add($"child{j}:size={data.UnscaledSize.X:0.##}x{data.UnscaledSize.Y:0.##},text=[{text}],stringId=[{stringId}],flags=0x{data.Flags:X8}");
            }
            output.Add($"UNIQUES-CATEGORY-DETAIL index={i} children=[{string.Join(" | ", childDetails)}]");
        }

        var inventories = ReadServerInventoryEntitySets(areaInstance, output);
        var pageRoot = ResolvePath(uniquePanel, new[] { 0, 1 });
        var pages = IsUserPointer(pageRoot)
            ? ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(pageRoot).ChildrensPtr)
            : Array.Empty<IntPtr>();
        for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
        {
            var page = pages[pageIndex];
            if (!IsUserPointer(page)) continue;
            var entities = new Dictionary<long, string>();
            var rawViews = new List<string>();
            var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
            var visited = new HashSet<long>();
            queue.Enqueue((page, $"Unq/0/1/{pageIndex}", 0));
            while (queue.Count > 0 && visited.Count < 2400)
            {
                var (address, path, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
                try
                {
                    var entity = FindItemAddress(address);
                    if (IsUserPointer(entity)) entities.TryAdd(entity.ToInt64(), path);

                    // Preserve raw backlink evidence independently of the stricter
                    // view-container collector. The backlink may refer to a separate
                    // collection-owned inventory not registered in PlayerInventories.
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    if (ui.Self == address &&
                        TryReadMemory(address + 0x758, out IntPtr backlink) &&
                        IsUserPointer(backlink) &&
                        TryReadMemory(address + 0x760, out uint itemId))
                    {
                        TryReadMemory(backlink + 0x150, out int columns);
                        TryReadMemory(backlink + 0x154, out int rows);
                        TryReadMemory(backlink + 0x170, out IntPtr first);
                        TryReadMemory(backlink + 0x178, out IntPtr last);
                        rawViews.Add($"{path}:view=0x{address.ToInt64():X},itemId={itemId},container=0x{backlink.ToInt64():X},grid={columns}x{rows},items=0x{first.ToInt64():X}..0x{last.ToInt64():X}");
                    }

                    if (depth >= 26) continue;
                    var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                    for (var childIndex = 0; childIndex < children.Length; childIndex++)
                        if (IsUserPointer(children[childIndex]))
                            queue.Enqueue((children[childIndex], $"{path}/{childIndex}", depth + 1));
                }
                catch { }
            }

            var matches = inventories
                .Select(pair => new
                {
                    Id = pair.Key,
                    Overlap = entities.Keys.Count(pair.Value.Contains),
                    Complete = entities.Count > 0 && entities.Keys.All(pair.Value.Contains),
                    InventoryCount = pair.Value.Count
                })
                .Where(x => x.Overlap > 0)
                .OrderByDescending(x => x.Complete)
                .ThenByDescending(x => x.Overlap)
                .ThenBy(x => x.Id)
                .Take(12)
                .ToArray();
            output.Add($"UNIQUES-PAGE-CORRELATION index={pageIndex} uiEntities={entities.Count} visitedNodes={visited.Count} exactServerMatches=[{string.Join(",", matches.Where(x => x.Complete).Select(x => x.Id))}] bestOverlaps=[{string.Join(",", matches.Select(x => $"{x.Id}:{x.Overlap}/{entities.Count}(server={x.InventoryCount})"))}]");
            foreach (var item in entities.OrderBy(x => x.Key))
                output.Add($"  UNIQUES-PAGE-ENTITY page={pageIndex} ptr=0x{item.Key:X} uiPath={item.Value}");
            foreach (var view in rawViews)
                output.Add($"  UNIQUES-RAW-VIEW page={pageIndex} {view}");
        }
    }


    /// <summary>
    /// Broad read-only reference scan for the Uniques collection. The normal item
    /// resolver intentionally stops at the first candidate in a limited field
    /// window; this probe records every valid item-entity pointer across a wider
    /// range and follows one level of referenced objects to expose alternate
    /// collection records/view wrappers.
    /// </summary>

    /// <summary>
    /// Resolves the item identity of entities referenced by the Uniques collection
    /// and checks the observed +/-0xC0 neighbouring-address relationship. This is
    /// diagnostic-only; the offset is treated as a hypothesis, never as a mapping.
    /// </summary>
    private void AppendUniqueEntityIdentityProbe(IntPtr uniquePanel, List<string> output)
    {
        output.Add("--- UNIQUES ITEM IDENTITY / NEIGHBOUR PROBE ---");
        var pageRoot = ResolvePath(uniquePanel, new[] { 0, 1 });
        if (!IsUserPointer(pageRoot))
        {
            output.Add("Identity probe: page root unavailable.");
            return;
        }

        var pages = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(pageRoot).ChildrensPtr);
        var pageIndex = Math.Min(10, pages.Length - 1);
        if (pageIndex < 0 || !IsUserPointer(pages[pageIndex]))
        {
            output.Add("Identity probe: page 10 unavailable.");
            return;
        }

        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var visited = new HashSet<long>();
        var entities = new Dictionary<long, string>();
        queue.Enqueue((pages[pageIndex], $"Unq/0/1/{pageIndex}", 0));
        while (queue.Count > 0 && visited.Count < 3000)
        {
            var (address, path, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                for (var offset = 0x20; offset + IntPtr.Size <= 0xA00; offset += IntPtr.Size)
                {
                    if (!TryReadMemory(address + offset, out IntPtr candidate) || !IsValidItemEntity(candidate))
                        continue;
                    entities.TryAdd(candidate.ToInt64(), $"{path}+0x{offset:X}");
                }

                if (depth >= 28) continue;
                var children = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(address).ChildrensPtr);
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i])) queue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }
            catch { }
        }

        output.Add($"UNIQUES-IDENTITY-PAGE page={pageIndex} nodes={visited.Count} entities={entities.Count}");
        foreach (var pair in entities.OrderBy(x => x.Key))
        {
            var entity = new IntPtr(pair.Key);
            var path = pair.Value;
            var detailsText = string.Empty;
            try
            {
                var item = Activator.CreateInstance(
                    typeof(Item), BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new object[] { entity }, null) as Item;
                if (item != null)
                {
                    var baseName = string.Empty;
                    var internalName = string.Empty;
                    var rarity = string.Empty;
                    if (item.TryGetComponent<GameHelper.RemoteObjects.Components.Base>(out var baseComponent))
                    {
                        baseName = baseComponent.BaseItemName ?? string.Empty;
                        internalName = baseComponent.InternalName ?? string.Empty;
                    }
                    if (item.TryGetComponent<Mods>(out var mods))
                        rarity = mods.Rarity.ToString();
                    detailsText = $"valid={item.IsValid},path=[{item.Path}],base=[{baseName}],internal=[{internalName}],rarity=[{rarity}]";
                    output.Add($"  ITEM-VALIDATION valid={item.IsValid}; path=[{item.Path}]; base=[{baseName}]; internal=[{internalName}]; rarity=[{rarity}]");

                    // Collection cards are real Item entities, so read the same
                    // modifier-bearing components used by the normal stash scanner.
                    // Keep every source separate: Mods and ObjectMagicProperties
                    // are distinct component representations and must not be merged.
                    if (item.TryGetComponent<Mods>(out var itemMods))
                    {
                        AppendUniqueComponentMods(output, "Implicit", itemMods.ImplicitMods);
                        AppendUniqueComponentMods(output, "Explicit", itemMods.ExplicitMods);
                        AppendUniqueComponentMods(output, "Enchant", itemMods.EnchantMods);
                        AppendUniqueComponentMods(output, "Hellscape/Crucible", itemMods.HellscapeMods);
                    }
                    else
                    {
                        output.Add("  COMPONENT Mods: absent");
                    }

                    if (item.TryGetComponent<ObjectMagicProperties>(out var magicProperties))
                        AppendUniqueComponentMods(output, "ObjectMagicProperties", magicProperties.Mods);
                    else
                        output.Add("  COMPONENT ObjectMagicProperties: absent");
                }
            }
            catch (Exception ex)
            {
                detailsText = $"itemReadError={ex.GetType().Name}:{ex.Message}";
            }

            var minus = entity - 0xC0;
            var plus = entity + 0xC0;
            var minusValid = IsValidItemEntity(minus);
            var plusValid = IsValidItemEntity(plus);
            output.Add($"UNIQUES-IDENTITY entity=0x{pair.Key:X} ref={path} {detailsText} minusC0=0x{minus.ToInt64():X}/{minusValid} plusC0=0x{plus.ToInt64():X}/{plusValid}");

            // A compact read-only snapshot helps distinguish an embedded object
            // from two independent entities without assuming either layout.
            for (var offset = 0; offset <= 0x100; offset += 0x10)
            {
                if (TryReadMemory(entity + offset, out ulong value))
                    output.Add($"  ENTITY-QWORD +0x{offset:X3}=0x{value:X16}");
            }
        }
        output.Add("END UNIQUES ITEM IDENTITY / NEIGHBOUR PROBE");
    }

    private static void AppendUniqueComponentMods(
        List<string> output,
        string label,
        List<(string name, (float value0, float value1) values)>? mods)
    {
        if (mods == null || mods.Count == 0)
        {
            output.Add($"  COMPONENT {label}: present, no modifiers");
            return;
        }

        output.Add($"  COMPONENT {label}: {mods.Count} modifier(s)");
        foreach (var mod in mods)
            output.Add($"    MOD [{label}] {mod.name} | values=({FormatFloat(mod.values.value0)}, {FormatFloat(mod.values.value1)})");
    }

    private void AppendUniqueDeepReferenceProbe(IntPtr uniquePanel, List<string> output)
    {
        output.Add("--- UNIQUES DEEP ITEM / VIEW REFERENCE SCAN ---");
        var pageRoot = ResolvePath(uniquePanel, new[] { 0, 1 });
        if (!IsUserPointer(pageRoot))
        {
            output.Add("Deep scan: page root unavailable.");
            return;
        }

        var pages = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(pageRoot).ChildrensPtr);
        var totalNodes = 0;
        var totalEntities = 0;
        for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
        {
            var page = pages[pageIndex];
            if (!IsUserPointer(page)) continue;
            var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
            var visited = new HashSet<long>();
            var found = new Dictionary<long, List<string>>();
            var backlinkCandidates = new List<string>();
            queue.Enqueue((page, $"Unq/0/1/{pageIndex}", 0));

            while (queue.Count > 0 && visited.Count < 3000)
            {
                var (address, path, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
                try
                {
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    // Do not rely on FindItemAddress: collect all valid item pointers
                    // and preserve their exact owning field offsets.
                    for (var offset = 0x20; offset + IntPtr.Size <= 0xA00; offset += IntPtr.Size)
                    {
                        if (!TryReadMemory(address + offset, out IntPtr candidate) ||
                            !IsValidItemEntity(candidate))
                            continue;
                        var key = candidate.ToInt64();
                        if (!found.TryGetValue(key, out var locations))
                            found[key] = locations = new List<string>();
                        locations.Add($"{path}+0x{offset:X}");
                    }

                    // Record plausible pointer/scalar pairs around the known view
                    // fields, but do not assume the standard offsets are universal.
                    for (var offset = 0x300; offset <= 0xA00; offset += 8)
                    {
                        if (!TryReadMemory(address + offset, out IntPtr candidate) ||
                            !IsUserPointer(candidate))
                            continue;
                        if (TryReadMemory(candidate + 0x150, out int cols) &&
                            TryReadMemory(candidate + 0x154, out int rows) &&
                            cols is >= 1 and <= 128 && rows is >= 1 and <= 128 &&
                            TryReadMemory(candidate + 0x170, out StdVector items) &&
                            IsPlausibleVector(items, IntPtr.Size, 0, 16384))
                        {
                            uint id = 0;
                            TryReadMemory(address + offset + 8, out id);
                            backlinkCandidates.Add($"{path}+0x{offset:X}:ptr=0x{candidate.ToInt64():X},nextU32={id},grid={cols}x{rows},itemCount={(items.Last.ToInt64()-items.First.ToInt64())/IntPtr.Size}");
                        }
                    }

                    if (depth >= 28) continue;
                    var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                    for (var childIndex = 0; childIndex < children.Length; childIndex++)
                        if (IsUserPointer(children[childIndex]))
                            queue.Enqueue((children[childIndex], $"{path}/{childIndex}", depth + 1));
                }
                catch { }
            }

            totalNodes += visited.Count;
            totalEntities += found.Count;
            output.Add($"UNIQUES-DEEP-PAGE index={pageIndex} nodes={visited.Count} entities={found.Count} backlinkCandidates={backlinkCandidates.Count}");
            foreach (var entity in found.OrderBy(x => x.Key))
                output.Add($"  UNIQUES-DEEP-ENTITY page={pageIndex} ptr=0x{entity.Key:X} refs=[{string.Join(",", entity.Value.Take(12))}]");
            foreach (var candidate in backlinkCandidates.Distinct().Take(80))
                output.Add($"  UNIQUES-DEEP-BACKLINK page={pageIndex} {candidate}");
        }
        output.Add($"UNIQUES-DEEP-SUMMARY pages={pages.Length} nodes={totalNodes} distinctEntities={totalEntities}");
    }

    private int DiscoverEntitiesInSubtree(IntPtr root, int maxNodes, int maxDepth)
    {
        if (!IsUserPointer(root)) return 0;
        var entities = new HashSet<long>();
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && visited.Count < maxNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                var entity = FindItemAddress(address);
                if (IsUserPointer(entity)) entities.Add(entity.ToInt64());
                if (depth >= maxDepth) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        return entities.Count;
    }

    private void AppendTabIdentityMetadataProbe(StdVector entries, int countEntries, List<string> output)
    {
        const int stride = 0x90;
        output.Add("");
        output.Add("=== ENGINE STRING-ID / TYPE-HEURISTIC INVESTIGATION ===");
        output.Add("StringId values below come from UiElementBaseOffset.StringIdPtr, not the editable display label.");
        for (var tabIndex = 0; tabIndex < countEntries; tabIndex++)
        {
            var entry = entries.First + tabIndex * stride;
            if (!TryReadMemory(entry, out StdWString nameHeader) ||
                !TryReadMemory(entry + 0x80, out IntPtr panel) || !IsUserPointer(panel))
                continue;
            var displayName = ReadStdWString(nameHeader).Trim();
            var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
            var visited = new HashSet<long>();
            var ids = new List<(string Path, string Value, string Classified)>();
            queue.Enqueue((panel, "panel", 0));
            while (queue.Count > 0 && visited.Count < 900)
            {
                var (address, path, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
                try
                {
                    var data = ReadMemory<UiElementBaseOffset>(address);
                    var id = ReadStdWString(data.StringIdPtr).Trim();
                    if (!string.IsNullOrWhiteSpace(id))
                        ids.Add((path, id, TypeFromText(id)));
                    if (depth >= 18) continue;
                    var children = ReadVector<IntPtr>(data.ChildrensPtr);
                    for (var childIndex = 0; childIndex < children.Length; childIndex++)
                        if (IsUserPointer(children[childIndex]))
                            queue.Enqueue((children[childIndex], $"{path}/{childIndex}", depth + 1));
                }
                catch { }
            }

            var relevant = displayName.Contains("breach", StringComparison.OrdinalIgnoreCase) ||
                           displayName.Contains("frag", StringComparison.OrdinalIgnoreCase) ||
                           ids.Any(x => x.Value.Contains("breach", StringComparison.OrdinalIgnoreCase) ||
                                        x.Value.Contains("fragment", StringComparison.OrdinalIgnoreCase));
            if (!relevant) continue;

            output.Add($"IDENTITY TAB[{tabIndex}] label=[{displayName}] panel=0x{panel.ToInt64():X} scannedNodes={visited.Count} stringIds={ids.Count}");
            foreach (var item in ids.Take(100))
                output.Add($"  STRING-ID path={item.Path} classified=[{(string.IsNullOrEmpty(item.Classified) ? "none" : item.Classified)}] value=[{item.Value}]");

            var fragmentRoot = ResolvePath(panel, new[] { 0, 0, 0, 1 });
            if (IsUserPointer(fragmentRoot))
            {
                var data = ReadMemory<UiElementBaseOffset>(fragmentRoot);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                output.Add($"  STRUCTURE DetectTabType.FragmentFallback path=panel/0/0/0/1 width={data.UnscaledSize.X} height={data.UnscaledSize.Y} childCount={children.Length}");
            }
            else
            {
                output.Add("  STRUCTURE DetectTabType.FragmentFallback path=panel/0/0/0/1 unavailable");
            }
        }
    }

    /// <summary>
    /// Compares the catalogue's selected entry index with every visible child
    /// under the content container. The old active-tab resolver assumes the first
    /// visible child is the active one; this probe records whether that assumption
    /// agrees with the catalogue selection.
    /// </summary>
    private void AppendActiveSelectionConsistencyProbe(
        IntPtr leftPanel, IntPtr catalogue, StdVector entries, int countEntries,
        int catalogueSelectedIndex, List<string> output)
    {
        output.Add("");
        output.Add("=== CATALOGUE SELECTION VS CONTENT VISIBILITY ===");
        output.Add($"Catalogue object=0x{catalogue.ToInt64():X}; selectedIndex(+0x358)={catalogueSelectedIndex}");
        var container = FindTabContentContainer(leftPanel, out var childCount);
        if (!IsUserPointer(container))
        {
            output.Add("Content container unresolved by FindTabContentContainer.");
            return;
        }

        var tabs = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(container).ChildrensPtr);
        var visible = new List<int>();
        for (var index = 0; index < tabs.Length; index++)
        {
            var child = tabs[index];
            if (IsUserPointer(child) && IsElementVisible(child))
                visible.Add(index);
        }
        output.Add($"Content container=0x{container.ToInt64():X}; reportedChildCount={childCount}; actualChildren={tabs.Length}; visibleChildIndices=[{string.Join(",", visible)}]; firstVisible={(visible.Count == 0 ? -1 : visible[0])}");
        output.Add($"Catalogue/content agreement: {(visible.Contains(catalogueSelectedIndex) ? "selected index is visible" : "selected index is NOT visible")}; first-visible agreement: {(visible.Count > 0 && visible[0] == catalogueSelectedIndex ? "yes" : "no")}");

        foreach (var index in visible.Concat(new[] { catalogueSelectedIndex }).Where(i => i >= 0 && i < countEntries).Distinct().OrderBy(i => i))
        {
            var entry = entries.First + index * 0x90;
            TryReadMemory(entry, out StdWString nameHeader);
            TryReadMemory(entry + 0x80, out IntPtr panel);
            var contentRoot = index < tabs.Length ? tabs[index] : IntPtr.Zero;
            output.Add($"  INDEX[{index}] catalogueLabel=[{ReadStdWString(nameHeader).Trim()}] cataloguePanel={(IsUserPointer(panel) ? $"0x{panel.ToInt64():X}" : "invalid")} contentRoot={(IsUserPointer(contentRoot) ? $"0x{contentRoot.ToInt64():X}" : "invalid")} contentVisible={(IsUserPointer(contentRoot) && IsElementVisible(contentRoot))}");
        }
    }

    private HashSet<long> CollectPanelItemEntities(IntPtr panel, int maxNodes, int maxDepth)
    {
        var result = new HashSet<long>();
        if (!IsUserPointer(panel)) return result;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((panel, 0));
        while (queue.Count > 0 && visited.Count < maxNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                var entity = FindItemAddress(address);
                if (IsUserPointer(entity)) result.Add(entity.ToInt64());
                if (depth >= maxDepth) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        return result;
    }

    private Dictionary<int, HashSet<long>> ReadServerInventoryEntitySets(IntPtr areaInstance, List<string> output)
    {
        var result = new Dictionary<int, HashSet<long>>();
        if (!IsUserPointer(areaInstance) ||
            !TryReadMemory(areaInstance + 0x5B8, out IntPtr serverData) ||
            !IsUserPointer(serverData) ||
            !TryReadMemory(serverData + 0x48, out StdVector playerData))
        {
            output.Add("Server inventory source: unavailable.");
            return result;
        }
        long pFirst = playerData.First.ToInt64(), pLast = playerData.Last.ToInt64(), pEnd = playerData.End.ToInt64();
        long pCount = pLast >= pFirst && (pLast - pFirst) % IntPtr.Size == 0 ? (pLast - pFirst) / IntPtr.Size : -1;
        if (!IsUserPointer(playerData.First) || pEnd < pLast || pCount < 1 || pCount > 64 ||
            !TryReadMemory(playerData.First, out IntPtr localData) || !IsUserPointer(localData) ||
            !TryReadMemory(localData + 0x320, out StdVector inventories))
        {
            output.Add("Server inventory source: invalid PlayerServerData/PlayerInventories chain.");
            return result;
        }
        long first = inventories.First.ToInt64(), last = inventories.Last.ToInt64(), end = inventories.End.ToInt64();
        long count = last >= first && (last - first) % 0x18 == 0 ? (last - first) / 0x18 : -1;
        if (!IsUserPointer(inventories.First) || end < last || count < 1 || count > 256)
        {
            output.Add("Server inventory source: invalid PlayerInventories vector.");
            return result;
        }
        for (var i = 0; i < count; i++)
        {
            var item = new IntPtr(first + i * 0x18);
            if (!TryReadMemory(item, out int id) ||
                !TryReadMemory(item + 0x08, out IntPtr inventory) || !IsUserPointer(inventory) ||
                !TryReadMemory(inventory + 0x170, out IntPtr itemFirst) ||
                !TryReadMemory(inventory + 0x178, out IntPtr itemLast))
                continue;
            long bytes = itemLast.ToInt64() - itemFirst.ToInt64();
            if (!IsUserPointer(itemFirst) || bytes < 0 || bytes % IntPtr.Size != 0 || bytes / IntPtr.Size > 1024)
                continue;
            var entities = new HashSet<long>();
            for (var cellIndex = 0; cellIndex < bytes / IntPtr.Size; cellIndex++)
            {
                var cellAddress = new IntPtr(itemFirst.ToInt64() + cellIndex * IntPtr.Size);
                if (TryReadMemory(cellAddress, out IntPtr cell) && IsUserPointer(cell) &&
                    TryReadMemory(cell, out IntPtr entity) && IsUserPointer(entity))
                    entities.Add(entity.ToInt64());
            }
            result[id] = entities;
        }
        output.Add($"Server inventories indexed for correlation: {result.Count}");
        return result;
    }

    /// <summary>
    /// Maps server inventory object addresses to their game inventory IDs.
    /// The ID is not a UI tab index; the pointer map is used to validate the
    /// InventoryItemView.ContainerBacklink relationship.
    /// </summary>
    private Dictionary<long, int> ReadServerInventoryPointerIds(IntPtr areaInstance, List<string> output)
    {
        var result = new Dictionary<long, int>();
        if (!IsUserPointer(areaInstance) ||
            !TryReadMemory(areaInstance + 0x5B8, out IntPtr serverData) ||
            !IsUserPointer(serverData) ||
            !TryReadMemory(serverData + 0x48, out StdVector playerData))
        {
            output.Add("Inventory pointer index: unavailable (AreaInstance/ServerData chain).");
            return result;
        }

        long pFirst = playerData.First.ToInt64();
        long pLast = playerData.Last.ToInt64();
        long pEnd = playerData.End.ToInt64();
        long pCount = pLast >= pFirst && (pLast - pFirst) % IntPtr.Size == 0
            ? (pLast - pFirst) / IntPtr.Size : -1;
        if (!IsUserPointer(playerData.First) || pEnd < pLast ||
            pCount < 1 || pCount > 64 ||
            !TryReadMemory(playerData.First, out IntPtr localData) ||
            !IsUserPointer(localData) ||
            !TryReadMemory(localData + 0x320, out StdVector inventories))
        {
            output.Add("Inventory pointer index: invalid PlayerServerData/PlayerInventories chain.");
            return result;
        }

        long first = inventories.First.ToInt64();
        long last = inventories.Last.ToInt64();
        long end = inventories.End.ToInt64();
        long count = last >= first && (last - first) % 0x18 == 0
            ? (last - first) / 0x18 : -1;
        if (!IsUserPointer(inventories.First) || end < last || count < 1 || count > 256)
        {
            output.Add("Inventory pointer index: invalid PlayerInventories vector.");
            return result;
        }

        for (var i = 0; i < count; i++)
        {
            var entry = new IntPtr(first + i * 0x18);
            if (!TryReadMemory(entry, out int id) ||
                !TryReadMemory(entry + 0x08, out IntPtr inventory) ||
                !IsUserPointer(inventory))
                continue;
            result[inventory.ToInt64()] = id;
        }

        output.Add($"Inventory pointer index: {result.Count} inventory addresses indexed.");
        return result;
    }

    /// <summary>
    /// Finds InventoryItemView-like nodes under a stash panel using the
    /// independently documented Self, ContainerBacklink (+0x758), and item-ID
    /// (+0x760) fields. A candidate is retained only when its backlink points
    /// to a plausible InventoryStruct (grid dimensions and item-list vector).
    /// No visibility test is applied, so hidden descendants are included.
    /// </summary>
    private Dictionary<long, HashSet<uint>> CollectPanelInventoryViewContainers(
        IntPtr panel, int maxNodes, int maxDepth)
    {
        var result = new Dictionary<long, HashSet<uint>>();
        if (!IsUserPointer(panel))
            return result;

        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((panel, 0));

        while (queue.Count > 0 && visited.Count < maxNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;

            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(address);
                if (ui.Self == address &&
                    TryReadMemory(address + 0x758, out IntPtr container) &&
                    IsUserPointer(container) &&
                    TryReadMemory(address + 0x760, out uint itemId) &&
                    TryReadMemory(container + 0x150, out int columns) &&
                    TryReadMemory(container + 0x154, out int rows) &&
                    columns is >= 1 and <= 64 && rows is >= 1 and <= 64 &&
                    TryReadMemory(container + 0x170, out IntPtr itemFirst) &&
                    TryReadMemory(container + 0x178, out IntPtr itemLast))
                {
                    long first = itemFirst.ToInt64();
                    long last = itemLast.ToInt64();
                    long bytes = last - first;
                    bool validList = (itemFirst == IntPtr.Zero && itemLast == IntPtr.Zero) ||
                        (IsUserPointer(itemFirst) && last >= first &&
                         bytes % IntPtr.Size == 0 && bytes / IntPtr.Size <= 1024);
                    if (validList)
                    {
                        if (!result.TryGetValue(container.ToInt64(), out var ids))
                        {
                            ids = new HashSet<uint>();
                            result[container.ToInt64()] = ids;
                        }
                        ids.Add(itemId);
                    }
                }

                if (depth >= maxDepth)
                    continue;
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child))
                        queue.Enqueue((child, depth + 1));
            }
            catch { }
        }

        return result;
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

                // Exploratory structure dump: the name field is known, but the
                // record's identity-bearing fields are not. Capture a wider 0x200-byte window of aligned
                // qwords and any independently valid std::wstring fields without
                // assigning semantics to offsets. This lets us compare records
                // across rename/reorder/reopen captures before choosing an ID.
                output.Add("Record field survey (raw evidence only; offsets are not interpreted):");
                foreach (var entry in found.OrderBy(x => x.Offset))
                {
                    output.Add($"  RECORD name=\"{entry.Name}\" arenaOffset=0x{entry.Offset:X4} ptr=0x{entry.Record.ToInt64():X}");
                    for (var fieldOffset = 0; fieldOffset <= 0x200; fieldOffset += IntPtr.Size)
                    {
                        if (!TryReadMemory(entry.Record + fieldOffset, out long raw))
                        {
                            output.Add($"    +0x{fieldOffset:X2}: <unreadable>");
                            continue;
                        }

                        var pointer = new IntPtr(raw);
                        var pointerText = IsUserPointer(pointer) ? $" ptr=0x{raw:X}" : string.Empty;
                        var stringText = TryReadRecordString(entry.Record, fieldOffset, out var stringHeader);
                        if (stringText.Length > 0)
                            output.Add($"    +0x{fieldOffset:X2}: 0x{raw:X16}{pointerText} std::wstring=\"{stringText}\" ({stringHeader})");
                        else
                            output.Add($"    +0x{fieldOffset:X2}: 0x{raw:X16}{pointerText}");
                    }
                }

                // Follow a bounded set of pointer-shaped fields from each candidate record.
                // This is a read-only structural probe: target pointers are accepted only
                // when they lead to additional pointer/string evidence, never as IDs by shape.
                output.Add("Nested pointer-target survey (bounded; raw evidence only):");
                foreach (var entry in found.OrderBy(x => x.Offset))
                {
                    var targets = new HashSet<long>();
                    var emitted = 0;
                    for (var fieldOffset = 0; fieldOffset <= 0x200 && emitted < 16; fieldOffset += IntPtr.Size)
                    {
                        if (!TryReadMemory(entry.Record + fieldOffset, out IntPtr target) ||
                            !IsUserPointer(target) || !targets.Add(target.ToInt64()))
                            continue;

                        var targetFields = new List<string>();
                        var stringFields = new List<string>();
                        var pointerFields = 0;
                        for (var nestedOffset = 0; nestedOffset <= 0xA0; nestedOffset += IntPtr.Size)
                        {
                            if (!TryReadMemory(target + nestedOffset, out long raw))
                                continue;
                            var nestedPointer = new IntPtr(raw);
                            if (IsUserPointer(nestedPointer))
                                pointerFields++;
                            var nestedString = TryReadRecordString(target, nestedOffset, out _);
                            if (nestedString.Length > 0)
                                stringFields.Add($"+0x{nestedOffset:X2}=\"{nestedString}\"");
                            if (raw != 0 && targetFields.Count < 12)
                                targetFields.Add($"+0x{nestedOffset:X2}=0x{raw:X}");
                        }

                        // Skip isolated pointer-like values with no corroborating structure.
                        if (pointerFields < 2 && stringFields.Count == 0)
                            continue;

                        emitted++;
                        output.Add($"  RECORD \"{entry.Name}\" field +0x{fieldOffset:X2} -> 0x{target.ToInt64():X} | pointerFields={pointerFields}");
                        if (stringFields.Count > 0)
                            output.Add($"    strings: {string.Join(" | ", stringFields.Take(8))}");
                        output.Add($"    qwords: {string.Join(" | ", targetFields)}");
                    }
                    if (emitted == 0)
                        output.Add($"  RECORD \"{entry.Name}\": no corroborated nested pointer targets.");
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

        // Capture raw button-object state for repeated, structurally consistent
        // sibling controls. The normal tree dump exposes flags and dimensions,
        // but selected state may live in fields owned by the concrete button class.
        var selectorCandidates = new List<(IntPtr Address, string Path, string ParentPath, int ChildCount, float Width, float Height, long Vtable, uint Flags)>();
        var childCountsByPath = new Dictionary<string, int>(StringComparer.Ordinal);
        var addressesByPath = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        // Re-walk only the already discovered UI graph; this remains a read-only probe.
        var probeQueue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var probeVisited = new HashSet<long>();
        probeQueue.Enqueue((leftPanel, "LeftPanel", 0));
        while (probeQueue.Count > 0 && probeVisited.Count < maxNodes)
        {
            var (address, path, depth) = probeQueue.Dequeue();
            if (!IsUserPointer(address) || !probeVisited.Add(address.ToInt64())) continue;
            try
            {
                var data = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                childCountsByPath[path] = children.Length;
                addressesByPath[path] = address;
                if (depth > 0 &&
                    data.UnscaledSize.X is >= 48 and <= 120 &&
                    data.UnscaledSize.Y is >= 48 and <= 120 &&
                    children.Length <= 3)
                {
                    var slash = path.LastIndexOf('/');
                    var parentPath = slash >= 0 ? path[..slash] : string.Empty;
                    selectorCandidates.Add((address, path, parentPath, children.Length,
                        data.UnscaledSize.X, data.UnscaledSize.Y, data.Vtable.ToInt64(), data.Flags));
                }
                if (depth >= maxDepth) continue;
                for (var childIndex = 0; childIndex < children.Length; childIndex++)
                    if (IsUserPointer(children[childIndex]))
                        probeQueue.Enqueue((children[childIndex], $"{path}/{childIndex}", depth + 1));
            }
            catch { }
        }

        var selectorGroups = selectorCandidates
            .GroupBy(x => (x.ParentPath, x.Vtable, x.ChildCount,
                WidthBand: (int)Math.Round(x.Width / 4f),
                HeightBand: (int)Math.Round(x.Height / 4f)))
            .Where(group =>
            {
                if (group.Count() < 2 || !childCountsByPath.TryGetValue(group.Key.ParentPath, out var parentChildren) ||
                    parentChildren != group.Count()) return false;
                if (!addressesByPath.TryGetValue(group.Key.ParentPath, out var parentAddress) ||
                    !IsUserPointer(parentAddress)) return false;
                var parentData = ReadMemory<UiElementBaseOffset>(parentAddress);
                return parentData.UnscaledSize.Y is >= 60 and <= 140 &&
                       parentData.UnscaledSize.X >= group.Count() * 48f &&
                       parentData.UnscaledSize.X <= group.Count() * 120f &&
                       parentData.UnscaledSize.X / parentData.UnscaledSize.Y >= 3f;
            })
            .OrderByDescending(group => group.Count())
            .ToArray();

        if (selectorGroups.Length > 0)
        {
            output.Add("");
            output.Add("=== REPEATED SELECTOR BUTTON RAW-STATE PROBE ===");
            output.Add("Read-only qword snapshots of repeated sibling button candidates; compare the same paths across selector changes.");
            foreach (var group in selectorGroups)
            {
                output.Add($"Selector group parent={group.Key.ParentPath} controls={group.Count()} vtable=0x{group.Key.Vtable:X} childCount={group.Key.ChildCount}");
                var buttonIndex = 0;
                foreach (var button in group.OrderBy(x => x.Path, StringComparer.Ordinal))
                {
                    output.Add($"  Button[{buttonIndex++}] path={button.Path} addr=0x{button.Address.ToInt64():X} flags=0x{button.Flags:X8} size={button.Width:0.##}x{button.Height:0.##}");
                    for (var offset = 0; offset < 0x180; offset += 8)
                    {
                        if (TryReadMemory(button.Address + offset, out ulong value))
                            output.Add($"    +0x{offset:X3}=0x{value:X16}");
                    }
                }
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
