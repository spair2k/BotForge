using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.Console.Core;
using EFT.UI;

namespace BotForge
{
    internal static class BotForgeSettings
    {
        internal static ConfigEntry<int> MaxCount;
        internal static ConfigEntry<BotDifficulty> DefaultDifficulty;
        internal static ConfigEntry<EPlayerSide> DefaultSide;
        internal static ConfigEntry<bool> DefaultForced;
        internal static ConfigEntry<bool> MirrorToBepInExLog;

        internal static void Bind(ConfigFile config)
        {
            MaxCount = config.Bind(
                "General",
                "MaxCount",
                10,
                new ConfigDescription("Maximum number of bots spawned by one bf command.", new AcceptableValueRange<int>(1, 50)));

            DefaultDifficulty = config.Bind(
                "Defaults",
                "Difficulty",
                BotDifficulty.normal,
                "Difficulty used when the command omits it.");

            DefaultSide = config.Bind(
                "Defaults",
                "Side",
                EPlayerSide.Savage,
                "Side used when the command omits it. Ignored for boss/follower roles.");

            DefaultForced = config.Bind(
                "Defaults",
                "Forced",
                true,
                "Bypass wave limits and spawn-point safety checks by default.");

            MirrorToBepInExLog = config.Bind(
                "Debug",
                "MirrorToBepInExLog",
                true,
                "Also write bf command output to BepInEx log.");
        }
    }

    public class BotForgeCommands
    {
        private static readonly Dictionary<string, WildSpawnType> RoleAliases =
            new Dictionary<string, WildSpawnType>(StringComparer.OrdinalIgnoreCase)
            {
                { "scav", WildSpawnType.assault },
                { "scavs", WildSpawnType.assault },
                { "assault", WildSpawnType.assault },
                { "pmc", WildSpawnType.pmcBot },
                { "pmcbot", WildSpawnType.pmcBot },
                { "bear", WildSpawnType.pmcBEAR },
                { "usec", WildSpawnType.pmcUSEC },
                { "cursed", WildSpawnType.cursedAssault },
                { "ex", WildSpawnType.exUsec },
                { "killa", WildSpawnType.bossKilla },
                { "tagilla", WildSpawnType.bossTagilla },
                { "gluhar", WildSpawnType.bossGluhar },
                { "sanitar", WildSpawnType.bossSanitar },
                { "kojaniy", WildSpawnType.bossKojaniy },
                { "zryachiy", WildSpawnType.bossZryachiy },
                { "boar", WildSpawnType.bossBoar },
                { "kolontay", WildSpawnType.bossKolontay },
                { "partisan", WildSpawnType.bossPartisan },
                { "btr", WildSpawnType.shooterBTR }
            };

        private static readonly Dictionary<string, EPlayerSide> SideAliases =
            new Dictionary<string, EPlayerSide>(StringComparer.OrdinalIgnoreCase)
            {
                { "s", EPlayerSide.Savage },
                { "savage", EPlayerSide.Savage },
                { "scav", EPlayerSide.Savage },
                { "b", EPlayerSide.Bear },
                { "bear", EPlayerSide.Bear },
                { "u", EPlayerSide.Usec },
                { "usec", EPlayerSide.Usec }
            };

        [ConsoleCommand("bf", "", null,
            "BotForge: spawn bots. Comma-separated args or one quoted string. 'bf help' for details.",
            new[] { "botforge" })]
        public static async Task Execute(string[] args)
        {
            try
            {
                await ExecuteInternal(args);
            }
            catch (Exception ex)
            {
                Fail("Command failed: " + ex.Message);
                Plugin.Log?.LogError(ex);
            }
        }

        private static async Task ExecuteInternal(string[] args)
        {
            List<string> tokens = Normalize(args);

            if (tokens.Count == 0 || IsWord(tokens[0], "help", "?"))
            {
                PrintHelp();
                return;
            }

            if (IsWord(tokens[0], "zones"))
            {
                PrintZones();
                return;
            }

            if (IsWord(tokens[0], "roles"))
            {
                PrintEnumNames("Roles", typeof(WildSpawnType));
                return;
            }

            if (IsWord(tokens[0], "sides"))
            {
                PrintEnumNames("Sides", typeof(EPlayerSide));
                return;
            }

            if (IsWord(tokens[0], "difficulties"))
            {
                PrintEnumNames("Difficulties", typeof(BotDifficulty));
                return;
            }

            if (IsWord(tokens[0], "spawn"))
            {
                tokens.RemoveAt(0);
            }

            if (tokens.Count == 0)
            {
                Fail("Missing role. Use 'bf help'.");
                return;
            }

            if (tokens.Count > 6)
            {
                Fail("Too many arguments. Use 'bf help'.");
                return;
            }

            string roleText = tokens[0];
            string difficultyText = tokens.Count > 1 ? tokens[1] : "-";
            string countText = tokens.Count > 2 ? tokens[2] : "-";
            string sideText = tokens.Count > 3 ? tokens[3] : "-";
            string forcedText = tokens.Count > 4 ? tokens[4] : "-";
            string zoneText = tokens.Count > 5 ? tokens[5] : null;

            if (!TryParseRole(roleText, out WildSpawnType role))
            {
                Fail("Unknown role '" + roleText + "'. Use 'bf roles' for valid names.");
                return;
            }

            BotDifficulty difficulty = BotForgeSettings.DefaultDifficulty.Value;
            if (!IsDefault(difficultyText) && !TryParseEnum(difficultyText, out difficulty))
            {
                Fail("Unknown difficulty '" + difficultyText + "'. Use 'bf difficulties'.");
                return;
            }

            int count = 1;
            if (!IsDefault(countText))
            {
                if (!int.TryParse(countText, out count) || count < 1)
                {
                    Fail("Count must be a positive number, got '" + countText + "'.");
                    return;
                }
            }

            int maxCount = BotForgeSettings.MaxCount.Value;
            if (count > maxCount)
            {
                Say("Count " + count + " clamped to MaxCount " + maxCount + ".");
                count = maxCount;
            }

            EPlayerSide side = BotForgeSettings.DefaultSide.Value;
            if (!IsDefault(sideText) && !TryParseSide(sideText, out side))
            {
                Fail("Unknown side '" + sideText + "'. Use 'bf sides'.");
                return;
            }

            bool forced = BotForgeSettings.DefaultForced.Value;
            if (!IsDefault(forcedText) && !TryParseBool(forcedText, out forced))
            {
                Fail("Invalid forced flag '" + forcedText + "'. Use 1/0, true/false or t/f.");
                return;
            }

            if (!TryGetSpawner(out BotSpawner spawner))
            {
                return;
            }

            BotZone zone = null;
            if (!string.IsNullOrEmpty(zoneText) && !IsDefault(zoneText))
            {
                zone = spawner.GetZoneByName(zoneText);
                if (zone == null)
                {
                    Fail("Zone '" + zoneText + "' not found. Use 'bf zones'.");
                    return;
                }
            }

            if (zone == null)
            {
                zone = spawner.GetRandomBotZone(false);
            }

            if (zone == null)
            {
                Fail("No bot spawn zones are available on this map.");
                return;
            }

            bool isBossRole = role.IsBossOrFollower();

            for (int i = 0; i < count; i++)
            {
                if (isBossRole)
                {
                    await SpawnBoss(spawner, role, difficulty, zone, forced);
                }
                else
                {
                    await spawner.SpawnAndActivateNowDebugServer(side, zone, role, difficulty, forced);
                }
            }

            string sideLabel = isBossRole ? "boss side" : side.ToString();
            Say("Queued " + count + " x " + role + " | difficulty " + difficulty +
                " | side " + sideLabel + " | forced " + forced + " | zone " + zone.name);

            if (isBossRole)
            {
                Say("Boss/follower roles use the boss spawner: side is fixed by the game, difficulty is honored.");
            }
        }

        private static async Task SpawnBoss(BotSpawner spawner, WildSpawnType role, BotDifficulty difficulty, BotZone zone, bool forced)
        {
            BossLocationSpawn wave = new BossLocationSpawn
            {
                BossName = role.ToString(),
                BossChance = 100f,
                BossZone = zone.NameZone,
                BossDifficult = difficulty.ToString(),
                BossEscortDifficult = difficulty.ToString(),
                BossEscortType = WildSpawnType.followerBully.ToString(),
                BossEscortAmount = "0",
                Time = 1f,
                Delay = 0f,
                TriggerId = string.Empty,
                TriggerName = string.Empty,
                DependKarma = false,
                ForceSpawn = forced,
                IgnoreMaxBots = forced
            };

            wave.Init();
            await spawner.BossSpawner.Spawn(wave, new BotSpawnParams());
        }

        private static bool TryGetSpawner(out BotSpawner spawner)
        {
            spawner = null;

            if (!Singleton<GameWorld>.Instantiated)
            {
                Fail("Not in a raid: GameWorld is not active.");
                return false;
            }

            if (!Singleton<IBotGame>.Instantiated)
            {
                Fail("Bot game is not active.");
                return false;
            }

            spawner = Singleton<IBotGame>.Instance.BotsController?.BotSpawner;
            if (spawner == null)
            {
                Fail("Bot spawner is not available yet.");
                return false;
            }

            return true;
        }

        private static void PrintHelp()
        {
            Say("Usage: bf [spawn,]<role> [difficulty] [count] [side] [forced] [zone]");
            Say("Examples: bf assault,normal,3 | bf spawn,bossKilla,hard,1,bear,true");
            Say("Quoted form also works: bf \"spawn assault normal 3\"");
            Say("Use '-' for a config default. Helpers: bf zones | roles | sides | difficulties");
        }

        private static void PrintZones()
        {
            if (!TryGetSpawner(out BotSpawner spawner))
            {
                return;
            }

            string[] zones = spawner.SpawnZones(false)
                .Select(z => z.name)
                .Where(n => !string.IsNullOrEmpty(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Say(zones.Length == 0 ? "No spawn zones found." : "Zones: " + string.Join(", ", zones));
        }

        private static void PrintEnumNames(string title, Type enumType)
        {
            string[] names = Enum.GetNames(enumType)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Say(title + ": " + string.Join(", ", names));
        }

        private static List<string> Normalize(string[] args)
        {
            List<string> result = new List<string>();
            if (args == null)
            {
                return result;
            }

            char[] separators = { ' ', '\t', '\r', '\n', ',' };
            foreach (string arg in args)
            {
                if (string.IsNullOrWhiteSpace(arg))
                {
                    continue;
                }

                foreach (string piece in arg.Split(separators, StringSplitOptions.RemoveEmptyEntries))
                {
                    string trimmed = piece.Trim();
                    if (trimmed.Length > 0)
                    {
                        result.Add(trimmed);
                    }
                }
            }

            return result;
        }

        private static bool TryParseRole(string text, out WildSpawnType role)
        {
            if (RoleAliases.TryGetValue(text, out role))
            {
                return true;
            }

            return TryParseEnum(text, out role);
        }

        private static bool TryParseSide(string text, out EPlayerSide side)
        {
            if (SideAliases.TryGetValue(text, out side))
            {
                return true;
            }

            return TryParseEnum(text, out side);
        }

        private static bool TryParseEnum<T>(string text, out T value) where T : struct
        {
            if (Enum.TryParse(text, true, out value) && Enum.IsDefined(typeof(T), value))
            {
                return true;
            }

            value = default;
            return false;
        }

        private static bool TryParseBool(string text, out bool value)
        {
            switch (text.ToLowerInvariant())
            {
                case "1":
                case "t":
                case "true":
                case "y":
                case "yes":
                    value = true;
                    return true;
                case "0":
                case "f":
                case "false":
                case "n":
                case "no":
                    value = false;
                    return true;
                default:
                    value = false;
                    return false;
            }
        }

        private static bool IsDefault(string text)
        {
            return string.IsNullOrWhiteSpace(text) || text == "-" || text.Equals("default", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsWord(string text, params string[] words)
        {
            foreach (string word in words)
            {
                if (text.Equals(word, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void Say(string message)
        {
            ConsoleScreen.Log("[BotForge] " + message);
            if (BotForgeSettings.MirrorToBepInExLog != null && BotForgeSettings.MirrorToBepInExLog.Value)
            {
                Plugin.Log?.LogInfo(message);
            }
        }

        private static void Fail(string message)
        {
            ConsoleScreen.LogError("[BotForge] " + message);
            if (BotForgeSettings.MirrorToBepInExLog != null && BotForgeSettings.MirrorToBepInExLog.Value)
            {
                Plugin.Log?.LogWarning(message);
            }
        }
    }
}
