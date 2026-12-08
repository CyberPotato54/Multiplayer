using Multiplayer.Client.Guardrails;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Client.AsyncTime;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Multiplayer.Client
{
    public static class FactionSidebar
    {
        private static SidebarTabs currentTab = SidebarTabs.CreateFaction;

        private static string factionNameTextField;
        private static Color factionColor = new Color32(0x00, 0xBC, 0xD8, 255);
        private static bool setupNextMapFromTickZero;
        private static ScenarioDef chosenScenarioField = ScenarioDefOf.Crashlanded;

        // The pick that the sidebar shows, the pages use and the creation command carries. A scenario that the server blocks
        // (ODY-10) is never kept: the pick falls back to Crashlanded the moment it is read while blocked, so a player who
        // picked The Gravship while the flag was on learns at the first page, not when the command refuses at the last.
        private static ScenarioDef chosenScenario
        {
            get
            {
                if (ScenarioGuard.Effective(chosenScenarioField?.defName, UnsafeActions.Allowed, ScenarioDefOf.Crashlanded?.defName) !=
                    chosenScenarioField?.defName)
                    chosenScenarioField = ScenarioDefOf.Crashlanded;
                return chosenScenarioField;
            }
            set => chosenScenarioField = value;
        }

        /// <summary>The scenario picked on the Create Faction tab. The creation pages show it through CreationScenario;
        /// the game's own scenario stays the world's.</summary>
        internal static ScenarioDef ChosenScenario => chosenScenario;

        // The map size picked on the Create Faction tab; null until the player picks one (design-sync 2c).
        private static int? chosenMapSize;

        /// <summary>The height of the sidebar window. The Create Faction tab's rows and buttons end about 20 pixels
        /// above 370; the scenario note under the scenario button takes up to two tiny lines, and the map size row
        /// and its note take about 50 pixels.</summary>
        internal const float WindowHeight = 460f;

        /// <summary>The size the command carries: the picked one, else the world's size when the tab offers it.
        /// </summary>
        internal static int MapSizeForCommand() =>
            chosenMapSize ?? MapSizeRules.Preselect(Find.World.info.initialMapSize.x);

        private static Vector2 joinFactionScroll;

        private enum SidebarTabs
        {
            CreateFaction,
            JoinFaction
        }

        public static void DoFactionSidebarContents(Rect inRect)
        {
            // The window requested in the last frame of a session stays on the window stack for one more
            // WindowStackOnGUI, so this draw can run after StopMultiplayer. The getter Multiplayer.GameComp
            // dereferences Multiplayer.game, so the guard tests the game itself.
            if (Multiplayer.Client == null || Multiplayer.game == null)
                return;

            using var _ = MpStyle.Set(GameFont.Small);

            var tabs = new List<TabRecord>
            {
            new("MpCreateFaction".Translate(), () => currentTab = SidebarTabs.CreateFaction, currentTab == SidebarTabs.CreateFaction),
            new("MpJoinFaction".Translate(), () => currentTab = SidebarTabs.JoinFaction, currentTab == SidebarTabs.JoinFaction),
            };
            inRect.yMin += 35f;

            TabDrawer.DrawTabs(inRect, tabs);


            // The group ends in a finally, so a throw inside the tab code still pops the group's GUIClip.
            GUI.BeginGroup(new Rect(0, inRect.yMin, inRect.width, inRect.height));
            try
            {
                Rect groupRect = inRect.AtZero();
                switch (currentTab)
                {
                    case SidebarTabs.CreateFaction:
                        DrawFactionCreator(groupRect);
                        break;
                    case SidebarTabs.JoinFaction:
                        DrawFactionChooser(groupRect);
                        break;
                }
            }
            finally
            {
                GUI.EndGroup();
            }

            VisitLinkPanel.DoSidebarFooter(inRect);
        }

        private static void DrawFactionChooser(Rect inRect)
        {
            var allPlayerFactions = Find.FactionManager.AllFactions.Where(f => f.IsPlayer).Where(f => f.name != "Spectator");

            // Join Faction Headline
            inRect.yMin += 5f;
            using (MpStyle.Set(GameFont.Medium))
                Widgets.Label(inRect.Right(16), "MpJoinFaction".Translate());
            inRect.yMin += 25f + 5f;
            // END Join Faction Headline

            // Line
            float lineX = inRect.x + 16f;
            float lineY = inRect.yMin;
            float lineWidth = inRect.width - 32f;
            Widgets.DrawLineHorizontal(lineX, lineY, lineWidth);
            inRect.yMin += 5f;
            // END Line

            // Faction List
            // The 24 px at the bottom belong to the visit link line of VisitLinkPanel.DoSidebarFooter.
            Rect outRect = new Rect(0, inRect.yMin + 10, inRect.width - 16, inRect.height - 20 - 24f);
            float height = allPlayerFactions.Count() * 40;
            Rect viewRect = new Rect(0, 0, outRect.width - 16f, height);
            Widgets.BeginScrollView(outRect, ref joinFactionScroll, viewRect, true);

            float y = 0;
            int i = 0;

            foreach (var playerFaction in allPlayerFactions)
            {
                Rect entryRect = new Rect(16, y, viewRect.width, 40);
                if (i % 2 == 0)
                    Widgets.DrawAltRect(entryRect);

                using (MpStyle.Set(TextAnchor.MiddleLeft))
                    LabelWithIcon(entryRect, PlayerText.Show(playerFaction.Name), playerFaction.def.FactionIcon, playerFaction.Color, 0.6f);

                Rect joinButton = new Rect(entryRect.xMax - 75, entryRect.y + 5, 70, 40 - 10);
                if (Widgets.ButtonText(joinButton, "MpJoin".Translate()))
                {
                    var factionHome = Find.Maps.FirstOrDefault(m => m.ParentFaction == playerFaction);
                    if (factionHome != null)
                    {
                        Current.Game.CurrentMap = factionHome;
                        Find.World.renderer.wantedMode = WorldRenderMode.None;
                    }

                    Multiplayer.Client.Send(
                        new ClientSetFactionPacket(Multiplayer.session.playerId, playerFaction.loadID));
                }

                Rect locateButton = new Rect(entryRect.xMax - 110, entryRect.y+7, 24, 24);
                if (Widgets.ButtonImage(locateButton, TexButton.OpenInspector))
                {
                    var factionHomes = Find.Maps.Where(m => m.ParentFaction == playerFaction).ToList();

                    if (factionHomes.Count == 1)
                    {
                        CameraJumper.TryJumpAndSelect(factionHomes[0].Parent, CameraJumper.MovementMode.Pan);
                    }
                    else if (factionHomes.Count > 1)
                    {
                        List<FloatMenuOption> list = new();
                        foreach (Map m in factionHomes)
                        {
                            if (!m.IsPocketMap)
                            {
                                string label = m.Parent.LabelCap;
                                if (GravshipUtility.TryGetNameOfGravshipOnMap(m, out string shipName))
                                    label += " (" + shipName + ")";

                                var capturedMap = m; // <-- Closure-safe
                                list.Add(new FloatMenuOption(label, () =>
                                {
                                    CameraJumper.TryJumpAndSelect(capturedMap.Parent, CameraJumper.MovementMode.Pan);
                                },
                                capturedMap.Parent.ExpandingIcon,
                                capturedMap.Parent.ExpandingIconColor));
                            }
                        }
                        Find.WindowStack.Add(new FloatMenu(list));
                    }
                }

                TooltipHandler.TipRegion(locateButton, "MpLocateOnMap".Translate());

                y += entryRect.height;
                i++;
            }
            Widgets.EndScrollView();
            // END Faction List
        }
        private static void DrawFactionCreator(Rect inRect)
        {
            // Create Faction Headline
            inRect.yMin += 5f;
            using (MpStyle.Set(GameFont.Medium))
                Widgets.Label(inRect.Right(16), "MpCreateFaction".Translate());
            inRect.yMin += 25f + 5f;
            // END Create Faction Headline

            // Line
            float lineX = inRect.x + 16f;
            float lineY = inRect.yMin;
            float lineWidth = inRect.width - 32f;
            Widgets.DrawLineHorizontal(lineX, lineY, lineWidth);
            inRect.yMin += 5f;
            // END Line

            // Row Settings
            float rowHeight = 25f;
            float spacing = 5f;

            Rect outRect = new Rect(0, inRect.yMin + 10, inRect.width - 16, inRect.height - 20);
            Rect viewRect = new Rect(16, outRect.y, outRect.width - 16f, 300);
            // END Row Settings

            // Faction Name Row
            float fieldWidth = 160f;

            viewRect.yMin += 5f;
            Vector2 labelSize = Text.CalcSize("MpFactionName".Translate());
            float labelWidth = labelSize.x;

            Rect factionNameRowRect = new Rect(
                viewRect.x,
                viewRect.y,
                viewRect.width,
                rowHeight
            );

            Rect labelRect = new Rect(
                factionNameRowRect.x,
                factionNameRowRect.y,
                labelWidth,
                rowHeight
            );
            using (MpStyle.Set(GameFont.Small))
                Widgets.Label(labelRect, "MpFactionName".Translate());

            Rect fieldRect = new Rect(
                factionNameRowRect.xMax - fieldWidth,
                factionNameRowRect.y,
                fieldWidth,
                rowHeight
            );
            factionNameTextField = Widgets.TextField(fieldRect, factionNameTextField);

            viewRect.yMin += rowHeight + spacing;
            // END Faction Name Row

            // Faction Color Picker
            rowHeight = 24f;
            float boxSize = 24f;

            Rect colorRowRect = new Rect(viewRect.x, viewRect.y, viewRect.width, rowHeight);

            Rect colorPreviewRect = new Rect(
                colorRowRect.xMax - boxSize,
                colorRowRect.y + (rowHeight - boxSize) / 2f,
                boxSize,
                boxSize
            );

            Rect colorPreviewlabelRect = new Rect(
              colorRowRect.x,
              colorRowRect.y,
              colorRowRect.width - boxSize - spacing,
              rowHeight
            );
            using (MpStyle.Set(GameFont.Small))
                Widgets.Label(colorPreviewlabelRect, "MpFactionColor".Translate());


            Widgets.DrawBoxSolid(colorPreviewRect, factionColor);
            Widgets.DrawBox(colorPreviewRect);
            Widgets.DrawHighlightIfMouseover(colorPreviewRect);

            if (Widgets.ButtonInvisible(colorPreviewRect))
            {
                Find.WindowStack.Add(new Dialog_ChooseFactionColor(color =>
                {
                    factionColor = color;
                },factionColor));
            }
            viewRect.yMin += rowHeight + spacing;
            // END Faction Color Picker

            // Default Map Time Row
            float checkSize = 24f;
            bool asyncTimeDisabled = !Multiplayer.GameComp.asyncTime;

            StringBuilder sb = new StringBuilder();
            if (asyncTimeDisabled)
            {
                sb.Append("MpAsyncTimeDisabled".Translate());
            }
            sb.AppendLine("MpDefaultMapTimeDesc1".Translate());
            sb.AppendLine("MpDefaultMapTimeDesc2".Translate());
            sb.AppendLine("MpDefaultMapTimeDesc3".Translate());

            Rect defaultMapTimeRowRect = new Rect(viewRect.x, viewRect.y, viewRect.width, rowHeight);

            Rect checkRect = new Rect(
                defaultMapTimeRowRect.xMax - checkSize,
                defaultMapTimeRowRect.y + (rowHeight - checkSize) / 2f,
                checkSize,
                checkSize
            );

            Rect defaultMapTimelabelRect = new Rect(
                defaultMapTimeRowRect.x,
                defaultMapTimeRowRect.y,
                defaultMapTimeRowRect.width - checkSize - spacing,
                rowHeight
            );

            using (MpStyle.Set(GameFont.Small))
                Widgets.Label(defaultMapTimelabelRect, "MpDefaultMapTime".Translate());

            MpUI.Checkbox(
                checkRect.position.x,
               checkRect.position.y,
               ref setupNextMapFromTickZero,
               asyncTimeDisabled,
               checkSize);

            TooltipHandler.TipRegion(defaultMapTimeRowRect, sb.ToString());

            viewRect.yMin += rowHeight + spacing;
            // END Default Map Time Row

            // Scanerio Chooser
            rowHeight = 30f;

            Rect scenarioRect = new Rect(
                viewRect.x,
                viewRect.y,
                viewRect.width,
                rowHeight
            );

            if (Mouse.IsOver(scenarioRect))
                Widgets.DrawMenuSection(scenarioRect);
            else
                Widgets.DrawHighlight(scenarioRect);

            if (Widgets.ButtonInvisible(scenarioRect))
                OpenScenarioChooser();

            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(scenarioRect, $"{chosenScenario?.label ?? Find.Scenario.name}");
            Text.Anchor = TextAnchor.UpperLeft;

            viewRect.yMin += rowHeight + spacing;

            // The picked scenario sets the new colony's start; the world's scenario keeps the ongoing rules.
            string scenarioNote = CreationTexts.ScenarioNote(Find.Scenario.name);
            float noteHeight;
            using (MpStyle.Set(GameFont.Tiny))
            {
                noteHeight = Text.CalcHeight(scenarioNote, viewRect.width);
                Widgets.Label(new Rect(viewRect.x, viewRect.y, viewRect.width, noteHeight), scenarioNote);
            }

            viewRect.yMin += noteHeight + spacing;
            // END Scanerio Chooser

            // Map Size Row
            rowHeight = 24f;
            Rect mapSizeRowRect = new Rect(viewRect.x, viewRect.y, viewRect.width, rowHeight);
            Rect mapSizeButtonRect =
                new Rect(mapSizeRowRect.xMax - fieldWidth, mapSizeRowRect.y, fieldWidth, rowHeight);

            using (MpStyle.Set(TextAnchor.MiddleLeft))
                Widgets.Label(mapSizeRowRect, CreationTexts.MapSizeLabel);

            if (Widgets.ButtonText(mapSizeButtonRect, CreationTexts.MapSizeOption(MapSizeForCommand())))
            {
                var options = MapSizeRules.Offered
                    .Select(size => new FloatMenuOption(CreationTexts.MapSizeOption(size), () => chosenMapSize = size))
                    .ToList();
                Find.WindowStack.Add(new FloatMenu(options));
            }

            viewRect.yMin += rowHeight + spacing;

            float mapSizeNoteHeight;
            using (MpStyle.Set(GameFont.Tiny))
            {
                mapSizeNoteHeight = Text.CalcHeight(CreationTexts.MapSizeNote, viewRect.width);
                Widgets.Label(new Rect(viewRect.x, viewRect.y, viewRect.width, mapSizeNoteHeight),
                    CreationTexts.MapSizeNote);
            }

            viewRect.yMin += mapSizeNoteHeight + spacing;
            // END Map Size Row

            // Buttons
            float buttonHeight = 35f;

            Rect createFactionRect = new Rect(
                viewRect.x,
                viewRect.yMin + spacing + 5f,
                viewRect.width,
                buttonHeight
            );
            if (Widgets.ButtonText(createFactionRect, "MpSettleFaction".Translate()) && FactionCreationCanBeStarted())
            {
                OpenConfigurationPages();
            }

            Rect selectRandomSiteRect = new Rect(
                viewRect.x,
                createFactionRect.yMax + spacing + 10f,
                viewRect.width,
                buttonHeight
            );
            if (Widgets.ButtonText(selectRandomSiteRect, "MpSelectRandomSite".Translate()))
            {
                SoundDefOf.Click.PlayOneShotOnCamera(null);
                if (ModsConfig.OdysseyActive && Rand.Bool)
                {
                    Find.WorldInterface.SelectedTile = TileFinder.RandomSettlementTileFor(Find.WorldGrid.Surface, Faction.OfPlayer, true, (PlanetTile x) => x.Tile.Landmark != null);
                }
                else
                {
                    Find.WorldInterface.SelectedTile = TileFinder.RandomStartingTile();
                }
                CameraJumper.TryJumpAndSelect(new GlobalTargetInfo(Find.WorldInterface.SelectedTile), CameraJumper.MovementMode.Pan);
            }

            Rect worldFactionsRect = new Rect(
             viewRect.x,
             selectRandomSiteRect.yMax + spacing,
             viewRect.width,
             buttonHeight
            );
            if (Widgets.ButtonText(worldFactionsRect, "MpWorldFactions".Translate()))
            {
                Find.WindowStack.Add(new Dialog_FactionDuringLanding());
            }
            // END Buttons
        }

        private static void DoCreateFaction(IdeologyData chooseIdeoInfo, bool generateMap)
        {
            int playerId = Multiplayer.session.playerId;
            var prevState = Current.programStateInt;
            List<Pawn> startingPawns = new List<Pawn>();
            FactionCreationData factionCreationDto = new FactionCreationData();

            // OldComment: This is to force a sync
            // TODO: Make this clearer without a needed comment
            // LookUp Multiplayer.InInterface && Multiplayer.ShouldSync

            Current.programStateInt = ProgramState.Playing;

            try
            {
                if (Current.Game.InitData?.startingAndOptionalPawns is { } pawns)
                    for (int i = 0; i < Find.GameInitData.startingPawnCount; i++)
                    {
                        FactionCreator.SendPawn(playerId, pawns[i]);
                        startingPawns.Add(pawns[i]);
                    }

                factionCreationDto.factionName = PlayerText.NewColonyName(factionNameTextField);
                factionCreationDto.factionColor = factionColor;
                factionCreationDto.startingTile = Find.WorldInterface.SelectedTile;
                factionCreationDto.scenarioDef = chosenScenario;
                factionCreationDto.chooseIdeoInfo = chooseIdeoInfo;
                factionCreationDto.generateMap = generateMap;
                factionCreationDto.startingPossessions = GetStartingPossessions(startingPawns);
                factionCreationDto.setupNextMapFromTickZero = setupNextMapFromTickZero;
                factionCreationDto.mapSize = MapSizeForCommand();

                FactionCreator.CreateFaction(playerId, factionCreationDto);
            }
            finally
            {
                Current.programStateInt = prevState;
            }
        }

        private static void OpenScenarioChooser()
        {
            Find.WindowStack.Add(new Page_SelectScenario_Multifaction
            {
                curScen = chosenScenario?.scenario,
                onScenChosen = chosenScen =>
                {
                    var selectedDef = DefDatabase<ScenarioDef>.AllDefsListForReading.Find(def => def.scenario == chosenScen);

                    if (selectedDef != null)
                        chosenScenario = selectedDef;
                }
            });
        }
        private static void OpenConfigurationPages()
        {
            using var scenarioScope = CreationScenario.Enter();
            var gameConfigurationPages = new List<Page>();
            Page_ChooseIdeo_Multifaction ideologyConfigPage = null;
            Page_ConfigureStartingPawns pawnConfigPage = null;

            InitializeDataForGameConfigurationPages();

            ideologyConfigPage = TryGetIdeologyConfigurationPage();

            pawnConfigPage = new Page_ConfigureStartingPawns_Multifaction()
            {
                nextAct = () =>
                {
                    IdeologyData ideologyData = ideologyConfigPage?.GetIdeologyData() ?? new IdeologyData();
                    DoCreateFaction(ideologyData, true);
                }
            };

            if (ideologyConfigPage != null)
                gameConfigurationPages.Add(ideologyConfigPage);

            gameConfigurationPages.Add(pawnConfigPage);

            Find.WindowStack.Add(PageUtility.StitchedPages(gameConfigurationPages));
        }

        // The picked scenario is not set here: the pages show it inside CreationScenario's scope (design-sync 2a).
        private static void InitializeDataForGameConfigurationPages()
        {
            Current.Game.InitData = new GameInitData
            {
                startedFromEntry = true,
                gameToLoad = FactionCreator.preventSpecialCalculationPathInGenTicksTicksAbs
            };
        }

        private static List<ThingDefCount> GetStartingPossessions(List<Pawn> startingPawns)
        {
            Dictionary<Pawn, List<ThingDefCount>> allPossessions = Find.GameInitData.startingPossessions;
            List<ThingDefCount> startingPossessions = new List<ThingDefCount>();

            foreach (Pawn pawn in startingPawns)
            {
                startingPossessions.AddRange(allPossessions[pawn]);
            }

            return startingPossessions;
        }
        private static Page_ChooseIdeo_Multifaction TryGetIdeologyConfigurationPage()
        {
            Page_ChooseIdeo_Multifaction chooseIdeoPage = null;

            if (ModsConfig.IdeologyActive && !Find.IdeoManager.classicMode)
                chooseIdeoPage = new Page_ChooseIdeo_Multifaction();

            return chooseIdeoPage;
        }
        private static bool FactionCreationCanBeStarted()
        {
            var tileError = new StringBuilder();

            if (string.IsNullOrWhiteSpace(factionNameTextField))
            {
                ShowRejectInputMessage("MpEmptyFactionName".Translate());
                return false;
            }
            else if (Find.FactionManager.AllFactions.Any(f => PlayerText.Show(f.Name) == PlayerText.NewColonyName(factionNameTextField)))
            {
                ShowRejectInputMessage("MpTakenFactionName".Translate());
                return false;
            }
            else if (Find.WorldInterface.SelectedTile < 0)
            {
                ShowRejectInputMessage("MustSelectStartingSite".TranslateWithBackup("MustSelectLandingSite"));
                return false;
            }
            else if (!TileFinder.IsValidTileForNewSettlement(Find.WorldInterface.SelectedTile, tileError))
            {
                ShowRejectInputMessage(tileError.ToString());
                return false;
            }
            else if (Current.Game.FindMap(Find.WorldInterface.SelectedTile) != null)
            {
                // IsValidTileForNewSettlement accepts a tile with a Camp on it, also while the camp's map is up
                ShowRejectInputMessage(SettleTexts.ColonyTileHasMapReason);
                return false;
            }
            return true;
        }

        private static void ShowRejectInputMessage(string message)
        {
            Messages.Message(message, MessageTypeDefOf.RejectInput, historical: false);
        }
        public static void LabelWithIcon(Rect rect, string label, Texture2D labelIcon, Color iconColor, float labelIconScale = 1f)
        {
            float num = Mathf.Min((float)labelIcon.width, rect.height);
            Rect outerRect = new Rect(rect.x, rect.y, num, rect.height);
            rect.xMin += num;
            Color color = GUI.color;
            GUI.color = new Color(iconColor.r, iconColor.g, iconColor.b, iconColor.a * GUI.color.a);
            Widgets.DrawTextureFitted(outerRect, labelIcon, labelIconScale, 1f);
            GUI.color = color;
            Widgets.Label(rect, label);
        }
    }
}
