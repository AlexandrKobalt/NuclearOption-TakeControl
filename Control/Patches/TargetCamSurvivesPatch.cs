using HarmonyLib;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>
    /// The target camera deletes itself in an aircraft without the local player. The player may take the aircraft
    /// later and will need it, so it only goes to sleep.
    /// </summary>
    [HarmonyPatch(typeof(TargetCam), "Update")]
    internal static class TargetCamSurvivesPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(TargetCam __instance, Aircraft ___aircraft)
        {
            if (___aircraft == null || (___aircraft.Player != null && ___aircraft.Player.IsLocalPlayer))
            {
                return true;
            }

            __instance.enabled = false;
            return false;
        }
    }
}
