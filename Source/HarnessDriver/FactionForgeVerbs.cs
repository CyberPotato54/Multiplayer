using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. This verb sends the packet a modified client could send,
    // so it exists in the harness driver and nowhere else: no file of the client, the common library or the server names it,
    // and the driver is loaded by a harness build only (FactionIdsRowTest pins both).

    /// <summary>forge-set-faction npc|stale|high: moves the local player into a faction id the plan could not reach through
    /// the interface: an NPC faction that exists, an id below the world's faction id counter that no faction holds, or an id far
    /// above the counter (ForgedFaction). The packet is the one the sidebar's Join button sends (ClientSetFactionPacket); the
    /// server's faction id rule judges it (FactionIdRules). The verb changes no local state: a refused move leaves the
    /// player's faction as it was, and an accepted one is answered with a ServerSetFactionPacket. It writes a `forge-faction`
    /// event with the kind, the id and the counter.</summary>
    internal sealed class ForgeSetFactionVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeSetFactionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-set-faction needs a playing client, state is " + Mp.ClientState());
            if (ForgedFaction.Check(args) is { } refusal)
                throw new ArgumentException(refusal);
            if (!Mp.ForgeSetFaction(args[0], out var id, out var counter, out var reason))
            {
                // The world has no id of this kind (a fresh world has no gap below the counter, so no stale id): the leg did not come
                // about. A leg precondition, so the other legs still decide and a run that would pass is inconclusive, never a pass
                // and never a failure on a correct product. The log check expects one refusal fewer (FactionListCheck.SkippedLegs).
                Checks.WritePrecondition(runner, "forge-" + args[0], false, DlcChecks.LegScope,
                    "forge-" + args[0] + ": " + reason);
                return;
            }

            runner.Events.Write("forge-faction", ("kind", args[0]), ("id", id.ToString(CultureInfo.InvariantCulture)),
                ("counter", counter.ToString(CultureInfo.InvariantCulture)),
                ("own", Mp.MyFactionId().ToString(CultureInfo.InvariantCulture)));
        }
    }

    internal static partial class Mp
    {
        /// <summary>Picks the id of the kind from the world's factions (ForgedFaction.Pick) and sends the move packet for this
        /// player. False with the rule's reason, and nothing sent, when no id fits (a world with no gap has no stale id).</summary>
        public static bool ForgeSetFaction(string kind, out int id, out int counter, out string reason)
        {
            var field = AccessTools.Field(typeof(UniqueIDsManager), "nextFactionID");
            if (field == null)
                throw new InvalidOperationException("UniqueIDsManager has no field nextFactionID in this game version");
            counter = (int)field.GetValue(Find.UniqueIDsManager);
            var all = Find.FactionManager.AllFactionsListForReading;
            var picked = ForgedFaction.Pick(kind, counter, all.Select(f => f.loadID).ToList(),
                all.Where(f => !f.IsPlayer).Select(f => f.loadID).ToList(), out reason);
            if (picked == null)
            {
                id = -1;
                return false;
            }

            id = picked.Value;
            MP.Client.Send(new ClientSetFactionPacket(MP.session.playerId, id));
            return true;
        }
    }
}
