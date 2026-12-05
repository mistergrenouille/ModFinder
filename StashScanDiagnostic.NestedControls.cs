namespace ModFinder;

using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;

/// <summary>
/// Generic read-only inventory of nested controls beneath every stash catalogue
/// panel and its catalogue button. It deliberately does not assume a tab family,
/// a fixed number of selectors, or that every button represents an inventory.
/// </summary>
internal sealed partial class StashScanDiagnostic
{
    private sealed record NestedUiNode(IntPtr Address, string Path, int Depth,
        int ChildCount, bool Visible, float Width, float Height, IntPtr Vtable, uint Flags,
        string StringId, string Label);

    private void AppendNestedTabControlProbe(
        StdVector entries, int countEntries, int selectedIndex, List<string> output)
    {
        const int stride = 0x90;
        output.Add("");
        output.Add("=== GENERIC NESTED STASH-TAB CONTROL PROBE ===");
        output.Add("Panels and catalogue buttons are walked independently. No fixed button count or stash-family assumption is used.");
        output.Add("Branch nodes are reported with child signatures; repeated sibling shapes are selector/view candidates, not proof of inventory selectors.");
        output.Add("Upgrade/action buttons may appear in the same tree and are intentionally not classified from their label alone.");

        for (var tabIndex = 0; tabIndex < countEntries; tabIndex++)
        {
            var entry = entries.First + tabIndex * stride;
            TryReadMemory(entry, out StdWString nameHeader);
            var name = ReadStdWString(nameHeader).Trim();
            TryReadMemory(entry + 0x80, out IntPtr panel);
            TryReadMemory(entry + 0x88, out IntPtr button);

            output.Add("");
            output.Add($"Tab[{tabIndex}] selected={tabIndex == selectedIndex} name=[{name}]");
            AppendNestedUiTree(panel, "panel", output);
            AppendNestedUiTree(button, "catalogue-button", output);
        }
    }

    private void AppendNestedUiTree(IntPtr root, string rootLabel, List<string> output)
    {
        if (!IsUserPointer(root))
        {
            output.Add($"  {rootLabel}: invalid");
            return;
        }

        const int maxNodes = 2200;
        const int maxDepth = 28;
        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var visited = new HashSet<long>();
        var branches = new List<NestedUiNode>();
        queue.Enqueue((root, rootLabel, 0));

        while (queue.Count > 0 && visited.Count < maxNodes)
        {
            var (address, path, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;

            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(address);
                var children = ReadVector<IntPtr>(ui.ChildrensPtr);
                var childCount = children.Length;
                if (childCount >= 2)
                {
                    var stringId = ReadStdWString(ui.StringIdPtr).Trim();
                    var label = TryReadMemory(address + 0x390, out StdWString labelHeader)
                        ? ReadStdWString(labelHeader).Trim()
                        : string.Empty;
                    branches.Add(new NestedUiNode(address, path, depth, childCount,
                        IsElementVisible(address), ui.UnscaledSize.X, ui.UnscaledSize.Y, ui.Vtable, ui.Flags,
                        ClipDiagnosticText(stringId, 72), ClipDiagnosticText(label, 48)));
                }

                if (depth >= maxDepth)
                    continue;
                for (var i = 0; i < children.Length; i++)
                    if (IsUserPointer(children[i]))
                        queue.Enqueue((children[i], $"{path}/{i}", depth + 1));
            }
            catch { }
        }

        output.Add($"  {rootLabel}: nodes={visited.Count}, branchingNodes={branches.Count}, truncated={(queue.Count > 0)}");
        if (branches.Count == 0)
            return;

        // Prefer nodes that look like containers of several peer controls/views.
        // Keep the full set of branch-node paths available, but cap output per root.
        var ordered = branches
            .OrderByDescending(x => x.ChildCount)
            .ThenBy(x => x.Depth)
            .Take(24)
            .ToList();

        foreach (var branch in ordered)
        {
            var childDescriptions = new List<string>();
            try
            {
                var data = ReadMemory<UiElementBaseOffset>(branch.Address);
                var children = ReadVector<IntPtr>(data.ChildrensPtr);
                foreach (var child in children.Take(16))
                {
                    if (!IsUserPointer(child))
                    {
                        childDescriptions.Add("null");
                        continue;
                    }

                    try
                    {
                        var childData = ReadMemory<UiElementBaseOffset>(child);
                        var childCount = ReadVector<IntPtr>(childData.ChildrensPtr).Length;
                        var childId = ClipDiagnosticText(ReadStdWString(childData.StringIdPtr).Trim(), 44);
                        var childLabel = TryReadMemory(child + 0x390, out StdWString textHeader)
                            ? ClipDiagnosticText(ReadStdWString(textHeader).Trim(), 32)
                            : string.Empty;
                        childDescriptions.Add(
                            $"0x{child.ToInt64():X}[{(IsElementVisible(child) ? "V" : "H")};" +
                            $"{childData.UnscaledSize.X:0.#}x{childData.UnscaledSize.Y:0.#};kids={childCount};" +
                            $"vt=0x{childData.Vtable.ToInt64():X};flags=0x{childData.Flags:X8};" +
                            $"id={childId};text={childLabel}]");
                    }
                    catch { childDescriptions.Add($"0x{child.ToInt64():X}[read-error]"); }
                }
            }
            catch { }

            output.Add($"    branch path={branch.Path} ptr=0x{branch.Address.ToInt64():X} depth={branch.Depth} " +
                $"children={branch.ChildCount} visible={branch.Visible} size={branch.Width:0.#}x{branch.Height:0.#} " +
                $"vtable=0x{branch.Vtable.ToInt64():X} flags=0x{branch.Flags:X8} " +
                $"id=[{branch.StringId}] text=[{branch.Label}]");
            output.Add("      children: " + string.Join(" | ", childDescriptions));
        }

        if (branches.Count > ordered.Count)
            output.Add($"    ... {branches.Count - ordered.Count} additional branching nodes omitted for this root.");
    }

    private static string ClipDiagnosticText(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        value = value.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        return value.Length <= maxLength ? value : value[..maxLength] + "...";
    }
}
