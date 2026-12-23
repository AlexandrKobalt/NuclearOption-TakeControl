using System;
using System.Collections.Generic;
using Kobalt.TakeControl.Core;
using HarmonyLib;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace Kobalt.TakeControl.Control.Network
{
    /// <summary>
    /// The host's side of aircraft flown by clients (called drones here, though any type will do): decides who gets which, moves ownership and simulation, and returns
    /// a drone to its AI when the client gives it back, leaves the game or loses the ownership. The host's own player
    /// does not go through here (<see cref="ControlSession"/>).
    /// </summary>
    internal sealed class DroneLending : MonoBehaviour
    {
        private sealed class Loan
        {
            public Player Player;
            public INetworkPlayer Client;
            public Aircraft Drone;
            public PersistentUnit Record;
            public Player CreditedBefore;
        }

        // How far a client's last word about the drone may be from where the host sees it.
        private const float MaxPositionError = 400f;
        private const float MaxSpeed = 1000f;
        private const float MinTakeInterval = 0.5f;

        private static readonly Action<Player, PersistentID?> SetUnitId =
            AccessTools.MethodDelegate<Action<Player, PersistentID?>>(AccessTools.PropertySetter(typeof(Player), nameof(Player.UnitID)));

        private static readonly Dictionary<INetworkPlayer, Loan> Loans = new Dictionary<INetworkPlayer, Loan>();
        private static readonly Dictionary<INetworkPlayer, float> LastTake = new Dictionary<INetworkPlayer, float>();

        public static void Reset()
        {
            Loans.Clear();
            LastTake.Clear();
        }

        public static void OnRequest(INetworkPlayer client, DroneRequest request)
        {
            var reply = new DroneReply { Action = request.Action, Drone = request.Drone };
            try
            {
                reply.Refusal = Handle(client, request, out reply.Motion);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Drone lending: {request.Action} for {client} failed: {ex}");
                reply.Refusal = "error on the host";
                if (Loans.TryGetValue(client, out Loan broken))
                {
                    TakeBack(broken, null);
                }
            }

            Plugin.Log.LogInfo($"Drone lending: {client} {request.Action} {request.Drone}: {reply.Refusal ?? "done"}.");
            client.Send(reply, Channel.Reliable);
        }

        public static void OnDisconnected(INetworkPlayer client)
        {
            LastTake.Remove(client);
            if (Loans.TryGetValue(client, out Loan loan))
            {
                Plugin.Log.LogInfo($"Drone lending: {client} left the game.");
                TakeBack(loan, null);
            }
        }

        /// <summary>The player is about to get a newly spawned aircraft.</summary>
        public static void End(Player player)
        {
            foreach (Loan loan in new List<Loan>(Loans.Values))
            {
                if (loan.Player == player)
                {
                    TakeBack(loan, null);
                }
            }
        }

        private void Update()
        {
            if (Loans.Count == 0 || !NetworkRole.IsServer)
            {
                return;
            }

            foreach (Loan loan in new List<Loan>(Loans.Values))
            {
                // The game takes ownership away, for instance, from an aircraft under water.
                if (ControlSession.IsAlive(loan.Drone) && loan.Drone.Identity.Owner != loan.Client)
                {
                    Plugin.Log.LogInfo($"Drone lending: {loan.Client} no longer owns {loan.Drone.unitName}.");
                    TakeBack(loan, null);
                }
            }
        }

        // Returns why not, null when done.
        private static string Handle(INetworkPlayer client, DroneRequest request, out DroneMotion motion)
        {
            motion = null;
            if (!ProtocolCheck.IsMatching(client))
            {
                return "another version of " + Plugin.PluginName;
            }

            if (!client.TryGetPlayer(out Player player) || player == null)
            {
                return "not in the game yet";
            }

            Loans.TryGetValue(client, out Loan loan);
            if (request.Action == DroneAction.Release)
            {
                // Nothing to release is fine: the host may have taken the drone back already.
                if (loan != null)
                {
                    TakeBack(loan, request.Motion);
                }

                return null;
            }

            UnitRegistry.TryGetUnit(request.Drone, out Unit unit);
            Aircraft drone = unit as Aircraft;
            switch (request.Action)
            {
                case DroneAction.Take:
                    return loan != null ? "you already fly one" : Lend(client, player, drone, out motion);
                case DroneAction.HandOver:
                    return loan != null ? "you already fly one" : Accept(client, player, drone, request.Motion);
                default:
                    return "unknown request";
            }
        }

        private static string Lend(INetworkPlayer client, Player player, Aircraft drone, out DroneMotion motion)
        {
            motion = null;
            if (LastTake.TryGetValue(client, out float last) && Time.unscaledTime - last < MinTakeInterval)
            {
                return "too often";
            }

            LastTake[client] = Time.unscaledTime;
            if (player.HQ == null || player.AircraftSpawnPending)
            {
                return "not now";
            }

            if (ControlSession.IsAlive(player.Aircraft))
            {
                return "you are in an aircraft";
            }

            string whyNot = ControlSession.WhyNot(drone, player);
            if (whyNot != null)
            {
                return whyNot;
            }

            if (drone.Identity.Owner != null)
            {
                return "owned by another player";
            }

            var loan = new Loan
            {
                Player = player,
                Client = client,
                Drone = drone,
            };
            Loans[client] = loan;

            if (drone.countermeasureTrigger)
            {
                drone.Countermeasures(active: false, drone.countermeasureManager.activeIndex);
            }

            drone.pilots[0].SwitchState(null);

            // What the drone does under the player is the player's doing.
            if (UnitRegistry.TryGetPersistentUnit(drone.persistentID, out loan.Record))
            {
                loan.CreditedBefore = loan.Record.player;
                loan.Record.player = player;
            }

            PilotSeat.SetPlayerAircraft(player, drone);
            drone.NetworkplayerRef = player.PlayerRef;
            motion = DroneSimulation.Capture(drone);
            DroneSimulation.GiveAway(drone);
            drone.Identity.AssignClientAuthority(client);
            return null;
        }

        private static string Accept(INetworkPlayer client, Player player, Aircraft drone, DroneMotion motion)
        {
            if (!ControlSession.IsAlive(drone) || drone.NetworkHQ == null || player.Aircraft != drone || drone.Identity.Owner != client)
            {
                return "not your unit";
            }

            PilotSeat.SetPlayerAircraft(player, null);

            // The game destroys this unit when the player leaves the game; the drone is no longer theirs.
            SetUnitId(player, null);
            ToAi(drone, motion);
            return null;
        }

        private static void TakeBack(Loan loan, DroneMotion motion)
        {
            Loans.Remove(loan.Client);
            Aircraft drone = loan.Drone;
            try
            {
                if (ControlSession.IsAlive(drone))
                {
                    if (loan.Record != null)
                    {
                        loan.Record.player = loan.CreditedBefore;
                    }

                    ToAi(drone, motion);
                }
                else if (drone != null)
                {
                    drone.NetworkplayerRef = PlayerRef.Invalid;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Drone lending: returning the drone to the AI failed: {ex}");
            }

            // Gone when the client has left the game.
            Player player = loan.Player;
            if (player != null && (player.Aircraft == null || player.Aircraft == drone))
            {
                PilotSeat.SetPlayerAircraft(player, null);
            }
        }

        private static void ToAi(Aircraft drone, DroneMotion motion)
        {
            drone.pilots[0].player = null;
            drone.NetworkplayerRef = PlayerRef.Invalid;
            if (drone.Identity.Owner != null)
            {
                drone.Identity.RemoveClientAuthority();
            }

            DroneSimulation.TakeOn(drone, IsPlausible(drone, motion) ? motion : null);
            AiPilot.TakeCharge(drone.pilots[0]);
            TakeControlApi.RaiseGivenToAi(drone);
        }

        private static bool IsPlausible(Aircraft drone, DroneMotion motion)
        {
            return motion != null
                && (motion.Position - drone.GlobalPosition()).sqrMagnitude < MaxPositionError * MaxPositionError
                && motion.Velocity.sqrMagnitude < MaxSpeed * MaxSpeed;
        }
    }
}
