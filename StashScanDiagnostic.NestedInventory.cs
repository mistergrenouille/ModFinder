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
        StdVector entries, int countEntries, List<string> output)
    {
        output.Add("");
        output.Add("=== NESTED PANEL -> SERVER INVENTORY CORRELATION ===");
        output.Add("Each UI node is checked for exact references to validated inventory structs, item cells, and item entities.");
        output.Add("The reported owner is the immediate panel branch below panel/0; this is evidence of containment, not an assumed selector mapping.");

        // Reuse the validated PlayerInventories and InventoryItem layout probe.
        var inventories = ReadReverseInventories(IntPtr.Zero, output);
        // ReadReverseInventories requires AreaInstance, so recover the same source
        // through the current diagnostic's cached area pointer supplied below.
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
}
