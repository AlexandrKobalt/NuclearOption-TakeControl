using System;
using HarmonyLib;
using Rewired;

namespace Kobalt.TakeControl.Input.Patches
{
    /// <summary>The list of controls can be added to only before the input manager starts.</summary>
    [HarmonyPatch(typeof(InputManager_Base), "Awake")]
    internal static class AddSwitchActionPatch
    {
        [HarmonyPrefix]
        private static void Prefix(InputManager_Base __instance)
        {
            try
            {
                SwitchAction.Register(__instance.userData);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"The mod's key could not be added to the control settings: {ex}");
            }
        }
    }
}
