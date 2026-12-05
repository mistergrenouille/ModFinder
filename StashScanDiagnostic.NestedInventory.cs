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

    private void AppendNestedInventoryCorrelationProbe(
        StdVector entries, int countEntries, IntPtr areaInstance, List<string> output)
    {
        output.Add("");
        output.Add("=== NESTED PANEL -> SERVER INVENTORY CORRELATION ===");
        output.Add("Each UI node is checked for exact references to validated inventory structs, item cells, and item entities.");
        output.Add("The reported owner is the immediate panel branch below panel/0; this is evidence of containment, not an assumed selector mapping.");

        // Reuse the validated PlayerInventories and InventoryItem layout probe.
        var inventories = ReadReverseInventories(areaInstance, output);
        if (inventories.Count == 0)
        {
            output.Add("No validated inventory targets available for nested correlation.");
            return;
        }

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
            AppendPremiumGridSlotStructure(tabIndex, name, panel, targets, output);
            var tabHits = new Dictionary<int, Dictionary<int, HashSet<string>>>();
            var queue = new Queue<(IntPtr Address, string Path, int Depth, int OwnerBranch)>();
            var visited = new HashSet<long>();
            queue.Enqueue((panel, "panel", 0, -1));

            while (queue.Count > 0 && visited.Count < 2400)
            {
                var (address, path, depth, ownerBranch) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                    continue;

                try
                {
                    var ui = ReadMemory<UiElementBaseOffset>(address);
                    for (var offset = 0x20; offset <= 0x600; offset += IntPtr.Size)
                    {
                        if (!TryReadMemory(address + offset, out IntPtr value) ||
                            !targets.TryGetValue(value.ToInt64(), out var target))
                            continue;

                        var branch = ownerBranch;
                        if (branch < 0 && path.StartsWith("panel/0/", StringComparison.Ordinal))
                        {
                            var tail = path.AsSpan("panel/0/".Length);
                            var slash = tail.IndexOf('/');
                            var first = slash < 0 ? tail : tail[..slash];
                            if (int.TryParse(first, out var parsed))
                                branch = parsed;
                        }
                        if (branch < 0)
                            branch = -1;

                        if (!tabHits.TryGetValue(branch, out var byInventory))
                            tabHits[branch] = byInventory = new();
                        if (!byInventory.TryGetValue(target.InventoryId, out var kinds))
                            byInventory[target.InventoryId] = kinds = new();
                        kinds.Add(target.Kind);
                    }

                    if (depth >= 28)
                        continue;
                    var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                    for (var i = 0; i < children.Length; i++)
                    {
                        if (!IsUserPointer(children[i]))
                            continue;
                        var childBranch = ownerBranch;
                        if (depth == 1 && path == "panel/0")
                            childBranch = i;
                        queue.Enqueue((children[i], $"{path}/{i}", depth + 1, childBranch));
                    }
                }
                catch { }
            }

            var totalHits = tabHits.Sum(branch => branch.Value.Sum(inv => inv.Value.Count));
            if (totalHits == 0)
                continue;

            output.Add($"Tab[{tabIndex}] name=[{name}] nested exact-reference owners:");
            foreach (var branch in tabHits.OrderBy(x => x.Key))
            {
                var summaries = branch.Value.OrderBy(x => x.Key)
                    .Select(x => $"id={x.Key} kinds={string.Join("+", x.Value.OrderBy(k => k))}");
                output.Add($"  panel/0/{(branch.Key < 0 ? "root-or-unclassified" : branch.Key.ToString())}: " +
                    string.Join(" | ", summaries));
            }
        }

        output.Add("A branch is a candidate sub-inventory owner only when its exact references are unique and repeatable; selector-to-branch pairing still requires a structural or state link.");
    }
    /// <summary>
    /// Dumps large square direct panel branches as candidate premium grids.
    /// Both members of each observed two-node slot pattern are inspected;
    /// neither member is presumed to own the item.
    /// </summary>
    /// <summary>
    /// Finds large premium-grid containers anywhere below a catalogue panel.
    /// Premium tabs commonly wrap their grid views in an additional content
    /// root (panel/0), so inspecting only the panel's direct children misses
    /// the actual grids. Discovery is structural and bounded; no tab family,
    /// selector count, or fixed nesting path is assumed.
    /// </summary>
    private void AppendPremiumGridSlotStructure(
        int tabIndex, string tabName, IntPtr panel,
        Dictionary<long, NestedReferenceTarget> targets, List<string> output)
    {
        const int maxNodes = 2400;
        const int maxDepth = 16;
        try
        {
            var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
            var visited = new HashSet<long>();
            queue.Enqueue((panel, "panel", 0));
            var gridCount = 0;

            while (queue.Count > 0 && visited.Count < maxNodes)
            {
                var (address, path, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                    continue;

                UiElementBaseOffset node;
                IntPtr[] children;
                try
                {
                    node = ReadMemory<UiElementBaseOffset>(address);
                    children = ReadVector<IntPtr>(node.ChildrensPtr);
                }
                catch { continue; }

                // Premium stash grids are large square containers with many
                // direct children. Their location in the panel tree varies.
                if (children.Length >= 16 &&
                    node.UnscaledSize.X >= 700 &&
                    node.UnscaledSize.Y >= 700 &&
                    Math.Abs(node.UnscaledSize.X - node.UnscaledSize.Y) <= 8)
                {
                    gridCount++;
                    output.Add("");
                    output.Add($"PREMIUM GRID SLOT STRUCTURE: Tab[{tabIndex}] [{tabName}] {path}");
                    output.Add($"  grid=0x{address.ToInt64():X} size={node.UnscaledSize.X:0.#}x{node.UnscaledSize.Y:0.#} visible={IsElementVisible(address)} directChildren={children.Length} completePairs={children.Length / 2} trailingChildren={children.Length % 2}");
                    output.Add("  Pairing is positional only; both UI nodes and their descendants are inspected independently.");

                    for (var pairIndex = 0; pairIndex * 2 < children.Length; pairIndex++)
                    {
                        var firstIndex = pairIndex * 2;
                        var secondIndex = firstIndex + 1;
                        output.Add($"  SLOT-CANDIDATE[{pairIndex}] childIndices={firstIndex},{(secondIndex < children.Length ? secondIndex.ToString() : "none")}");
                        AppendPremiumSlotNodeProbe("A", children[firstIndex], targets, output);
                        if (secondIndex < children.Length)
                            AppendPremiumSlotNodeProbe("B", children[secondIndex], targets, output);
                    }
                }

                if (depth >= maxDepth)
                    continue;
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i]))
                        queue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }

            output.Add($"PREMIUM GRID DISCOVERY: Tab[{tabIndex}] [{tabName}] gridsFound={gridCount}, nodesVisited={visited.Count}, truncated={(queue.Count > 0)}");
        }
        catch (Exception ex)
        {
            output.Add($"PREMIUM GRID SLOT STRUCTURE: Tab[{tabIndex}] failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void AppendPremiumSlotNodeProbe(
        string label, IntPtr nodeAddress,
        Dictionary<long, NestedReferenceTarget> targets, List<string> output)
    {
        if (!IsUserPointer(nodeAddress))
        {
            output.Add($"    {label}: invalid");
            return;
        }

        try
        {
            var node = ReadMemory<UiElementBaseOffset>(nodeAddress);
            var children = ReadVector<IntPtr>(node.ChildrensPtr);
            var hits = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<(IntPtr Address, int Depth)>();
            var visited = new HashSet<long>();
            queue.Enqueue((nodeAddress, 0));

            while (queue.Count > 0 && visited.Count < 12)
            {
                var (address, depth) = queue.Dequeue();
                if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;

                for (var offset = 0x20; offset <= 0x600; offset += IntPtr.Size)
                {
                    if (TryReadMemory(address + offset, out IntPtr value) &&
                        targets.TryGetValue(value.ToInt64(), out var target))
                        hits.Add($"id={target.InventoryId}:{target.Kind}@+0x{offset:X}");
                }

                if (depth >= 2) continue;
                try
                {
                    var data = ReadMemory<UiElementBaseOffset>(address);
                    foreach (var child in ReadVector<IntPtr>(data.ChildrensPtr).Take(8))
                        if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
                }
                catch { }
            }

            output.Add($"    {label}: ptr=0x{nodeAddress.ToInt64():X} size={node.UnscaledSize.X:0.#}x{node.UnscaledSize.Y:0.#} visible={IsElementVisible(nodeAddress)} flags=0x{node.Flags:X8} children={children.Length} descendantsInspected={visited.Count} exactRefs={(hits.Count == 0 ? "none" : string.Join(",", hits.OrderBy(x => x, StringComparer.Ordinal)))}");
            for (var i = 0; i < Math.Min(children.Length, 8); i++)
            {
                var child = children[i];
                if (!IsUserPointer(child))
                {
                    output.Add($"      child[{i}]=invalid");
                    continue;
                }
                try
                {
                    var childData = ReadMemory<UiElementBaseOffset>(child);
                    output.Add($"      child[{i}]=0x{child.ToInt64():X} size={childData.UnscaledSize.X:0.#}x{childData.UnscaledSize.Y:0.#} visible={IsElementVisible(child)} grandchildren={ReadVector<IntPtr>(childData.ChildrensPtr).Length}");
                }
                catch { output.Add($"      child[{i}]=0x{child.ToInt64():X} read-error"); }
            }
        }
        catch (Exception ex)
        {
            output.Add($"    {label}: ptr=0x{nodeAddress.ToInt64():X} read-error={ex.GetType().Name}: {ex.Message}");
        }
    }

}