namespace ModFinder;

using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;

/// <summary>
/// Read-only, consolidated inventory/panel/affinity probe.
/// Captures server inventory membership, item-cell coordinates, catalogue entries,
/// UI entity references, and per-capture inventory membership changes.
/// </summary>
internal sealed partial class StashScanDiagnostic
{
    private sealed record AffinityItem(long Cell, long Entity, int X, int Y);
    private sealed record AffinityInventory(int Id, long Address, int Columns, int Rows, List<AffinityItem> Items);
    private static readonly object AffinitySnapshotLock = new();
    private static Dictionary<int, HashSet<long>>? previousAffinitySnapshot;
    private static DateTime previousAffinityCaptureUtc;
    private static int affinityCaptureSequence;

    public List<string> RunConsolidatedInventoryDiagnostic(IntPtr leftPanel, IntPtr areaInstance)
    {
        var output = new List<string>
        {
            "=== MOD FINDER CONSOLIDATED INVENTORY / PANEL / AFFINITY DIAGNOSTIC ===",
            $"Capture UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}",
            "Read-only: this diagnostic does not write to game memory or move items.",
            "Pointer values are runtime-only; compare IDs, entity membership, paths and slot coordinates across captures."
        };

        var inventories = ReadAffinityInventories(areaInstance, output);
        var current = inventories.ToDictionary(x => x.Id, x => x.Items
            .Where(item => item.Entity != 0).Select(item => item.Entity).ToHashSet());

        Dictionary<int, HashSet<long>>? previous;
        DateTime previousTime;
        int sequence;
        lock (AffinitySnapshotLock)
        {
            previous = previousAffinitySnapshot?.ToDictionary(x => x.Key, x => new HashSet<long>(x.Value));
            previousTime = previousAffinityCaptureUtc;
            sequence = ++affinityCaptureSequence;
            previousAffinitySnapshot = current.ToDictionary(x => x.Key, x => new HashSet<long>(x.Value));
            previousAffinityCaptureUtc = DateTime.UtcNow;
        }

        output.Add("");
        output.Add($"=== CAPTURE-TO-CAPTURE INVENTORY DELTA (sequence {sequence}) ===");
        if (previous == null)
        {
            output.Add("No previous capture in this plugin session. Export once before the affinity transfer, then export again after.");
        }
        else
        {
            output.Add($"Previous capture UTC: {previousTime:yyyy-MM-dd HH:mm:ss.fff}");
            var ids = previous.Keys.Union(current.Keys).OrderBy(x => x).ToArray();
            var any = false;
            foreach (var id in ids)
            {
                previous.TryGetValue(id, out var before);
                current.TryGetValue(id, out var after);
                before ??= [];
                after ??= [];
                var added = after.Except(before).OrderBy(x => x).ToArray();
                var removed = before.Except(after).OrderBy(x => x).ToArray();
                if (added.Length == 0 && removed.Length == 0) continue;
                any = true;
                output.Add($"INVENTORY DELTA id={id}: before={before.Count} after={after.Count} added={added.Length} removed={removed.Length}");
                foreach (var entity in added.Take(100)) output.Add($"  + entity=0x{entity:X}");
                foreach (var entity in removed.Take(100)) output.Add($"  - entity=0x{entity:X}");
                if (added.Length > 100 || removed.Length > 100)
                    output.Add($"  (truncated; added={added.Length}, removed={removed.Length})");
            }
            if (!any) output.Add("No inventory membership changes detected between the two captures.");
            output.Add("Affinity-transfer clue: a matching entity removed from one inventory and added to another is strong evidence of the actual transfer destination.");
        }

        output.Add("");
        output.Add("=== SERVER INVENTORY SNAPSHOT ===");
        output.Add($"Validated inventories: {inventories.Count}");
        foreach (var inv in inventories.OrderBy(x => x.Id))
        {
            output.Add($"INVENTORY id={inv.Id} ptr=0x{inv.Address:X} grid={inv.Columns}x{inv.Rows} itemCount={inv.Items.Count}");
            foreach (var item in inv.Items.OrderBy(x => x.Y).ThenBy(x => x.X))
                output.Add($"  ITEM slot=({item.X},{item.Y}) cell=0x{item.Cell:X} entity=0x{item.Entity:X}");
        }

        output.Add("");
        output.AddRange(BuildCatalogueUiCorrelation(leftPanel, inventories));
        return output;
    }

    private List<AffinityInventory> ReadAffinityInventories(IntPtr areaInstance, List<string> output)
    {
        var result = new List<AffinityInventory>();
        if (!IsUserPointer(areaInstance) ||
            !TryReadMemory(areaInstance + 0x5B8, out IntPtr serverData) || !IsUserPointer(serverData) ||
            !TryReadMemory(serverData + 0x48, out StdVector playerData))
        {
            output.Add("SERVER INVENTORY ERROR: AreaInstance -> ServerData chain unavailable (AreaInstance +0x5B8 / ServerData +0x48).");
            return result;
        }

        if (!IsPlausibleVector(playerData, IntPtr.Size, 1, 64) ||
            !TryReadMemory(playerData.First, out IntPtr localData) || !IsUserPointer(localData) ||
            !TryReadMemory(localData + 0x320, out StdVector inventoryVector))
        {
            output.Add("SERVER INVENTORY ERROR: PlayerServerData / PlayerInventories vector failed validation.");
            return result;
        }
        if (!IsPlausibleVector(inventoryVector, 0x18, 1, 256))
        {
            output.Add("SERVER INVENTORY ERROR: PlayerInventories vector failed validation.");
            return result;
        }

        var count = (int)((inventoryVector.Last.ToInt64() - inventoryVector.First.ToInt64()) / 0x18);
        for (var i = 0; i < count; i++)
        {
            var entry = inventoryVector.First + i * 0x18;
            if (!TryReadMemory(entry, out int id) ||
                !TryReadMemory(entry + 0x08, out IntPtr inventory) || !IsUserPointer(inventory) ||
                !TryReadMemory(inventory + 0x150, out int columns) ||
                !TryReadMemory(inventory + 0x154, out int rows) ||
                columns is < 1 or > 128 || rows is < 1 or > 128 ||
                !TryReadMemory(inventory + 0x170, out StdVector itemVector) ||
                !IsPlausibleVector(itemVector, IntPtr.Size, 0, 16384))
            {
                output.Add($"Rejected inventory entry index={i} (invalid ID, pointer, dimensions or item vector).");
                continue;
            }

            var items = new List<AffinityItem>();
            var cellCount = (int)((itemVector.Last.ToInt64() - itemVector.First.ToInt64()) / IntPtr.Size);
            for (var cellIndex = 0; cellIndex < cellCount; cellIndex++)
            {
                var cellSlot = itemVector.First + cellIndex * IntPtr.Size;
                if (!TryReadMemory(cellSlot, out IntPtr cell) || !IsUserPointer(cell) ||
                    !TryReadMemory(cell, out IntPtr entity) || !IsUserPointer(entity))
                    continue;
                TryReadMemory(cell + 0x08, out int x);
                TryReadMemory(cell + 0x0C, out int y);
                if (x < 0 || x >= columns || y < 0 || y >= rows)
                {
                    // Preserve the entry but mark invalid coordinates rather than silently dropping it.
                    output.Add($"  WARNING inventory id={id} cell=0x{cell.ToInt64():X} has out-of-range slot ({x},{y}) for {columns}x{rows}.");
                }
                items.Add(new AffinityItem(cell.ToInt64(), entity.ToInt64(), x, y));
            }
            result.Add(new AffinityInventory(id, inventory.ToInt64(), columns, rows, items));
        }
        output.Add($"ServerData chain validated. PlayerInventories entries={count}; usable inventories={result.Count}.");
        return result;
    }

    private static bool IsPlausibleVector(StdVector vector, int stride, int minCount, int maxCount)
    {
        long first = vector.First.ToInt64(), last = vector.Last.ToInt64(), end = vector.End.ToInt64();
        long bytes = last - first, capacityBytes = end - first;
        if (bytes < 0 || capacityBytes < bytes || bytes % stride != 0 || capacityBytes % stride != 0)
            return false;
        long count = bytes / stride, capacity = capacityBytes / stride;
        return (count == 0 || IsUserPointer(vector.First)) &&
               count >= minCount && count <= maxCount && capacity >= count && capacity <= maxCount * 2L;
    }

    private List<string> BuildCatalogueUiCorrelation(IntPtr leftPanel, List<AffinityInventory> inventories)
    {
        var output = new List<string> { "=== CATALOGUE ENTRY / UI ENTITY / SERVER INVENTORY CORRELATION ===" };
        if (!IsUserPointer(leftPanel))
        {
            output.Add("LeftPanel pointer unavailable.");
            return output;
        }

        const int vectorOffset = 0x340, selectedOffset = 0x358, stride = 0x90;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));
        StdVector entries = default;
        var selected = -1;
        IntPtr catalogue = IntPtr.Zero;
        while (queue.Count > 0 && visited.Count < 6000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                if (TryReadMemory(address + vectorOffset, out StdVector candidate) &&
                    IsPlausibleVector(candidate, stride, 1, 400) &&
                    TryReadMemory(address + selectedOffset, out int candidateSelected))
                {
                    var n = (int)((candidate.Last.ToInt64() - candidate.First.ToInt64()) / stride);
                    if (candidateSelected >= -1 && candidateSelected < n)
                    {
                        int validNames = 0;
                        for (int i = 0; i < Math.Min(n, 12); i++)
                            if (TryReadMemory(candidate.First + i * stride, out StdWString name) &&
                                ReadStdWString(name).Trim() is { Length: > 0 and <= 80 } text &&
                                !text.Any(char.IsControl)) validNames++;
                        if (validNames >= Math.Min(2, n))
                        {
                            catalogue = address; entries = candidate; selected = candidateSelected; break;
                        }
                    }
                }
                if (depth >= 42) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }

        if (catalogue == IntPtr.Zero)
        {
            output.Add($"Catalogue not found. UI nodes visited={visited.Count}.");
            return output;
        }

        int entryCount = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / stride);
        output.Add($"Catalogue=0x{catalogue.ToInt64():X}; entries={entryCount}; selectedIndex={selected}.");
        var inventorySets = inventories.ToDictionary(x => x.Id,
            x => x.Items.Select(item => item.Entity).Where(x => x != 0).ToHashSet());

        for (int i = 0; i < entryCount; i++)
        {
            var entry = entries.First + i * stride;
            if (!TryReadMemory(entry, out StdWString nameHeader)) continue;
            var name = ReadStdWString(nameHeader).Trim();
            TryReadMemory(entry + 0x80, out IntPtr panel);
            TryReadMemory(entry + 0x88, out IntPtr button);
            var uiEntities = new HashSet<long>();
            int nodes = 0, itemViews = 0;
            if (IsUserPointer(panel))
            {
                var scan = new Queue<(IntPtr Address, int Depth)>();
                var seen = new HashSet<long>();
                scan.Enqueue((panel, 0));
                while (scan.Count > 0 && seen.Count < 2400)
                {
                    var (address, depth) = scan.Dequeue();
                    if (!IsUserPointer(address) || !seen.Add(address.ToInt64())) continue;
                    nodes++;
                    try
                    {
                        var entity = FindItemAddress(address);
                        if (IsUserPointer(entity)) { uiEntities.Add(entity.ToInt64()); itemViews++; }
                        if (depth >= 28) continue;
                        var ui = ReadMemory<UiElementBaseOffset>(address);
                        foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                            if (IsUserPointer(child)) scan.Enqueue((child, depth + 1));
                    }
                    catch { }
                }
            }

            var overlaps = inventorySets.Select(pair =>
                (Id: pair.Key, Count: uiEntities.Count(pair.Value.Contains), Total: pair.Value.Count))
                .Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToArray();
            var overlapText = overlaps.Length == 0 ? "none" :
                string.Join(" | ", overlaps.Take(8).Select(x => $"id={x.Id}:{x.Count}/{uiEntities.Count} (server={x.Total})"));
            var exact = overlaps.Where(x => uiEntities.Count > 0 && x.Count == uiEntities.Count).ToArray();
            output.Add($"TAB[{i}] selected={i == selected} name=[{name}] entry=0x{entry.ToInt64():X} panel=0x{panel.ToInt64():X} button=0x{button.ToInt64():X} uiNodes={nodes} uiItemViews={itemViews} uniqueUiEntities={uiEntities.Count} inventoryOverlaps=[{overlapText}] completeCandidates={string.Join(",", exact.Select(x => x.Id))}");

            // Also inspect the catalogue panel for exact inventory-struct/cell pointers.
            if (IsUserPointer(panel))
            {
                var targetPointers = new Dictionary<long, string>();
                foreach (var inv in inventories)
                {
                    targetPointers[inv.Address] = $"inventory:{inv.Id}";
                    foreach (var item in inv.Items)
                    {
                        targetPointers[item.Cell] = $"cell:{inv.Id}@({item.X},{item.Y})";
                        targetPointers[item.Entity] = $"entity:{inv.Id}@({item.X},{item.Y})";
                    }
                }
                var refs = new Dictionary<string, int>(StringComparer.Ordinal);
                var scan = new Queue<(IntPtr Address, string Path, int Depth)>();
                var seen = new HashSet<long>();
                scan.Enqueue((panel, "panel", 0));
                while (scan.Count > 0 && seen.Count < 2400)
                {
                    var (address, path, depth) = scan.Dequeue();
                    if (!IsUserPointer(address) || !seen.Add(address.ToInt64())) continue;
                    try
                    {
                        for (int offset = 0x08; offset <= 0x500; offset += 8)
                            if (TryReadMemory(address + offset, out IntPtr value) &&
                                targetPointers.TryGetValue(value.ToInt64(), out var target))
                            {
                                string key = $"{target} via {path} +0x{offset:X}";
                                refs[key] = refs.GetValueOrDefault(key) + 1;
                            }
                        if (depth >= 28) continue;
                        var ui = ReadMemory<UiElementBaseOffset>(address);
                        var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                        for (int childIndex = 0; childIndex < children.Length; childIndex++)
                            if (IsUserPointer(children[childIndex]))
                                scan.Enqueue((children[childIndex], $"{path}/{childIndex}", depth + 1));
                    }
                    catch { }
                }
                foreach (var reference in refs.OrderBy(x => x.Key, StringComparer.Ordinal).Take(100))
                    output.Add($"  EXACT-REFERENCE {reference.Key} hits={reference.Value}");
            }
        }

        // Tab-content roots can differ from catalogue panel roots; compare by catalogue index.
        output.Add("--- TAB-CONTENT ENTITY MATCHES (catalogue order) ---");
        for (int i = 0; i < entryCount; i++)
        {
            var entities = DiscoverTabContentItemEntities(leftPanel, i, null, out int children, out int paths, out string detail);
            var overlaps = inventorySets.Select(pair =>
                (Id: pair.Key, Count: entities.Count(pair.Value.Contains), Total: pair.Value.Count))
                .Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToArray();
            output.Add($"CONTENT[{i}] childCount={children} paths={paths} uiEntities={entities.Count} overlaps={(overlaps.Length == 0 ? "none" : string.Join(" | ", overlaps.Take(6).Select(x => $"id={x.Id}:{x.Count}/{entities.Count} (server={x.Total})")))} detail=[{detail}]");
        }
        return output;
    }


    /// <summary>
    /// Correlates every catalogue tab with its server inventory using item entity
    /// references beneath that tab's panel. Inactive tabs with no UI item views
    /// remain unresolved until the game instantiates their item views.
    /// </summary>
    public Dictionary<int, int> DiscoverCatalogueInventoryMappings(IntPtr leftPanel, IntPtr areaInstance)
    {
        var mappings = new Dictionary<int, int>();
        var inventories = ReadAffinityInventories(areaInstance, []);
        if (inventories.Count == 0 || !IsUserPointer(leftPanel)) return mappings;

        const int vectorOffset = 0x340, selectedOffset = 0x358, stride = 0x90;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));
        StdVector entries = default;
        var found = false;
        while (queue.Count > 0 && visited.Count < 6000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                if (TryReadMemory(address + vectorOffset, out StdVector candidate) &&
                    IsPlausibleVector(candidate, stride, 1, 400) &&
                    TryReadMemory(address + selectedOffset, out int selected))
                {
                    var count = (int)((candidate.Last.ToInt64() - candidate.First.ToInt64()) / stride);
                    if (selected >= -1 && selected < count)
                    {
                        var validNames = 0;
                        for (var i = 0; i < Math.Min(count, 12); i++)
                            if (TryReadMemory(candidate.First + i * stride, out StdWString nameHeader))
                            {
                                var name = ReadStdWString(nameHeader).Trim();
                                if (name.Length > 0 && name.Length <= 80 && !name.Any(char.IsControl)) validNames++;
                            }
                        if (validNames >= Math.Min(2, count)) { entries = candidate; found = true; break; }
                    }
                }
                if (depth >= 42) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        if (!found) return mappings;

        var inventorySets = inventories.ToDictionary(
            inv => inv.Id,
            inv => inv.Items.Select(item => item.Entity).Where(entity => entity != 0).ToHashSet());
        var inventoryAddressToId = inventories.ToDictionary(inv => inv.Address, inv => inv.Id);
        var entryCount = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / stride);
        for (var tabIndex = 0; tabIndex < entryCount; tabIndex++)
        {
            var entry = entries.First + tabIndex * stride;
            if (!TryReadMemory(entry + 0x80, out IntPtr panel) || !IsUserPointer(panel)) continue;
            var uiEntities = new HashSet<long>();
            var scan = new Queue<(IntPtr Address, int Depth)>();
            var seen = new HashSet<long>();
            scan.Enqueue((panel, 0));
            while (scan.Count > 0 && seen.Count < 2400)
            {
                var (address, depth) = scan.Dequeue();
                if (!IsUserPointer(address) || !seen.Add(address.ToInt64())) continue;
                try
                {
                    var entity = FindItemAddress(address);
                    if (IsUserPointer(entity)) uiEntities.Add(entity.ToInt64());
                    if (depth >= 28) continue;
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                        if (IsUserPointer(child)) scan.Enqueue((child, depth + 1));
                }
                catch { }
            }
            // Resolve exact native InventoryStruct references before considering UI item
            // entities. A partially instantiated tab can expose only one stray/visible item
            // view; treating that one entity as a complete match can incorrectly bind the tab
            // to an unrelated inventory (the Uniques tab demonstrated this in Build 318).
            var referencedInventoryIds = new HashSet<int>();
            var referenceScan = new Queue<(IntPtr Address, int Depth)>();
            var referenceSeen = new HashSet<long>();
            referenceScan.Enqueue((panel, 0));
            while (referenceScan.Count > 0 && referenceSeen.Count < 2400)
            {
                var (address, depth) = referenceScan.Dequeue();
                if (!IsUserPointer(address) || !referenceSeen.Add(address.ToInt64())) continue;
                try
                {
                    // Exact pointer identity against the validated PlayerInventories snapshot.
                    for (var offset = 0x08; offset <= 0x500; offset += IntPtr.Size)
                    {
                        if (TryReadMemory(address + offset, out IntPtr value) &&
                            inventoryAddressToId.TryGetValue(value.ToInt64(), out var inventoryId))
                            referencedInventoryIds.Add(inventoryId);
                    }

                    if (depth >= 28) continue;
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                        if (IsUserPointer(child)) referenceScan.Enqueue((child, depth + 1));
                }
                catch { }
            }

            // An exact inventory pointer is stronger evidence than a partial set of
            // item views. Only accept it when the subtree references one inventory.
            if (referencedInventoryIds.Count == 1)
            {
                mappings[tabIndex] = referencedInventoryIds.Single();
                continue;
            }

            // Entity matching is a fallback only when the UI and server inventory
            // contain exactly the same entities. Subset matches are ambiguous because
            // a single instantiated item view can belong to another inventory.
            if (uiEntities.Count == 0) continue;
            var exactEntityCandidates = inventorySets
                .Where(pair => pair.Value.Count == uiEntities.Count &&
                               uiEntities.SetEquals(pair.Value))
                .Select(pair => pair.Key)
                .Distinct()
                .ToArray();
            if (exactEntityCandidates.Length == 1)
                mappings[tabIndex] = exactEntityCandidates[0];
        }
        return mappings;
    }

    /// <summary>Returns deduplicated server-side item entity pointers for one inventory.</summary>
    public HashSet<long> DiscoverServerInventoryItemEntities(IntPtr areaInstance, int inventoryId)
    {
        var inventory = ReadAffinityInventories(areaInstance, []).FirstOrDefault(candidate => candidate.Id == inventoryId);
        return inventory == null ? [] :
            inventory.Items.Select(item => item.Entity).Where(entity => entity != 0).ToHashSet();
    }

}