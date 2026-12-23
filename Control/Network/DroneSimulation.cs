using System;
using System.Collections.Generic;
using System.Threading;
using Kobalt.TakeControl.Core;
using HarmonyLib;
using Mirage;
using NuclearOption.NetworkTransforms;
using UnityEngine;

namespace Kobalt.TakeControl.Control.Network
{
    /// <summary>What the next machine must know to go on simulating a drone where the previous one stopped.</summary>
    internal sealed class DroneMotion
    {
        public GlobalPosition Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
        public Vector3 AngularVelocity;
        public float Throttle;

        /// <summary>For each fuel tank: the fuel, and the mass of the part it sits in. Only the machine that simulates
        /// the aircraft takes burnt fuel off the mass.</summary>
        public Vector2[] Tanks;
    }

    /// <summary>
    /// Moves the simulation of a flying drone from one machine to another. The game decides who simulates an aircraft
    /// once, when it spawns, and only knows how to stop simulating later; what it sets up at spawn for the simulating
    /// machine is set up here again. Who owns the drone is decided by the host (<see cref="DroneLending"/>).
    /// </summary>
    internal static class DroneSimulation
    {
        private static readonly AccessTools.FieldRef<Aircraft, bool> InitializedLocalSim =
            AccessTools.FieldRefAccess<Aircraft, bool>("initializedLocalSim");
        private static readonly AccessTools.FieldRef<FuelTank, UnitPart> TankPart =
            AccessTools.FieldRefAccess<FuelTank, UnitPart>("part");
        private static readonly System.Reflection.FieldInfo PartCheckerField = AccessTools.Field(typeof(Aircraft), "partChecker");
        private static readonly AccessTools.FieldRef<Aircraft, List<AeroPart>> AeroParts =
            AccessTools.FieldRefAccess<Aircraft, List<AeroPart>>("partsWithAero");
        private static readonly AccessTools.FieldRef<Aircraft, List<ControlSurface>> ControlSurfaces =
            AccessTools.FieldRefAccess<Aircraft, List<ControlSurface>>("controlSurfaces");
        private static readonly Action<AeroPart> StartAero =
            AccessTools.MethodDelegate<Action<AeroPart>>(AccessTools.Method(typeof(AeroPart), "AeroPart_OnInitialize"));
        private static readonly Action<ControlSurface> StartSurface =
            AccessTools.MethodDelegate<Action<ControlSurface>>(AccessTools.Method(typeof(ControlSurface), "ControlSurface_OnInitialize"));

        private static readonly AccessTools.FieldRef<SnapshotBuffer<NetworkTransformBase.LocalSnapshot>, List<SnapshotBuffer<NetworkTransformBase.LocalSnapshot>.TimedSnapshot>> Snapshots =
            AccessTools.FieldRefAccess<SnapshotBuffer<NetworkTransformBase.LocalSnapshot>, List<SnapshotBuffer<NetworkTransformBase.LocalSnapshot>.TimedSnapshot>>("buffer");
        private static readonly AccessTools.FieldRef<AircraftNetworkTransform, CancellationTokenSource> SendingCancel =
            AccessTools.FieldRefAccess<AircraftNetworkTransform, CancellationTokenSource>("cancelClientAuthUpdate");
        private static readonly System.Reflection.MethodInfo SendSnapshot =
            AccessTools.Method(typeof(AircraftNetworkTransform), "ClientAuthUpdate");

        private static readonly System.Reflection.FieldInfo OwnerSnapshots = AccessTools.Field(typeof(AircraftNetworkTransform), "clientSnapshots");
        private static readonly AccessTools.FieldRef<AircraftNetworkTransform, Queue<(NetworkTransformBase.NetworkSnapshot, double, double)>> OwnerQueue =
            AccessTools.FieldRefAccess<AircraftNetworkTransform, Queue<(NetworkTransformBase.NetworkSnapshot, double, double)>>("_clientAuthQueue");
        private static readonly AccessTools.FieldRef<AircraftNetworkTransform, ExponentialMovingAverage> OwnerOffset =
            AccessTools.FieldRefAccess<AircraftNetworkTransform, ExponentialMovingAverage>("clientAuthOffset");
        private static readonly AccessTools.FieldRef<AircraftNetworkTransform, ExponentialMovingAverage> OwnerRoundTrip =
            AccessTools.FieldRefAccess<AircraftNetworkTransform, ExponentialMovingAverage>("clientRttEMA");
        private static readonly AccessTools.FieldRef<AircraftNetworkTransform, int> OwnerRejects =
            AccessTools.FieldRefAccess<AircraftNetworkTransform, int>("rejectResetCount");
        private static readonly AccessTools.FieldRef<AircraftNetworkTransform, double>[] OwnerTimes =
        {
            AccessTools.FieldRefAccess<AircraftNetworkTransform, double>("lastClientLocalTime"),
            AccessTools.FieldRefAccess<AircraftNetworkTransform, double>("lastReceivedClientTime"),
            AccessTools.FieldRefAccess<AircraftNetworkTransform, double>("lastServerLocalTime"),
            AccessTools.FieldRefAccess<AircraftNetworkTransform, double>("lastClientSnapshotTime"),
        };

        public static DroneMotion Capture(Aircraft drone)
        {
            List<FuelTank> tanks = drone.GetFuelTanks();
            var motion = new DroneMotion
            {
                Position = drone.rb.transform.GlobalPosition(),
                Rotation = drone.rb.transform.rotation,
                Velocity = drone.rb.linearVelocity,
                AngularVelocity = drone.rb.angularVelocity,
                Throttle = drone.GetInputs().throttle,
                Tanks = new Vector2[tanks.Count],
            };
            for (int i = 0; i < tanks.Count; i++)
            {
                if (tanks[i] != null && TankPart(tanks[i]) != null)
                {
                    motion.Tanks[i] = new Vector2(tanks[i].fuelMass, TankPart(tanks[i]).mass);
                }
            }

            return motion;
        }

        /// <summary>This machine stops simulating the drone and follows the snapshots of the one that does.</summary>
        public static void GiveAway(Aircraft drone)
        {
            AircraftNetworkTransform network = drone.GetComponent<AircraftNetworkTransform>();
            StopSending(network);
            Forget(network);

            // The game may have done this part itself when the ownership was taken away.
            if (drone.LocalSim)
            {
                drone.SetLocalSim(localSim: false);
            }

            foreach (FuelTank tank in drone.GetFuelTanks())
            {
                if (tank != null)
                {
                    tank.enabled = false;
                }
            }
        }

        /// <summary>This machine starts simulating the drone. <paramref name="motion"/> is null when the previous one is
        /// gone; the drone then goes on from where it is seen here.</summary>
        public static void TakeOn(Aircraft drone, DroneMotion motion)
        {
            if (drone.LocalSim)
            {
                return;
            }

            AircraftNetworkTransform network = drone.GetComponent<AircraftNetworkTransform>();
            Forget(network);
            if (motion != null)
            {
                Apply(drone, motion);
            }

            // Before the change: with the full physics the parts are no longer children of the aircraft.
            ControlSurface[] surfaces = drone.GetComponentsInChildren<ControlSurface>(includeInactive: true);
            LandingGear[] gears = drone.GetComponentsInChildren<LandingGear>(includeInactive: true);

            // The game reports the change as an error; everything it warns about is done below.
            InitializedLocalSim(drone) = false;
            drone.SetLocalSim(localSim: true);

            // Or the first step would see the whole speed as acceleration and hurt the pilot.
            drone.velocityPrev = Vector3.zero;
            foreach (Pilot pilot in drone.pilots)
            {
                pilot.velocityPrev = Vector3.zero;
            }

            PartCheckerField.SetValue(drone, Activator.CreateInstance(PartCheckerField.FieldType, drone));
            foreach (AeroPart part in new List<AeroPart>(AeroParts(drone)))
            {
                if (part != null)
                {
                    StartAero(part);
                }
            }

            foreach (ControlSurface surface in surfaces)
            {
                if (!ControlSurfaces(drone).Contains(surface))
                {
                    StartSurface(surface);
                }
            }

            foreach (FuelTank tank in drone.GetFuelTanks())
            {
                if (tank != null)
                {
                    tank.enabled = true;
                }
            }

            foreach (LandingGear gear in gears)
            {
                gear.enabled = drone.gearState != LandingGear.GearState.LockedRetracted;
            }

            if (NetworkRole.IsRemoteClient)
            {
                StartSending(network);
            }
        }

        private static void Apply(Aircraft drone, DroneMotion motion)
        {
            Vector3 position = motion.Position.ToLocalPosition();
            drone.transform.SetPositionAndRotation(position, motion.Rotation);
            drone.rb.position = position;
            drone.rb.rotation = motion.Rotation;
            drone.rb.linearVelocity = motion.Velocity;
            drone.rb.angularVelocity = motion.AngularVelocity;
            drone.GetInputs().throttle = Mathf.Clamp01(motion.Throttle);

            List<FuelTank> tanks = drone.GetFuelTanks();
            for (int i = 0; i < tanks.Count && i < motion.Tanks.Length; i++)
            {
                FuelTank tank = tanks[i];
                UnitPart part = tank != null ? TankPart(tank) : null;
                float mass = motion.Tanks[i].y;
                if (part == null || part.rb == null || !(mass > 0f) || mass > part.mass + tank.GetCapacity())
                {
                    continue;
                }

                tank.fuelMass = Mathf.Clamp(motion.Tanks[i].x, 0f, tank.GetCapacity());
                part.ModifyMass(mass - part.mass);
            }
        }

        // The game starts this only when the aircraft spawns.
        private static void StartSending(AircraftNetworkTransform network)
        {
            StopSending(network);
            var cancel = new CancellationTokenSource();
            SendingCancel(network) = cancel;
            var send = (Action)Delegate.CreateDelegate(typeof(Action), network, SendSnapshot);
            network.StartSlowUpdateDelayed(network.SyncInterval, send, cancel.Token);
        }

        private static void StopSending(AircraftNetworkTransform network)
        {
            CancellationTokenSource cancel = SendingCancel(network);
            if (cancel != null)
            {
                cancel.Cancel();
                SendingCancel(network) = null;
            }
        }

        // Old snapshots would throw the drone back, and the host would measure the new owner's clock against the old one's.
        private static void Forget(AircraftNetworkTransform network)
        {
            Snapshots(network.SnapshotBuffer).Clear();
            if (!NetworkRole.IsServer)
            {
                return;
            }

            var snapshots = (Array)OwnerSnapshots.GetValue(network);
            Array.Clear(snapshots, 0, snapshots.Length);
            OwnerQueue(network).Clear();
            OwnerOffset(network).Reset();
            OwnerRoundTrip(network).Reset();
            OwnerRejects(network) = 0;
            foreach (AccessTools.FieldRef<AircraftNetworkTransform, double> time in OwnerTimes)
            {
                time(network) = 0.0;
            }

            // Starts the speed check anew from where the drone is now.
            network.Setup(network.SendBatcher);
        }
    }
}
