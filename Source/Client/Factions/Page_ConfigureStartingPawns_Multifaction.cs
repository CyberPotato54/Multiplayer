using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions
{
    // Every call of the window stack and of the page's buttons runs inside CreationScenario's scope, so the page reads
    // the scenario picked on the Create Faction tab and the game keeps the world's scenario (design-sync 2a).
    internal class Page_ConfigureStartingPawns_Multifaction : Page_ConfigureStartingPawns
    {
        Faction _temporaryFactionForPawnCreation;
        Scenario _scenario;

        public override void PreOpen()
        {
            using var scenarioScope = CreationScenario.Enter();
            base.PreOpen();

            _scenario = Find.Scenario;

            GenerateTemporaryFaction();
            GeneratePawnsForConfigurePage();
        }

        public override void PostOpen()
        {
            using var scenarioScope = CreationScenario.Enter();
            base.PostOpen();
        }

        public override void DoWindowContents(Rect rect)
        {
            using var scenarioScope = CreationScenario.Enter();
            base.DoWindowContents(rect);
        }

        public override bool CanDoNext()
        {
            using var scenarioScope = CreationScenario.Enter();
            return base.CanDoNext();
        }

        public override void PostClose()
        {
            using var scenarioScope = CreationScenario.Enter();
            base.PostClose();

            CleanUpTemporaryFaction();
        }

        public override void DoNext()
        {
            using var scenarioScope = CreationScenario.Enter();
            CleanUpTemporaryFaction();

            base.DoNext();
        }

        public override void DoBack()
        {
            using var scenarioScope = CreationScenario.Enter();
            base.DoBack();
        }

        private void CleanUpTemporaryFaction()
        {
            if (_temporaryFactionForPawnCreation == null) return;

            Find.FactionManager.RemoveKeepingOfPlayer(_temporaryFactionForPawnCreation);
            Find.FactionManager.toRemove.Remove(_temporaryFactionForPawnCreation);

            Current.Game.InitData.playerFaction = null;
            _temporaryFactionForPawnCreation = null;
        }

        private void GenerateTemporaryFaction()
        {
            _temporaryFactionForPawnCreation = FactionGenerator.NewGeneratedFaction(new FactionGeneratorParms(_scenario.playerFaction.factionDef));
            _temporaryFactionForPawnCreation.temporary = true;

            // Keeps Faction.OfPlayer: the pawn generation's faction pops would otherwise make the first player
            // faction's world data current on this PC, and pawn events would change that colony (A157).
            Find.FactionManager.AddKeepingOfPlayer(_temporaryFactionForPawnCreation);
        }

        private void GeneratePawnsForConfigurePage()
        {
            var prevProgramState = Current.programStateInt;
            SetEntryProgramStateForCorrectPawnCreation();

            Current.Game.InitData.playerFaction = _temporaryFactionForPawnCreation;

            try
            {
                GeneratingPawns();
            }
            finally
            {       
                Current.programStateInt = prevProgramState;
            }
        }

        private static void SetEntryProgramStateForCorrectPawnCreation()
        {
            // Set ProgramState.Entry to ensure InInterface is false.
            // (#508 Tick-git)  InInterface seems unrelated to PawnCreation to me,
            //                  but it's necessary because it makes Faction.OfPlayer return
            //                  the temporary generated faction — which is required for proper apparel generation.

            Current.programStateInt = ProgramState.Entry;
        }

        private void GeneratingPawns()
        {
            // PostIdeoChosen changes shared state on this PC only: it clears and refills the world's custom xenotype
            // list, and MakePolicyDefault moves the ideology's default policy to the front of the installed drug policy
            // list. The pages put both back.
            var saved = Multiplayer.Client != null
                ? new List<CustomXenotype>(Current.Game.customXenotypeDatabase.customXenotypes)
                : null;
            var policyDatabase = Current.Game.drugPolicyDatabase;
            var savedPolicies = Multiplayer.Client != null
                ? new List<DrugPolicy>(policyDatabase.policies)
                : null;

            try
            {
                _scenario.PostIdeoChosen();
            }
            finally
            {
                if (saved != null)
                {
                    var list = Current.Game.customXenotypeDatabase.customXenotypes;
                    list.Clear();
                    list.AddRange(saved);
                }

                if (savedPolicies != null)
                {
                    policyDatabase.policies.Clear();
                    policyDatabase.policies.AddRange(savedPolicies);
                }
            }
        }
    }
}
