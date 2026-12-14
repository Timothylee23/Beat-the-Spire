using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace OneHpEnemies;

// Autopilot: plays solo runs by itself, using the game's built-in AutoSlay player
// (normally only available in developer builds).
//
// It only runs when mods/OneHpEnemies/autopilot.txt exists. That file lists character ids,
// one per line (for example SILENT). Each run plays the listed character with the lowest
// max ascension that is still under 10, at that max ascension, so a win raises it by 1.
//
// After a run, the next one starts from the main menu in the same session. The game quits
// (and an outside script relaunches it) after a failed run, every RunsPerLaunch runs, and
// when every listed character is at Ascension 10. Each run adds a line to autopilot-runs.txt.
//
// AutoSlay abandons any solo run in progress before it starts. Progress is saved by the
// game the normal way at the end of each run.
public static class Autopilot
{
    private const int RunsPerLaunch = 10;

    public static string ModDir =>
        Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", MainFile.ModId);

    private static string ControlFile => Path.Combine(ModDir, "autopilot.txt");
    private static string LogFile => Path.Combine(ModDir, "autopilot.log");
    private static string RunsFile => Path.Combine(ModDir, "autopilot-runs.txt");

    // True for the whole launch when autopilot.txt exists: the game is muted, minimized and
    // runs at full speed in the background.
    public static bool SessionActive { get; } = File.Exists(ControlFile);

    // The character the current run plays; null when the autopilot is off.
    public static string? TargetEntry { get; private set; }

    private static AutoSlayer? _slayer;
    private static bool _started;
    private static int _runsThisLaunch;
    private static int _startAscension;

    // First run of a launch, once the main menu exists.
    public static void TryStart()
    {
        if (_started || !SessionActive)
        {
            return;
        }
        _started = true;
        StartNextRun();
    }

    private static void StartNextRun()
    {
        CharacterModel? target = PickTarget(out int ascension);
        if (target == null)
        {
            AppendRunLine("AUTOPILOT DONE: every listed character is at Ascension 10.");
            MainFile.Logger.Info("Autopilot: every listed character is at Ascension 10, quitting.");
            NGame.Instance?.GetTree().Quit();
            return;
        }

        // The character select screen starts at min(preferred, max) ascension.
        SaveManager.Instance.Progress.GetOrCreateCharacterStats(target.Id).PreferredAscension = ascension;
        TargetEntry = target.Id.Entry;
        _startAscension = ascension;
        _runsThisLaunch++;

        MainFile.Logger.Info($"Autopilot: playing {TargetEntry} at Ascension {ascension}.");
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Minimized);
        _slayer = new AutoSlayer();
        _slayer.Start(SeedHelper.GetRandomSeed(), null, LogFile);
    }

    private static CharacterModel? PickTarget(out int ascension)
    {
        ascension = 0;
        if (!File.Exists(ControlFile))
        {
            return null;
        }
        ProgressState progress = SaveManager.Instance.Progress;
        CharacterModel? target = null;
        int lowest = int.MaxValue;
        foreach (string line in File.ReadAllLines(ControlFile))
        {
            string entry = line.Trim();
            if (entry.Length == 0 || entry.StartsWith('#'))
            {
                continue;
            }
            CharacterModel? character = ModelDb.AllCharacters
                .FirstOrDefault(c => string.Equals(c.Id.Entry, entry, StringComparison.OrdinalIgnoreCase));
            if (character == null)
            {
                MainFile.Logger.Warn($"Autopilot: no character with id {entry}");
                continue;
            }
            int maxAscension = progress.GetOrCreateCharacterStats(character.Id).MaxAscension;
            if (maxAscension < 10 && maxAscension < lowest)
            {
                target = character;
                lowest = maxAscension;
            }
        }
        ascension = target == null ? 0 : lowest;
        return target;
    }

    // Called instead of AutoSlay quitting the game. Returns true to let the game quit.
    public static bool OnRunFinished(int exitCode)
    {
        string summary = "";
        try
        {
            summary = File.ReadLines(LogFile).LastOrDefault(l => l.Contains("Run summary:")) ?? "";
        }
        catch (IOException)
        {
        }
        string outcome = exitCode != 0 ? "FAILED" : summary.Contains("outcome=victory") ? "win" : "loss";
        int now = TargetEntry == null ? 0 : SaveManager.Instance.Progress.CharacterStats.Values
            .FirstOrDefault(s => s.Id?.Entry == TargetEntry)?.MaxAscension ?? 0;
        AppendRunLine($"{TargetEntry} A{_startAscension}: {outcome}, now A{now}");

        if (exitCode != 0 || _runsThisLaunch >= RunsPerLaunch)
        {
            return true;
        }
        Callable.From(StartNextRun).CallDeferred();
        return false;
    }

    private static void AppendRunLine(string text) =>
        File.AppendAllText(RunsFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\n");
}

// AutoSlay quits the game when a run ends. Start the next run instead, unless the
// autopilot says to quit.
[HarmonyPatch(typeof(AutoSlayer), "QuitGame")]
public static class AutopilotKeepRunningPatch
{
    public static bool Prefix(int exitCode) =>
        !Autopilot.SessionActive || Autopilot.OnRunFinished(exitCode);
}

// Start once the main menu exists. Deferred so the menu finishes setting up first.
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class AutopilotStartPatch
{
    public static void Postfix()
    {
        Callable.From(Autopilot.TryStart).CallDeferred();
    }
}

// AutoSlay picks a random character, and also force-unlocks every character button.
// Pick the autopilot's character instead, and leave unlocks alone.
[HarmonyPatch]
public static class AutopilotSelectCharacterPatch
{
    public static MethodBase TargetMethod() =>
        AccessTools.Method(
            AccessTools.TypeByName("MegaCrit.Sts2.Core.AutoSlay.Launchers.ModeScreen"),
            "SelectRandomCharacterAsync");

    public static bool Prefix(Control screen, CancellationToken ct, ref Task __result)
    {
        if (Autopilot.TargetEntry == null)
        {
            return true;
        }
        __result = SelectTarget(screen, ct);
        return false;
    }

    private static async Task SelectTarget(Control screen, CancellationToken ct)
    {
        Node container = screen.GetNode("CharSelectButtons/ButtonContainer");
        NCharacterSelectButton? button = UiHelper.FindAll<NCharacterSelectButton>(container)
            .FirstOrDefault(b => b.Character.Id.Entry == Autopilot.TargetEntry && !b.IsLocked);
        if (button == null)
        {
            throw new InvalidOperationException($"Autopilot: {Autopilot.TargetEntry} is not selectable on the character select screen");
        }
        AutoSlayLog.Action($"Autopilot selecting character: {Autopilot.TargetEntry}");
        button.Select();
        await Task.Delay(100, ct);
    }
}

// AutoSlay normally reveals timeline epochs on the profile (it's built for empty test
// profiles). Only mark the popups seen, which keeps them from blocking the run.
[HarmonyPatch(typeof(AutoSlayUnlocks), nameof(AutoSlayUnlocks.Apply))]
public static class AutopilotUnlocksPatch
{
    public static bool Prefix()
    {
        if (Autopilot.TargetEntry == null)
        {
            return true;
        }
        foreach (string id in new[] { "ascension_singleplayer_ftue", "blitz_disclaimer", "dread_disclaimer" })
        {
            SaveManager.Instance.MarkFtueAsComplete(id);
        }
        return false;
    }
}

// Muted: every master-volume change is forced to 0 during an autopilot launch.
// The saved volume setting is not changed.
[HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.SetMasterVol))]
public static class AutopilotMutePatch
{
    public static void Prefix(ref float volume)
    {
        if (Autopilot.SessionActive)
        {
            volume = 0f;
        }
    }
}

[HarmonyPatch(typeof(NDebugAudioManager), nameof(NDebugAudioManager.SetMasterAudioVolume))]
public static class AutopilotDebugMutePatch
{
    public static void Prefix(ref float linearVolume)
    {
        if (Autopilot.SessionActive)
        {
            linearVolume = 0f;
        }
    }
}

// The game caps itself at 30 FPS when its window loses focus. Skip that so runs stay
// fast while minimized.
[HarmonyPatch(typeof(NBackgroundModeHandler), "EnterBackgroundMode")]
public static class AutopilotBackgroundFpsPatch
{
    public static bool Prefix() => !Autopilot.SessionActive;
}

// AutoSlay sets the game speed to Fast; use Instant instead. (The game resets Instant
// back to Fast on its next normal start.)
[HarmonyPatch(typeof(PrefsSave), nameof(PrefsSave.FastMode), MethodType.Setter)]
public static class AutopilotInstantPatch
{
    public static void Prefix(ref FastModeType value)
    {
        if (Autopilot.SessionActive && value == FastModeType.Fast)
        {
            value = FastModeType.Instant;
        }
    }
}
