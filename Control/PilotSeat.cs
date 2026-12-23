using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Kobalt.TakeControl.Control.Network;
using NuclearOption.Networking;
using UnityEngine;

namespace Kobalt.TakeControl.Control
{
    /// <summary>
    /// Puts the local player into an aircraft that already flies and takes them out of it, on the machine that
    /// simulates it. <c>Player.Aircraft</c> is changed only here and in <see cref="DroneLending"/>: the game's own way
    /// (<c>Player.SetAircraft</c>) ejects the pilot of the previous aircraft.
    /// Only one aircraft at a time belongs to the player (<c>Aircraft.playerRef</c>), so whatever happens to the one
    /// left behind does not touch the player's camera or end the mission.
    /// Leaving one aircraft and entering another must be at least a frame apart: Unity destroys at the end of the frame.
    /// </summary>
    internal static class PilotSeat
    {
        /// <summary>Only the reference, without what the game does around it. The host calls it for clients' players too.</summary>
        internal static readonly Action<Player, Aircraft> SetPlayerAircraft =
            AccessTools.MethodDelegate<Action<Player, Aircraft>>(AccessTools.PropertySetter(typeof(Player), nameof(Player.Aircraft)));

        private static readonly AccessTools.FieldRef<CombatHUD, List<Unit>> HudTargets =
            AccessTools.FieldRefAccess<CombatHUD, List<Unit>>("targetList");
        private static readonly AccessTools.FieldRef<PilotPlayerState, float> SimulatedThrottle =
            AccessTools.FieldRefAccess<PilotPlayerState, float>("simulatedThrottle");
        private static readonly AccessTools.FieldRef<PilotPlayerState, bool> Collective =
            AccessTools.FieldRefAccess<PilotPlayerState, bool>("collective");

        private static readonly AccessTools.FieldRef<TargetCam, Camera> CameraOf =
            AccessTools.FieldRefAccess<TargetCam, Camera>("cam");

        public static void Enter(Player player, Aircraft aircraft)
        {
            Pilot pilot = aircraft.pilots[0];
            aircraft.NetworkplayerRef = player.PlayerRef;
            SetPlayerAircraft(player, aircraft);

            ResetCountermeasures(aircraft);

            // Far from the camera the game flies AI aircraft with simple physics; a player always gets the full one.
            if (aircraft.simplePhysics)
            {
                aircraft.SetPhysicsMode(simplePhysics: false).Forget();
            }

            // Set up by the game only for aircraft the player spawned in. The cockpit screens need it. The reference
            // alone says nothing: on the Q-4D it is filled in the prefab, with no camera behind it.
            TargetCam targetCam = FindTargetCam(aircraft);
            if (CameraOf(targetCam) == null)
            {
                targetCam.Initialize();
            }

            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            DynamicMap map = SceneSingleton<DynamicMap>.i;

            // The aircraft keeps its targets; they are selected anew below, or the HUD and the map would not mark them.
            List<Unit> targets = TakeTargets(aircraft);
            hud.SetAircraft(aircraft);
            map.DeselectAllIcons();
            player.AttachToAircraft(aircraft);
            float throttle = aircraft.GetInputs().throttle;
            pilot.SwitchState(pilot.playerState);
            KeepThrottle(pilot.playerState, throttle);
            CockpitHud.For(aircraft).Show();
            if (aircraft.weaponManager.currentWeaponStation != null)
            {
                hud.ShowWeaponStation(aircraft.weaponManager.currentWeaponStation);
            }

            for (int i = targets.Count - 1; i >= 0; i--)
            {
                hud.SelectUnit(targets[i]);
            }

            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            camera.SetFollowingUnit(aircraft);
            camera.SwitchState(camera.cockpitState);
            map.Maximize();
            map.Minimize();
            DynamicMap.EnableCanvas(enable: true);
        }

        /// <summary>Gets out of a living aircraft; <paramref name="handOver"/> gives its pilot another state.
        /// A step that fails does not stop the others: an aircraft that stayed the player's by mistake would answer
        /// their controls, could not be taken again, and its loss would throw them out of the one they fly.</summary>
        public static void Leave(Player player, Aircraft aircraft, Action<Pilot> handOver)
        {
            Step("camera", () =>
            {
                CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
                if (camera.currentState == camera.cockpitState && camera.followingUnit == aircraft)
                {
                    camera.SwitchState(camera.orbitState);
                }
            });

            Step("countermeasures", () =>
            {
                if (aircraft.countermeasureTrigger)
                {
                    aircraft.Countermeasures(active: false, aircraft.countermeasureManager.activeIndex);
                }
            });

            Step("target camera", () =>
            {
                if (aircraft.targetCam != null && CameraOf(aircraft.targetCam) != null)
                {
                    aircraft.targetCam.CancelTarget();
                }
            });

            // Through the HUD first: it unmarks the targets on the map only while they are still in the list, which it
            // shares with the aircraft.
            Step("target marks", () =>
            {
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                if (hud.aircraft == aircraft)
                {
                    hud.DeselectAll();
                }
            });
            Step("targets", () => TakeTargets(aircraft));
            Step("pilot", () => handOver(aircraft.pilots[0]));
            Step("cockpit HUD", () => CockpitHud.For(aircraft).PutAway());
            Step("release", () => Release(player, aircraft));
        }

        private static void Step(string what, Action step)
        {
            try
            {
                step();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"leaving an aircraft, {what} failed: {ex}");
            }
        }

        /// <summary>Clears up after an aircraft that was lost under the player. The game removes its HUD itself.</summary>
        public static void Abandon(Player player, Aircraft aircraft)
        {
            if (aircraft != null)
            {
                Pilot pilot = aircraft.pilots[0];
                if (pilot != null && pilot.currentState == pilot.playerState)
                {
                    pilot.SwitchState(null);
                }
            }

            Release(player, aircraft);
        }

        /// <summary>Null when the camera is gone, for instance with the part it was mounted on.</summary>
        public static TargetCam FindTargetCam(Aircraft aircraft)
        {
            return aircraft.targetCam != null ? aircraft.targetCam : aircraft.GetComponentInChildren<TargetCam>(includeInactive: true);
        }

        // The AI may have been releasing them, or have left none chosen: the player starts with the first kind, not in use.
        private static void ResetCountermeasures(Aircraft aircraft)
        {
            CountermeasureManager manager = aircraft.countermeasureManager;
            bool chosen = manager.GetActiveCountermeasure() != null;
            if (manager.StationCount > 0 && (aircraft.countermeasureTrigger || !chosen))
            {
                aircraft.Countermeasures(active: false, chosen ? manager.activeIndex : (byte)0);
            }
        }

        // Empties the aircraft's target list and returns what was in it, the lost ones left out.
        private static List<Unit> TakeTargets(Aircraft aircraft)
        {
            List<Unit> targets = aircraft.weaponManager.GetTargetList().FindAll(target => target != null && !target.disabled);
            aircraft.weaponManager.ClearTargetList();
            return targets;
        }

        // PilotPlayerState starts from its own fixed throttle (40 % in the air, idle on the ground). This is its
        // conversion from the lever to the engine (PlayerThrottleAxis1Controls) backwards. A hardware lever still
        // takes over as soon as it is moved.
        private static void KeepThrottle(PilotPlayerState state, float throttle)
        {
            if (Collective(state) && PlayerSettings.invertCollective)
            {
                throttle = 1f - throttle;
            }

            SimulatedThrottle(state) = PlayerSettings.throttleUseNegative ? 2f * throttle - 1f : throttle;
        }

        private static void Release(Player player, Aircraft aircraft)
        {
            if (aircraft != null)
            {
                Pilot pilot = aircraft.pilots[0];
                if (pilot != null)
                {
                    pilot.player = null;

                    // PilotPlayerState adds a new one every time it is entered and never removes it.
                    foreach (GLOC gloc in pilot.GetComponents<GLOC>())
                    {
                        UnityEngine.Object.Destroy(gloc);
                    }
                }

                aircraft.NetworkplayerRef = PlayerRef.Invalid;
            }

            // The HUD keeps the list of the aircraft it was on: the AI fills it now, and the player's keys must not reach it.
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && hud.aircraft == null)
            {
                HudTargets(hud) = new List<Unit>();
            }

            if (player.Aircraft == aircraft || player.Aircraft == null)
            {
                SetPlayerAircraft(player, null);
            }
        }
    }
}
