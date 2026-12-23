using HarmonyLib;
using Kobalt.TakeControl.Control.Network;
using NuclearOption.Networking;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>The player gets a new aircraft while in a drone: the drone goes back to its AI, instead of being ejected from.</summary>
    [HarmonyPatch(typeof(Player), nameof(Player.SetAircraft))]
    internal static class SpawnEndsControlPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Player __instance)
        {
            // On the host, for a client's player. Before the game ejects from what it takes for their aircraft.
            if (__instance.IsServer)
            {
                DroneLending.End(__instance);
            }

            if (ControlSession.Current != null && GameManager.IsLocalPlayer(__instance))
            {
                ControlSession.Current.Interrupt();
            }
        }
    }
}
