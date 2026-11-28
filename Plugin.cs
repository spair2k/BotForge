using System;
using BepInEx;
using BepInEx.Logging;
using EFT.UI;
using HarmonyLib;

namespace BotForge
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.q8b1q.botforge";
        public const string Name = "BotForge";
        public const string Version = "0.1.0";

        internal static ManualLogSource Log;

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            BotForgeSettings.Bind(Config);

            _harmony = new Harmony(Guid);
            _harmony.PatchAll();

            Logger.LogInfo($"{Name} {Version} loaded. Console command: bf");
        }

        private void OnDestroy()
        {
            ConsoleRegistration.Unregister();
            _harmony?.UnpatchSelf();
        }
    }

    internal static class ConsoleRegistration
    {
        private static Action _unregister;

        internal static void Register()
        {
            if (_unregister != null)
            {
                return;
            }

            _unregister = ConsoleScreen.Processor.RegisterCommandGroup<BotForgeCommands>();
            Plugin.Log?.LogDebug("Console command group registered: bf");
        }

        internal static void Unregister()
        {
            _unregister?.Invoke();
            _unregister = null;
        }
    }

    [HarmonyPatch(typeof(ConsoleScreen), "InitConsole")]
    internal static class InitConsolePatch
    {
        [HarmonyPostfix]
        internal static void Postfix()
        {
            ConsoleRegistration.Register();
        }
    }
}
