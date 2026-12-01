using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Presence;
using Multiplayer.Client.Persistent;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Multiplayer.Client.AsyncTime;


[HarmonyPatch(typeof(GlobalControlsUtility), nameof(GlobalControlsUtility.DoTimespeedControls))]
public static class TimeControlPatch
{
    private static TimeVote[] GameSpeeds = { TimeVote.Paused, TimeVote.Normal, TimeVote.Fast, TimeVote.Superfast };

    private static bool ShouldReset => Event.current.shift && Multiplayer.GameComp.IsLowestWins;

    internal static ITickable Tickable =>
        !WorldRendererUtility.WorldSelected && Multiplayer.GameComp.asyncTime
            ? Find.CurrentMap.AsyncTime()
            : Multiplayer.AsyncWorldTime;

    // The map the controls show; null when they show the world tickable. The visit link routes a map's speed input
    // and reads its votes over its group (TimeControlRouting, Task 20); the world view is not routed.
    private static Map ViewedMap => (Tickable as AsyncTimeComp)?.map;

    private static TimeVote CurTimeSpeedGame =>
        (TimeVote)(Multiplayer.IsReplay ? TickPatch.replayTimeSpeed : Tickable.DesiredTimeSpeed);

    // Under LowestWins: the local player's vote for the id their input names.
    private static TimeVote? CurTimeSpeedUI =>
        Multiplayer.IsReplay ? (TimeVote?)TickPatch.replayTimeSpeed :
        Multiplayer.GameComp.IsLowestWins
            ? Multiplayer.GameComp.LocalPlayerDataOrNull?.GetTimeVoteOrNull(TimeControlRouting.TargetFor(ViewedMap))
            : (TimeVote?)Tickable.DesiredTimeSpeed;

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        foreach (var inst in insts)
        {
            if (inst.operand as MethodInfo == AccessTools.Method(typeof(TimeControls), nameof(TimeControls.DoTimeControlsGUI)))
                inst.operand = AccessTools.Method(typeof(TimeControlPatch), nameof(DoTimeControlsGUI));

            yield return inst;

            if (inst.operand as ConstructorInfo == AccessTools.Constructor(typeof(Rect),
                    new[] { typeof(float), typeof(float), typeof(float), typeof(float) }))
            {
                yield return new CodeInstruction(OpCodes.Ldloca_S, 1);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TimeControlPatch), nameof(ModifyRect)));
            }
        }
    }

    static void ModifyRect(ref Rect timerRect)
    {
        // Make space for time speed vote summary
        if (Multiplayer.Client != null && Multiplayer.GameComp.IsLowestWins)
            timerRect.yMin -= TimeControls.TimeButSize.y;
    }

    // Based on TimeControls.DoTimeControlsGUI
    private static void DoTimeControlsGUI(Rect timerRect)
    {
        if (Multiplayer.Client == null)
        {
            TimeControls.DoTimeControlsGUI(timerRect);
            return;
        }

        Widgets.BeginGroup(timerRect);
        Rect rect = new Rect(0f, 0f, TimeControls.TimeButSize.x, TimeControls.TimeButSize.y);

        if (AnyVotes(TimeControlRouting.VoteIdsFor(ViewedMap)))
        {
            var descRect = rect.Down(TimeControls.TimeButSize.y).Width(timerRect.width);

            Widgets.DrawHighlightIfMouseover(descRect);
            TooltipHandler.TipRegion(descRect, new TipSignal(
                MpUtil.TranslateWithDoubleNewLines("MpLowestWinsButtonsDesc", 3) + VoteCountDetailed(),
                483922
            ));

            if (Widgets.ButtonInvisible(descRect, false) && ShouldReset && Multiplayer.LocalServer != null)
                SendTimeVote(TimeVote.ResetTickable);
        }

        foreach (var speed in GameSpeeds)
        {
            if (Widgets.ButtonImage(rect, TexButton.SpeedButtonTextures[(uint)speed]))
            {
                // todo Move the host check to the server?
                if (ShouldReset && Multiplayer.LocalServer != null)
                    SendTimeVote(TimeVote.ResetTickable);
                else if (speed == TimeVote.Paused)
                    SendTimeVote(TogglePaused(CurTimeSpeedUI));
                else
                    SendTimeVote(speed);
            }

            if (speed == CurTimeSpeedGame)
                GUI.DrawTexture(rect, TexUI.HighlightTex);

            if (Multiplayer.GameComp.IsLowestWins)
                using (MpStyle.Set(TextAnchor.MiddleCenter))
                    Widgets.Label(rect.Down(TimeControls.TimeButSize.y), VoteCountLabel(speed));

            rect.x += rect.width;
        }

        float normalSpeed = Tickable.ActualRateMultiplier(TimeSpeed.Normal);
        float fastSpeed = Tickable.ActualRateMultiplier(TimeSpeed.Fast);

        if (normalSpeed == 0f) // Completely paused
            Widgets.DrawLineHorizontal(rect.width, rect.height / 2f, rect.width * 3f);
        else if (normalSpeed == fastSpeed) // Slowed down
            Widgets.DrawLineHorizontal(rect.width * 2f, rect.height / 2f, rect.width * 2f);

        HeldLockUi.Mark(new Rect(0f, 0f, TimeControls.TimeButSize.x * GameSpeeds.Length, TimeControls.TimeButSize.y), ViewedMap);
        var speedReason = SpeedReason.Of(SpeedFactsReader.Read(Tickable));
        if (speedReason != null)
            TooltipHandler.TipRegion(new Rect(0f, 0f, TimeControls.TimeButSize.x * GameSpeeds.Length, TimeControls.TimeButSize.y),
                new TipSignal(speedReason, 774230));
        Widgets.EndGroup();
        GenUI.AbsorbClicksInRect(timerRect);
        UIHighlighter.HighlightOpportunity(timerRect, "TimeControls");

        DoTimeControlsHotkeys();
    }

    private static void DoTimeControlsHotkeys()
    {
        if (Event.current.type != EventType.KeyDown)
            return;

        // Prevent multiple players changing the speed too quickly
        if (Time.realtimeSinceStartup - AsyncWorldTimeComp.lastSpeedChange < 0.4f)
            return;

        if (KeyBindingDefOf.TogglePause.KeyDownEvent)
        {
            SendTimeVote(ShouldReset ? TimeVote.PlayerResetTickable : TogglePaused(CurTimeSpeedUI));
            if (ShouldReset)
                prePauseTimeSpeed = null;
        }

        if (!Find.WindowStack.WindowsForcePause)
        {
            if (KeyBindingDefOf.TimeSpeed_Normal.KeyDownEvent)
                SendTimeVote(TimeVote.Normal);

            if (KeyBindingDefOf.TimeSpeed_Fast.KeyDownEvent)
                SendTimeVote(TimeVote.Fast);

            if (KeyBindingDefOf.TimeSpeed_Superfast.KeyDownEvent)
                SendTimeVote(TimeVote.Superfast);

            if (KeyBindingDefOf.TimeSpeed_Slower.KeyDownEvent && CurTimeSpeedUI != null && CurTimeSpeedUI != TimeVote.Paused)
                SendTimeVote(CurTimeSpeedUI.Value - 1);

            if (KeyBindingDefOf.TimeSpeed_Faster.KeyDownEvent && CurTimeSpeedUI != null && (TimeSpeed)CurTimeSpeedUI < TimeSpeed.Superfast)
                SendTimeVote(CurTimeSpeedUI.Value + 1);
        }

        if (Prefs.DevMode)
        {
            if (KeyBindingDefOf.TimeSpeed_Ultrafast.KeyDownEvent)
                SendTimeVote(TimeVote.Ultrafast);

            // Only for replaying
            if (KeyBindingDefOf.Dev_TickOnce.KeyDownEvent && CurTimeSpeedGame == TimeVote.Paused)
            {
                DoSingleTick();
                SoundDefOf.Clock_Stop.PlayOneShotOnCamera();
            }
        }
    }

    // The vote display reads the votes stored under any of the ids (the viewed map's visit link group, Task 20) and
    // counts each player once, at their lowest vote over them.
    static bool AnyVotes(IReadOnlyList<int> ids)
    {
        return Multiplayer.GameComp.playerData.Values
            .Any(p => VisitLinkRouting.PlayerVote(p.AllTimeVotes, ids) != null);
    }

    static IEnumerable<string> PlayerVotes(IReadOnlyList<int> ids, TimeVote vote)
    {
        return Multiplayer.GameComp.playerData
            .Where(p => VisitLinkRouting.PlayerVote(p.Value.AllTimeVotes, ids) == vote)
            .Select(p => Multiplayer.session.GetPlayerInfo(p.Key)?.username)
            .AllNotNull();
    }

    static string VoteCountLabel(TimeVote speed)
    {
        int votes = PlayerVotes(TimeControlRouting.VoteIdsFor(ViewedMap), speed).Count();
        if (votes == 0) return "";
        return (CurTimeSpeedUI == speed ? $"{votes} ▲" : $"{votes}");
    }

    static string VoteCountDetailed()
    {
        var ids = TimeControlRouting.VoteIdsFor(ViewedMap);
        if (!AnyVotes(ids)) return "";
        var result = "\n";
        for (var speed = TimeVote.Paused; speed <= TimeVote.Ultrafast; speed++)
        {
            var players = PlayerVotes(ids, speed).JoinStringsAtMost();
            if (!players.NullOrEmpty())
                result += $"\n{speed}: {players}";
        }
        return result;
    }

    public static TimeVote? prePauseTimeSpeed;

    private static TimeVote TogglePaused(TimeVote? fromSpeed)
    {
        if (fromSpeed == null)
        {
            if (CurTimeSpeedGame != TimeVote.Paused)
            {
                prePauseTimeSpeed = CurTimeSpeedGame;
                return TimeVote.Paused;
            }

            var lowestNotPaused = Multiplayer.GameComp.GetLowestTimeVote(Tickable.TickableId, true);
            if (lowestNotPaused != TimeSpeed.Paused)
                return (TimeVote)lowestNotPaused;
        }

        if (fromSpeed != null && fromSpeed != TimeVote.Paused)
        {
            prePauseTimeSpeed = fromSpeed;
            return TimeVote.Paused;
        }

        if (prePauseTimeSpeed != null && prePauseTimeSpeed != fromSpeed)
            return prePauseTimeSpeed.Value;

        return TimeVote.Normal;
    }

    private static void SendTimeVote(TimeVote vote)
    {
        if (Multiplayer.IsReplay)
            TickPatch.replayTimeSpeed = (TimeSpeed)vote;

        // Task 20: while the viewed map is linked, the button and the hotkeys name the player's own map of its group.
        var target = TimeControlRouting.TargetFor(ViewedMap);
        if (vote != CurTimeSpeedUI)
            if (Multiplayer.GameComp.IsLowestWins)
                Multiplayer.Client.SendCommand(CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)vote, target);
            else
                MpTimeControls.SendTimeChange(Tickable, target, (TimeSpeed)vote);

        if (Event.current.type == EventType.KeyDown)
            Event.current.Use();

        TimeControls.PlaySoundOf(vote >= TimeVote.PlayerResetTickable ? TimeSpeed.Paused : (TimeSpeed)vote);
    }

    private static void DoSingleTick()
    {
        if (TickPatch.Timer < TickPatch.tickUntil)
        {
            var replaySpeed = TickPatch.replayTimeSpeed;
            TickPatch.replayTimeSpeed = TimeSpeed.Normal;
            TickPatch.ticksToRun = 1;

            TickPatch.DoUpdate(out _);

            TickPatch.ticksToRun = 0;
            TickPatch.replayTimeSpeed = replaySpeed;
        }
    }
}

[HarmonyPatch(typeof(ColonistBar), nameof(ColonistBar.ShowGroupFrames), MethodType.Getter)]
static class AlwaysShowColonistBarFrames
{
    static void Postfix(ref bool __result)
    {
        if (Multiplayer.Client == null) return;
        __result = true;
    }
}


[HarmonyPatch(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI))]
public static class ColonistBarTimeControl
{
    public static Color normalBgColor = new Color(0.5f, 0.5f, 0.5f, 0.4f);
    public static Color pauseBgColor = new Color(1f, 0.5f, 0.5f, 0.4f);
    public static float btnWidth = TimeControls.TimeButSize.x;
    public static float btnHeight = TimeControls.TimeButSize.y;

    private static Dictionary<Vector2, float> flashDict = new Dictionary<Vector2, float>();
    private static float flashInterval = 6f;
    private static Color flashColor = Color.red;

    private static bool IsSpectator =>
        Multiplayer.Client != null &&
        Multiplayer.RealPlayerFaction == Multiplayer.WorldComp.spectatorFaction;

    static bool Prefix(ref bool __state)
    {
        if (IsSpectator)
            return false;

        if (Event.current.type is EventType.MouseDown or EventType.MouseUp)
        {
            DrawButtons();
            __state = true;
        }

        return true;
    }

    static void Postfix(bool __state)
    {
        if (!__state && !IsSpectator)
            DrawButtons();
    }

    static void DrawButtons()
    {
        if (Multiplayer.Client == null) return;

        ColonistBar bar = Find.ColonistBar;
        if (!bar.Visible || bar.Entries.Count == 0) return;

        int curGroup = -1;
        foreach (var entry in bar.Entries)
        {
            if (curGroup == entry.group) continue;

            ITickable entryTickable = entry.map?.AsyncTime();
            if (entryTickable == null) entryTickable = Multiplayer.AsyncWorldTime;

            Rect groupBar = bar.drawer.GroupFrameRect(entry.group);
            float drawXPos = groupBar.x;
            Color bgColor = (entryTickable.ActualRateMultiplier(TimeSpeed.Normal) == 0f) ? pauseBgColor : normalBgColor;
            Vector2 flashPos = new Vector2(drawXPos + btnWidth / 2, groupBar.yMax + btnHeight / 2);

            if (Multiplayer.GameComp.asyncTime)
            {
                Rect button = new Rect(drawXPos, groupBar.yMax, btnWidth, btnHeight);

                if (entry.map != null)
                {
                    MpTimeControls.TimeControlButton(button, bgColor, entryTickable);
                    HeldLockUi.Mark(button, entry.map);
                    drawXPos += TimeControls.TimeButSize.x;
                }
                else if (entryTickable.ActualRateMultiplier(TimeSpeed.Normal) == 0f)
                {
                    MpTimeControls.TimeIndicateBlockingPause(button, bgColor);
                    drawXPos += TimeControls.TimeButSize.x;
                }
            }
            else if (entryTickable.TickRateMultiplier(TimeSpeed.Normal) == 0f)
            {
                Rect button = new Rect(drawXPos, groupBar.yMax, btnWidth, btnHeight);
                MpTimeControls.TimeIndicateBlockingPause(button, bgColor);
                drawXPos += TimeControls.TimeButSize.x;

                float pauseTime = flashDict.GetValueOrDefault(flashPos);
                if (flashDict.ContainsKey(flashPos))
                {
                    // Draw flash for ongoing blocking pause
                    DrawPauseFlash(flashPos);
                }
                else
                {
                    // There is a new blocking pause
                    flashDict.Add(flashPos, Time.time);
                }
            }

            if (entryTickable.ActualRateMultiplier(TimeSpeed.Normal) != 0f && flashDict.ContainsKey(flashPos))
            {
                // No longer any blocking pauses, stop flashing here
                flashDict.Remove(flashPos);
            }

            List<FloatMenuOption> options = GetBlockingWindowOptions(entry, entryTickable);
            if (!options.NullOrEmpty())
                DrawWindowShortcuts(new Rect(drawXPos, groupBar.yMax, 70, btnHeight), bgColor, options);

            curGroup = entry.group;
        }
    }

    static void DrawWindowShortcuts(Rect button, Color bgColor, List<FloatMenuOption> options)
    {
        Widgets.DrawRectFast(button, bgColor);

        using (MpStyle.Set(GameFont.Tiny))
            if (Widgets.ButtonText(button, "MpDialogsButton".Translate()))
                Find.WindowStack.Add(new FloatMenu(options));
    }

    static List<FloatMenuOption> GetBlockingWindowOptions(ColonistBar.Entry entry, ITickable tickable)
    {
        var result = new List<FloatMenuOption>();

        foreach (var s in Multiplayer.WorldComp.sessionManager.AllSessions
                     .ConcatIfNotNull(entry.map?.MpComp().sessionManager.AllSessions))
        {
            try
            {
                var open = s.GetBlockingWindowOptions(entry);
                if (open == null) continue;

                result.Add(open);

                if (SessionCancel.RowFor(s).Entry == SessionCancelEntry.Cancel)
                {
                    var label = open.Label;
                    result.Add(new FloatMenuOption(SessionCancelRules.MenuLabel(label),
                        () => SessionCancel.AskCancel(s, label)));
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce($"Dialogs menu: {s.GetType().Name} failed: {e}", s.GetType().FullName.GetHashCode());
            }
        }

        return result;
    }

    static void SwitchToMapOrWorld(Map map)
    {
        if (map == null)
        {
            Find.World.renderer.wantedMode = WorldRenderMode.Planet;
        }
        else
        {
            if (WorldRendererUtility.WorldSelected) CameraJumper.TryHideWorld();
            Current.Game.CurrentMap = map;
        }
    }

    static void DrawPauseFlash(Vector2 pos)
    {
        float pauseTime = flashDict.GetValueOrDefault(pos);
        float pauseDuration = Time.time - pauseTime;

        // Only flash at flashInterval from the time the blocking pause began
        if (pauseDuration > 0f && pauseDuration % flashInterval < 1f)
        {
            GenUI.DrawFlash(pos.x, pos.y, UI.screenWidth * 0.6f, Pulser.PulseBrightness(1f, 1f, pauseDuration) * 0.4f, flashColor);
        }
    }
}

[HarmonyPatch(typeof(MainButtonWorker), nameof(MainButtonWorker.DoButton))]
static class MainButtonWorldTimeControl
{
    static void Prefix(MainButtonWorker __instance, Rect rect, ref Rect? __state)
    {
        if (Multiplayer.Client == null) return;
        if (__instance.def != MainButtonDefOf.World) return;
        if (__instance.Disabled) return;
        if (Find.CurrentMap == null) return;
        if (!Multiplayer.GameComp.asyncTime) return;

        Rect button = new Rect(rect.xMax - TimeControls.TimeButSize.x - 5f,
            rect.y + (rect.height - TimeControls.TimeButSize.y) / 2f, TimeControls.TimeButSize.x,
            TimeControls.TimeButSize.y);
        __state = button;

        if (Event.current.type is EventType.MouseDown or EventType.MouseUp)
            MpTimeControls.TimeControlButton(__state.Value, ColonistBarTimeControl.normalBgColor, Multiplayer.AsyncWorldTime);
    }

    static void Postfix(MainButtonWorker __instance, Rect? __state)
    {
        if (__state == null) return;

        if (Event.current.type == EventType.Repaint)
            MpTimeControls.TimeControlButton(__state.Value, ColonistBarTimeControl.normalBgColor, Multiplayer.AsyncWorldTime);
    }
}

static class MpTimeControls
{
    public static void TimeIndicateBlockingPause(Rect button, Color bgColor)
    {
        Widgets.DrawRectFast(button, bgColor);
        Widgets.ButtonImage(button, TexButton.SpeedButtonTextures[0], doMouseoverSound: false);
    }

    public static void TimeControlButton(Rect button, Color bgColor, ITickable tickable)
    {
        int speed = (int)tickable.DesiredTimeSpeed;
        if (tickable.ActualRateMultiplier(TimeSpeed.Normal) == 0f)
            speed = 0;

        Widgets.DrawRectFast(button, bgColor);
        if (Widgets.ButtonImage(button, TexButton.SpeedButtonTextures[speed]))
        {
            int dir = Event.current.button == 0 ? 1 : -1;
            SendTimeChange(tickable, TimeControlRouting.TargetFor((tickable as AsyncTimeComp)?.map),
                (TimeSpeed)GenMath.PositiveMod(speed + dir, (int)TimeSpeed.Ultrafast));
            Event.current.Use();
        }
    }

    // target is the id the input names, TimeControlRouting.TargetFor of the tickable's map (Task 20). Under LowestWins
    // a linked map's input is a vote for it, so all speed input of a linked group goes through votes (addendum 3.4
    // step 3). The world tickable ignores it.
    public static void SendTimeChange(ITickable tickable, int target, TimeSpeed newSpeed)
    {
        if (tickable is AsyncWorldTimeComp)
            Multiplayer.Client.SendCommand(CommandType.GlobalTimeSpeed, ScheduledCommand.Global, (byte)newSpeed);
        else if (tickable is AsyncTimeComp comp)
        {
            if (Multiplayer.GameComp.IsLowestWins && TimeControlRouting.IsLinked(comp.map))
                Multiplayer.Client.SendCommand(CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)newSpeed,
                    target);
            else
                Multiplayer.Client.SendCommand(CommandType.MapTimeSpeed, target, (byte)newSpeed);
        }
    }
}
