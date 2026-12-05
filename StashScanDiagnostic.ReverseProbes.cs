namespace ModFinder;

using GameOffsets.Natives;
using GameOffsets.Objects.UiElement;

/// <summary>
/// Additional read-only probes for stash tab correlation. These deliberately
/// test independent reference paths in one capture:
/// 1) exact pointer references from the global UI graph to server inventories,
///    inventory cells, and item entities;
/// 2) InventoryStruct / InventoryItem cell layout snapshots;
/// 3) panel/button-local reference hits;
/// 4) broader StashTabRecord field-layout candidates.
/// No memory writes, tab clicks, or guessed tab-index mappings are performed.
/// </summary>
internal sealed partial class StashScanDiagnostic
{
    private sealed record ReverseInventory(int Id, IntPtr Address, int Columns, int Rows,
        IntPtr ItemFirst, IntPtr ItemLast, List<(IntPtr Cell, IntPtr Entity, int X, int Y)> Items);

    private void AppendReverseReferenceProbes(IntPtr leftPanel, IntPtr areaInstance, List<string> output)
    {
        output.Add("");
        output.Add("=== BUNDLED REVERSE-REFERENCE PROBES ===");
        output.Add("All matches below are exact pointer equality against live PlayerInventories targets; pointer-shaped values alone are not treated as matches.");

        var inventories = ReadReverseInventories(areaInstance, output);
        if (inventories.Count == 0)
        {
            output.Add("Reverse probes skipped: no validated server inventories.");
            return;
        }

        DumpInventoryAndCellLayouts(inventories, output);

        var targets = new Dictionary<long, string>();
        foreach (var inv in inventories)
        {
            targets[inv.Address.ToInt64()] = $"inventory:id={inv.Id}";
            foreach (var item in inv.Items)
            {
                if (item.Cell != IntPtr.Zero)
                    targets.TryAdd(item.Cell.ToInt64(), $"cell:id={inv.Id}");
                if (item.Entity != IntPtr.Zero)
                    targets.TryAdd(item.Entity.ToInt64(), $"entity:id={inv.Id}");
            }
        }
        output.Add($"Exact targets indexed: {targets.Count} (inventory structs + item cells + item entities).");

        var globalHits = ScanUiGraphForTargets(leftPanel, targets, 9000, 24);
        output.Add($"Global UI graph reverse scan: nodes={globalHits.Nodes}; qwords tested={globalHits.Qwords}; exact target hits={globalHits.Hits.Count}.");
        foreach (var hit in globalHits.Hits.OrderByDescending(x => x.Value.Count).Take(100))
        {
            var samples = string.Join(", ", hit.Value.Take(5).Select(x => $"{x.Path}@+0x{x.Offset:X}"));
            output.Add($"  {targets[hit.Key]} 0x{hit.Key:X}: refs={hit.Value.Count}; {samples}");
        }

        AppendPanelAndButtonReferenceProbe(leftPanel, targets, output);
        AppendTabRecordLayoutProbe(areaInstance, output);
        output.Add("Probe interpretation: a global reference hit is a lead, not a tab mapping. A mapping is considered confirmed only when its ownership path uniquely links one catalogue entry to one inventory ID.");
    }

    private List<ReverseInventory> ReadReverseInventories(IntPtr areaInstance, List<string> output)
    {
        var result = new List<ReverseInventory>();
        if (!IsUserPointer(areaInstance) ||
            !TryReadMemory(areaInstance + 0x5B8, out IntPtr outer) || !IsUserPointer(outer) ||
            !TryReadMemory(outer + 0x48, out StdVector players))
        {
            output.Add("Reverse inventory source: AreaInstance/outer ServerData chain unavailable.");
            return result;
        }

        long pFirst = players.First.ToInt64(), pLast = players.Last.ToInt64(), pEnd = players.End.ToInt64();
        long pCount = pLast >= pFirst && (pLast - pFirst) % IntPtr.Size == 0 ? (pLast - pFirst) / IntPtr.Size : -1;
        if (!IsUserPointer(players.First) || pEnd < pLast || pCount < 1 || pCount > 64 ||
            !TryReadMemory(players.First, out IntPtr holder) || !IsUserPointer(holder) ||
            !TryReadMemory(holder + 0x320, out StdVector vector))
        {
            output.Add("Reverse inventory source: PlayerServerData/PlayerInventories chain failed validation.");
            return result;
        }

        long first = vector.First.ToInt64(), last = vector.Last.ToInt64(), end = vector.End.ToInt64();
        long count = last >= first && (last - first) % 0x18 == 0 ? (last - first) / 0x18 : -1;
        if (!IsUserPointer(vector.First) || end < last || count < 1 || count > 256)
        {
            output.Add("Reverse inventory source: PlayerInventories vector failed validation.");
            return result;
        }

        for (var i = 0; i < count; i++)
        {
            var entry = new IntPtr(first + i * 0x18);
            if (!TryReadMemory(entry, out int id) ||
                !TryReadMemory(entry + 0x08, out IntPtr inv) || !IsUserPointer(inv) ||
                !TryReadMemory(inv + 0x150, out int cols) ||
                !TryReadMemory(inv + 0x154, out int rows) ||
                cols is < 1 or > 64 || rows is < 1 or > 64 ||
                !TryReadMemory(inv + 0x170, out IntPtr itemFirst) ||
                !TryReadMemory(inv + 0x178, out IntPtr itemLast))
                continue;

            long bytes = itemLast.ToInt64() - itemFirst.ToInt64();
            if (itemFirst == IntPtr.Zero && itemLast == IntPtr.Zero)
                bytes = 0;
            if (bytes < 0 || bytes % IntPtr.Size != 0 || bytes / IntPtr.Size > 1024 ||
                (bytes > 0 && !IsUserPointer(itemFirst)))
                continue;

            var items = new List<(IntPtr Cell, IntPtr Entity, int X, int Y)>();
            var cellCount = (int)(bytes / IntPtr.Size);
            for (var c = 0; c < cellCount; c++)
            {
                var cellSlot = new IntPtr(itemFirst.ToInt64() + c * IntPtr.Size);
                if (!TryReadMemory(cellSlot, out IntPtr cell) || !IsUserPointer(cell))
                    continue;
                TryReadMemory(cell, out IntPtr entity);
                TryReadMemory(cell + 0x08, out int x);
                TryReadMemory(cell + 0x0C, out int y);
                items.Add((cell, IsUserPointer(entity) ? entity : IntPtr.Zero, x, y));
            }
            result.Add(new ReverseInventory(id, inv, cols, rows, itemFirst, itemLast, items));
        }

        output.Add($"Reverse inventory snapshot: {result.Count} validated inventory structures.");
        return result;
    }

    private void DumpInventoryAndCellLayouts(List<ReverseInventory> inventories, List<string> output)
    {
        output.Add("");
        output.Add("--- InventoryStruct and InventoryItem layout snapshots ---");
        var selected = inventories
            .Where(x => x.Id is 145 or 147 or 148 or 149 || (x.Id >= 100 && x.Items.Count > 0))
            .OrderBy(x => x.Id)
            .Take(16)
            .ToList();

        foreach (var inv in selected)
        {
            output.Add($"Inventory id={inv.Id} ptr=0x{inv.Address.ToInt64():X} grid={inv.Columns}x{inv.Rows} cells={inv.Items.Count} itemVector=[0x{inv.ItemFirst.ToInt64():X},0x{inv.ItemLast.ToInt64():X}]");
            var fields = new List<string>();
            for (var offset = 0x100; offset <= 0x1B0; offset += 8)
            {
                if (TryReadMemory(inv.Address + offset, out IntPtr ptr) && IsUserPointer(ptr))
                    fields.Add($"+0x{offset:X}=ptr:0x{ptr.ToInt64():X}");
                else if (TryReadMemory(inv.Address + offset, out long value) && value != 0)
                    fields.Add($"+0x{offset:X}=0x{unchecked((ulong)value):X}");
            }
            output.Add("  nonzero qwords: " + (fields.Count == 0 ? "(none)" : string.Join(" | ", fields.Take(24))));

            foreach (var item in inv.Items.Where(x => x.Entity != IntPtr.Zero).Take(2))
            {
                output.Add($"  cell=0x{item.Cell.ToInt64():X} entity=0x{item.Entity.ToInt64():X} grid=({item.X},{item.Y})");
                var cellFields = new List<string>();
                for (var offset = 0; offset <= 0x40; offset += 8)
                {
                    if (TryReadMemory(item.Cell + offset, out IntPtr ptr) && IsUserPointer(ptr))
                        cellFields.Add($"+0x{offset:X}=ptr:0x{ptr.ToInt64():X}");
                    else if (TryReadMemory(item.Cell + offset, out long value) && value != 0)
                        cellFields.Add($"+0x{offset:X}=0x{unchecked((ulong)value):X}");
                }
                output.Add("    cell qwords: " + (cellFields.Count == 0 ? "(none)" : string.Join(" | ", cellFields)));
                var entityFields = new List<string>();
                for (var offset = 0; offset <= 0x80; offset += 8)
                {
                    if (TryReadMemory(item.Entity + offset, out IntPtr ptr) && IsUserPointer(ptr))
                        entityFields.Add($"+0x{offset:X}=ptr:0x{ptr.ToInt64():X}");
                }
                output.Add("    entity pointer fields: " + (entityFields.Count == 0 ? "(none)" : string.Join(" | ", entityFields.Take(20))));
            }
        }
    }

    private sealed record UiReferenceHit(string Path, int Offset);
    private sealed record UiReferenceScan(int Nodes, long Qwords, Dictionary<long, List<UiReferenceHit>> Hits);

    private UiReferenceScan ScanUiGraphForTargets(IntPtr root, Dictionary<long, string> targets, int maxNodes, int maxDepth)
    {
        var hits = new Dictionary<long, List<UiReferenceHit>>();
        if (!IsUserPointer(root))
            return new UiReferenceScan(0, 0, hits);

        var queue = new Queue<(IntPtr Address, string Path, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((root, "LeftPanel", 0));
        long qwords = 0;
        var nodes = 0;

        while (queue.Count > 0 && nodes < maxNodes)
        {
            var (address, path, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;
            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(address);
                for (var offset = 0x20; offset <= 0x600; offset += IntPtr.Size)
                {
                    if (!TryReadMemory(address + offset, out IntPtr value))
                        continue;
                    qwords++;
                    if (targets.ContainsKey(value.ToInt64()))
                    {
                        if (!hits.TryGetValue(value.ToInt64(), out var list))
                            hits[value.ToInt64()] = list = new List<UiReferenceHit>();
                        list.Add(new UiReferenceHit(path, offset));
                    }
                }

                nodes++;
                if (depth >= maxDepth)
                    continue;
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child))
                        queue.Enqueue((child, $"{path}/{Array.IndexOf(ReadVector<IntPtr>(ui.ChildrensPtr), child)}", depth + 1));
            }
            catch { nodes++; }
        }
        return new UiReferenceScan(nodes, qwords, hits);
    }

    private void AppendPanelAndButtonReferenceProbe(IntPtr leftPanel, Dictionary<long, string> targets, List<string> output)
    {
        const int vectorOffset = 0x340, stride = 0x90;
        output.Add("");
        output.Add("--- Catalogue panel/button local reverse-reference scan ---");
        if (!TryFindCatalogue(leftPanel, vectorOffset, stride, out StdVector entries, out int selected))
        {
            output.Add("Catalogue not found for local reference scan.");
            return;
        }

        var count = (int)((entries.Last.ToInt64() - entries.First.ToInt64()) / stride);
        for (var i = 0; i < count; i++)
        {
            var entry = entries.First + i * stride;
            TryReadMemory(entry + 0x00, out StdWString nameHeader);
            var name = ReadStdWString(nameHeader).Trim();
            TryReadMemory(entry + 0x80, out IntPtr panel);
            TryReadMemory(entry + 0x88, out IntPtr button);
            var panelHits = ScanSubtreeForTargets(panel, targets, 900, 16);
            var buttonHits = ScanSubtreeForTargets(button, targets, 250, 10);
            if (panelHits.Count == 0 && buttonHits.Count == 0)
                continue;
            output.Add($"Tab[{i}] selected={i == selected} name=[{name}] panel exact refs={panelHits.Count}: {FormatTargetHits(panelHits, targets)}; button exact refs={buttonHits.Count}: {FormatTargetHits(buttonHits, targets)}");
        }
        output.Add("If these local scans are empty while global hits exist, the reference is outside the tab's child subtree or the UI node graph does not store the server pointer directly.");
    }

    private Dictionary<long, int> ScanSubtreeForTargets(IntPtr root, Dictionary<long, string> targets, int maxNodes, int maxDepth)
    {
        var hits = new Dictionary<long, int>();
        if (!IsUserPointer(root))
            return hits;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && visited.Count < maxNodes)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64()))
                continue;
            try
            {
                var ui = ReadMemory<UiElementBaseOffset>(address);
                for (var offset = 0x20; offset <= 0x600; offset += IntPtr.Size)
                {
                    if (!TryReadMemory(address + offset, out IntPtr value))
                        continue;
                    if (targets.ContainsKey(value.ToInt64()))
                        hits[value.ToInt64()] = hits.GetValueOrDefault(value.ToInt64()) + 1;
                }
                if (depth >= maxDepth) continue;
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        return hits;
    }

    private static string FormatTargetHits(Dictionary<long, int> hits, Dictionary<long, string> targets)
        => string.Join(", ", hits.Select(x => $"{targets[x.Key]}(0x{x.Key:X})x{x.Value}").Take(20));

    private bool TryFindCatalogue(IntPtr root, int vectorOffset, int stride, out StdVector entries, out int selected)
    {
        entries = default;
        selected = -1;
        if (!IsUserPointer(root)) return false;
        var queue = new Queue<(IntPtr Address, int Depth)>();
        var visited = new HashSet<long>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && visited.Count < 6000)
        {
            var (address, depth) = queue.Dequeue();
            if (!IsUserPointer(address) || !visited.Add(address.ToInt64())) continue;
            try
            {
                if (TryReadMemory(address + vectorOffset, out StdVector candidate))
                {
                    long first = candidate.First.ToInt64(), last = candidate.Last.ToInt64(), end = candidate.End.ToInt64();
                    long bytes = last - first, capBytes = end - first;
                    long count = bytes >= 0 && bytes % stride == 0 ? bytes / stride : -1;
                    long cap = capBytes >= 0 && capBytes % stride == 0 ? capBytes / stride : -1;
                    if (IsUserPointer(candidate.First) && last >= first && end >= last &&
                        count is >= 2 and <= 400 && cap >= count && cap <= 400 &&
                        TryReadMemory(address + 0x358, out int index) && index >= -1 && index < count)
                    {
                        entries = candidate;
                        selected = index;
                        return true;
                    }
                }
                if (depth >= 40) continue;
                var ui = ReadMemory<UiElementBaseOffset>(address);
                foreach (var child in ReadVector<IntPtr>(ui.ChildrensPtr))
                    if (IsUserPointer(child)) queue.Enqueue((child, depth + 1));
            }
            catch { }
        }
        return false;
    }

    private void AppendTabRecordLayoutProbe(IntPtr areaInstance, List<string> output)
    {
        output.Add("");
        output.Add("--- TabRecords candidate record field-layout probe ---");
        if (!IsUserPointer(areaInstance) ||
            !TryReadMemory(areaInstance + 0x5B8, out IntPtr outer) || !IsUserPointer(outer) ||
            !TryReadMemory(outer + 0x38, out IntPtr block) || !IsUserPointer(block))
        {
            output.Add("TabRecords arena unavailable.");
            return;
        }

        var seen = new HashSet<long>();
        var candidates = new List<(int Offset, IntPtr Record, string Name)>();
        for (var offset = 0; offset < 0x8000; offset += IntPtr.Size)
        {
            if (!TryReadMemory(block + offset, out IntPtr record) || !IsUserPointer(record) ||
                !seen.Add(record.ToInt64()))
                continue;
            var name = TryReadRecordString(record, 0x08, out _);
            if (name.Length > 0)
                candidates.Add((offset, record, name));
        }

        foreach (var candidate in candidates.Take(20))
        {
            output.Add($"candidate arena+0x{candidate.Offset:X} record=0x{candidate.Record.ToInt64():X} name(+0x08)=[{candidate.Name}]");
            var fields = new List<string>();
            for (var offset = 0; offset <= 0xA0; offset += 8)
            {
                if (TryReadMemory(candidate.Record + offset, out IntPtr ptr) && IsUserPointer(ptr))
                    fields.Add($"+0x{offset:X}=ptr:0x{ptr.ToInt64():X}");
                else if (TryReadMemory(candidate.Record + offset, out long value) && value != 0)
                    fields.Add($"+0x{offset:X}=0x{unchecked((ulong)value):X}");
            }
            output.Add("  qwords: " + (fields.Count == 0 ? "(none)" : string.Join(" | ", fields.Take(24))));

            var stringFields = new List<string>();
            for (var offset = 0; offset <= 0x80; offset += 8)
            {
                if (!TryReadMemory(candidate.Record + offset, out StdWString header))
                    continue;
                if (header.Length is < 1 or > 80 || header.Capacity < header.Length || header.Capacity > 256)
                    continue;
                if (header.Capacity > 7 && !IsUserPointer(header.Buffer))
                    continue;
                var value = ReadStdWString(header).Trim();
                if (value.Length > 0 && value.Length <= 80 && !value.Any(char.IsControl))
                    stringFields.Add($"+0x{offset:X}=[{value}]");
            }
            output.Add("  plausible wstrings: " + (stringFields.Count == 0 ? "(none)" : string.Join(" | ", stringFields)));
        }
        output.Add("These are structural candidates only; no record-to-tab or record-to-inventory relationship is assumed.");
    }
}
