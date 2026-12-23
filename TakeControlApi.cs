using System;

namespace Kobalt.TakeControl
{
    /// <summary>For other mods. Everything here is called on the host (also in single player).</summary>
    public static class TakeControlApi
    {
        /// <summary>
        /// A player has given the aircraft to the AI, and the game's AI already flies it. A mod with an AI of its own
        /// may put its state in here (<c>Pilot.SwitchState</c>).
        /// </summary>
        public static event Action<Aircraft> GivenToAi;

        internal static void RaiseGivenToAi(Aircraft aircraft)
        {
            if (GivenToAi == null)
            {
                return;
            }

            foreach (Action<Aircraft> subscriber in GivenToAi.GetInvocationList())
            {
                try
                {
                    subscriber(aircraft);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"{subscriber.Method.DeclaringType?.Assembly.GetName().Name} failed to handle an aircraft given to the AI: {ex}");
                }
            }
        }
    }
}
