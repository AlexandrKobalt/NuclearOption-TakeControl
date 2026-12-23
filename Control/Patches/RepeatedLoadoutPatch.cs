using HarmonyLib;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>The other half of <see cref="OwnershipKeepsWeaponsPatch"/>: no new weapons for a repeated loadout.</summary>
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.WeaponManager_OnLoadoutChanged))]
    internal static class RepeatedLoadoutPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Aircraft ___aircraft)
        {
            return ___aircraft == null || ___aircraft != OwnershipKeepsWeaponsPatch.Repeated;
        }
    }
}
