namespace ModFinder;

using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;

/// <summary>Discovers nested stash panels across the complete catalogue in one pass.</summary>
internal sealed partial class StashScanDiagnostic
{
    public List<ModFinderStashTab> DiscoverStashTree(IntPtr leftPanel)
    {
        const int vectorOffset = 0x340, selectedOffset = 0x358, stride = 0x90;
        var result = new List<ModFinderStashTab>();
        if (!IsUserPointer(leftPanel)) return result;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((leftPanel, 0));
        StdVector entries = default;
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
                    if (IsUserPointer(candidate.First) && count is >= 1 and <= 400 && end >= last &&
                        (end - first) % stride == 0 &&
                        TryReadMemory(address + selectedOffset, out int selected) && selected >= -1 && selected < count)
                    {
                        var validNames = 0;
                        for (var i = 0; i < Math.Min((int)count, 24); i++)
                            if (TryReadMemory(candidate.First + i * stride, out StdWString header))
                            {
                                var value = ReadStdWString(header).Trim();
                                if (value.Length > 0 && value.Length <= 80 && !value.Any(char.IsControl)) validNames++;
                            }
                        if (validNames >= Math.Min(2, (int)count))
                        { entries = candidate; found = true; break; }
                    }
                }
                if (depth >= 40) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        if (!found) return result;

        var entryCount = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / stride);
        for (var i = 0; i < entryCount; i++)
        {
            var entry = entries.First + i * stride;
            if (!TryReadMemory(entry, out StdWString header) ||
                !TryReadMemory(entry + 0x80, out IntPtr panel) || !IsUserPointer(panel)) continue;
            var name = ReadStdWString(header).Trim();
            if (name.Length > 80 || name.Any(char.IsControl)) name = string.Empty;
            var key = $"index:{i}";
            result.Add(new ModFinderStashTab
            {
                Key = key, Index = i,
                Name = string.IsNullOrWhiteSpace(name) ? $"Tab {i + 1}" : name,
                Type = "Unknown", InventoryId = -1,
                Panels = DiscoverChildPanels(panel, key)
            });
        }
        return result;
    }

    private List<ModFinderStashPanel> DiscoverChildPanels(IntPtr panel, string tabKey)
    {
        const int maxNodes = 3200, maxDepth = 28;
        var nodes = new List<(IntPtr Address, string Path, int Parent, int Depth, int ChildCount, float Width, float Height)>();
        var indices = new Dictionary<long, int>();
        var queue = new Queue<(IntPtr Address, string Path, int Parent, int Depth)>();
        queue.Enqueue((panel, "panel", -1, 0));
        while (queue.Count > 0 && nodes.Count < maxNodes)
        {
            var item = queue.Dequeue();
            if (!IsUserPointer(item.Address) || indices.ContainsKey(item.Address.ToInt64())) continue;
            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(item.Address);
                var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                var index = nodes.Count;
                nodes.Add((item.Address, item.Path, item.Parent, item.Depth, children.Length, ui.UnscaledSize.X, ui.UnscaledSize.Y));
                indices[item.Address.ToInt64()] = index;
                if (item.Depth >= maxDepth) continue;
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i])) queue.Enqueue((children[i], $"{item.Path}/{i}", index, item.Depth + 1));
            }
            catch { }
        }

        // Skt's confirmed signature: multiple large, square, slot-bearing grid siblings.
        var candidates = nodes.Select((node, index) => (node, index))
            .Where(x => x.node.Depth > 0 && x.node.ChildCount >= 16 &&
                        x.node.Width >= 700 && x.node.Height >= 700 &&
                        Math.Abs(x.node.Width - x.node.Height) <= 8).ToArray();
        var groups = candidates.GroupBy(x => x.node.Parent)
            .Where(g => g.Key >= 0 && g.Count() >= 2).ToArray();
        if (groups.Length == 0) return [];

        var selected = groups.SelectMany(g => g).OrderBy(x => x.node.Path, StringComparer.Ordinal).ToArray();
        var result = new List<ModFinderStashPanel>();
        var cache = new Dictionary<long, IntPtr>();
        for (var i = 0; i < selected.Length; i++)
        {
            var candidate = selected[i];
            var entities = CollectDescendantItemEntities(candidate.index, nodes, cache);
            var fingerprint = $"path:{candidate.node.Path}|size:{candidate.node.Width:0}x{candidate.node.Height:0}|slots:{candidate.node.ChildCount}";
            result.Add(new ModFinderStashPanel
            {
                Key = $"{tabKey}/{fingerprint}", DisplayName = $"Panel {i + 1}",
                StructuralPath = candidate.node.Path, Width = candidate.node.Width,
                Height = candidate.node.Height, SlotCount = candidate.node.ChildCount,
                ItemCount = entities.Count
            });
        }
        return result;
    }

    private HashSet<long> CollectDescendantItemEntities(
        int rootIndex,
        List<(IntPtr Address, string Path, int Parent, int Depth, int ChildCount, float Width, float Height)> nodes,
        Dictionary<long, IntPtr> cache)
    {
        var childrenByParent = new Dictionary<int, List<int>>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var parent = nodes[i].Parent;
            if (parent < 0) continue;
            if (!childrenByParent.TryGetValue(parent, out var children))
                childrenByParent[parent] = children = [];
            children.Add(i);
        }
        var result = new HashSet<long>();
        var queue = new Queue<int>();
        var visited = new HashSet<int>();
        queue.Enqueue(rootIndex);
        while (queue.Count > 0)
        {
            var index = queue.Dequeue();
            if (!visited.Add(index)) continue;
            var address = nodes[index].Address;
            if (!cache.TryGetValue(address.ToInt64(), out var entity))
                cache[address.ToInt64()] = entity = FindItemAddress(address);
            if (IsUserPointer(entity)) result.Add(entity.ToInt64());
            if (childrenByParent.TryGetValue(index, out var children))
                foreach (var child in children) queue.Enqueue(child);
        }
        return result;
    }
}
