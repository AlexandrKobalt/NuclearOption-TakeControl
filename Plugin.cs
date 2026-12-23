using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Kobalt.TakeControl.Control;
using Kobalt.TakeControl.Control.Network;
using Kobalt.TakeControl.Core;
using NuclearOption.Networking;

namespace Kobalt.TakeControl
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "kobalt.takecontrol";
        public const string PluginName = "Kobalt Take Control";
        public const string PluginVersion = "0.1.0";

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            _harmony = new Harmony(PluginGuid);
            ApplyPatchesDefensively();
            gameObject.AddComponent<SwitchKey>();
            gameObject.AddComponent<DroneLending>();

            // The network manager may already exist if the plugin was loaded late; otherwise NetworkHookPatch hooks it.
            if (NetworkManagerNuclearOption.IsLoaded)
            {
                ProtocolCheck.Hook(NetworkManagerNuclearOption.i);
                DroneMessages.Hook(NetworkManagerNuclearOption.i);
            }
        }

        private void ApplyPatchesDefensively()
        {
            int classCount = 0;
            int methodCount = 0;
            int failureCount = 0;

            Type[] types = AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly);
            foreach (Type type in types)
            {
                if (type.GetCustomAttribute<HarmonyPatch>() == null)
                {
                    continue;
                }

                try
                {
                    var patchedMethods = _harmony.CreateClassProcessor(type).Patch();
                    int count = patchedMethods?.Count ?? 0;
                    if (count == 0)
                    {
                        failureCount++;
                        Log.LogError($"Harmony patch class '{type.FullName}' matched 0 target methods. Game API may have changed.");
                    }
                    else
                    {
                        classCount++;
                        methodCount += count;
                    }
                }
                catch (Exception ex)
                {
                    failureCount++;
                    Log.LogError($"Failed to apply Harmony patch class '{type.FullName}': {ex}");
                }
            }

            if (failureCount > 0)
            {
                Log.LogWarning($"{PluginName} {PluginVersion} initialized with {failureCount} patch error(s) ({classCount} patch classes / {methodCount} methods active).");
            }
            else
            {
                Log.LogInfo($"{PluginName} {PluginVersion} loaded successfully ({classCount} patch classes / {methodCount} methods patched).");
            }
        }
    }
}
