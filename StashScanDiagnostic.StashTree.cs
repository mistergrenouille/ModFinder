namespace ModFinder;

using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;

/// <summary>Discovers nested stash panels across the complete catalogue in one pass.</summary>
internal sealed partial class StashScanDiagnostic
{
    public List<ModFinderStashTab> DiscoverStashTree(IntPtr leftPanel, bool forceDeepDiscovery = false)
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
                !TryReadMemory(entry + 0x80, out IntPtr cataloguePanel) || !IsUserPointer(cataloguePanel)) continue;
            var name = ReadStdWString(header).Trim();
            if (name.Length > 80 || name.Any(char.IsControl)) name = string.Empty;
            var key = $"index:{i}";
            var displayName = string.IsNullOrWhiteSpace(name) ? $"Tab {i + 1}" : name;

            // Identify the internal type before deciding whether expensive recursive
            // panel discovery is needed. Never infer type from the editable tab name.
            var detectedType = "Unknown";
            var identification = "Unidentified; custom display name ignored";
            if (IsUserPointer(cataloguePanel))
            {
                try
                {
                    detectedType = DetectTabType(cataloguePanel);
                    if (!string.IsNullOrWhiteSpace(detectedType) &&
                        !detectedType.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                        identification = "UI StringId/structure hint; native tab type ID not yet verified";
                    else
                        detectedType = "Unknown";
                }
                catch { detectedType = "Unknown"; }
            }

            // The Uniques collection is a specialised browser, not a normal stash.
            var isUniquesCollection =
                detectedType.Equals("Uniques", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Unq", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Uniques", StringComparison.OrdinalIgnoreCase);

            // Metadata discovery above still registers every tab. Deep traversal is
            // skipped for catalogue-only types unless a diagnostic explicitly opts in.
            var discoveryPolicy = StashDiscoveryPolicy.GetPolicy(detectedType);
            List<ModFinderStashPanel> discoveredPanels = [];
            if (!isUniquesCollection &&
                (forceDeepDiscovery || discoveryPolicy == StashDiscoveryDepth.Full))
            {
                // Discover panels from the same tab-content tree that the search scanner
                // reads. The catalogue entry's panel pointer is a separate UI representation
                // and its descendants do not reliably correspond to the visible inventory
                // slots (notably for multi-panel tabs such as Maps).
                var contentPanel = TryGetTabContentRoot(leftPanel, i);
                var contentPanels = IsUserPointer(contentPanel)
                    ? DiscoverChildPanels(contentPanel, key)
                    : [];
                // The catalogue entry and tab-content slot are distinct UI
                // representations. Some stash families expose their nested views
                // only in the catalogue branch, while others expose them only in
                // the content tree. Probe both without opening the individual tab
                // and prefer the tree that actually contains the richer panel set.
                // StructuralPath is later resolved against the tab-content tree by
                // DiscoverTabContentItemEntities. Never substitute paths discovered
                // from the catalogue-entry tree: that is a separate UI representation
                // with a different child-index hierarchy. Doing so can leave a valid
                // selected panel path (for example panel/1/0) resolving to zero roots.
                // Keep the content-tree discovery authoritative even when the
                // catalogue branch happens to expose more candidate containers.
                discoveredPanels = contentPanels;
            }

            var catalog = StashTabCatalog.ResolveType(detectedType);
            result.Add(new ModFinderStashTab
            {
                Key = key, Index = i,
                Name = displayName,
                Type = detectedType,
                TypeIdentification = identification,
                ExpectedPanelCount = catalog?.ExpectedTopLevelPanels ?? -1,
                CatalogNotes = catalog?.Notes ?? string.Empty,
                InventoryId = -1,
                Panels = discoveredPanels
            });
        }
        return result;
    }

    private IntPtr TryGetTabContentRoot(IntPtr leftPanel, int tabIndex)
    {
        var container = FindTabContentContainer(leftPanel, out var childCount);
        if (!IsUserPointer(container) || tabIndex < 0 || tabIndex >= childCount)
            return IntPtr.Zero;
        try
        {
            var children = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(container).ChildrensPtr);
            return tabIndex < children.Length && IsUserPointer(children[tabIndex])
                ? children[tabIndex] : IntPtr.Zero;
        }
        catch { return IntPtr.Zero; }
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

        // Nested stash panels are sibling views beneath a shared selector/container.
        // Their visual dimensions are not consistent across stash families, so do
        // not require square 936x936 grids. Instead look for repeated, substantial
        // child containers with compatible aspect ratios and slot-like child trees.
        // A single large inventory view is intentionally left as the main tab.
        var candidates = nodes.Select((node, index) => (node, index))
            .Where(x => x.node.Depth > 0 &&
                        // Panel families differ substantially in their wrapper
                        // structure and number of direct children. Requiring six
                        // children excluded valid Fragment/Breach panels. Keep a
                        // meaningful size floor, then rely on repeated structural
                        // grouping (rather than child count) to reject ordinary slots.
                        x.node.ChildCount >= 2 &&
                        float.IsFinite(x.node.Width) && float.IsFinite(x.node.Height) &&
                        x.node.Width >= 120 && x.node.Height >= 80 &&
                        x.node.Width * x.node.Height >= 16000)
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

        // Some stash families place panel roots in separate wrapper branches.
        // Discover these independently of sibling groups and merge the results:
        // a tab can contain more than one panel collection with different wrappers.
        // The previous exact-size fingerprint and >=4-member requirement dropped
        // legitimate smaller collections and panels whose dimensions/slot counts vary.
        var branchGroups = new Dictionary<string, List<( (IntPtr Address, string Path, int Parent, int Depth, int ChildCount, float Width, float Height, long Vtable) node, int index)>>();
        foreach (var candidate in candidates)
        {
            var segments = candidate.node.Path.Split('/');
            for (var varying = 1; varying < segments.Length; varying++)
            {
                var template = (string[])segments.Clone();
                template[varying] = "{*}";
                var key = string.Join("/", template) +
                          $"|depth:{candidate.node.Depth}|class:{candidate.node.Vtable:X}";
                if (!branchGroups.TryGetValue(key, out var members))
                    branchGroups[key] = members = [];
                members.Add(candidate);
            }
        }

        foreach (var members in branchGroups.Values)
        {
            var unique = members
                .GroupBy(x => x.node.Path, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToArray();
            if (unique.Length < 2) continue;

            // Split candidates into compatible inventory-view clusters. This keeps
            // similarly-shaped but unrelated nodes from being merged while allowing
            // small differences in slot count and dimensions across panel instances.
            var remaining = unique.OrderBy(x => x.node.Path, StringComparer.Ordinal).ToList();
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
                    var selectedPaths = compatible.Select(x => x.node.Path).ToHashSet(StringComparer.Ordinal);
                    remaining.RemoveAll(x => selectedPaths.Contains(x.node.Path));
                }
                else
                {
                    remaining.RemoveAt(0);
                }
            }
        }

        // Prefer the strongest repeated collection instead of unioning every
        // overlapping path-template hypothesis. Unioning sibling and branch
        // hypotheses inflated Maps from its 16 real panel branches to 31
        // candidates because wrappers at several depths described the same
        // collection with different structural paths.
        if (groups.Count > 0)
        {
            var strongest = groups
                .Select(g => g.DistinctBy(x => x.node.Address.ToInt64()).ToList())
                .OrderByDescending(g => g.Count)
                .ThenByDescending(g => g.Sum(x => x.node.ChildCount))
                .First();
            groups = [strongest];
        }

        // Some premium tabs expose one inventory grid rather than a repeated
        // panel collection. Fragments is a confirmed example: its 936x936
        // grid has 22 direct children and seven item entities. Keep this
        // narrowly structural fallback; do not promote ordinary small controls.
        if (groups.Count == 0)
        {
            var singleGrids = candidates
                .Where(x => x.node.ChildCount >= 16 &&
                            x.node.Width >= 700 && x.node.Height >= 700 &&
                            Math.Abs(x.node.Width - x.node.Height) <= 8)
                .OrderByDescending(x => x.node.Width * x.node.Height)
                .ToList();
            if (singleGrids.Count > 0)
            {
                var largestArea = singleGrids[0].node.Width * singleGrids[0].node.Height;
                var primary = singleGrids
                    .Where(x => Math.Abs(x.node.Width * x.node.Height - largestArea) <= largestArea * 0.02f)
                    .ToList();
                groups.Add(primary);
            }
        }

        if (groups.Count == 0) return [];
        var selected = groups[0]
            .DistinctBy(x => x.node.Address.ToInt64())
            .OrderBy(x => x.node.Path, StringComparer.Ordinal)
            .ToArray();
        var result = new List<ModFinderStashPanel>();
        var cache = new Dictionary<long, IntPtr>();
        var entitySets = selected.ToDictionary(
            x => x.node.Address.ToInt64(),
            x => CollectDescendantItemEntities(x.index, nodes, cache));
        // Collapse duplicate representations of the same inventory. Exact matches
        // retain the deeper view. Some nested UI copies omit a small number of slots,
        // so also suppress a descendant when its non-empty entity set is a strict
        // subset of its ancestor's set and both candidates have effectively identical
        // grid dimensions. This is deliberately ancestor-only: sibling panels (such
        // as the 16 real Maps panels) are never compared or merged.
        selected = selected.Where(candidate =>
        {
            var address = candidate.node.Address.ToInt64();
            var ownItems = entitySets[address];
            if (ownItems.Count == 0) return true;
            return !selected.Any(other =>
            {
                if (other.node.Address == candidate.node.Address ||
                    !other.node.Path.StartsWith(candidate.node.Path + "/", StringComparison.Ordinal))
                    return false;

                var otherItems = entitySets[other.node.Address.ToInt64()];
                if (otherItems.Count == 0) return false;

                // Existing exact-set rule: prefer the deeper, more specific view.
                if (otherItems.SetEquals(ownItems)) return true;

                // Strict-subset rule: only apply to same-sized grid candidates,
                // where the descendant is a near-complete duplicate of the ancestor.
                var sameGridSize =
                    Math.Abs(candidate.node.Width - other.node.Width) <= 8 &&
                    Math.Abs(candidate.node.Height - other.node.Height) <= 8;
                return sameGridSize &&
                       ownItems.Count < otherItems.Count &&
                       ownItems.IsSubsetOf(otherItems) &&
                       ownItems.Count >= Math.Ceiling(otherItems.Count * 0.90);
            });
        }).ToArray();

        for (var i = 0; i < selected.Length; i++)
        {
            var candidate = selected[i];
            var entities = entitySets[candidate.node.Address.ToInt64()];
            // Paths and UI class fingerprints survive item-count and viewport-size changes.
            // Runtime addresses are deliberately excluded from persisted identity.
            var fingerprint = $"view:{candidate.node.Path}|class:{candidate.node.Vtable:X}";
            result.Add(new ModFinderStashPanel
            {
                Key = $"{tabKey}/{fingerprint}", DisplayName = $"Panel {i + 1}",
                StructuralPath = candidate.node.Path, Width = candidate.node.Width,
                Height = candidate.node.Height, SlotCount = candidate.node.ChildCount,
                // A zero here means no item-view entities were instantiated
                // beneath this panel in the current UI snapshot. It is not proof
                // that the server-side inventory is empty (inactive pages are lazy).
                ItemCount = entities.Count > 0 ? entities.Count : -1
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
