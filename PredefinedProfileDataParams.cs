using System;
using System.Collections.Generic;
using EFT;

namespace BotForge
{
    /// <summary>
    /// Profile data backed by one already-created profile. Avoids the backend
    /// profile pool, which has no Bear/pmcBEAR entry when bots are disabled.
    /// </summary>
    internal sealed class PredefinedProfileDataParams : IGetProfileData
    {
        private readonly Profile _profile;
        private bool _used;

        public PredefinedProfileDataParams(EPlayerSide side, WildSpawnType role,
            BotDifficulty difficulty, Profile profile)
        {
            Side = side;
            Role = role;
            Difficulty = difficulty;
            _profile = profile;
            // pmcBEAR/pmcUSEC are flagged by the game as boss/follower roles, so the
            // spawner copies ShallBeGroup.StartCount into group.TargetMembersCount.
            // The default of 4 makes PIT treat a single bot as grouped and exclude it
            // from friendly encounters. One bot must be a one-member group.
            SpawnParams = new BotSpawnParams
            {
                Id_spawn = string.Empty,
                ShallBeGroup = new ShallBeGroupParams(group: false, bossGroup: false, 1)
            };
        }

        public EPlayerSide? Side { get; }
        public BotSpawnParams SpawnParams { get; set; }
        public bool KeepZoneOnSpawn => false;

        private WildSpawnType Role { get; }
        private BotDifficulty Difficulty { get; }

        public bool TryGetRole(out WildSpawnType role, out BotDifficulty difficulty)
        {
            role = Role;
            difficulty = Difficulty;
            return true;
        }

        public Profile ChooseProfile(List<Profile> profiles2Select, bool withDelete)
        {
            if (_used)
            {
                return null;
            }

            _used = true;
            if (withDelete)
            {
                profiles2Select.Remove(_profile);
            }

            return _profile;
        }

        public CountTypeBotWave[] PrepareToLoadBackend(int count)
        {
            return new[] { new CountTypeBotWave(count, Role, Difficulty) };
        }

        public bool IsValidSpawnType(WildSpawnType wildSpawnType) => wildSpawnType == Role;

        public string GetDebugLocalName() => $"{Side}{Role}Profile";

        public string GetDebugData() => $" Side:{Side} Type:{Role} Difficulty:{Difficulty}";

        public bool ShallChooseByData() => false;

        public bool IsBossOrFollowerByTime() => false;

        public bool IsZeroWave() => false;

        public bool IsBossOrFollower() => false;

        public bool IsSpawnOnStart() => true;

        public bool CanAtZoneByType(BotZone botZone,
            BotZonesLeaveController botsControllerZonesLeaveController) => true;
    }
}
