using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace BotForge
{
    /// <summary>
    /// Passive diagnostics for bots spawned by BotForge. Logs the actual activation
    /// state shortly after spawn and, while a bot stays relevant, the invitation
    /// gates that PIT's release build compiles out. Only reads state and pure
    /// predicates; never invokes decision or medical providers.
    /// </summary>
    internal static class BotActivationDiagnostics
    {
        internal static readonly Dictionary<string, float> Tracked = new Dictionary<string, float>(StringComparer.Ordinal);

        private sealed class InviteState
        {
            internal float NextLog;
            internal float Expires;
            internal float LastHeartbeat;
            internal string LastSignature;
            internal int LogCount;
        }

        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const float InviteRange = 17f;
        private const float InviteLogInterval = 2f;
        private const float InviteLogHeartbeat = 10f;
        private const float InviteLogWindow = 120f;
        private const int MaxInviteLogsPerBot = 60;

        private static readonly Dictionary<string, InviteState> InviteDiagnostics =
            new Dictionary<string, InviteState>(StringComparer.Ordinal);

        internal static void Track(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return;
            float now = Time.time;
            Tracked[profileId] = now + 2f;

            if (!InviteDiagnostics.TryGetValue(profileId, out InviteState invite))
            {
                invite = new InviteState();
                InviteDiagnostics[profileId] = invite;
            }
            invite.NextLog = now + 2f;
            invite.Expires = now + InviteLogWindow;
            invite.LastHeartbeat = now;
            invite.LastSignature = null;
            invite.LogCount = 0;
        }

        internal static void TickInviteDiagnostics(BotOwner bot)
        {
            if (bot == null || string.IsNullOrEmpty(bot.ProfileId)) return;
            if (!InviteDiagnostics.TryGetValue(bot.ProfileId, out InviteState invite)) return;
            if (Time.time >= invite.Expires || invite.LogCount >= MaxInviteLogsPerBot)
            {
                InviteDiagnostics.Remove(bot.ProfileId);
                return;
            }
            if (Time.time < invite.NextLog) return;

            float before = Time.realtimeSinceStartup;
            invite.NextLog = Time.time + InviteLogInterval;
            LogInviteGates(bot, invite);
            float spentMs = (Time.realtimeSinceStartup - before) * 1000f;
            if (spentMs > 1f)
            {
                Plugin.Log?.LogInfo(
                    "[diag-perf] bot=" + bot.ProfileId +
                    " inviteDiagnosticsMs=" + spentMs.ToString("0.0", CultureInfo.InvariantCulture));
            }
        }

        internal static void LogState(BotOwner bot)
        {
            if (bot == null) return;

            Player human = Singleton<GameWorld>.Instance?.MainPlayer;
            BotsGroup group = bot.BotsGroup;
            bool enemyToPlayer = group != null && human != null && group.Enemies?.ContainsKey(human) == true;
            bool neutralToPlayer = group != null && human != null && group.Neutrals?.ContainsKey(human) == true;

            Plugin.Log?.LogInfo(
                "[diag] bot=" + bot.ProfileId +
                " role=" + bot.Profile?.Info?.Settings?.Role +
                " botSide=" + bot.Side +
                " profileSide=" + bot.Profile?.Info?.Side +
                " groupSide=" + group?.Side +
                " enemyToPlayer=" + enemyToPlayer +
                " neutralToPlayer=" + neutralToPlayer +
                " groupEnemies=" + group?.Enemies?.Count +
                " haveEnemy=" + bot.Memory?.HaveEnemy +
                " pit=" + ReadPitDecision(bot.ProfileId));

            object shallBeGroup = ReadMember(bot.SpawnProfileData?.SpawnParams?.ShallBeGroup, "Group");
            object startCount = ReadMember(bot.SpawnProfileData?.SpawnParams?.ShallBeGroup, "StartCount");
            Plugin.Log?.LogInfo(
                "[diag-gates] humanSide=" + human?.Side +
                " botDead=" + bot.IsDead +
                " botAlive=" + bot.GetPlayer?.HealthController?.IsAlive +
                " botState=" + bot.BotState +
                " haveBoss=" + bot.BotFollower?.HaveBoss +
                " groupType=" + group?.GetType().Name +
                " members=" + group?.MembersCount +
                " targetMembers=" + group?.TargetMembersCount +
                " shallGroup=" + shallBeGroup +
                " startCount=" + startCount +
                " pitType=" + PitType("AllegiancePmcFriendship")?.Name +
                " mode=" + PitStatic("GameplayModeRuntime", "Current") +
                " enabled=" + PitStatic("AllegiancePmcFriendship", "IsEnabled") +
                " bossCompanions=" + PitStatic("GameplayModeAddons", "HasSelectedBossCompanions") +
                " candidate=" + PitCall("AllegiancePmcFriendship", "IsCandidate", bot) +
                " pitFollower=" + PitCall("BossPlayers", "IsFollower", bot, null));
        }

        private static Type PitType(string name) => Type.GetType("pitTeam.Modules." + name + ", pitFireTeam");

        private static object PitStatic(string typeName, string member)
        {
            Type type = PitType(typeName);
            if (type == null) return "<no-type>";
            MemberInfo info = (MemberInfo)type.GetField(member, AnyStatic) ?? type.GetProperty(member, AnyStatic);
            if (info == null) return "<no-member>";
            try
            {
                if (info is FieldInfo field) return field.GetValue(null);
                if (info is PropertyInfo property) return property.GetValue(null, null);
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ">";
            }
            return "<unknown>";
        }

        private static object PitCall(string typeName, string method, params object[] args)
        {
            Type type = PitType(typeName);
            MethodInfo info = type?.GetMethod(method, AnyStatic);
            if (info == null) return "<no-method>";
            try
            {
                return info.Invoke(null, args);
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ">";
            }
        }

        private static Type PitFullType(string fullName) => Type.GetType(fullName + ", pitFireTeam");

        private static object PitStaticFull(string fullName, string member)
        {
            Type type = PitFullType(fullName);
            if (type == null) return "<no-type>";
            MemberInfo info = (MemberInfo)type.GetField(member, AnyStatic) ?? type.GetProperty(member, AnyStatic);
            if (info == null) return "<no-member>";
            try
            {
                if (info is FieldInfo field) return field.GetValue(null);
                if (info is PropertyInfo property) return property.GetValue(null, null);
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ">";
            }
            return "<unknown>";
        }

        private static object PitFullCall(string fullName, string method, params object[] args)
        {
            Type type = PitFullType(fullName);
            MethodInfo info = type?.GetMethod(method, AnyStatic);
            if (info == null) return "<no-method>";
            try
            {
                return info.Invoke(null, args);
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ">";
            }
        }

        private static object ReadEffectiveTieredPickup()
        {
            try
            {
                Type configType = Type.GetType("pitFireTeam, pitFireTeam");
                object entry = configType?.GetField("tieredPickup", AnyStatic)?.GetValue(null);
                if (entry == null) return "unknown";

                Type runtime = PitType("GameplayModeRuntime");
                MethodInfo method = null;
                if (runtime != null)
                {
                    foreach (MethodInfo candidate in runtime.GetMethods(AnyStatic))
                    {
                        if (candidate.Name == "GetEffectiveValue" && candidate.IsGenericMethodDefinition &&
                            candidate.GetParameters().Length == 2)
                        {
                            method = candidate;
                            break;
                        }
                    }
                }
                if (method == null) return "no-method";
                return method.MakeGenericMethod(entry.GetType()).Invoke(null, new object[] { entry, false });
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ">";
            }
        }

        private static float ReadFloat(object value)
        {
            if (value is float number) return number;
            if (value is double numberDouble) return (float)numberDouble;
            if (value is int numberInt) return numberInt;
            return 0f;
        }

        private static string F(float value) => value.ToString("0.0", CultureInfo.InvariantCulture);

        private static string ReadArmedPhrase(string profileId)
        {
            try
            {
                IDictionary states = PitStaticFull("pitTeam.Patches.FollowerForcedPhraseGate", "StateByFollower") as IDictionary;
                object entry = states != null && !string.IsNullOrEmpty(profileId) && states.Contains(profileId)
                    ? states[profileId] : null;
                if (entry == null) return "none";

                object phrase = ReadMember(entry, "Phrase");
                float untilTime = ReadFloat(ReadMember(entry, "UntilTime"));
                bool recruitment = ReadMember(entry, "RecruitmentResponse") is bool isRecruitment && isRecruitment;
                return untilTime > Time.time ? phrase + (recruitment ? ":recruit" : string.Empty) : "expired";
            }
            catch
            {
                return "unavailable";
            }
        }

        private static void LogInviteGates(BotOwner bot, InviteState state)
        {
            Player human = Singleton<GameWorld>.Instance?.MainPlayer;
            if (human == null) return;

            Type friendship = PitType("AllegiancePmcFriendship");
            IDictionary decisions = friendship?.GetField("Decisions", AnyStatic)?.GetValue(null) as IDictionary;
            object decision = decisions != null && decisions.Contains(bot.ProfileId) ? decisions[bot.ProfileId] : null;
            object interaction = decision == null ? null : ReadMember(decision, "Interaction");

            bool friendly = ReadMember(decision, "Friendly") is bool isFriendly && isFriendly;
            object recruitmentAccepted = decision == null
                ? (object)"<no-decision>" : (ReadMember(decision, "RecruitmentAccepted") ?? (object)"null");
            object recruitmentChance = decision == null
                ? (object)"<no-decision>" : (ReadMember(decision, "RecruitmentChance") ?? (object)"null");

            float distance = (bot.Position - human.Position).magnitude;
            float distanceBucket = (float)Math.Floor(distance / 5f);
            bool waiting = ReadMember(interaction, "Waiting") is bool isWaiting && isWaiting;
            bool ownsHello = ReadMember(interaction, "ownsHello") is bool hasHello && hasHello;
            bool refusing = ReadMember(interaction, "refusing") is bool isRefusing && isRefusing;
            bool pending = ReadMember(interaction, "invitationPending") is bool isPending && isPending;
            bool declined = ReadMember(interaction, "playerDeclined") is bool hasDeclined && hasDeclined;
            bool cancelled = ReadMember(interaction, "cancelled") is bool isCancelled && isCancelled;
            float waitRemaining = ReadFloat(ReadMember(interaction, "until")) - Time.time;
            float cooldownRemaining = ReadFloat(ReadMember(interaction, "cooldownUntil")) - Time.time;

            bool canSignal = friendly &&
                PitCall("AllegianceFriendlyGreeting", "CanSignal", bot, waiting && ownsHello, refusing) is bool signal && signal;
            bool hasSight = friendly &&
                PitCall("AllegianceFriendlyGreeting", "HasSight", bot, human, InviteRange) is bool sight && sight;
            bool capacity = friendly &&
                PitFullCall("pitTeam.Patches.BotGroupRequestPatch", "HasPickupCapacity", human) is bool hasCapacity && hasCapacity;

            string armed = ReadArmedPhrase(bot.ProfileId);
            BotOwner inviter = PitStaticFull("pitTeam.Modules.FriendlyEncounterInteraction", "invitingBot") as BotOwner;
            float invitationRemaining = ReadFloat(
                PitStaticFull("pitTeam.Modules.FriendlyEncounterInteraction", "invitationUntil")) - Time.time;
            bool otherInviter = inviter != null && !ReferenceEquals(inviter, bot);
            object tieredPickup = ReadEffectiveTieredPickup();
            int botLevel = bot.Profile?.Info?.Level ?? -1;
            int playerLevel = human.Profile?.Info?.Level ?? -1;

            string signature = string.Join("|", new object[]
            {
                friendly, waiting, canSignal, hasSight, capacity, recruitmentAccepted, recruitmentChance,
                distanceBucket, armed, inviter == null ? "none" : inviter.ProfileId, pending, declined,
                cancelled, otherInviter, Math.Max(0f, waitRemaining) > 0f, Math.Max(0f, cooldownRemaining) > 0f
            });
            bool heartbeat = Time.time - state.LastHeartbeat >= InviteLogHeartbeat;
            if (!heartbeat && signature == state.LastSignature) return;
            state.LastSignature = signature;
            state.LastHeartbeat = Time.time;
            state.LogCount++;

            Plugin.Log?.LogInfo(
                "[diag-invite] bot=" + bot.ProfileId +
                " friendly=" + friendly +
                " lvl=" + botLevel + "/" + playerLevel +
                " effTiered=" + tieredPickup +
                " recChance=" + recruitmentChance +
                " accepted=" + recruitmentAccepted +
                " wait=" + waiting + "/" + F(Math.Max(0f, waitRemaining)) +
                " cd=" + F(Math.Max(0f, cooldownRemaining)) +
                " dist=" + F(distance) +
                " sight=" + hasSight +
                " signal=" + canSignal +
                " capacity=" + capacity +
                " armed=" + armed +
                " inviter=" + (inviter == null ? "none" : inviter.ProfileId) +
                " invLeft=" + F(Math.Max(0f, invitationRemaining)) +
                " pending=" + pending +
                " declined=" + declined +
                " cancelled=" + cancelled);
        }

        private static object ReadMember(object instance, string member)
        {
            if (instance == null) return null;
            MemberInfo info = (MemberInfo)instance.GetType().GetField(member, AnyInstance) ??
                              instance.GetType().GetProperty(member, AnyInstance);
            if (info == null) return "<no-member>";
            try
            {
                if (info is FieldInfo field) return field.GetValue(instance);
                if (info is PropertyInfo property) return property.GetValue(instance, null);
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ">";
            }
            return "<unknown>";
        }

        private static string ReadPitDecision(string profileId)
        {
            try
            {
                Type type = PitType("AllegiancePmcFriendship");
                FieldInfo field = type?.GetField("Decisions", AnyStatic);
                IDictionary decisions = field?.GetValue(null) as IDictionary;
                if (decisions == null) return "no-dictionary";
                object decision = decisions[profileId];
                if (decision == null) return "no-decision(count=" + decisions.Count + ")";

                object friendly = ReadMember(decision, "Friendly");
                object chance = ReadMember(decision, "SelectionChance");
                return "friendly=" + friendly + " chance=" + chance;
            }
            catch
            {
                return "unavailable";
            }
        }
    }

    [HarmonyPatch(typeof(BotOwner), "UpdateManual")]
    internal static class BotOwnerUpdateDiagnosticsPatch
    {
        [HarmonyPostfix]
        internal static void Postfix(BotOwner __instance)
        {
            try
            {
                if (__instance == null || string.IsNullOrEmpty(__instance.ProfileId)) return;
                string profileId = __instance.ProfileId;

                if (BotActivationDiagnostics.Tracked.TryGetValue(profileId, out float due) && Time.time >= due)
                {
                    BotActivationDiagnostics.Tracked.Remove(profileId);
                    BotActivationDiagnostics.LogState(__instance);
                }

                BotActivationDiagnostics.TickInviteDiagnostics(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug("BotForge diagnostics failed: " + ex.Message);
            }
        }
    }
}
