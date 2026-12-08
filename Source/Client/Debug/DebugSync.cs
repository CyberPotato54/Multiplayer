using HarmonyLib;
using LudeonTK;
using Multiplayer.Client.Patches;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using RimWorld;
using RimWorld.Planet;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{
    static class DebugSync
    {
        private static int currentPlayer;
        public static int currentHash;

        public static PlayerDebugState CurrentPlayerState =>
            Multiplayer.game.playerDebugState.GetOrAddNew(currentPlayer == -1 ? Multiplayer.session.playerId : currentPlayer);

        public static void HandleCmd(ByteReader data)
        {
            currentPlayer = data.ReadInt32();
            var source = (DebugSource)data.ReadInt32();
            int cursorX = data.ReadInt32();
            int cursorZ = data.ReadInt32();

            if (Multiplayer.MapContext != null)
                MouseCellPatch.result = new IntVec3(cursorX, 0, cursorZ);
            else
                MouseTilePatch.result = cursorX;

            currentHash = data.ReadInt32();
            var path = data.ReadStringNullable();

            var state = Multiplayer.game.playerDebugState.GetOrAddNew(currentPlayer);

            var prevTool = DebugTools.curTool;
            DebugTools.curTool = state.tool;

            List<object> prevSelected = Find.Selector.selected;
            List<WorldObject> prevWorldSelected = Find.WorldSelector.selected;

            Find.Selector.selected = new List<object>();
            FieldRefs.worldSelected(Find.WorldSelector) = new List<WorldObject>();

            int selectedId = data.ReadInt32();

            if (Multiplayer.MapContext != null)
            {
                var thing = Multiplayer.ThingsById.GetValueSafe(selectedId);
                if (thing != null)
                    Find.Selector.selected.Add(thing);
            }
            else
            {
                var obj = Find.WorldObjects.AllWorldObjects.FirstOrDefault(w => w.ID == selectedId);
                if (obj != null)
                    Find.WorldSelector.selected.Add(obj);
            }

            Log.Message($"Debug tool {source} ({cursorX}, {cursorZ}) {currentHash} {path}");

            // A global command of an action that reads Find.CurrentMap runs with no current map on every PC, so each PC
            // takes the sender's world path (Add Game Condition adds to the world). The view is put back in the finally.
            bool pinnedNoMap = false;
            sbyte prevMapIndex = 0;
            var prevWantedMode = WorldRenderMode.None;
            var prevLastRenderMode = WorldRenderMode.None;

            try
            {
                if (source == DebugSource.Tree)
                {
                    var node = RecreateGraphAndGetNode(path);
                    if (node != null)
                    {
                        if (Multiplayer.MapContext == null && DebugCommandScopePolicy.ReadsCurrentMap(path))
                        {
                            pinnedNoMap = true;
                            prevMapIndex = Current.Game.currentMapIndex;
                            prevWantedMode = Find.World.renderer.wantedMode;
                            prevLastRenderMode = WorldRenderModePatch.LastRenderMode;
                            Current.Game.currentMapIndex = -1;
                        }

                        node.Enter(null);
                        if (node.actionType is DebugActionType.ToolMap or DebugActionType.ToolWorld or DebugActionType.ToolMapForPawns)
                        {
                            DebugTools.curTool.clickAction();
                            DebugTools.curTool = null;
                        }
                    }
                }
                else if (source == DebugSource.Lister)
                {
                    var options = state.currentData as List<DebugMenuOption> ?? new List<DebugMenuOption>();
                    options.FirstOrDefault(o => o.Hash() == currentHash).method?.Invoke();
                }
                else if (source == DebugSource.Tool)
                {
                    DebugTools.curTool?.clickAction();
                }
                else if (source == DebugSource.FloatMenu)
                {
                    (state.currentData as List<FloatMenuOption>)?.FirstOrDefault(o => o.Hash() == currentHash)?.action();
                }
                else if (source == DebugSource.Targeter)
                {
                    var targetCell = new IntVec3(cursorX, 0, cursorZ);
                    var handleTargetSelected = (state.currentData as Action<LocalTargetInfo>);

                    handleTargetSelected?.Invoke(new LocalTargetInfo(targetCell));
                }
            }
            finally
            {
                if (pinnedNoMap)
                {
                    Current.Game.currentMapIndex = prevMapIndex;
                    Find.World.renderer.wantedMode = prevWantedMode;
                    WorldRenderModePatch.LastRenderMode = prevLastRenderMode;
                }

                if (TickPatch.currentExecutingCmdIssuedBySelf && DebugTools.curTool != null && DebugTools.curTool != state.tool)
                {
                    var map = Multiplayer.MapContext;
                    prevTool = new DebugTool(DebugTools.curTool.label, () =>
                    {
                        SendCmd(DebugSource.Tool, 0, null, map);
                    }, DebugTools.curTool.onGUIAction);
                }

                state.tool = DebugTools.curTool;
                DebugTools.curTool = prevTool;

                MouseCellPatch.result = null;
                MouseTilePatch.result = null;
                Find.Selector.selected = prevSelected;
                FieldRefs.worldSelected(Find.WorldSelector) = prevWorldSelected;

                currentHash = 0;
                currentPlayer = -1;
            }
        }

        public static void SendCmd(DebugSource source, int hash, string path, Map map, IntVec3? forcedCell = null)
        {
            var writer = new LoggingByteWriter();
            writer.Log.Node($"Debug tool {source}, map {map.ToStringSafe()}");
            int cursorX = 0, cursorZ = 0;

            if (forcedCell.HasValue)
            {
                cursorX = forcedCell.Value.x;
                cursorZ = forcedCell.Value.z;
            }
            else if (map != null)
            {
                cursorX = UI.MouseCell().x;
                cursorZ = UI.MouseCell().z;
            }
            else
            {
                cursorX = GenWorld.MouseTile(false);
            }

            writer.WriteInt32(Multiplayer.session.playerId);
            writer.WriteInt32((int)source);
            writer.WriteInt32(cursorX);
            writer.WriteInt32(cursorZ);
            writer.WriteInt32(hash);
            writer.WriteString(path);

            if (map != null)
                writer.WriteInt32(Find.Selector.SingleSelectedThing?.thingIDNumber ?? -1);
            else
                writer.WriteInt32(Find.WorldSelector.SingleSelectedObject?.ID ?? -1);

            Multiplayer.WriterLog.AddCurrentNode(writer);

            int mapId = map?.uniqueID ?? ScheduledCommand.Global;
            if (!Multiplayer.GhostMode)
                Multiplayer.Client.SendCommand(CommandType.DebugTools, mapId, writer.ToArray());
        }

        // From Dialog_Debug.GetNode
        private static DebugActionNode RecreateGraphAndGetNode(string path)
        {
            // Every PC builds the path's children inside the command, so a child getter's test run draws the same map
            // random numbers on every PC (the HOLD3 desync, Q-report 9.1).
            Multiplayer.game.rootDebugActionNode = null;
            TrySetupNodeGraph();

            DebugActionNode curNode = Multiplayer.game.rootDebugActionNode;
            string[] pathParts = path.Split('\\');
            for (int i = 0; i < pathParts.Length; i++)
            {
                DebugActionNode node = curNode.children.FirstOrDefault(n => n.LabelAndCategory() == pathParts[i]);
                if (node == null)
                    return null;
                curNode = node;
                curNode.TrySetupChildren();
            }
            return curNode;
        }

        // From Dialog_Debug.TrySetupNodeGraph
        private static void TrySetupNodeGraph()
        {
            if (Multiplayer.game.rootDebugActionNode != null)
                return;

            var rootNode = Multiplayer.game.rootDebugActionNode = new DebugActionNode("Root");
            foreach (DebugTabMenuDef allDef in DefDatabase<DebugTabMenuDef>.AllDefs)
                DebugTabMenu.CreateMenu(allDef, null, rootNode).InitActions(rootNode);
        }

        public static string LabelAndCategory(this DebugActionNode node)
        {
            return $"{node.label}@{node.category}";
        }

        public static string NodePath(this DebugActionNode node)
        {
            if (node.parent is { IsRoot: false })
                return node.parent.NodePath() + "\\" + LabelAndCategory(node);

            return LabelAndCategory(node);
        }

        public static bool ShouldHandle()
        {
#if DEBUG
            return !Event.current.shift;
#else
            return true;
#endif
        }
    }

    public class PlayerDebugState
    {
        public object currentData;
        public DebugTool tool;
    }

    public enum DebugSource
    {
        Tree,
        Lister,
        Tool,
        FloatMenu,
        Targeter
    }

    [HarmonyPatch]
    static class DebugExecuteDropPodRaidAtLocation
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(Targeter),
                nameof(Targeter.BeginTargeting),
                [
                typeof(TargetingParameters), typeof(Action<LocalTargetInfo>),
                typeof(Pawn), typeof(Action), typeof(Texture2D), typeof(bool)
                ]);
        }

        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static bool Prefix(ref Action<LocalTargetInfo> action)
        {
            if (Multiplayer.Client == null) return true;
            if (!Multiplayer.ExecutingCmdDebugTool) return true;
            if (!DebugWindowPolicy.Wraps(Multiplayer.GameComp.debugMode, TickPatch.currentExecutingCmdType)) return true;
            if (!DebugSync.ShouldHandle()) return true;

            DebugSync.CurrentPlayerState.currentData = action;

            if (Multiplayer.ExecutingCmds && !TickPatch.currentExecutingCmdIssuedBySelf)
                return false;

            action = targetInfo =>
            {
                DebugSync.SendCmd(DebugSource.Targeter, 0, null, null, targetInfo.Cell);
            };

            return true;
        }
    }

    // Vanilla's "Do incident" family asks the private DebugActionsIncidents.GetTarget, which reads the
    // executing PC's view: the world while WorldSelected, else Find.CurrentMap. A PC in the world view, or a joiner
    // with no map yet, then fired the incident at the world where the sender fired it at a map, and the PCs
    // diverged. While a debug command runs, the target comes from the command: its map, else the world object the
    // command rebuilt as the selection, else the world (DebugIncidentTargetPolicy).
    [HarmonyPatch]
    static class DebugIncidentTargetPatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.DeclaredMethod(typeof(DebugActionsIncidents), "GetTarget")
            ?? throw new MissingMethodException("DebugActionsIncidents.GetTarget is gone; the incident target of a synced debug command is no longer pinned");

        static bool Prefix(ref IIncidentTarget __result)
        {
            if (Multiplayer.Client == null || !Multiplayer.ExecutingCmdDebugTool) return true;

            var selected = Find.WorldSelector.SingleSelectedObject as IIncidentTarget;
            switch (DebugIncidentTargetPolicy.Decide(Multiplayer.MapContext != null, selected != null))
            {
                case DebugIncidentTarget.Map:
                    __result = Multiplayer.MapContext;
                    break;
                case DebugIncidentTarget.SelectedWorldObject:
                    __result = selected;
                    break;
                default:
                    __result = Find.World;
                    break;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(DebugActionNode), nameof(DebugActionNode.Enter))]
    static class DebugActionNodeEnter
    {
        static void Prefix(DebugActionNode __instance)
        {
            if (Multiplayer.Client != null && __instance.action is { Target: not MpDebugAction } &&
                __instance.category != MpDebugActions.MultiplayerLocalCategory)
                __instance.action = new MpDebugAction { node = __instance, original = __instance.action }.Action;
        }

        static void Postfix(DebugActionNode __instance)
        {
            // Other actionTypes get handled by the Prefix
            if (Multiplayer.Client != null && __instance.actionType == DebugActionType.ToolMapForPawns)
                DebugTools.curTool.clickAction = new MpDebugAction { node = __instance, original = DebugTools.curTool.clickAction }.Action;
        }

        class MpDebugAction
        {
            public DebugActionNode node;
            public Action original;

            // A global command sets no map index, so an action that reads Find.CurrentMap would read each PC's own view.
            // The sender's current map goes with the command for those actions even from the world view; a sender with no
            // map stays global (DebugCommandScopePolicy).
            public void Action()
            {
                if (Multiplayer.Client == null || Multiplayer.ExecutingCmds || !DebugSync.ShouldHandle())
                    original();
                else if (DebugCommandScopePolicy.Decide(
                             node.NodePath(),
                             Find.CurrentMap != null,
                             WorldRendererUtility.WorldSelected
                         ) == DebugCommandScope.Refuse)
                    Messages.Message(DebugCommandScopeTexts.OpenAMapFirst, MessageTypeDefOf.RejectInput, false);
                else
                    DebugSync.SendCmd(
                        DebugSource.Tree,
                        0,
                        node.NodePath(),
                        DebugCommandScopePolicy.Decide(
                            node.NodePath(),
                            Find.CurrentMap != null,
                            WorldRendererUtility.WorldSelected
                        ) == DebugCommandScope.Map ? Find.CurrentMap : null
                    );
            }
        }
    }

    [HarmonyPatch(typeof(WindowStack), nameof(WindowStack.Add))]
    static class DebugListerAddPatch
    {
        static bool Prefix(Window window)
        {
            if (Multiplayer.Client == null) return true;
            if (!Multiplayer.ExecutingCmds) return true;
            if (!DebugWindowPolicy.Wraps(Multiplayer.GameComp.debugMode, TickPatch.currentExecutingCmdType)) return true;
            if (!DebugSync.ShouldHandle()) return true;

            bool keepOpen = TickPatch.currentExecutingCmdIssuedBySelf;
            var map = Multiplayer.MapContext;

            if (window is Dialog_DebugOptionListLister lister)
            {
                var origOptions = lister.options;

                if (keepOpen)
                {
                    lister.options = new List<DebugMenuOption>();

                    foreach (var opt in origOptions)
                    {
                        int hash = opt.Hash();
                        lister.options.Add(new DebugMenuOption(
                            opt.label,
                            opt.mode,
                            () => DebugSync.SendCmd(DebugSource.Lister, hash, null, map)
                        ));
                    }
                }

                DebugSync.CurrentPlayerState.currentData = origOptions;
                return keepOpen;
            }

            if (window is FloatMenu menu)
            {
                var origOptions = menu.options;

                if (keepOpen)
                {
                    menu.options = new List<FloatMenuOption>();

                    foreach (var option in origOptions)
                    {
                        var copy = new FloatMenuOption(option.labelInt, option.action);
                        int hash = copy.Hash();
                        copy.action = () => DebugSync.SendCmd(DebugSource.FloatMenu, hash, null, map);
                        menu.options.Add(copy);
                    }
                }

                DebugSync.CurrentPlayerState.currentData = origOptions;
                return keepOpen;
            }

            return true;
        }

        public static int Hash(this FloatMenuOption opt)
        {
            return Gen.HashCombineInt(GenText.StableStringHash(opt.action.Method.MethodDesc()), GenText.StableStringHash(opt.labelInt));
        }

        public static int Hash(this DebugMenuOption opt)
        {
            return Gen.HashCombineInt(GenText.StableStringHash(opt.method.Method.MethodDesc()), GenText.StableStringHash(opt.label));
        }
    }

}
