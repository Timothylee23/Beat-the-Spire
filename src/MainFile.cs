using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace OneHpEnemies;

// The game's ModManager finds this attribute and calls Initialize once at startup.
[ModInitializer(nameof(Initialize))]
public static class MainFile
{
    public const string ModId = "OneHpEnemies";

    public static Logger Logger { get; } = new Logger(ModId, LogType.Generic);

    public static void Initialize()
    {
        new Harmony(ModId).PatchAll(typeof(MainFile).Assembly);
        Logger.Info("One HP Enemies loaded: every enemy now has 1 max HP.");
    }

    // True for monsters fighting against the player. Player-side allies are left alone.
    internal static bool IsEnemyMonster(Creature creature) =>
        creature.IsMonster && creature.Side == CombatSide.Enemy;
}

// Every enemy that enters a fight, including summons and split-offs, is created here.
// The constructor and SetUniqueMonsterHpValue write the HP fields directly, so we
// set the HP after CreateCreature returns.
[HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCreature))]
public static class CreateCreaturePatch
{
    public static void Postfix(Creature __result)
    {
        if (__result != null && MainFile.IsEnemyMonster(__result))
        {
            __result.SetMaxHpInternal(1m); // also caps current HP at 1
        }
    }
}

// Later max-HP changes (gaining max HP, phase changes, revives) all go through
// SetMaxHpInternal, so cap them at 1 for enemies.
[HarmonyPatch(typeof(Creature), nameof(Creature.SetMaxHpInternal))]
public static class SetMaxHpPatch
{
    public static void Prefix(Creature __instance, ref decimal amount)
    {
        if (amount > 1m && MainFile.IsEnemyMonster(__instance))
        {
            amount = 1m;
        }
    }
}

// Every Block gain (enemy moves, powers like Plated Armor, start-of-combat Block) goes
// through GainBlockInternal, so cap enemy Block at 1 here.
[HarmonyPatch(typeof(Creature), nameof(Creature.GainBlockInternal))]
public static class GainBlockPatch
{
    public static void Prefix(Creature __instance, ref decimal amount)
    {
        if (MainFile.IsEnemyMonster(__instance))
        {
            amount = Math.Min(amount, Math.Max(0m, 1m - __instance.Block));
        }
    }
}
