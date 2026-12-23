using Kobalt.TakeControl.Control.Network;
using Kobalt.TakeControl.Core;
using Kobalt.TakeControl.Input;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using UnityEngine;

namespace Kobalt.TakeControl.Control
{
    /// <summary>
    /// The switch key does one of two things: in an aircraft it gives the aircraft to the AI; outside one it takes the
    /// selected aircraft, which is the unit the camera follows (a click on the map also moves the camera there).
    /// </summary>
    internal sealed class SwitchKey : MonoBehaviour
    {
        private void Update()
        {
            if (!SwitchAction.IsPressed || InputFieldChecker.InsideInputField)
            {
                return;
            }

            if (ControlSession.Current != null)
            {
                if (ControlSession.Current.InFlight)
                {
                    Report(GivenMessage());
                }

                ControlSession.Current.End();
                return;
            }

            if (NetworkRole.IsRemoteClient && ProtocolCheck.HostProblem != null)
            {
                Report("Taking control is off: " + ProtocolCheck.HostProblem);
                return;
            }

            if (!ControlSession.IsAvailable || !GameManager.GetLocalPlayer(out Player player) || player.HQ == null)
            {
                Report("Taking control works only in a mission, on a side");
                return;
            }

            if (ControlSession.IsAlive(player.Aircraft))
            {
                Report(ControlSession.HandOver(player) ? GivenMessage() : "This unit could not be handed over");
                return;
            }

            Unit pointed = SceneSingleton<CameraStateManager>.i.followingUnit;
            if (pointed == null)
            {
                Report("Select a friendly unit on the map to take it");
                return;
            }

            Aircraft drone = pointed as Aircraft;
            string whyNot = drone != null ? ControlSession.WhyNot(drone, player) : "only aircraft can be taken for now";
            if (whyNot != null)
            {
                Report($"{pointed.definition.unitName} cannot be taken: {whyNot}");
                return;
            }

            ControlSession.Begin(player, drone);
        }

        private static string GivenMessage()
        {
            string key = SwitchAction.KeyName;
            return key != null ? $"Under AI control, {key} to take it back" : "Under AI control";
        }

        internal static void Report(string text)
        {
            Plugin.Log.LogInfo(text);
            if (SceneSingleton<GameplayUI>.i != null)
            {
                SceneSingleton<GameplayUI>.i.GameMessage(text);
            }
        }
    }
}
