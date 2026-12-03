namespace ModFinder;

using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteObjects.UiElement;
using GameOffsets.Objects.UiElement;
using GameOffsets.Natives;
using ImGuiNET;
using System.Reflection;
using System.Text;
using System.Numerics;

public sealed class ModFinderCore : PCore<ModFinderSettings>
{
    private object? handle;
    private MethodInfo? readVectorMethod;
    private readonly Dictionary<Type, MethodInfo> vectorMethods = new();
    private readonly List<string> report = new();
    private string status = "Waiting for game UI.";
    private string rootAddress = "—";
    private int nodesScanned;

    public override string GetDescription() =>
        "Mod Finder diagnostic: UI tree explorer to locate active stash tab controls.";

    public override void OnEnable(bool isGameOpened)
    {
        status = isGameOpened ? "Enabled; ready to inspect UI tree." : "Enabled; waiting for game.";
        InitializeReader();
    }

    public override void OnDisable() { }

    public override void DrawSettings()
    {
        ImGui.TextUnformatted("Mod Finder — UI Tree Explorer");
        ImGui.Separator();
        ImGui.TextWrapped("The previous build's fixed stash path was not found. This build maps the actual UI tree below GameUi.LeftPanel so we can identify the correct stash path instead of guessing.");
        ImGui.Text($"Status: {status}");
        ImGui.Text($"LeftPanel address: {rootAddress}");
        ImGui.Text($"Nodes listed: {nodesScanned}");
        if (ImGui.Button("Inspect UI tree"))
            InspectTree();
        ImGui.SameLine();
        if (ImGui.Button("Export report"))
            ExportReport();
        ImGui.SameLine();
        if (ImGui.Button("Clear"))
        {
            report.Clear();
            nodesScanned = 0;
        }
        ImGui.Separator();
        if (ImGui.BeginChild("UITreeReport", new Vector2(0, 420), ImGuiChildFlags.Borders))
        {
            foreach (var line in report)
                ImGui.TextUnformatted(line);
        }
        ImGui.EndChild();
    }

    public override void DrawUI() { }
    public override void SaveSettings() { }

    private void ExportReport()
    {
        try
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var folder = Path.Combine(documents, "ModFinder");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"UI-Tree-{DateTime.Now:yyyyMMdd-HHmmss}.txt");

            var lines = new List<string>
            {
                "Mod Finder — UI Tree Explorer",
                $"Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                $"Status: {status}",
                $"LeftPanel address: {rootAddress}",
                $"Nodes listed: {nodesScanned}",
                ""
            };
            lines.AddRange(report);
            File.WriteAllLines(file, lines, Encoding.UTF8);
            status = $"Report exported: {file}";
        }
        catch (Exception ex)
        {
            status = $"Export failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private void InitializeReader()
    {
        try
        {
            var property = Core.Process.GetType().GetProperty(
                "Handle", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            handle = property?.GetValue(Core.Process);
            status = handle == null ? "Could not obtain process memory handle." : "Memory reader initialized.";
        }
        catch (Exception ex)
        {
            handle = null;
            status = $"Reader initialization failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private void InspectTree()
    {
        report.Clear();
        nodesScanned = 0;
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
            rootAddress = root == IntPtr.Zero ? "0" : $"0x{root.ToInt64():X}";
            if (root == IntPtr.Zero)
            {
                status = "GameUi.LeftPanel has a null address.";
                return;
            }

            report.Add("Tree root: GameUi.LeftPanel");
            report.Add("Format: path | child count | visible | address");
            Walk(root, "root", 0);
            status = $"UI tree inspection complete. Listed {nodesScanned} nodes.";
        }
        catch (Exception ex)
        {
            status = $"Inspection failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private void Walk(IntPtr address, string path, int depth)
    {
        if (address == IntPtr.Zero || depth > 8 || nodesScanned >= 500) return;

        try
        {
            var element = ReadMemory<UiElementBaseOffset>(address);
            var children = ReadVector<IntPtr>(element.ChildrensPtr);
            var visible = UiElementBaseFuncs.IsVisibleChecker(element.Flags);
            report.Add($"{path} | children={children.Length} | visible={visible} | 0x{address.ToInt64():X}");
            nodesScanned++;

            for (int i = 0; i < children.Length && nodesScanned < 500; i++)
            {
                if (children[i] != IntPtr.Zero)
                    Walk(children[i], $"{path}/{i}", depth + 1);
            }
        }
        catch (Exception ex)
        {
            report.Add($"{path} | READ ERROR: {ex.GetType().Name}: {ex.Message}");
            nodesScanned++;
        }
    }

    private T ReadMemory<T>(IntPtr address) where T : unmanaged
    {
        var method = handle!.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .First(m => m.Name == "ReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 1)
            .MakeGenericMethod(typeof(T));
        return (T)method.Invoke(handle, new object[] { address })!;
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
