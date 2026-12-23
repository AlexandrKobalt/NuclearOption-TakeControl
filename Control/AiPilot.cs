using System;
using HarmonyLib;

namespace Kobalt.TakeControl.Control
{
    /// <summary>
    /// Puts the game's own AI in charge of an aircraft the player leaves, on the server. Any aircraft alike; other mods
    /// can change what follows through <see cref="TakeControlApi"/>.
    /// </summary>
    internal static class AiPilot
    {
        private static readonly Action<Pilot> StartAi =
            AccessTools.MethodDelegate<Action<Pilot>>(AccessTools.Method(typeof(Pilot), "SetStartingAiState"));

        public static void TakeCharge(Pilot pilot)
        {
            Aircraft drone = pilot.aircraft;
            if (pilot.AICombatState == null && pilot.AIHeloCombatState == null)
            {
                // Spawned with a player: the game has created neither the AI states nor the timers they run on.
                StartAi(pilot);
                if (pilot.currentState == pilot.playerState)
                {
                    // The game has no AI for this type.
                    pilot.SwitchState(pilot.parkedState);
                }
            }
            else if (pilot.pilotType != Pilot.PilotType.Plane)
            {
                pilot.SwitchState(drone.radarAlt <= 1f ? (PilotBaseState)pilot.AIHeloTakeoffState : pilot.AIHeloCombatState);
            }
            else if (drone.radarAlt <= 1f)
            {
                pilot.SwitchState(pilot.AITaxiState);
            }
            else
            {
                // The state listens to missile warnings only from its constructor until it is first left, so it is made anew.
                pilot.AICombatState = new AIPilotCombatModes(drone);
                pilot.SwitchState(pilot.AICombatState);
            }

            drone.SetFlightAssistToDefault();
        }
    }
}
