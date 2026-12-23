using System;
using Kobalt.TakeControl.Core;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace Kobalt.TakeControl.Control.Network
{
    internal enum DroneAction : byte
    {
        /// <summary>The player takes an AI drone.</summary>
        Take,

        /// <summary>The player gives a taken drone back.</summary>
        Release,

        /// <summary>The player gives the drone they spawned in to the AI.</summary>
        HandOver
    }

    /// <summary>Client to host. The motion comes with a drone that is given away, if the client still has it.</summary>
    internal struct DroneRequest
    {
        public DroneAction Action;
        public PersistentID Drone;
        public DroneMotion Motion;
    }

    /// <summary>Host to client. An empty refusal means yes; the motion comes with a drone that is taken.</summary>
    internal struct DroneReply
    {
        public DroneAction Action;
        public PersistentID Drone;
        public string Refusal;
        public DroneMotion Motion;
    }

    /// <summary>
    /// The exchange about drones between a client and the host. Raise the version in <see cref="ProtocolCheck"/> when
    /// the layout changes. A client may send only to a host known to have the mod.
    /// </summary>
    internal static class DroneMessages
    {
        private const int MaxTanks = 32;

        private static NetworkManagerNuclearOption _hookedManager;

        public static void Hook(NetworkManagerNuclearOption manager)
        {
            if (manager == null || ReferenceEquals(_hookedManager, manager))
            {
                return;
            }

            _hookedManager = manager;
            Writer<DroneRequest>.Write = (writer, message) =>
            {
                writer.WriteByte((byte)message.Action);
                writer.WritePackedUInt32(message.Drone.Id);
                WriteMotion(writer, message.Motion);
            };
            Reader<DroneRequest>.Read = reader => new DroneRequest
            {
                Action = (DroneAction)reader.ReadByte(),
                Drone = new PersistentID { Id = reader.ReadPackedUInt32() },
                Motion = ReadMotion(reader),
            };
            Writer<DroneReply>.Write = (writer, message) =>
            {
                writer.WriteByte((byte)message.Action);
                writer.WritePackedUInt32(message.Drone.Id);
                writer.WriteString(message.Refusal ?? string.Empty);
                WriteMotion(writer, message.Motion);
            };
            Reader<DroneReply>.Read = reader => new DroneReply
            {
                Action = (DroneAction)reader.ReadByte(),
                Drone = new PersistentID { Id = reader.ReadPackedUInt32() },
                Refusal = reader.ReadString(),
                Motion = ReadMotion(reader),
            };

            try
            {
                MessagePacker.RegisterMessage<DroneRequest>();
                MessagePacker.RegisterMessage<DroneReply>();
            }
            catch (ArgumentException ex)
            {
                Plugin.Log.LogError($"Drone control over the network is off: {ex.Message}");
                return;
            }

            manager.Server.Started.AddListener(() =>
            {
                DroneLending.Reset();
                manager.Server.MessageHandler.RegisterHandler<DroneRequest>(DroneLending.OnRequest, false);
            });
            manager.Server.Disconnected.AddListener(DroneLending.OnDisconnected);
            manager.Client.Started.AddListener(() =>
                manager.Client.MessageHandler.RegisterHandler<DroneReply>((_, reply) => ControlSession.OnReply(reply), false));
        }

        public static void Send(DroneAction action, PersistentID drone, DroneMotion motion = null)
        {
            NetworkManagerNuclearOption.i.Client.Send(new DroneRequest { Action = action, Drone = drone, Motion = motion }, Channel.Reliable);
        }

        private static void WriteMotion(NetworkWriter writer, DroneMotion motion)
        {
            writer.WriteBoolean(motion != null);
            if (motion == null)
            {
                return;
            }

            writer.WriteGlobalPosition(motion.Position);
            writer.WriteVector3(motion.Rotation * Vector3.forward);
            writer.WriteVector3(motion.Rotation * Vector3.up);
            writer.WriteVector3(motion.Velocity);
            writer.WriteVector3(motion.AngularVelocity);
            writer.WriteSingle(motion.Throttle);
            int tanks = Mathf.Min(motion.Tanks.Length, MaxTanks);
            writer.WriteByte((byte)tanks);
            for (int i = 0; i < tanks; i++)
            {
                writer.WriteSingle(motion.Tanks[i].x);
                writer.WriteSingle(motion.Tanks[i].y);
            }
        }

        private static DroneMotion ReadMotion(NetworkReader reader)
        {
            if (!reader.ReadBoolean())
            {
                return null;
            }

            var motion = new DroneMotion { Position = reader.ReadGlobalPosition() };
            Vector3 forward = reader.ReadVector3();
            Vector3 up = reader.ReadVector3();
            motion.Velocity = reader.ReadVector3();
            motion.AngularVelocity = reader.ReadVector3();
            motion.Throttle = reader.ReadSingle();
            motion.Tanks = new Vector2[Mathf.Min(reader.ReadByte(), MaxTanks)];
            bool valid = IsFinite(forward) && IsFinite(up) && forward.sqrMagnitude > 0.1f
                && IsFinite(motion.Velocity) && IsFinite(motion.AngularVelocity) && IsFinite(motion.Throttle)
                && IsFinite(motion.Position.x) && IsFinite(motion.Position.y) && IsFinite(motion.Position.z);
            for (int i = 0; i < motion.Tanks.Length; i++)
            {
                motion.Tanks[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                valid &= IsFinite(motion.Tanks[i].x) && IsFinite(motion.Tanks[i].y);
            }

            if (!valid)
            {
                return null;
            }

            motion.Rotation = Quaternion.LookRotation(forward, up);
            return motion;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
