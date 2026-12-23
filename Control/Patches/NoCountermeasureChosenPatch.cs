using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>
    /// The AI leaves no countermeasure chosen when it has none against the missile coming at it. The cockpit panel of an
    /// aircraft the player has been in still listens to that aircraft and does not expect this: its exception would cut
    /// <c>Aircraft.FixedUpdate</c> short, and the flight simulation with it.
    /// </summary>
    [HarmonyPatch]
    internal static class NoCountermeasureChosenPatch
    {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(WeaponCMStatus), "OnDeployCountermeasures");
            yield return AccessTools.Method(typeof(WeaponCMStatus), "OnNextCountermeasure");
        }

        [HarmonyPrefix]
        private static bool Prefix(Aircraft ___aircraft)
        {
            return ___aircraft != null && ___aircraft.countermeasureManager.GetActiveCountermeasure() != null;
        }
    }
}
