using HarmonyLib;
using Kobalt.TakeControl.Control.Network;
using Mirage.Serialization;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>
    /// A client that becomes the owner of an aircraft gets its whole state once more, as if it had just spawned. The
    /// loadout arrives as a new object, the game takes it for another loadout and builds the weapons anew, full again.
    /// Here the loadout of an aircraft that is already there stays as it was.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.DeserializeSyncVars))]
    internal static class OwnershipKeepsWeaponsPatch
    {
        /// <summary>The aircraft that is being told its state again, null at any other time.</summary>
        public static Aircraft Repeated { get; private set; }

        [HarmonyPrefix]
        private static void Prefix(Aircraft __instance, NetworkReader reader, bool initialState, bool ___initializedLocalSim)
        {
            Repeated = initialState && ___initializedLocalSim && !__instance.IsServer ? __instance : null;
        }

        [HarmonyFinalizer]
        private static void Finalizer()
        {
            Repeated = null;
        }
    }
}
