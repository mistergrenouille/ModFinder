namespace ModFinder;

using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;

/// <summary>
/// Correlates individual nested panel branches with exact server-inventory
/// pointers. This adds ownership paths to the earlier global reverse scan.
/// </summary>
internal sealed partial class StashScanDiagnostic
{
    private sealed record NestedReferenceTarget(int InventoryId, string Kind);
    private sealed record ServerItemLocation(int InventoryId, int ListIndex, int X, int Y, IntPtr Cell);


    private sealed class PremiumPanelNode
    {
        public IntPtr Address { get; init; }
        public string Path { get; init; } = string.Empty;
        public int Depth { get; init; }
        public int ParentIndex { get; init; } = -1;
        public List<int> Children { get; } = new();
        public HashSet<string> ExactRefs { get; } = new(StringComparer.Ordinal);
    }

    private void AppendNestedInventoryCorrelationProbe(
        StdVector entries, int countEntries, IntPtr areaInstance, List<string> output)
    {
        output.Add("");
        output.Add("=== BATCHED NESTED PANEL -> SERVER INVENTORY CORRELATION ===");
        output.Add("Each catalogue panel is traversed once breadth-first. Node structure and exact inventory/cell/entity references are collected together, then analysed by depth and parent-child relationships.");

        var inventories = ReadReverseInventories(areaInstance, output);
        if (inventories.Count == 0)
        {
            output.Add("No validated inventory targets available for nested correlation.");
            return;
        }

        // Keep a second, deliberately less restrictive entity index. Some stash
        // inventories (notably Socketable) expose non-grid dimensions such as
        // 232x1, but their item-list vector can still identify their contents.
        // Do not discard those inventories merely because they are not a normal
        // rectangular stash grid.
        var serverEntitySets = ReadServerInventoryEntitySets(areaInstance, output);
        var serverItemLocations = ReadServerInventoryItemLocations(areaInstance, output);
        var itemEntityCache = new Dictionary<long, IntPtr>();

        var targets = new Dictionary<long, NestedReferenceTarget>();
        foreach (var inventory in inventories)
        {
            targets[inventory.Address.ToInt64()] = new(inventory.Id, "inventory");
            foreach (var item in inventory.Items)
            {
                if (item.Cell != IntPtr.Zero)
                    targets.TryAdd(item.Cell.ToInt64(), new(inventory.Id, "cell"));
                if (item.Entity != IntPtr.Zero)
                    targets.TryAdd(item.Entity.ToInt64(), new(inventory.Id, "entity"));
            }
        }

        for (var tabIndex = 0; tabIndex < countEntries; tabIndex++)
        {
            var entry = entries.First + tabIndex * 0x90;
            if (!TryReadMemory(entry, out StdWString nameHeader) ||
                !TryReadMemory(entry + 0x80, out IntPtr panel) || !IsUserPointer(panel))
                continue;

            var name = ReadStdWString(nameHeader).Trim();
            var nodes = BuildPremiumPanelSnapshot(panel, targets, out var truncated);
            if (string.Equals(name, "Skt", StringComparison.OrdinalIgnoreCase))
            {
                var parentEntities = CollectSnapshotItemEntities(0, nodes, itemEntityCache);
                var parentMatches = serverEntitySets
                    .Select(x => (Id: x.Key, Matches: parentEntities.Count(x.Value.Contains), ServerItems: x.Value.Count))
                    .Where(x => x.Matches > 0)
                    .OrderByDescending(x => x.Matches)
                    .ThenBy(x => x.Id);
                output.Add($"PARENT TAB ITEM AGGREGATE: Tab[{tabIndex}] [{name}] uiItemEntities={parentEntities.Count} inventoryOverlaps=[{string.Join(" | ", parentMatches.Select(x => $"id={x.Id}:{x.Matches}/{parentEntities.Count} (serverItems={x.ServerItems})"))}]");
            }
            AppendGenericBranchEntityCorrelation(tabIndex, name, nodes, serverEntitySets, itemEntityCache, output);
            AppendPremiumGridSnapshot(tabIndex, name, nodes, serverEntitySets, serverItemLocations, itemEntityCache, output);

            var tabHits = new Dictionary<int, Dictionary<int, HashSet<string>>>();
            foreach (var node in nodes)
            {
                if (node.ExactRefs.Count == 0)
                    continue;

                var ownerBranch = -1;
                if (node.Path.StartsWith("panel/0/", StringComparison.Ordinal))
                {
                    var tail = node.Path.AsSpan("panel/0/".Length);
                    var slash = tail.IndexOf('/');
                    var first = slash < 0 ? tail : tail[..slash];
                    if (int.TryParse(first, out var parsed))
                        ownerBranch = parsed;
                }

                foreach (var hit in node.ExactRefs)
                {
                    // Stored as "id=<n>:<kind>@+<offset>" to retain evidence.
                    var idStart = hit.IndexOf("id=", StringComparison.Ordinal) + 3;
                    var idEnd = hit.IndexOf(':', idStart);
                    if (idStart < 3 || idEnd <= idStart ||
                        !int.TryParse(hit.AsSpan(idStart, idEnd - idStart), out var inventoryId))
                        continue;
                    if (!tabHits.TryGetValue(ownerBranch, out var byInventory))
                        tabHits[ownerBranch] = byInventory = new();
                    if (!byInventory.TryGetValue(inventoryId, out var kinds))
                        byInventory[inventoryId] = kinds = new();
                    var kindStart = hit.IndexOf(':', idEnd) + 1;
                    var kindEnd = hit.IndexOf('@', kindStart);
                    if (kindStart > 0 && kindEnd > kindStart)
                        kinds.Add(hit[kindStart..kindEnd]);
                }
            }

            var totalHits = tabHits.Sum(branch => branch.Value.Sum(inv => inv.Value.Count));
            if (totalHits > 0)
            {
                output.Add($"Tab[{tabIndex}] name=[{name}] nested exact-reference owners:");
                foreach (var branch in tabHits.OrderBy(x => x.Key))
                {
                    var summaries = branch.Value.OrderBy(x => x.Key)
                        .Select(x => $"id={x.Key} kinds={string.Join("+", x.Value.OrderBy(k => k))}");
                    output.Add($"  panel/0/{(branch.Key < 0 ? "root-or-unclassified" : branch.Key.ToString())}: " +
                        string.Join(" | ", summaries));
                }
            }

            output.Add($"BATCHED PANEL SCAN: Tab[{tabIndex}] [{name}] nodes={nodes.Count}, exact-reference nodes={nodes.Count(n => n.ExactRefs.Count > 0)}, truncated={truncated}");
        }

        output.Add("A branch is a candidate sub-inventory owner only when its exact references are unique and repeatable; selector-to-branch pairing still requires a structural or state link.");
    }

    /// <summary>
    /// Builds one breadth-first snapshot for a whole catalogue panel. The UI
    /// nodes, child relationships and exact pointer references are captured in
    /// the same pass, avoiding a second traversal for slot diagnostics.
    /// </summary>
    private List<PremiumPanelNode> BuildPremiumPanelSnapshot(
        IntPtr panel, Dictionary<long, NestedReferenceTarget> targets, out bool truncated)
    {
        const int maxNodes = 3200;
        const int maxDepth = 28;
        var nodes = new List<PremiumPanelNode>();
        var indices = new Dictionary<long, int>();
        var queue = new Queue<(IntPtr Address, string Path, int Depth, int ParentIndex)>();
        queue.Enqueue((panel, "panel", 0, -1));

        while (queue.Count > 0 && nodes.Count < maxNodes)
        {
            var (address, path, depth, parentIndex) = queue.Dequeue();
            if (!IsUserPointer(address) || indices.ContainsKey(address.ToInt64()))
                continue;

            UiElementBaseOffset ui;
            IntPtr[] children;
            try
            {
                ui = ReadMemory<UiElementBaseOffset>(address);
                children = ReadVector<IntPtr>(ui.ChildrensPtr);
            }
            catch { continue; }

            var node = new PremiumPanelNode
            {
                Address = address,
                Path = path,
                Depth = depth,
                ParentIndex = parentIndex
            };
            var index = nodes.Count;
            nodes.Add(node);
            indices[address.ToInt64()] = index;
            if (parentIndex >= 0)
                nodes[parentIndex].Children.Add(index);

            // One reference pass per unique UI node. This is the expensive
            // operation; do it once and reuse the result for all later reports.
            for (var offset = 0x20; offset <= 0x600; offset += IntPtr.Size)
            {
                if (!TryReadMemory(address + offset, out IntPtr value) ||
                    !targets.TryGetValue(value.ToInt64(), out var target))
                    continue;
                node.ExactRefs.Add($"id={target.InventoryId}:{target.Kind}@+0x{offset:X}");
            }

            if (depth >= maxDepth)
                continue;
            for (var i = 0; i < children.Length; i++)
                if (IsUserPointer(children[i]) && !indices.ContainsKey(children[i].ToInt64()))
                    queue.Enqueue((children[i], $"{path}/{i}", depth + 1, index));
        }

        truncated = queue.Count > 0;
        return nodes;
    }

    private void AppendPremiumGridSnapshot(
        int tabIndex, string tabName, List<PremiumPanelNode> nodes,
        Dictionary<int, HashSet<long>> serverEntitySets,
        Dictionary<long, List<ServerItemLocation>> serverItemLocations,
        Dictionary<long, IntPtr> itemEntityCache, List<string> output)
    {
        var indexByAddress = nodes.Select((node, index) => (node.Address, index))
            .ToDictionary(x => x.Address.ToInt64(), x => x.index);

        var grids = new List<(PremiumPanelNode Node, IntPtr[] Children)>();
        foreach (var node in nodes)
        {
            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(node.Address);
                var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                if (children.Length >= 16 && ui.UnscaledSize.X >= 700 &&
                    ui.UnscaledSize.Y >= 700 &&
                    Math.Abs(ui.UnscaledSize.X - ui.UnscaledSize.Y) <= 8)
                    grids.Add((node, children));
            }
            catch { }
        }

        foreach (var (gridNode, children) in grids)
        {
            output.Add("");
            output.Add($"PREMIUM GRID SLOT STRUCTURE: Tab[{tabIndex}] [{tabName}] {gridNode.Path}");
            try
            {
                var grid = ReadMemory<UiElementBaseOffset>(gridNode.Address);
                output.Add($"  grid=0x{gridNode.Address.ToInt64():X} size={grid.UnscaledSize.X:0.#}x{grid.UnscaledSize.Y:0.#} visible={IsElementVisible(gridNode.Address)} directChildren={children.Length} completePairs={children.Length / 2} trailingChildren={children.Length % 2}");
            }
            catch
            {
                output.Add($"  grid=0x{gridNode.Address.ToInt64():X} directChildren={children.Length}");
            }
            output.Add("  Slot nodes are resolved from the shared panel snapshot; exact references are shown for each node and its first two descendant levels.");

            var gridIndex = indexByAddress[gridNode.Address.ToInt64()];
            var gridEntities = CollectSnapshotItemEntities(gridIndex, nodes, itemEntityCache);
            var gridMatches = serverEntitySets
                .Select(x => (Id: x.Key, Matches: gridEntities.Count(x.Value.Contains), ServerItems: x.Value.Count))
                .Where(x => x.Matches > 0)
                .OrderByDescending(x => x.Matches)
                .ThenBy(x => x.Id)
                .ToList();
            var gridMatchText = gridMatches.Count == 0
                ? "none"
                : string.Join(" | ", gridMatches.Take(8).Select(x =>
                    $"id={x.Id}:{x.Matches}/{gridEntities.Count} (serverItems={x.ServerItems})"));
            output.Add($"GRID ITEM ENTITY CORRELATION: path={gridNode.Path} visible={IsElementVisible(gridNode.Address)} uiItemEntities={gridEntities.Count} inventoryOverlaps=[{gridMatchText}]");
            var locatedEntities = gridEntities
                .Where(entity => serverItemLocations.ContainsKey(entity))
                .SelectMany(entity => serverItemLocations[entity].Select(location => (Entity: entity, Location: location)))
                .OrderBy(x => x.Location.InventoryId)
                .ThenBy(x => x.Location.ListIndex)
                .ToList();
            if (locatedEntities.Count > 0)
            {
                output.Add($"  SERVER ITEM LOCATIONS: mapped={locatedEntities.Select(x => x.Entity).Distinct().Count()}/{gridEntities.Count}");
                foreach (var itemLocation in locatedEntities)
                {
                    var location = itemLocation.Location;
                    output.Add($"    entity=0x{itemLocation.Entity:X} inventory={location.InventoryId} listIndex={location.ListIndex} cell=0x{location.Cell.ToInt64():X} grid=({location.X},{location.Y})");
                }
            }
            else if (gridEntities.Count > 0)
                output.Add("  SERVER ITEM LOCATIONS: no entity-to-cell records matched.");

            for (var pair = 0; pair * 2 < children.Length; pair++)
            {
                var first = pair * 2;
                var second = first + 1;
                output.Add($"  SLOT-CANDIDATE[{pair}] childIndices={first},{(second < children.Length ? second.ToString() : "none")}");
                AppendSnapshotSlotNode("A", children[first], indexByAddress, nodes, output);
                if (second < children.Length)
                    AppendSnapshotSlotNode("B", children[second], indexByAddress, nodes, output);

                var pairEntities = new HashSet<long>();
                if (indexByAddress.TryGetValue(children[first].ToInt64(), out var firstIndex))
                    pairEntities.UnionWith(CollectSnapshotItemEntities(firstIndex, nodes, itemEntityCache));
                if (second < children.Length &&
                    indexByAddress.TryGetValue(children[second].ToInt64(), out var secondIndex))
                    pairEntities.UnionWith(CollectSnapshotItemEntities(secondIndex, nodes, itemEntityCache));
                if (pairEntities.Count > 0)
                {
                    var pairMatches = serverEntitySets
                        .Select(x => (Id: x.Key, Matches: pairEntities.Count(x.Value.Contains)))
                        .Where(x => x.Matches > 0)
                        .OrderByDescending(x => x.Matches)
                        .ThenBy(x => x.Id)
                        .Take(4)
                        .Select(x => $"id={x.Id}:{x.Matches}/{pairEntities.Count}");
                    output.Add($"    SLOT-ITEM-ENTITY CORRELATION[{pair}]: uiEntities={pairEntities.Count} inventoryOverlaps=[{string.Join(" | ", pairMatches)}]");
                }
            }
        }

        output.Add($"PREMIUM GRID DISCOVERY: Tab[{tabIndex}] [{tabName}] gridsFound={grids.Count}, snapshotNodes={nodes.Count}");
    }

    /// <summary>
    /// Aggregates item entities bottom-up for every UI branch, then compares each
    /// structurally meaningful branch with every server inventory. This reuses the
    /// single panel snapshot and avoids a second recursive UI walk per branch.
    /// </summary>
    private void AppendGenericBranchEntityCorrelation(
        int tabIndex, string tabName, List<PremiumPanelNode> nodes,
        Dictionary<int, HashSet<long>> serverEntitySets,
        Dictionary<long, IntPtr> itemEntityCache, List<string> output)
    {
        if (nodes.Count == 0)
            return;

        var subtreeEntities = new HashSet<long>[nodes.Count];
        for (var index = nodes.Count - 1; index >= 0; index--)
        {
            var node = nodes[index];
            var aggregate = new HashSet<long>();
            var address = node.Address.ToInt64();
            if (!itemEntityCache.TryGetValue(address, out var entity))
            {
                entity = FindItemAddress(node.Address);
                itemEntityCache[address] = entity;
            }
            if (IsUserPointer(entity))
                aggregate.Add(entity.ToInt64());

            foreach (var childIndex in node.Children)
                if (childIndex >= 0 && childIndex < subtreeEntities.Length &&
                    subtreeEntities[childIndex] != null)
                    aggregate.UnionWith(subtreeEntities[childIndex]);

            subtreeEntities[index] = aggregate;
        }

        var candidates = Enumerable.Range(0, nodes.Count)
            .Where(index => nodes[index].Depth is >= 1 and <= 8 &&
                            nodes[index].Children.Count >= 2 &&
                            subtreeEntities[index].Count > 0)
            .OrderBy(index => nodes[index].Depth)
            .ThenBy(index => nodes[index].Path, StringComparer.Ordinal)
            .ToArray();

        output.Add("");
        output.Add($"GENERIC BRANCH ITEM-ENTITY CORRELATION: Tab[{tabIndex}] [{tabName}] candidateBranches={candidates.Length} (not assumed to be logical stash panels)");
        foreach (var index in candidates.Take(100))
        {
            var node = nodes[index];
            var entities = subtreeEntities[index];
            var overlaps = serverEntitySets
                .Select(pair => (Id: pair.Key, Matches: entities.Count(pair.Value.Contains), ServerItems: pair.Value.Count))
                .Where(match => match.Matches > 0)
                .OrderByDescending(match => match.Matches)
                .ThenBy(match => match.Id)
                .Take(6)
                .Select(match =>
                {
                    var branchCoverage = 100.0 * match.Matches / entities.Count;
                    var inventoryCoverage = match.ServerItems == 0 ? 0 : 100.0 * match.Matches / match.ServerItems;
                    var complete = match.Matches == entities.Count ? ",allBranchEntities" : "";
                    return $"id={match.Id}:{match.Matches}/{entities.Count} branch={branchCoverage:0.#}% server={inventoryCoverage:0.#}%{complete}";
                });
            var directChildCounts = node.Children.Select(childIndex => subtreeEntities[childIndex].Count).ToArray();
            output.Add($"  BRANCH path={node.Path} depth={node.Depth} children={node.Children.Count} uiEntities={entities.Count} childEntityCounts=[{string.Join(",", directChildCounts)}] inventoryOverlaps=[{string.Join(" | ", overlaps)}]");
        }

        var siblingGroups = candidates
            .GroupBy(index => nodes[index].ParentIndex)
            .Where(group => group.Key >= 0 && group.Count() >= 2)
            .OrderBy(group => nodes[group.Key].Depth)
            .ThenBy(group => nodes[group.Key].Path, StringComparer.Ordinal);
        foreach (var group in siblingGroups.Take(40))
        {
            var siblings = group.OrderBy(index => nodes[index].Path, StringComparer.Ordinal).ToArray();
            var overlapPairs = new List<string>();
            for (var i = 0; i < siblings.Length; i++)
            for (var j = i + 1; j < siblings.Length; j++)
            {
                var left = subtreeEntities[siblings[i]];
                var right = subtreeEntities[siblings[j]];
                var shared = left.Count(right.Contains);
                if (shared > 0)
                    overlapPairs.Add($"{nodes[siblings[i]].Path}<->{nodes[siblings[j]].Path}:{shared}");
            }
            output.Add($"  SIBLING SETS parent={nodes[group.Key].Path} branches={siblings.Length} overlaps=[{(overlapPairs.Count == 0 ? "disjoint" : string.Join(" | ", overlapPairs.Take(20)))}]");
        }
    }

    /// <summary>
    /// Retains each server item entity's actual InventoryItem cell and grid coordinates,
    /// including inventories whose dimensions are not conventional stash-grid sizes.
    /// </summary>
    private Dictionary<long, List<ServerItemLocation>> ReadServerInventoryItemLocations(
        IntPtr areaInstance, List<string> output)
    {
        var result = new Dictionary<long, List<ServerItemLocation>>();
        if (!IsUserPointer(areaInstance) ||
            !TryReadMemory(areaInstance + 0x5B8, out IntPtr serverData) || !IsUserPointer(serverData) ||
            !TryReadMemory(serverData + 0x48, out StdVector playerData))
        {
            output.Add("Server item locations: unavailable (AreaInstance/ServerData chain).");
            return result;
        }

        long pFirst = playerData.First.ToInt64(), pLast = playerData.Last.ToInt64(), pEnd = playerData.End.ToInt64();
        long pCount = pLast >= pFirst && (pLast - pFirst) % IntPtr.Size == 0
            ? (pLast - pFirst) / IntPtr.Size : -1;
        if (!IsUserPointer(playerData.First) || pEnd < pLast || pCount < 1 || pCount > 64 ||
            !TryReadMemory(playerData.First, out IntPtr localData) || !IsUserPointer(localData) ||
            !TryReadMemory(localData + 0x320, out StdVector inventories))
        {
            output.Add("Server item locations: invalid PlayerServerData/PlayerInventories chain.");
            return result;
        }

        long first = inventories.First.ToInt64(), last = inventories.Last.ToInt64(), end = inventories.End.ToInt64();
        long count = last >= first && (last - first) % 0x18 == 0 ? (last - first) / 0x18 : -1;
        if (!IsUserPointer(inventories.First) || end < last || count < 1 || count > 256)
        {
            output.Add("Server item locations: invalid PlayerInventories vector.");
            return result;
        }

        var indexedInventories = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = new IntPtr(first + i * 0x18);
            if (!TryReadMemory(entry, out int id) ||
                !TryReadMemory(entry + 0x08, out IntPtr inventory) || !IsUserPointer(inventory) ||
                !TryReadMemory(inventory + 0x170, out IntPtr itemFirst) ||
                !TryReadMemory(inventory + 0x178, out IntPtr itemLast))
                continue;

            long bytes = itemLast.ToInt64() - itemFirst.ToInt64();
            if (!IsUserPointer(itemFirst) || bytes < 0 || bytes % IntPtr.Size != 0 || bytes / IntPtr.Size > 1024)
                continue;

            TryReadMemory(inventory + 0x150, out int columns);
            TryReadMemory(inventory + 0x154, out int rows);
            indexedInventories++;
            for (var slot = 0; slot < bytes / IntPtr.Size; slot++)
            {
                var cellAddress = new IntPtr(itemFirst.ToInt64() + slot * IntPtr.Size);
                if (!TryReadMemory(cellAddress, out IntPtr cell) || !IsUserPointer(cell) ||
                    !TryReadMemory(cell, out IntPtr entity) || !IsUserPointer(entity))
                    continue;
                TryReadMemory(cell + 0x08, out int x);
                TryReadMemory(cell + 0x0C, out int y);
                var entityAddress = entity.ToInt64();
                if (!result.TryGetValue(entityAddress, out var locations))
                    result[entityAddress] = locations = new List<ServerItemLocation>();
                locations.Add(new ServerItemLocation(id, slot, x, y, cell));
            }

            if (id == 149)
                output.Add($"SERVER INVENTORY LOCATION INDEX: id={id} dimensions={columns}x{rows} listEntries={bytes / IntPtr.Size} populatedEntities={result.Count(x => x.Value.Any(location => location.InventoryId == id))}");
        }

        output.Add($"Server item locations indexed: inventories={indexedInventories}, uniqueEntities={result.Count}");
        return result;
    }

    private HashSet<long> CollectSnapshotItemEntities(
        int rootIndex, List<PremiumPanelNode> nodes, Dictionary<long, IntPtr> itemEntityCache)
    {
        var entities = new HashSet<long>();
        var queue = new Queue<int>();
        var visited = new HashSet<int>();
        queue.Enqueue(rootIndex);

        while (queue.Count > 0)
        {
            var index = queue.Dequeue();
            if (index < 0 || index >= nodes.Count || !visited.Add(index))
                continue;

            var node = nodes[index];
            var address = node.Address.ToInt64();
            if (!itemEntityCache.TryGetValue(address, out var entity))
            {
                entity = FindItemAddress(node.Address);
                itemEntityCache[address] = entity;
            }

            if (IsUserPointer(entity))
                entities.Add(entity.ToInt64());

            foreach (var childIndex in node.Children)
                queue.Enqueue(childIndex);
        }

        return entities;
    }

    private static void AppendSnapshotSlotNode(
        string label, IntPtr address, Dictionary<long, int> indexByAddress,
        List<PremiumPanelNode> nodes, List<string> output)
    {
        if (!indexByAddress.TryGetValue(address.ToInt64(), out var index))
        {
            output.Add($"    {label}: ptr=0x{address.ToInt64():X} not-in-snapshot");
            return;
        }

        var root = nodes[index];
        var refs = new HashSet<string>(root.ExactRefs, StringComparer.Ordinal);
        foreach (var childIndex in root.Children)
        {
            var child = nodes[childIndex];
            refs.UnionWith(child.ExactRefs);
            foreach (var grandchildIndex in child.Children)
                refs.UnionWith(nodes[grandchildIndex].ExactRefs);
        }

        output.Add($"    {label}: ptr=0x{address.ToInt64():X} depth={root.Depth} children={root.Children.Count} snapshotRefs={(refs.Count == 0 ? "none" : string.Join(",", refs.OrderBy(x => x, StringComparer.Ordinal).Take(24)))}");
    }


}