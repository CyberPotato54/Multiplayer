using System;
using System.Collections.Generic;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client
{
    /// The one box of a clean join when the planned list has mods to download and the freeze offer applies too (P3).
    public static class CleanJoinOffer
    {
        /// Shows the merged box and returns true; returns false, showing nothing, when the freeze offer does not apply and
        /// the caller keeps its single box. joinAsIs continues the join without a restart.
        public static bool ShowMerged(RemoteData remote, IConnector connector, IReadOnlyList<GetModsItem> plannedItems,
            int plannedWithId, bool inBootstrap, Action joinAsIs)
        {
            if (!ModSyncOffer.ShouldOffer(remote, inBootstrap)) return false;

            ModSyncOffer.MarkShown();

            void Act(MergedChoice choice)
            {
                var outcome = CleanJoinChoice.OutcomeOf(choice);
                if (outcome.Download)
                {
                    GetModsWindow.RequestDownloads(plannedItems);
                    Messages.Message(GetModsTexts.CleanJoinStarted(plannedWithId), MessageTypeDefOf.PositiveEvent, false);
                }

                if (outcome.Freeze)
                    Find.WindowStack.Add(new ModSyncWindow(remote, connector, joinAsIs));
                else
                    joinAsIs();
            }

            // The game lays out three buttons as B, C, A from the left, so Not now is on the left and the full offer on the right.
            Find.WindowStack.Add(new Dialog_MessageBox(GetModsTexts.MergedOffer(plannedWithId),
                GetModsTexts.MergedDownloadAndFreeze, () => Act(MergedChoice.DownloadAndFreeze),
                GetModsTexts.MergedNotNow, () => Act(MergedChoice.NotNow), GetModsTexts.MergedTitle)
            {
                buttonCText = GetModsTexts.MergedFreezeOnly,
                buttonCAction = () => Act(MergedChoice.FreezeOnly)
            });
            return true;
        }
    }
}
