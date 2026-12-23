using System;
using System.Collections;
using Kobalt.TakeControl.Core;
using Kobalt.TakeControl.Control.Network;
using NuclearOption.Networking;
using UnityEngine;

namespace Kobalt.TakeControl.Control
{
    /// <summary>
    /// The local player flying an aircraft taken from the AI, from taking it over to giving it back or losing it.
    /// There are two moves only: out of an aircraft, which goes to the AI while the player stays with it as a spectator,
    /// and from there into another one. The aircraft stays the same unit all along.
    /// On the host and in single player the session does everything itself; on a client the host decides
    /// (<see cref="DroneLending"/>) and the simulation of the drone moves to this machine and back.
    /// </summary>
    internal sealed class ControlSession : MonoBehaviour
    {
        private enum Phase
        {
            TakingOver,
            Flying,
            Lost,
            Returning
        }

        private const float AuthorityTimeout = 2f;
        private const float HostTimeout = 5f;
        private const float ReleaseTimeout = 2f;
        // The time the game itself gives the player to look at the loss before it opens the map.
        private const float LostDelay = 5f;

        private Player _player;
        private Aircraft _drone;
        private PersistentUnit _droneRecord;
        private Player _creditedBefore;
        private Phase _phase;
        private float _lostFor;
        private PersistentID _droneId;
        private bool _remote;

        // On a client: the host has answered the request to take the drone, and has not been told to take it back yet.
        private bool _answered;
        private bool _lent;
        private bool _released;
        private string _refusal;

        public static ControlSession Current { get; private set; }

        public bool InFlight
        {
            get { return _phase == Phase.Flying && IsAlive(_drone); }
        }

        public bool IsFlying(Aircraft aircraft)
        {
            return _phase == Phase.Flying && aircraft != null && aircraft == _drone;
        }

        /// <summary>Why the aircraft cannot be taken over, null if it can.</summary>
        public static string WhyNot(Aircraft aircraft, Player player)
        {
            if (!IsAlive(aircraft))
            {
                return "destroyed";
            }

            if (aircraft.NetworkHQ == null || aircraft.NetworkHQ != player.HQ)
            {
                return "not of your side";
            }

            if (aircraft.Player != null)
            {
                return "flown by a player";
            }

            // On a client the host has the last word.
            if (NetworkRole.IsServer && !aircraft.LocalSim)
            {
                return "not simulated here";
            }

            return PilotSeat.FindTargetCam(aircraft) == null ? "no target camera" : null;
        }

        public static void Begin(Player player, Aircraft drone)
        {
            if (Current != null || !IsAvailable || player.AircraftSpawnPending || IsAlive(player.Aircraft)
                || WhyNot(drone, player) != null)
            {
                return;
            }

            Current = new GameObject("KTC_ControlSession").AddComponent<ControlSession>();
            Current._player = player;
            Current._drone = drone;
            Current._droneId = drone.persistentID;
            Current._remote = NetworkRole.IsRemoteClient;
            Current.StartCoroutine(Current._remote ? Current.TakeOverFromHost() : Current.TakeOver());
        }

        /// <summary>
        /// The player gives the aircraft they fly to the AI and stays with it as a spectator. From then on it can be
        /// taken like any other.
        /// </summary>
        public static bool HandOver(Player player)
        {
            Aircraft drone = player.Aircraft;
            if (Current != null || !IsAvailable || !IsAlive(drone) || drone.NetworkHQ == null)
            {
                return false;
            }

            Plugin.Log.LogInfo($"{drone.unitName} is handed over to the AI.");
            if (NetworkRole.IsRemoteClient)
            {
                DroneMotion motion = null;
                bool left = Attempt(() =>
                {
                    PilotSeat.Leave(player, drone, pilot => pilot.SwitchState(null));
                    motion = DroneSimulation.Capture(drone);
                    DroneSimulation.GiveAway(drone);
                }, "handing the drone over");
                DroneMessages.Send(DroneAction.HandOver, drone.persistentID, motion);
                return left;
            }

            return Attempt(() =>
            {
                PilotSeat.Leave(player, drone, AiPilot.TakeCharge);
                drone.Identity.RemoveClientAuthority();
                TakeControlApi.RaiseGivenToAi(drone);
            }, "handing the aircraft over");
        }

        /// <summary>Whether aircraft can be taken here: always on the host, on a client only from a host with the same mod.</summary>
        public static bool IsAvailable
        {
            get { return NetworkRole.IsServer || (NetworkRole.IsRemoteClient && ProtocolCheck.HostProblem == null); }
        }

        /// <summary>On a client: the host has answered. Runs right on the message, before the state that follows it:
        /// from then on the own aircraft has no player, and the player must be out of it by that time.</summary>
        public static void OnReply(DroneReply reply)
        {
            bool refused = !string.IsNullOrEmpty(reply.Refusal);
            ControlSession session = Current;
            switch (reply.Action)
            {
                case DroneAction.Take:
                    if (session != null && session._phase == Phase.TakingOver && !session._answered && session._droneId.Equals(reply.Drone))
                    {
                        session.OnTakeAnswered(refused ? reply.Refusal : null, reply.Motion);
                    }
                    else if (!refused)
                    {
                        // Too late: nobody waits for this drone any more.
                        DroneMessages.Send(DroneAction.Release, reply.Drone);
                    }

                    break;
                case DroneAction.Release:
                    if (session != null)
                    {
                        session._released = true;
                    }

                    break;
                case DroneAction.HandOver:
                    if (refused)
                    {
                        SwitchKey.Report("The host did not take the unit: " + reply.Refusal);
                        ReturnToSeat(reply.Drone);
                    }

                    break;
            }
        }

        // The host would not have the drone, so it is still this player's.
        private static void ReturnToSeat(PersistentID id)
        {
            if (Current == null && GameManager.GetLocalPlayer(out Player player) && player.Aircraft == null
                && UnitRegistry.TryGetUnit(id, out Unit unit) && unit is Aircraft drone && IsAlive(drone) && drone.Identity.HasAuthority)
            {
                Attempt(() =>
                {
                    drone.NetworkplayerRef = player.PlayerRef;
                    DroneSimulation.TakeOn(drone, null);
                    PilotSeat.Enter(player, drone);
                }, "returning to the drone");
            }
        }

        /// <summary>Gives the drone back to its AI, or skips the wait after its loss.</summary>
        public void End()
        {
            if (_phase == Phase.Flying || _phase == Phase.Lost)
            {
                StartCoroutine(Return());
            }
        }

        /// <summary>The game is about to put the player into a newly spawned aircraft: get out of its way at once.</summary>
        public void Interrupt()
        {
            StopAllCoroutines();
            Attempt(LeaveDrone, "leaving the drone");
            Finish();
        }

        private IEnumerator TakeOver()
        {
            _phase = Phase.TakingOver;
            Plugin.Log.LogInfo($"taking {_drone.unitName}.");

            bool ok = Attempt(() => _drone.Identity.AssignClientAuthority(_player.Owner), "becoming the owner");

            // The host's client side learns about the new owner from a message.
            yield return null;
            float deadline = Time.unscaledTime + AuthorityTimeout;
            while (ok && IsAlive(_drone) && !_drone.Identity.HasAuthority && Time.unscaledTime < deadline)
            {
                yield return null;
            }

            if (ok && IsAlive(_drone) && !_drone.Identity.HasAuthority)
            {
                Plugin.Log.LogError("no authority over the drone.");
                ok = false;
            }

            if (ok && IsAlive(_drone) && Attempt(EnterDrone, "entering the drone"))
            {
                _phase = Phase.Flying;
                if (_droneRecord != null && _creditedBefore == _player)
                {
                    // Back in the aircraft the player had taken off in: nothing about it is special any more.
                    Finish();
                }

                yield break;
            }

            yield return Return();
        }

        private IEnumerator TakeOverFromHost()
        {
            _phase = Phase.TakingOver;
            Plugin.Log.LogInfo($"asking the host for {_drone.unitName}.");
            DroneMessages.Send(DroneAction.Take, _droneId);
            float deadline = Time.unscaledTime + HostTimeout;
            while (!_answered && Time.unscaledTime < deadline)
            {
                yield return null;
            }

            if (!_lent)
            {
                // A late yes is turned down in OnReply.
                SwitchKey.Report("The unit could not be taken: " + (_answered ? _refusal : "no answer from the host"));
                Finish();
                yield break;
            }

            yield return null;
            if (IsAlive(_drone) && _drone.LocalSim && Attempt(EnterDrone, "entering the drone"))
            {
                _phase = Phase.Flying;
                yield break;
            }

            yield return Return();
        }

        private void OnTakeAnswered(string refusal, DroneMotion motion)
        {
            _answered = true;
            _refusal = refusal;
            if (refusal != null)
            {
                return;
            }

            _lent = true;
            if (IsAlive(_drone) && _drone.Identity.HasAuthority)
            {
                Attempt(() =>
                {
                    // The full physics is for an aircraft with a player.
                    _drone.NetworkplayerRef = _player.PlayerRef;
                    DroneSimulation.TakeOn(_drone, motion);
                }, "starting the simulation of the drone");
            }
            else
            {
                Plugin.Log.LogError("the host agreed, but the drone is lost or has no authority here.");
            }
        }

        private void EnterDrone()
        {
            // What the drone does under the player is the player's doing.
            if (UnitRegistry.TryGetPersistentUnit(_drone.persistentID, out _droneRecord))
            {
                _creditedBefore = _droneRecord.player;
                _droneRecord.player = _player;
            }

            PilotSeat.Enter(_player, _drone);
        }

        private void Update()
        {
            if (_phase == Phase.Flying && !IsAlive(_drone))
            {
                Plugin.Log.LogInfo("the drone is lost.");
                _phase = Phase.Lost;
            }

            if (_phase == Phase.Flying && _remote && !_drone.Identity.HasAuthority)
            {
                Plugin.Log.LogInfo("the host has taken the drone back.");
                End();
            }

            if (_phase == Phase.Lost)
            {
                _lostFor += Time.unscaledDeltaTime;
                if (_lostFor > LostDelay)
                {
                    StartCoroutine(Return());
                }
            }
        }

        private IEnumerator Return()
        {
            _phase = Phase.Returning;
            Attempt(LeaveDrone, "leaving the drone");
            yield return null;
            yield return null;

            // The host must have the drone back before the player can take another.
            float deadline = Time.unscaledTime + ReleaseTimeout;
            while (_remote && !_released && Time.unscaledTime < deadline)
            {
                yield return null;
            }

            Finish();
            if (IsAlive(_drone))
            {
                // The player stays with the drone as a spectator.
                yield break;
            }

            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            if (camera.followingUnit == null || camera.followingUnit == _drone)
            {
                camera.SwitchState(camera.freeState);
            }

            // The game ends a mission without respawn when the player loses the aircraft they had taken off in.
            if (_creditedBefore == _player && !MissionHelper.CanRespawn)
            {
                GameManager.FinishGame(GameResolution.Defeat);
            }
            else if (!DynamicMap.mapMaximized)
            {
                _player.ShowMap(0f);
            }
        }

        private void LeaveDrone()
        {
            if (_remote)
            {
                LeaveLentDrone();
                return;
            }

            if (!IsAlive(_drone))
            {
                PilotSeat.Abandon(_player, _drone);
                return;
            }

            if (_drone.Player == _player)
            {
                PilotSeat.Leave(_player, _drone, AiPilot.TakeCharge);
            }

            if (_droneRecord != null)
            {
                _droneRecord.player = _creditedBefore;
            }

            _drone.Identity.RemoveClientAuthority();
            TakeControlApi.RaiseGivenToAi(_drone);
        }

        // On a client. The host must hear about it whatever happens here, or the drone would fly on with nobody in it.
        private void LeaveLentDrone()
        {
            DroneMotion motion = null;
            if (!IsAlive(_drone))
            {
                Attempt(() => PilotSeat.Abandon(_player, _drone), "leaving the lost drone");
            }
            else if (_lent)
            {
                if (_drone.Player == _player)
                {
                    Attempt(() => PilotSeat.Leave(_player, _drone, pilot => pilot.SwitchState(null)), "leaving the seat");
                }

                Attempt(() =>
                {
                    if (_drone.LocalSim)
                    {
                        motion = DroneSimulation.Capture(_drone);
                    }

                    DroneSimulation.GiveAway(_drone);
                }, "stopping the simulation of the drone");

                if (_droneRecord != null)
                {
                    _droneRecord.player = _creditedBefore;
                }
            }

            if (_lent)
            {
                _lent = false;
                DroneMessages.Send(DroneAction.Release, _droneId, motion);
            }
        }

        private void Finish()
        {
            if (Current == this)
            {
                Current = null;
            }

            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (Current == this)
            {
                Current = null;
            }
        }

        private static bool Attempt(Action step, string what)
        {
            try
            {
                step();
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"{what} failed: {ex}");
                return false;
            }
        }

        internal static bool IsAlive(Aircraft aircraft)
        {
            return aircraft != null
                && !aircraft.disabled
                && !aircraft.HasEjected()
                && aircraft.pilots != null
                && aircraft.pilots.Length > 0
                && aircraft.pilots[0] != null
                && !aircraft.pilots[0].dead
                && !aircraft.pilots[0].ejected;
        }
    }
}
