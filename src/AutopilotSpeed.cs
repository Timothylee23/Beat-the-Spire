using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Rooms;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Screens;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Random;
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

// AutoSlay picks a random rest-site option. Mods can add options that open screens
// AutoSlay can't handle (the Plague Doctor's Blend opens BlendTrayScreen and hangs the
// run). Pick the game's own Rest option instead: it needs no screen and is quickest.
// If Rest isn't available, pick any option from the base game.
[HarmonyPatch(typeof(RestSiteRoomHandler), nameof(RestSiteRoomHandler.HandleAsync))]
public static class AutopilotRestSitePatch
{
    private const string RoomPath = "/root/Game/RootSceneContainer/Run/RoomContainer/RestSiteRoom";

    public static bool Prefix(Rng random, CancellationToken ct, ref Task __result)
    {
        if (!Autopilot.SessionActive)
        {
            return true;
        }
        __result = HandleRestSite(random, ct);
        return false;
    }

    private static async Task HandleRestSite(Rng random, CancellationToken ct)
    {
        AutoSlayLog.Action("Waiting for rest site room");
        Node root = ((SceneTree)Engine.GetMainLoop()).Root;
        NRestSiteRoom room = await WaitHelper.ForNode<NRestSiteRoom>(root, RoomPath, ct);
        Assembly gameAssembly = typeof(RestSiteRoomHandler).Assembly;
        List<NRestSiteButton> buttons = UiHelper.FindAll<NRestSiteButton>(room)
            .Where(b => b.Option.IsEnabled && b.Option.GetType().Assembly == gameAssembly)
            .ToList();
        NRestSiteButton? choice = buttons.FirstOrDefault(b => b.Option is HealRestSiteOption)
            ?? (buttons.Count > 0 ? random.NextItem(buttons) : null);
        NProceedButton proceed = room.ProceedButton;
        if (choice == null)
        {
            AutoSlayLog.Warn("Autopilot: no base-game rest site option, proceeding");
            await UiHelper.Click(proceed);
            return;
        }
        AutoSlayLog.Action("Autopilot selecting rest site option: " + choice.Option.GetType().Name);
        await UiHelper.Click(choice);
        await WaitHelper.Until(
            () => proceed.IsEnabled || (NOverlayStack.Instance?.ScreenCount ?? 0) > 0,
            ct, TimeSpan.FromSeconds(10L), "Rest site option did not respond");
        if ((NOverlayStack.Instance?.ScreenCount ?? 0) > 0)
        {
            AutoSlayLog.Action("Overlay screen detected, deferring proceed to drain loop");
            return;
        }
        AutoSlayLog.Action("Clicking proceed");
        await UiHelper.Click(proceed);
    }
}

// Skip shops: nothing there helps against 1-HP enemies. Leave right away.
[HarmonyPatch(typeof(ShopRoomHandler), nameof(ShopRoomHandler.HandleAsync))]
public static class AutopilotSkipShopPatch
{
    public static bool Prefix(CancellationToken ct, ref Task __result)
    {
        if (!Autopilot.SessionActive)
        {
            return true;
        }
        __result = LeaveShop(ct);
        return false;
    }

    private static async Task LeaveShop(CancellationToken ct)
    {
        AutoSlayLog.Action("Waiting for shop room");
        await WaitHelper.Until(() => NMerchantRoom.Instance?.Visible ?? false, ct, null, "Merchant room not found");
        AutoSlayLog.Action("Autopilot skipping shop");
        await UiHelper.Click(NMerchantRoom.Instance!.ProceedButton);
    }
}
