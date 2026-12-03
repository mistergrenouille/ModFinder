namespace ModFinder;

using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteObjects.UiElement;
using GameOffsets.Objects.UiElement;
using GameOffsets.Natives;
using ImGuiNET;
using System.Reflection;
using System.Text;

public sealed class ModFinderCore : PCore<ModFinderSettings>
{
    private object? handle;
    private MethodInfo? readStdWStringMethod;
    private readonly Dictionary<Type, MethodInfo> readMethods = new();
    private readonly Dictionary<Type, MethodInfo> vectorMethods = new();
    private readonly List<string> report = new();
    private string status = "Waiting for game UI";
    private string tabType = "Unknown";
    private int occupiedSlots;
    private int totalSlots;
    private string tabPath = "2,0,0,0,1,1,45,0,1";
    private DateTime lastScan = DateTime.MinValue;

    public override string GetDescription() =>
        "Mod Finder: active stash tab scanner diagnostics (no hover dependency).";

    public override void OnEnable(bool isGameOpened)
    {
        status = isGameOpened ? "Enabled; waiting for stash panel." : "Enabled; waiting for game.";
        InitializeReader();
    }

    public override void OnDisable() { }

    public override void DrawSettings()
    {
        ImGui.TextUnformatted("Mod Finder — Active Stash Scanner");
        ImGui.Separator();
        ImGui.Text($"Status: {status}");
        ImGui.Text($"Detected layout: {tabType}");
        ImGui.Text($"Occupied slots: {occupiedSlots} / {totalSlots}");
        ImGui.InputText("Stash tabs path (from LeftPanel)", ref tabPath, 128);
        if (ImGui.Button("Scan active stash now"))
            ScanActiveStash();
        ImGui.SameLine();
        if (ImGui.Button("Clear results"))
        {
            report.Clear();
            occupiedSlots = totalSlots = 0;
        }
        ImGui.Separator();
        if (ImGui.BeginChild("ScanReport", new System.Numerics.Vector2(0, 300), ImGuiChildFlags.Borders))
        {
            foreach (var line in report)
                ImGui.TextWrapped(line);
        }
        ImGui.EndChild();
    }

    public override void DrawUI()
    {
        // Scan at a modest interval; no mouse/hover state is consulted.
        if ((DateTime.UtcNow - lastScan).TotalMilliseconds >= 500)
            ScanActiveStash();
    }

    public override void SaveSettings() { }

    private void InitializeReader()
    {
        try
        {
            var handleProperty = Core.Process.GetType().GetProperty(
                "Handle", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            handle = handleProperty?.GetValue(Core.Process);
            if (handle == null)
            {
                status = "Could not obtain GameHelper process handle.";
                return;
            }

            readStdWStringMethod = handle.GetType().GetMethods(
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(m => m.Name == "ReadStdWString" && m.GetParameters().Length == 1);
            status = "Memory reader initialized.";
        }
        catch (Exception ex)
        {
            status = $"Reader initialization failed: {ex.GetType().Name}: {ex.Message}";
            handle = null;
        }
    }

    private void ScanActiveStash()
    {
        lastScan = DateTime.UtcNow;
        try
        {
            if (handle == null) InitializeReader();
            if (handle == null) return;

            var gameUi = Core.States.InGameStateObject.GameUi;
            if (gameUi == null || gameUi.Address == IntPtr.Zero)
            {
                status = "Game UI unavailable.";
                return;
            }

            var root = gameUi.LeftPanel.Address;
            if (root == IntPtr.Zero)
            {
                status = "Left panel unavailable.";
                return;
            }

            var path = tabPath.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                              .Select(int.Parse).ToArray();
            var tabsContainer = ResolvePath(root, path);
            if (tabsContainer == IntPtr.Zero)
            {
                status = $"Stash tabs container not found at path {tabPath}. Is the stash open?";
                tabType = "Not detected";
                occupiedSlots = totalSlots = 0;
                return;
            }

            var tabs = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(tabsContainer).ChildrensPtr);
            var active = FindActiveTab(tabs, out int activeIndex);
            if (active == IntPtr.Zero)
            {
                status = $"Stash tabs found ({tabs.Length}), but no active content tab identified.";
                tabType = "Unknown";
                occupiedSlots = totalSlots = 0;
                return;
            }

            report.Clear();
            occupiedSlots = totalSlots = 0;
            tabType = ClassifyAndScan(active);
            status = $"Scanned active tab index {activeIndex}; {occupiedSlots} occupied slots detected.";
        }
        catch (Exception ex)
        {
            status = $"Scan failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private IntPtr FindActiveTab(IntPtr[] tabs, out int index)
    {
        index = -1;
        for (int i = 0; i < tabs.Length; i++)
        {
            var tab = tabs[i];
            if (tab == IntPtr.Zero || !IsVisible(tab)) continue;
            var waystone = ResolvePath(tab, new[] { 0, 1 });
            if (waystone != IntPtr.Zero &&
                ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(waystone).ChildrensPtr).Length == 16)
            { index = i; return tab; }

            var fragment = ResolvePath(tab, new[] { 0, 0, 0, 1 });
            if (fragment != IntPtr.Zero &&
                ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(fragment).ChildrensPtr).Length == 6)
            { index = i; return tab; }

            var grid = ResolvePath(tab, new[] { 0, 0 });
            if (grid != IntPtr.Zero && IsVisible(grid) &&
                ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(grid).ChildrensPtr).Length > 0)
            { index = i; return tab; }
        }

        // Fallback mirrors the documented StashUtility strategy: first visible tab.
        for (int i = 0; i < tabs.Length; i++)
            if (tabs[i] != IntPtr.Zero && IsVisible(tabs[i]))
            { index = i; return tabs[i]; }

        return IntPtr.Zero;
    }

    private string ClassifyAndScan(IntPtr activeTab)
    {
        var waystoneRoot = ResolvePath(activeTab, new[] { 0, 1 });
        if (waystoneRoot != IntPtr.Zero)
        {
            var tiers = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(waystoneRoot).ChildrensPtr);
            if (tiers.Length == 16)
            {
                foreach (var tier in tiers)
                {
                    if (tier == IntPtr.Zero || !IsVisible(tier)) continue;
                    var pagesRoot = ResolvePath(tier, new[] { 0, 1 });
                    if (pagesRoot == IntPtr.Zero) continue;
                    foreach (var page in ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(pagesRoot).ChildrensPtr))
                        ScanGrid(page);
                }
                return "Waystone tab (16 tier groups)";
            }
        }

        var fragmentRoot = ResolvePath(activeTab, new[] { 0, 0, 0, 1 });
        if (fragmentRoot != IntPtr.Zero)
        {
            var pages = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(fragmentRoot).ChildrensPtr);
            if (pages.Length == 6)
            {
                foreach (var page in pages)
                    if (page != IntPtr.Zero && IsVisible(page))
                        ScanGrid(ResolvePath(page, new[] { 0, 0 }));
                return "Fragment Premium tab (6 internal sections)";
            }
        }

        var selfSlots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(activeTab).ChildrensPtr);
        if (selfSlots.Any(p => p != IntPtr.Zero && TryFindItemEntity(p) != IntPtr.Zero))
        {
            ScanGrid(activeTab);
            return "Normal / quad tab (flat grid)";
        }

        var flat = ResolvePath(activeTab, new[] { 0 });
        if (flat != IntPtr.Zero)
        {
            var flatSlots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(flat).ChildrensPtr);
            if (flatSlots.Any(p => p != IntPtr.Zero && TryFindItemEntity(p) != IntPtr.Zero))
            {
                ScanGrid(flat);
                return "Normal / quad tab (grid path 0)";
            }
        }

        var gridRoot = ResolvePath(activeTab, new[] { 0, 0 });
        if (gridRoot != IntPtr.Zero)
        {
            ScanGrid(gridRoot);
            return "Normal / quad tab (grid path 0→0)";
        }

        return "Active tab found; grid layout not recognized";
    }

    private void ScanGrid(IntPtr gridRoot)
    {
        if (gridRoot == IntPtr.Zero) return;
        var slots = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(gridRoot).ChildrensPtr);
        foreach (var slot in slots)
        {
            if (slot == IntPtr.Zero || !IsVisible(slot)) continue;
            totalSlots++;
            var item = TryFindItemEntity(slot);
            if (item == IntPtr.Zero) continue;
            occupiedSlots++;
            report.Add($"Slot {occupiedSlots}: item entity at 0x{item.ToInt64():X}");
        }
    }

    private IntPtr TryFindItemEntity(IntPtr slot)
    {
        // Entity-pointer signature used by StashUtility: scan slot fields and validate
        // the candidate's Details -> Metadata/Items path before accepting it.
        for (int offset = 0x100; offset <= 0x600; offset += 8)
        {
            if (!TryReadMemory(slot + offset, out IntPtr candidate) || !IsValidItemEntity(candidate))
                continue;
            return candidate;
        }
        return IntPtr.Zero;
    }

    private bool IsValidItemEntity(IntPtr address)
    {
        if (address.ToInt64() < 0x10000 || address.ToInt64() > 0x7FFFFFFFFFFF) return false;
        try
        {
            if (!TryReadMemory(address + 0x08, out IntPtr details) || details == IntPtr.Zero) return false;
            if (!TryReadMemory(details + 0x08, out StdWString pathContainer)) return false;
            var path = (string?)readStdWStringMethod?.Invoke(handle, new object[] { pathContainer }) ?? "";
            return path.StartsWith("Metadata/Items", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private bool IsVisible(IntPtr address)
    {
        if (address == IntPtr.Zero) return false;
        var current = address;
        for (int depth = 0; current != IntPtr.Zero && depth < 20; depth++)
        {
            var off = ReadMemory<UiElementBaseOffset>(current);
            if (off.Self != IntPtr.Zero && off.Self != current) return false;
            if (!UiElementBaseFuncs.IsVisibleChecker(off.Flags)) return false;
            current = off.ParentPtr;
        }
        return true;
    }

    private IntPtr ResolvePath(IntPtr root, int[] path)
    {
        if (root == IntPtr.Zero) return IntPtr.Zero;
        var current = root;
        foreach (var index in path)
        {
            var kids = ReadVector<IntPtr>(ReadMemory<UiElementBaseOffset>(current).ChildrensPtr);
            if (index < 0 || index >= kids.Length) return IntPtr.Zero;
            current = kids[index];
            if (current == IntPtr.Zero) return IntPtr.Zero;
        }
        return current;
    }

    private T ReadMemory<T>(IntPtr address) where T : unmanaged
    {
        if (handle == null) throw new InvalidOperationException("GameHelper memory handle unavailable.");
        if (!readMethods.TryGetValue(typeof(T), out var method))
        {
            method = handle.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(m => m.Name == "ReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 1)
                .MakeGenericMethod(typeof(T));
            readMethods[typeof(T)] = method;
        }
        return (T)method.Invoke(handle, new object[] { address })!;
    }

    private bool TryReadMemory<T>(IntPtr address, out T value) where T : unmanaged
    {
        try
        {
            var method = handle!.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(m => m.Name == "TryReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(T));
            object?[] args = { address, default(T) };
            bool ok = (bool)method.Invoke(handle, args)!;
            value = (T)args[1]!;
            return ok;
        }
        catch { value = default; return false; }
    }

    private T[] ReadVector<T>(StdVector vector) where T : unmanaged
    {
        if (!vectorMethods.TryGetValue(typeof(T), out var method))
        {
            method = handle!.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(m => m.Name == "ReadStdVector" && m.IsGenericMethod)
                .MakeGenericMethod(typeof(T));
            vectorMethods[typeof(T)] = method;
        }
        return (T[])method.Invoke(handle, new object[] { vector })!;
    }
}
