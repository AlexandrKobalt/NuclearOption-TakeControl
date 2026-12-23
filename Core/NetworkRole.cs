using NuclearOption.Networking;

namespace Kobalt.TakeControl.Core
{
    /// <summary>Which side of the game's Mirage network this machine is on. Single player counts as the server.</summary>
    internal static class NetworkRole
    {
        /// <summary>The server or host (also true in single player).</summary>
        public static bool IsServer
        {
            get
            {
                NetworkManagerNuclearOption manager = NetworkManagerNuclearOption.i;
                return manager != null && manager.Server.Active;
            }
        }

        /// <summary>A connected client that is not also the host.</summary>
        public static bool IsRemoteClient
        {
            get
            {
                NetworkManagerNuclearOption manager = NetworkManagerNuclearOption.i;
                return manager != null && manager.Client.Active && !manager.Server.Active;
            }
        }
    }
}
