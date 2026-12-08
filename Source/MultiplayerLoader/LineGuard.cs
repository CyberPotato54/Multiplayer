using RimWorld;
using Verse;

namespace MultiplayerLoader
{
    // The loader's self-check against the running game, with the vanilla calls LineGate leaves out. A build for
    // RimWorld 1.6 uses Mono internals, so on any other line it loads nothing, patches nothing and tells the player
    // once. Both the Mod constructor and the Prepatcher free patches ask RunsHere first; nothing here touches the
    // mod's other assemblies. VersionControl reads the assembly version of the game and needs no loaded game.
    internal static class LineGuard
    {
        private static bool shown;

        public static bool RunsHere() => LineGate.Allows(VersionControl.CurrentVersionString);

        public static void ShowStaysOff()
        {
            if (shown) return;
            shown = true;

            var text = LineGate.StaysOffText(VersionControl.CurrentVersionString);
            Log.Message("Multiplayer: " + text);
            LongEventHandler.ExecuteWhenFinished(() => Find.WindowStack.Add(new Dialog_MessageBox(text)));
        }
    }
}
