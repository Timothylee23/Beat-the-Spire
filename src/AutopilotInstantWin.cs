using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Screens;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.AutoSlay.Launchers;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace OneHpEnemies;

// Instant wins: instead of playing the run floor by floor, start it the normal way, wait
// for the first room, then call the game's own RunManager.WinRun() (what the developer
// console's "win run" does). That ends the run through RunManager.OnEnded(isVictory: true),
// the same path as a real victory, so max ascension goes up and the Dread check runs.
// Then click through the victory screen back to the main menu.
[HarmonyPatch(typeof(AutoSlayer), "PlayRunAsync")]
public static class AutopilotInstantWinPatch
{
    private static readonly MethodInfo PlayMainMenu = AccessTools.Method(typeof(AutoSlayer), "PlayMainMenuAsync");
    private static readonly FieldInfo SeedField = AccessTools.Field(typeof(AutoSlayer), "_seed");
    private static readonly FieldInfo RandomField = AccessTools.Field(typeof(AutoSlayer), "_random");

    public static bool Prefix(AutoSlayer __instance, string seed, AutoSlayMode mode, CancellationToken ct, ref Task __result)
    {
        if (!Autopilot.SessionActive)
        {
            return true;
        }
        __result = InstantWin(__instance, seed, mode, ct);
        return false;
    }

    private static async Task InstantWin(AutoSlayer slayer, string seed, AutoSlayMode mode, CancellationToken ct)
    {
        await WaitHelper.Until(() => NGame.Instance != null, ct, AutoSlayConfig.gameInitTimeout, "Game instance not initialized");
        Rng random = new Rng(StringHelper.GetDeterministicHashCode(seed));
        SeedField.SetValue(slayer, seed);
        RandomField.SetValue(slayer, random);
        NGame.Instance!.DebugSeedOverride = seed;
        SaveManager.Instance.PrefsSave.FastMode = FastModeType.Fast;
        SaveManager.Instance.SetFtuesEnabled(enabled: false);
        AutoSlayUnlocks.Apply(SaveManager.Instance.Progress, mode);

        // Main menu -> character select -> embark, the same way AutoSlay does it.
        await (Task)PlayMainMenu.Invoke(slayer, new object[] { RunLaunchers.For(mode), ct })!;
        await WaitHelper.Until(() => RunManager.Instance.DebugOnlyGetState() != null, ct, AutoSlayConfig.runStateTimeout, "Run state not initialized");
        RunState runState = RunManager.Instance.DebugOnlyGetState()!;
        AutoSlayLog.Info($"Run started: mode={runState.GameMode}, character={runState.Players[0].Character.Id}, ascension={runState.AscensionLevel}, seed={runState.Rng.StringSeed}");
        await WaitHelper.Until(() => runState.CurrentRoom != null && runState.CurrentRoom.RoomType != RoomType.Unassigned,
            ct, AutoSlayConfig.nodeWaitTimeout, "Room type not assigned");
        await Task.Delay(500, ct);

        AutoSlayLog.Action("Autopilot: winning the run");
        await RunManager.Instance.WinRun();

        await WaitHelper.Until(() => NOverlayStack.Instance?.Peek() is NGameOverScreen, ct, TimeSpan.FromSeconds(15L), "Victory screen did not appear");
        await new GameOverScreenHandler().HandleAsync(random, ct);
        Node root = ((SceneTree)Engine.GetMainLoop()).Root;
        await WaitHelper.Until(() => root.GetNodeOrNull<Control>("/root/Game/RootSceneContainer/MainMenu")?.IsVisibleInTree() ?? false,
            ct, TimeSpan.FromSeconds(30L), "Main menu did not appear after victory");
        AutoSlayLog.Info($"Run summary: outcome=victory, mode={runState.GameMode}, character={runState.Players[0].Character.Id}, floor={runState.TotalFloor}");
    }
}
