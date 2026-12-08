using Multiplayer.Client.Factions;
using Multiplayer.Client.Patches;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// ORBIT-TRAVEL (ODY-12): the questions that the five option guards and the launch cancel (OrbitPair) all ask, so a
    /// button greyed in the interface and a launch refused in the command always get one verdict. Each answer reads only
    /// world state that every client holds equally (the saved multifaction flag, the maps and their parents, the layer def),
    /// and a client that joins later reads the same values from the save.
    /// </summary>
    internal static class OrbitTravelRule
    {
        /// <summary>
        /// Whether ORBIT-TRAVEL applies in this game. The block's reason for a co-op game was the refill of generated orbit
        /// locations, which ran at a tick keyed by an object's identity hash and differed on every PC. LocationGeneratorLayerKeyPatch
        /// replaces that key by the layer's id. When it applied, a game with multifaction off plays as 0.1.2 did and the block
        /// is for a multifaction game only (a launch to orbit also makes maps for another colony); when it did not apply (its
        /// error line), the block stays on in every multiplayer game. The patch's flag is a property of the installed game
        /// and mods, the same on every PC that runs the same build, as the pair's Whole is; multifaction is a saved world flag.
        /// </summary>
        internal static bool Applies =>
            !LocationGeneratorLayerKeyPatch.Applied || Multiplayer.GameComp?.multifaction == true;

        /// <summary>
        /// The tile is on a space layer: the layer def's own flag (isSpace, set on every orbit layer def by Odyssey's
        /// abstract OrbitLayer def), which also covers a modded space layer. An invalid tile has no layer.
        /// </summary>
        internal static bool IsSpace(PlanetTile tile) => tile.Valid && tile.LayerDef.isSpace;

        /// <summary>
        /// The map is a real player colony's home: its parent is a real player faction's, and a home by the colony map rule
        /// (a parent that can be a player home, or a map made by a gravship landing), as MapRouting.IsHomeOf answers it with
        /// no local faction. Chosen over the routing owner (MapRouting.OwnerOf), which also answers for a pocket map and for
        /// any map where a colonist stands, a generated orbit location included. A landing there makes no new map, so the
        /// block's reason does not apply to it, whichever colony's home it is: a visit to another colony's home is a visit
        /// that makes no map, as on the surface.
        /// </summary>
        internal static bool IsColonyHome(Map map)
        {
            if (map == null) return false;
            var faction = map.ParentFaction;
            return PlayerFactions.IsReal(faction) && MapRouting.IsHomeOf(map, faction);
        }

        /// <summary>The map parent has a map and that map is a colony's home.</summary>
        internal static bool IsColonyHome(MapParent parent) => parent != null && parent.HasMap && IsColonyHome(parent.Map);
    }
}
