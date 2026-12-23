using Kobalt.TakeControl.Control.Network;
using Kobalt.TakeControl.Core;
using HarmonyLib;
using NuclearOption.Networking;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>
    /// Hooks the mod's messages into the game's network manager as soon as it exists
    /// (the manager is loaded asynchronously, after the plugin starts).
    /// </summary>
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), nameof(NetworkManagerNuclearOption.Awake))]
    internal static class NetworkHookPatch
    {
        [HarmonyPostfix]
        private static void Postfix(NetworkManagerNuclearOption __instance)
        {
            ProtocolCheck.Hook(__instance);
            DroneMessages.Hook(__instance);
        }
    }
}
