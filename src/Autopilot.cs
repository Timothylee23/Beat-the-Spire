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
// max ascension that hasn't yet won at Ascension 10, at that max ascension. A win raises
// it by 1, and a win at 10 completes the character (the Dread unlock needs that win).
//
// After a run, the next one starts from the main menu in the same session. The game quits
// (and an outside script relaunches it) after a failed run, every RunsPerLaunch runs, and
// when every listed character has won at Ascension 10. Each run adds a line to autopilot-runs.txt.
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
        LogDreadCharacters();
        StartNextRun();
    }

    private static void StartNextRun()
    {
        CharacterModel? target = PickTarget(out int ascension) ?? PickExtraRun(out ascension);
        if (target == null)
        {
            AppendRunLine("AUTOPILOT DONE: every listed character has won at Ascension 10.");
            MainFile.Logger.Info("Autopilot: every listed character has won at Ascension 10, quitting.");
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

    // Dread unlocks when every character in ModelDb.AllCharacters (mods included) has
    // reached Ascension 10. Log them so a missing one is easy to spot.
    private static void LogDreadCharacters()
    {
        ProgressState progress = SaveManager.Instance.Progress;
        IEnumerable<string> lines = ModelDb.AllCharacters.Select(c =>
            $"{c.Id.Entry}=A{progress.GetStatsForCharacter(c.Id)?.MaxAscension.ToString() ?? "none"}");
        AppendRunLine("Characters counted for Dread: " + string.Join(", ", lines));
    }

    // Once every listed character is at 10: if autopilot-extra.txt names a character, play it
    // once more at its max ascension, then delete the file. End-of-run checks such as the
    // Dread unlock run after every solo run, so this gives them another chance.
    private static CharacterModel? PickExtraRun(out int ascension)
    {
        ascension = 0;
        string extraFile = Path.Combine(ModDir, "autopilot-extra.txt");
        if (!File.Exists(extraFile))
        {
            return null;
        }
        string entry = File.ReadAllText(extraFile).Trim();
        File.Delete(extraFile);
        CharacterModel? character = ModelDb.AllCharacters
            .FirstOrDefault(c => string.Equals(c.Id.Entry, entry, StringComparison.OrdinalIgnoreCase));
        if (character == null)
        {
            MainFile.Logger.Warn($"Autopilot: extra run names unknown character {entry}");
            return null;
        }
        ascension = SaveManager.Instance.Progress.GetOrCreateCharacterStats(character.Id).MaxAscension;
        return character;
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
            // Done once the character has won at Ascension 10 (what the Dread unlock checks).
            CharacterStats stats = progress.GetOrCreateCharacterStats(character.Id);
            if (stats.HighestAscensionWon < 10 && stats.MaxAscension < lowest)
            {
                target = character;
                lowest = stats.MaxAscension;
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
