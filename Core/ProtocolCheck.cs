using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;

namespace Kobalt.TakeControl.Core
{
    /// <summary>
    /// Host to client and back: the network protocol the sender's copy of the mod speaks. The layout of this message
    /// must never change, or different versions could not tell each other apart.
    /// </summary>
    internal struct ProtocolMessage
    {
        public byte Version;
    }

    /// <summary>
    /// Finds out whether the host and a client have copies of the mod that understand each other; neither the game nor
    /// BepInEx compares mods. The host speaks first and a client only answers: a server without the mod counts unknown
    /// messages as errors and in the end disconnects their sender, while a client without the mod ignores them.
    /// </summary>
    internal static class ProtocolCheck
    {
        /// <summary>Raise when the mod's network messages change, not with every release.</summary>
        private const byte Version = 1;

        private static readonly HashSet<INetworkPlayer> MatchingClients = new HashSet<INetworkPlayer>();
        private static NetworkManagerNuclearOption _hookedManager;

        // 0: the host has not named its version, so it has no mod or one from before this check.
        private static byte _hostVersion;

        /// <summary>On a client: why the mod cannot work with this host, or null when it can.</summary>
        public static string HostProblem
        {
            get
            {
                if (_hostVersion == Version)
                {
                    return null;
                }

                if (_hostVersion == 0)
                {
                    return "the host does not have " + Plugin.PluginName + " or has an old version";
                }

                return _hostVersion > Version
                    ? "the host has a newer version of " + Plugin.PluginName + ", update yours"
                    : "the host has an older version of " + Plugin.PluginName;
            }
        }

        /// <summary>On the host: whether this client has a matching copy of the mod.</summary>
        public static bool IsMatching(INetworkPlayer client)
        {
            return client != null && (client.IsHost || MatchingClients.Contains(client));
        }

        public static void Hook(NetworkManagerNuclearOption manager)
        {
            if (manager == null || ReferenceEquals(_hookedManager, manager))
            {
                return;
            }

            _hookedManager = manager;
            Writer<ProtocolMessage>.Write = (writer, message) => writer.WriteByte(message.Version);
            Reader<ProtocolMessage>.Read = reader => new ProtocolMessage { Version = reader.ReadByte() };
            try
            {
                MessagePacker.RegisterMessage<ProtocolMessage>();
            }
            catch (ArgumentException ex)
            {
                Plugin.Log.LogError($"The version check is off: {ex.Message}");
                return;
            }

            manager.Server.Started.AddListener(() =>
            {
                MatchingClients.Clear();
                manager.Server.MessageHandler.RegisterHandler<ProtocolMessage>(OnClientVersion, false);
            });
            manager.Server.Authenticated.AddListener(GreetClient);
            manager.Server.Disconnected.AddListener(client => MatchingClients.Remove(client));
            manager.Client.Started.AddListener(() =>
            {
                _hostVersion = 0;
                manager.Client.MessageHandler.RegisterHandler<ProtocolMessage>(OnHostVersion, false);
            });
        }

        private static void GreetClient(INetworkPlayer client)
        {
            if (!client.IsHost)
            {
                client.Send(new ProtocolMessage { Version = Version }, Channel.Reliable);
            }
        }

        private static void OnHostVersion(INetworkPlayer host, ProtocolMessage message)
        {
            _hostVersion = message.Version;
            Plugin.Log.LogInfo($"Network protocol: host {message.Version}, this game {Version}.");
            host.Send(new ProtocolMessage { Version = Version }, Channel.Reliable);
        }

        private static void OnClientVersion(INetworkPlayer client, ProtocolMessage message)
        {
            Plugin.Log.LogInfo($"Network protocol: {client} {message.Version}, this host {Version}.");
            if (message.Version == Version)
            {
                MatchingClients.Add(client);
            }
            else
            {
                MatchingClients.Remove(client);
            }
        }
    }
}
