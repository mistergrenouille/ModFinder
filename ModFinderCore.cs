namespace ModFinder;
using GameHelper;
using GameHelper.Plugin;
using ImGuiNET;

public sealed class ModFinderCore : PCore<ModFinderSettings>
{
    private string status = "Waiting for GameHelper game UI...";
    private string address = "—";

    public override string GetDescription() =>
        "Mod Finder diagnostic: active-stash scanner foundation (no hover scan).";

    public override void OnEnable(bool isGameOpened)
    {
        status = isGameOpened ? "Enabled; game already open." : "Enabled; waiting for game.";
    }

    public override void OnDisable() { }

    public override void DrawSettings()
    {
        ImGui.TextUnformatted("Mod Finder — Diagnostic");
        ImGui.Separator();
        ImGui.TextWrapped("This build verifies the plugin and GameHelper UI API. It does not inspect hovered items or draw highlights.");
        ImGui.Text($"Status: {status}");
        ImGui.Text($"Game UI address: {address}");
        ImGui.TextWrapped("Next: resolve the active stash tab, enumerate its visible item slots, then report item names and modifier IDs.");
    }

    public override void DrawUI()
    {
        try
        {
            var gameUi = Core.States.InGameStateObject.GameUi;
            if (gameUi == null || gameUi.Address == IntPtr.Zero)
            {
                status = "Game UI not available.";
                address = "—";
                return;
            }
            address = $"0x{gameUi.Address.ToInt64():X}";
            status = "Game UI available; active stash scan not yet enabled.";
        }
        catch (Exception ex)
        {
            status = $"Game UI read failed: {ex.GetType().Name}: {ex.Message}";
        }
    }

    public override void SaveSettings() { }
}
