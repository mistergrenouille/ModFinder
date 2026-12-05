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
        var nodes = new List<(IntPtr Address, string Path, int Parent, int Depth, int ChildCount, float Width, float Height, long Vtable)>();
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
                nodes.Add((item.Address, item.Path, item.Parent, item.Depth, children.Length, ui.UnscaledSize.X, ui.UnscaledSize.Y, ui.Vtable.ToInt64()));
                indices[item.Address.ToInt64()] = index;
                if (item.Depth >= maxDepth) continue;
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i])) queue.Enqueue((children[i], $"{item.Path}/{i}", index, item.Depth + 1));
            }
            catch { }
        }

        // Some stash tabs expose two parallel child collections beneath the
        // same structural owner: one collection contains selector controls and
        // the other contains the corresponding page/view roots. The controls
        // and views are not themselves siblings, so discovering only repeated
        // large grids misses this layout (e.g. the 16-page map tab).
        //
        // Build homogeneous direct-child groups, then pair groups whose owners
        // are siblings and whose cardinalities match. The smaller repeated
        // controls are the selectors; the larger repeated roots are their views.
        // This is relationship-based and does not depend on a stash family,
        // fixed panel count, absolute vtable, or fixed dimensions.
        var directChildGroups = nodes.Select((node, index) => (node, index))
            .Where(x => x.node.Parent >= 0)
            .GroupBy(x => x.node.Parent)
            .Select(parentGroup =>
            {
                var members = parentGroup.OrderBy(x => x.index).ToArray();
                if (members.Length < 2) return null;
                var first = members[0].node;
                var homogeneous = members.All(x =>
                    x.node.Vtable == first.Vtable &&
                    x.node.ChildCount == first.ChildCount &&
                    float.IsFinite(x.node.Width) && float.IsFinite(x.node.Height) &&
                    Math.Abs(x.node.Width - first.Width) <= Math.Max(8f, first.Width * 0.12f) &&
                    Math.Abs(x.node.Height - first.Height) <= Math.Max(8f, first.Height * 0.12f));
                if (!homogeneous || members.Length != nodes[parentGroup.Key].ChildCount)
                    return null;
                return new
                {
                    Parent = parentGroup.Key,
                    Owner = nodes[parentGroup.Key].Parent,
                    Members = members,
                    Vtable = first.Vtable,
                    ChildCount = first.ChildCount,
                    Width = first.Width,
                    Height = first.Height,
                    Area = first.Width * first.Height
                };
            })
            .Where(group => group != null)
            .ToArray();

        foreach (var ownerGroup in directChildGroups.GroupBy(group => group!.Owner))
        {
            var peers = ownerGroup.Where(group => group != null).ToArray();
            if (peers.Length < 2) continue;
            foreach (var selectorGroup in peers)
            {
                if (selectorGroup!.ChildCount is < 1 or > 8 ||
                    selectorGroup.Width <= 0 || selectorGroup.Height <= 0)
                    continue;
                foreach (var viewGroup in peers)
                {
                    if (ReferenceEquals(selectorGroup, viewGroup) ||
                        selectorGroup.Members.Length != viewGroup!.Members.Length ||
                        selectorGroup.Area * 2.5f >= viewGroup.Area ||
                        viewGroup.ChildCount < 1)
                        continue;

                    // Selector controls are compact interactive elements with
                    // a child subtree; their paired views are substantially
                    // larger page roots. Keep the ratio relative, not absolute.
                    if (selectorGroup.Members.Any(x => x.node.ChildCount == 0) ||
                        viewGroup.Members.Any(x => x.node.Width < selectorGroup.Width * 2f ||
                                                   x.node.Height < selectorGroup.Height * 2f))
                        continue;

                    var pairedPanels = new List<ModFinderStashPanel>(selectorGroup.Members.Length);
                    for (var i = 0; i < selectorGroup.Members.Length; i++)
                    {
                        var selector = selectorGroup.Members[i];
                        var view = viewGroup.Members[i];
                        var itemEntities = CollectDescendantItemEntities(view.index, nodes, new Dictionary<long, IntPtr>());
                        pairedPanels.Add(new ModFinderStashPanel
                        {
                            Key = $"{tabKey}/view:{selector.node.Path}|class:{selector.node.Vtable:X}",
                            DisplayName = $"Panel {i + 1}",
                            StructuralPath = selector.node.Path,
                            Width = selector.node.Width,
                            Height = selector.node.Height,
                            SlotCount = selector.node.ChildCount,
                            ItemCount = itemEntities.Count
                        });
                    }

                    return pairedPanels;
                }
            }
        }

        // Nested stash panels are sibling views beneath a shared selector/container.
        // Their visual dimensions are not consistent across stash families, so do
        // not require square 936x936 grids. Instead look for repeated, substantial
        // child containers with compatible aspect ratios and slot-like child trees.
        // A single large inventory view is intentionally left as the main tab.
        var candidates = nodes.Select((node, index) => (node, index))
            .Where(x => x.node.Depth > 0 &&
                        x.node.ChildCount >= 8 &&
                        float.IsFinite(x.node.Width) && float.IsFinite(x.node.Height) &&
                        x.node.Width >= 160 && x.node.Height >= 100 &&
                        x.node.Width * x.node.Height >= 40000)
            .ToArray();

        var groups = new List<List<( (IntPtr Address, string Path, int Parent, int Depth, int ChildCount, float Width, float Height, long Vtable) node, int index)>>();
        foreach (var parentGroup in candidates.GroupBy(x => x.node.Parent).Where(g => g.Key >= 0))
        {
            var remaining = parentGroup.OrderBy(x => x.node.Path, StringComparer.Ordinal).ToList();
            while (remaining.Count > 1)
            {
                var seed = remaining[0];
                var seedAspect = seed.node.Width / seed.node.Height;
                var compatible = remaining.Where(candidate =>
                {
                    var aspect = candidate.node.Width / candidate.node.Height;
                    var aspectCompatible = Math.Abs(aspect - seedAspect) <= Math.Max(0.12f, seedAspect * 0.18f);
                    var countRatio = (float)Math.Max(candidate.node.ChildCount, seed.node.ChildCount) /
                                     Math.Max(1, Math.Min(candidate.node.ChildCount, seed.node.ChildCount));
                    return aspectCompatible && countRatio <= 4.5f;
                }).ToList();

                if (compatible.Count >= 2)
                {
                    groups.Add(compatible);
                    var selectedAddresses = compatible.Select(x => x.node.Address.ToInt64()).ToHashSet();
                    remaining.RemoveAll(x => selectedAddresses.Contains(x.node.Address.ToInt64()));
                }
                else
                {
                    remaining.RemoveAt(0);
                }
            }
        }

        if (groups.Count == 0)
        {
            // Some tabs expose one shared inventory view and a set of selector
            // controls. Those controls are not necessarily siblings: the Relic
            // tab, for example, places eight controls under one branch and the
            // ninth under a separate branch. Group across the complete tab tree
            // by the control's structural fingerprint instead of immediate parent.
            var selectorGroups = nodes.Select((node, index) => (node, index))
                .Where(x => x.node.Depth > 0 &&
                            x.node.ChildCount is >= 1 and <= 3 &&
                            float.IsFinite(x.node.Width) && float.IsFinite(x.node.Height) &&
                            x.node.Width is >= 48 and <= 120 &&
                            x.node.Height is >= 48 and <= 120)
                .GroupBy(x => (
                    x.node.Vtable,
                    x.node.ChildCount,
                    WidthBand: (int)Math.Round(x.node.Width / 4f),
                    HeightBand: (int)Math.Round(x.node.Height / 4f)))
                .Where(group => group.Count() >= 2)
                .Select(group => group.OrderBy(x => x.node.Path, StringComparer.Ordinal).ToArray())
                .OrderByDescending(group => group.Length)
                .ThenBy(group => group[0].node.Vtable)
                .ToArray();

            // A repeated class/shape is only a candidate, not proof by itself.
            // Accept the strongest group only when it is unambiguous in this tab
            // tree; ties are safer to leave undiscovered than to map incorrectly.
            var best = selectorGroups.FirstOrDefault();
            var hasTie = best != null && selectorGroups.Length > 1 &&
                         selectorGroups[1].Length == best.Length;
            if (best is { Length: >= 2 } && !hasTie)
            {
                var selectorPanels = new List<ModFinderStashPanel>(best.Length);
                for (var i = 0; i < best.Length; i++)
                {
                    var selector = best[i];
                    selectorPanels.Add(new ModFinderStashPanel
                    {
                        Key = $"{tabKey}/view:{selector.node.Path}|class:{selector.node.Vtable:X}",
                        DisplayName = $"Panel {i + 1}",
                        StructuralPath = selector.node.Path,
                        Width = selector.node.Width,
                        Height = selector.node.Height,
                        SlotCount = selector.node.ChildCount,
                        // The button subtree is not the inventory. Its item count
                        // is unknown here; the shared grid is correlated separately.
                        ItemCount = -1
                    });
                }

                return selectorPanels;
            }
        }

        if (groups.Count == 0) return [];
        var selected = groups.SelectMany(g => g)
            .DistinctBy(x => x.node.Address.ToInt64())
            .OrderBy(x => x.node.Path, StringComparer.Ordinal)
            .ToArray();
        var result = new List<ModFinderStashPanel>();
        var cache = new Dictionary<long, IntPtr>();
        for (var i = 0; i < selected.Length; i++)
        {
            var candidate = selected[i];
            var entities = CollectDescendantItemEntities(candidate.index, nodes, cache);
            // Paths and UI class fingerprints survive item-count and viewport-size changes.
            // Runtime addresses are deliberately excluded from persisted identity.
            var fingerprint = $"view:{candidate.node.Path}|class:{candidate.node.Vtable:X}";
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
        List<(IntPtr Address, string Path, int Parent, int Depth, int ChildCount, float Width, float Height, long Vtable)> nodes,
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
