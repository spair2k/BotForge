using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BepInEx.Configuration;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.Console.Core;
using EFT.Customization;
using EFT.Game.Spawning;
using EFT.UI;
using JsonType;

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
                "Side used when the command omits it and the role does not imply a side. Explicit side always wins.");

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

        // Short commands such as "bf usec" must not inherit a config side that
        // contradicts the role. Explicit side arguments still take precedence.
        private static readonly Dictionary<WildSpawnType, EPlayerSide> RoleSideDefaults =
            new Dictionary<WildSpawnType, EPlayerSide>
            {
                { WildSpawnType.pmcBEAR, EPlayerSide.Bear },
                { WildSpawnType.pmcUSEC, EPlayerSide.Usec },
                { WildSpawnType.assault, EPlayerSide.Savage },
                { WildSpawnType.cursedAssault, EPlayerSide.Savage }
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

            string roleText = tokens[0];
            bool wantsRandomBoss = IsWord(roleText, "boss");

            WildSpawnType role = default;
            if (wantsRandomBoss && tokens.Count > 1 &&
                TryParseRole(tokens[1], out WildSpawnType requestedBoss) &&
                IsSelectableBoss(requestedBoss))
            {
                // "bf boss,killa" means that exact boss, not a random one.
                role = requestedBoss;
                wantsRandomBoss = false;
                tokens.RemoveAt(1);
            }

            if (tokens.Count > 6)
            {
                Fail("Too many arguments. Use 'bf help'.");
                return;
            }

            string difficultyText = tokens.Count > 1 ? tokens[1] : "-";
            string countText = tokens.Count > 2 ? tokens[2] : "-";
            string sideText = tokens.Count > 3 ? tokens[3] : "-";
            string forcedText = tokens.Count > 4 ? tokens[4] : "-";
            string zoneText = tokens.Count > 5 ? tokens[5] : null;

            if (!wantsRandomBoss && !TryParseRole(roleText, out role))
            {
                Fail("Unknown role '" + roleText + "'. Use 'bf roles' for valid names.");
                return;
            }

            // The game marks pmcBEAR/pmcUSEC/pmcBot as both boss and follower. Using
            // IsBossOrFollower() here would send ordinary PMCs to the boss spawner and
            // silently override their side with Savage.
            bool isBossRole = wantsRandomBoss || (!IsPmcRole(role) && role.IsBossOrFollower());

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

            EPlayerSide side;
            if (IsDefault(sideText))
            {
                side = ResolveDefaultSide(role, isBossRole);
            }
            else if (!TryParseSide(sideText, out side))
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

            if (wantsRandomBoss)
            {
                // An auto-picked random spawn zone must not narrow the boss pool;
                // only an explicitly requested zone should do that.
                BotZone bossSelectionZone = IsDefault(zoneText) ? null : zone;
                if (!TryPickRandomBoss(bossSelectionZone, out role, out string bossSource))
                {
                    Fail("No bosses are available on the current location" +
                         (bossSelectionZone == null ? "" : " for zone " + zone.name) +
                         ". Name one explicitly, e.g. 'bf boss,tagilla'.");
                    return;
                }

                Say("Random boss from " + bossSource + ": " + role + ".");
            }

            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                if (isBossRole)
                {
                    if (await SpawnBoss(spawner, role, difficulty, zone, forced)) spawned++;
                }
                else
                {
                    if (await SpawnRegular(spawner, side, role, difficulty, zone, forced)) spawned++;
                }
            }

            if (spawned == 0)
            {
                Fail("Nothing was spawned. See BotForge messages above for the reason.");
                return;
            }

            string sideLabel = isBossRole ? "boss side" : side.ToString();
            Say("Spawned " + spawned + " of " + count + " x " + role + " | difficulty " + difficulty +
                " | side " + sideLabel + " | forced " + forced + " | zone " + zone.name);

            if (isBossRole)
            {
                Say("Boss/follower roles use the boss spawner: side is fixed by the game, difficulty is honored.");
            }
        }

        private static bool IsPmcRole(WildSpawnType role) =>
            role == WildSpawnType.pmcBEAR || role == WildSpawnType.pmcUSEC || role == WildSpawnType.pmcBot;

        private static EPlayerSide ResolveDefaultSide(WildSpawnType role, bool isBossRole)
        {
            // Boss spawner owns the side, so a role default would be misleading here.
            if (!isBossRole && RoleSideDefaults.TryGetValue(role, out EPlayerSide roleSide))
            {
                return roleSide;
            }

            return BotForgeSettings.DefaultSide.Value;
        }

        private static bool IsSelectableBoss(WildSpawnType role)
        {
            // IsBoss() alone would admit PMCs, exUsec and BTR: the game marks those
            // as boss+follower. IsPureBoss() is the game's own named-boss filter.
            if (!role.IsPureBoss() || role.IsInfected())
            {
                return false;
            }

            return role != WildSpawnType.bossTest &&
                   role != WildSpawnType.gifter &&
                   role != WildSpawnType.bossBoarSniper &&
                   role != WildSpawnType.bossKillaAgro &&
                   role != WildSpawnType.bossTagillaAgro;
        }

        private static bool BossZoneMatches(BossLocationSpawn wave, BotZone zone)
        {
            if (zone == null || string.IsNullOrWhiteSpace(wave.BossZone))
            {
                return true;
            }

            return wave.BossZone
                .Split(',')
                .Select(part => part.Trim())
                .Any(part => part.Length == 0 ||
                             string.Equals(part, zone.NameZone, StringComparison.OrdinalIgnoreCase));
        }

        private static WildSpawnType? ParseBossName(string bossName)
        {
            if (string.IsNullOrWhiteSpace(bossName))
            {
                return null;
            }

            return Enum.TryParse(bossName.Trim(), true, out WildSpawnType role)
                ? (WildSpawnType?)role
                : null;
        }

        // The raid scenario exposes the parsed role in BossType; the backend location keeps the
        // configured name in BossName. Accept either source so one selector serves both.
        private static WildSpawnType? ResolveWaveRole(BossLocationSpawn wave)
        {
            WildSpawnType? byName = ParseBossName(wave.BossName);
            if (byName.HasValue)
            {
                return byName;
            }

            return wave.BossType == default ? (WildSpawnType?)null : wave.BossType;
        }

        private static WildSpawnType[] CollectBossRoles(BossLocationSpawn[] waves, BotZone zone, bool onlyRolled)
        {
            return waves
                .Where(wave => wave != null)
                .Where(wave => !onlyRolled || wave.ShallSpawn)
                .Where(wave => BossZoneMatches(wave, zone))
                .Select(ResolveWaveRole)
                .Where(role => role.HasValue && IsSelectableBoss(role.Value))
                .Select(role => role.Value)
                .Distinct()
                .ToArray();
        }

        private static bool TryGetBossRoles(
            BossLocationSpawn[] waves,
            BotZone zone,
            bool preferRolled,
            out WildSpawnType[] roles)
        {
            roles = Array.Empty<WildSpawnType>();
            if (waves == null)
            {
                return false;
            }

            // A boss configured for the location stays selectable even when this raid's roll
            // skipped it (ShallSpawn = false). `bf boss` is an explicit spawn request, so the
            // rolled subset is a preference, not a gate.
            WildSpawnType[] configured = CollectBossRoles(waves, zone, false);
            if (preferRolled)
            {
                WildSpawnType[] rolled = CollectBossRoles(waves, zone, true);
                roles = rolled.Length > 0 ? rolled : configured;
            }
            else
            {
                roles = configured;
            }

            return roles.Length > 0;
        }

        private static bool TryPickFromScenario(BotZone zone, out WildSpawnType[] roles)
        {
            roles = Array.Empty<WildSpawnType>();
            if (!Singleton<IBotGame>.Instantiated)
            {
                return false;
            }

            BossLocationSpawn[] waves =
                Singleton<IBotGame>.Instance.BossSpawnScenario?.BossSpawnWaves;
            return TryGetBossRoles(waves, zone, true, out roles);
        }

        private static bool TryPickFromBackendLocation(BotZone zone, out WildSpawnType[] roles)
        {
            roles = Array.Empty<WildSpawnType>();

            string locationId = Singleton<GameWorld>.Instance?.LocationId;
            if (string.IsNullOrEmpty(locationId))
            {
                Plugin.Log?.LogInfo("[boss] backend fallback skipped: no current location id.");
                return false;
            }

            LocationSettings settings = Singleton<ClientApplication<IEftSession>>.Instance
                ?.GetClientBackEndSession()?.LocationSettings;
            if (settings?.locations == null ||
                !settings.locations.TryGetValue(locationId, out LocationSettings.Location location))
            {
                Plugin.Log?.LogInfo("[boss] backend fallback skipped: location settings unavailable for '" + locationId + "'.");
                return false;
            }

            return TryGetBossRoles(location.BossLocationSpawn, zone, false, out roles);
        }

        private static bool TryPickRandomBoss(BotZone zone, out WildSpawnType role, out string source)
        {
            WildSpawnType[] roles;
            if (TryPickFromScenario(zone, out roles))
            {
                source = "current raid";
            }
            else if (TryPickFromBackendLocation(zone, out roles))
            {
                source = "location config";
            }
            else
            {
                Plugin.Log?.LogInfo("[boss] no selectable boss for zone " + (zone?.NameZone ?? "<any>") + ".");
                role = default;
                source = string.Empty;
                return false;
            }

            Plugin.Log?.LogInfo("[boss] candidates from " + source + " for zone " +
                (zone?.NameZone ?? "<any>") + ": " + string.Join(", ", roles.Select(candidate => candidate.ToString())));
            role = roles.RandomElement();
            return true;
        }

        private static async Task<bool> SpawnRegular(BotSpawner spawner, EPlayerSide side, WildSpawnType role,
            BotDifficulty difficulty, BotZone zone, bool forced)
        {
            // Local debug profiles are absent in this build and lack a Voice customization,
            // so take a real backend profile and override its identity instead.
            Profile profile = await FetchBackendProfile(spawner, side, role, difficulty);
            if (profile == null)
            {
                Fail("No backend bot profile is available. Retry after the bot profile pool has loaded.");
                return false;
            }

            profile.Info.Side = side;
            profile.Info.Settings.Role = role;
            profile.Info.Settings.BotDifficulty = difficulty;
            EnsureVoice(profile, side);
            BotActivationDiagnostics.Track(profile.ProfileId);

            await Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(
                ObjectsFactory.PoolsCategory.Raid,
                ObjectsFactory.AssemblyType.Local,
                profile.GetAllPrefabPaths(allCustomization: false).ToArray(),
                JobYieldPriority.General);

            BotCreationData data = BotCreationData.CreateWithoutProfile(
                new PredefinedProfileDataParams(side, role, difficulty, profile));
            data.Profiles.Add(profile);

            // SelectAISpawnPoints treats pmcBEAR/pmcUSEC/pmcBot as PMC waves and filters
            // points by PMC category and side. With bots disabled, Factory has no points
            // that pass those filters, so pick a raw zone marker like the game's own
            // DebugSpawnAnyway does and spawn on it directly.
            List<SpawnPointMarker> markers = zone.SpawnPointMarkers?
                .Where(marker => marker != null && marker.SpawnPoint != null)
                .ToList();
            if (markers == null || markers.Count == 0)
            {
                Fail("Zone '" + zone.name + "' has no spawn point markers.");
                return false;
            }

            SpawnPointMarker marker = markers.FirstOrDefault(m => m.SpawnPoint.IsValid(side)) ?? markers[0];
            Plugin.Log?.LogInfo("BotForge: spawning " + role + " side " + side +
                " in " + zone.name + " from marker " + marker.SpawnPoint.Id +
                " (" + markers.Count + " marker(s) available).");
            spawner.SpawnBotsInZoneOnPositions(
                new List<ISpawnPoint> { marker.SpawnPoint }, zone, data);
            return true;
        }

        private static async Task<Profile> FetchBackendProfile(BotSpawner spawner, EPlayerSide side,
            WildSpawnType role, BotDifficulty difficulty)
        {
            BotCreatorClient botCreator = spawner._botCreator as BotCreatorClient;
            BotProfileClient profileClient = botCreator?._creatorProfile as BotProfileClient;
            var session = profileClient?._backEndSession;
            if (session == null)
            {
                return null;
            }

            // Request a real PMC profile when possible. An assault profile has no
            // DogTag customization, so its equipment slot stays empty and the bot
            // dies like a Scav even after Side/Role are overridden.
            WildSpawnType requestRole = role;
            if (role == WildSpawnType.pmcBot)
            {
                requestRole = side == EPlayerSide.Bear ? WildSpawnType.pmcBEAR
                    : side == EPlayerSide.Usec ? WildSpawnType.pmcUSEC
                    : WildSpawnType.assault;
            }

            try
            {
                Profile[] generated = await session.LoadBots(new List<CountTypeBotWave>
                {
                    new CountTypeBotWave(2, requestRole, difficulty)
                });
                Profile result = generated?.FirstOrDefault(profile => profile != null);
                if (result != null)
                {
                    Plugin.Log?.LogInfo("BotForge: backend profile " + requestRole + "/" + difficulty + ".");
                    return result;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug("BotForge: PMC profile request failed: " + ex.Message);
            }

            Profile[] fallback = await session.LoadBots(new List<CountTypeBotWave>
            {
                new CountTypeBotWave(2, WildSpawnType.assault, BotDifficulty.easy)
            });
            Profile fallbackProfile = fallback?.FirstOrDefault(profile => profile != null);
            if (fallbackProfile != null)
            {
                Plugin.Log?.LogWarning("BotForge: PMC profile unavailable, using assault profile (no dog tag).");
            }
            return fallbackProfile;
        }

        private static void EnsureVoice(Profile profile, EPlayerSide side)
        {
            if (profile?.Customization == null || profile.Customization.ContainsKey(EBodyModelPart.Voice))
            {
                return;
            }

            try
            {
                CustomizationSolver solver = Singleton<CustomizationSolver>.Instance;
                CustomizationPlayerVoice voice = solver?.GetAvailableVoices(side).FirstOrDefault(v => v != null);
                if (voice != null)
                {
                    profile.Customization[EBodyModelPart.Voice] = voice.Id;
                }
            }
            catch
            {
                // Voice is cosmetic; never fail a spawn because of customization data.
            }
        }

        private static async Task<bool> SpawnBoss(BotSpawner spawner, WildSpawnType role, BotDifficulty difficulty, BotZone zone, bool forced)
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
            return true;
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
            Say("Examples: bf usec | bf bear | bf scav | bf spawn,bossKilla,hard,1,bear,true");
            Say("bf boss = random boss on this map; bf boss,killa = that boss; bf boss,hard,2 = two hard random bosses");
            Say("Quoted form also works: bf \"spawn assault normal 3\"");
            Say("Omitted side follows the role: usec/bear/scav. Other roles use the config side.");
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
