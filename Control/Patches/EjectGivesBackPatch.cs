using HarmonyLib;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>In a drone taken over from the AI, "Eject" gives it back instead of destroying it.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    internal static class EjectGivesBackPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft __instance)
        {
            ControlSession session = ControlSession.Current;
            if (session == null || !session.IsFlying(__instance) || __instance.disabled || __instance.pilots[0].dead)
            {
                return true;
            }

            session.End();
            return false;
        }
    }
}
