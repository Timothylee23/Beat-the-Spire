using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Screens;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace OneHpEnemies;

// Speed-ups for autopilot runs. With 1-HP enemies only attacks matter, so:
// rewards are skipped entirely, and attacks are played before any other card.

// Skip every reward (gold, potions, relics, card choices): click Proceed straight away.
[HarmonyPatch(typeof(RewardsScreenHandler), nameof(RewardsScreenHandler.HandleAsync))]
public static class AutopilotSkipRewardsPatch
{
    public static bool Prefix(CancellationToken ct, ref Task __result)
    {
        if (!Autopilot.SessionActive)
        {
            return true;
        }
        __result = SkipRewards(ct);
        return false;
    }

    private static async Task SkipRewards(CancellationToken ct)
    {
        AutoSlayLog.EnterScreen("NRewardsScreen");
        NRewardsScreen screen = AutoSlayer.GetCurrentScreen<NRewardsScreen>();
        NProceedButton? proceed = UiHelper.FindFirst<NProceedButton>(screen);
        if (proceed != null)
        {
            AutoSlayLog.Action("Autopilot skipping rewards");
            await UiHelper.Click(proceed);
            await WaitHelper.Until(
                () => !GodotObject.IsInstanceValid(screen) || NOverlayStack.Instance?.Peek() != screen || (NMapScreen.Instance?.IsOpen ?? false),
                ct, TimeSpan.FromSeconds(10L), "Rewards screen did not close after skipping");
        }
        AutoSlayLog.ExitScreen("NRewardsScreen");
    }
}

// AutoSlay plays a random playable card from hand. While an attack is playable, report
// every non-attack card as unplayable, so attacks go first and fights end sooner.
[HarmonyPatch(typeof(CardModel), nameof(CardModel.CanPlay),
    new[] { typeof(UnplayableReason), typeof(AbstractModel) },
    new[] { ArgumentType.Out, ArgumentType.Out })]
public static class AutopilotAttacksFirstPatch
{
    [ThreadStatic] private static bool _checking;

    public static void Postfix(CardModel __instance, ref bool __result)
    {
        if (!__result || _checking || !AutoSlayer.IsActive || !Autopilot.SessionActive
            || __instance.Type == CardType.Attack)
        {
            return;
        }
        _checking = true;
        try
        {
            bool attackPlayable = PileType.Hand.GetPile(__instance.Owner).Cards
                .Any(c => c.Type == CardType.Attack && c.CanPlay());
            if (attackPlayable)
            {
                __result = false;
            }
        }
        catch (Exception)
        {
            // Not a card in a player's hand during combat; leave it alone.
        }
        finally
        {
            _checking = false;
        }
    }
}
