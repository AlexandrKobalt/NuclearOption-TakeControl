using HarmonyLib;

namespace Kobalt.TakeControl.Control.Patches
{
    /// <summary>
    /// In a mission without respawn the game declares defeat when the local player's aircraft is lost. The loss of an
    /// aircraft taken from the AI is not that; if the player had taken off in it, the session ends the mission itself.
    /// </summary>
    [HarmonyPatch(typeof(MissionHelper), nameof(MissionHelper.CanRespawn), MethodType.Getter)]
    internal static class TakenLossIsNotDefeatPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref bool __result)
        {
            __result |= ControlSession.Current != null;
        }
    }
}
