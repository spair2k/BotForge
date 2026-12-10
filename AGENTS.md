# BotForge engineering guidance

You are working on a C# BepInEx 5 client mod for SPT 4.1.6 that spawns bots via the in-game `bf` console command. Preserve runtime stability, existing PIT FireTeam integration, and correct role/side semantics. Verify EFT/SPT APIs against source or installed metadata rather than guessing.

## Start here

- Read [README.md](README.md) for command syntax, install, config, and build instructions.
- `Plugin.cs` — entry point, Harmony init, console command registration via `ConsoleScreen.InitConsole` patch.
- `BotForgeCommands.cs` — all command logic, parsing, spawning, boss selection, profile fetching.
- `BotActivationDiagnostics.cs` — passive diagnostics for PIT Allegiance integration (bot activation, invitation gates).
- `PredefinedProfileDataParams.cs` — profile data provider that bypasses the backend pool.

## Terminology and ownership

- **Regular role** — any non-boss/follower spawn type (`assault`, `scav`, `pmcBEAR`, `pmcUSEC`, etc.). Uses `SpawnAndActivateNowDebugServer` path.
- **Boss/follower role** — `IsBossOrFollower()` roles (`bossKilla`, `followerBully`, etc.). Uses `BossSpawner.Spawn` path.
- **PMC role** — `pmcBEAR`, `pmcUSEC`, `pmcBot`. The game marks these as boss/follower internally, but BotForge treats them as **regular roles** to preserve side control. Do not send PMCs through the boss spawner.
- **PIT FireTeam Allegiance** — external mod (`pitFireTeam`) that provides bot recruitment. BotForge diagnostics read PIT state via reflection; BotForge never calls PIT APIs directly.
- **Forced spawn** — bypasses wave limits and spawn-point safety checks (`ForceSpawn` + `IgnoreMaxBots` on boss spawns, raw marker selection for regular spawns).

## Working rules

1. Read code first. Inspect `Assembly-CSharp.dll` metadata or installed SPT/BepInEx when behavior or signatures are unclear. Separate BotForge behavior from PIT behavior in investigations.
2. Make the smallest correct change, preserve architecture/naming, reuse centralized helpers (`TryParseRole`, `TryParseSide`, `ResolveDefaultSide`), and remove abandoned implementations. Prefer runtime stability, existing architecture, minimal changes, clear diagnostics, then elegance.
3. **Never send PMC roles through the boss spawner.** The game marks `pmcBEAR`/`pmcUSEC`/`pmcBot` as boss/follower, which forces side `Savage` and breaks PIT recruitment. PMC roles always use `SpawnRegular` with a raw zone marker.
4. Preserve `PredefinedProfileDataParams.SpawnParams.ShallBeGroup(group: false, bossGroup: false, 1)`. The `StartCount=1` is critical — PIT treats a single bot as a one-member group and excludes it from friendly encounters. Changing this breaks recruitment.
5. Keep passive diagnostics in `BotActivationDiagnostics` read-only: never invoke decision/medical providers solely to record state. Only read state and pure predicates. The `[diag-invite]`, `[diag]`, `[diag-perf]` log tags are the established convention.
6. Boss selection: prefer current raid `BossSpawnScenario.BossSpawnWaves`, fall back to backend `LocationSettings` when waves are empty. A boss configured for the location stays selectable even when this raid's roll skipped it (`ShallSpawn = false`).
7. Profile fetching: request a real PMC profile when possible (`session.LoadBots`), fall back to `assault` profile when unavailable. Always call `EnsureVoice` to set voice customization — cosmetic, never fail a spawn because of it.
8. Spawn point selection: when bots are disabled, `SelectAISpawnPoints` filters by PMC category and side, which may yield zero points. Use raw `zone.SpawnPointMarkers` directly (mirrors the game's `DebugSpawnAnyway`).
9. For a user-visible change, update the matching heading in [README.md](README.md) before building/packaging. Preserve unrelated local work.
10. Validate the changed boundary with the appropriate existing checks. Source/fixture success does not establish Unity navigation, perception, healing, or frame time.

## Config

Config at `BepInEx/config/com.q8b1q.botforge.cfg`:

| Section | Key | Default | Notes |
|---|---|---|---|
| `General` | `MaxCount` | `10` | Hard cap per command (1–50) |
| `Defaults` | `Difficulty` | `normal` | Fallback difficulty |
| `Defaults` | `Side` | `Savage` | Fallback side when role does not imply one |
| `Defaults` | `Forced` | `true` | Bypass wave limits and spawn-point checks |
| `Debug` | `MirrorToBepInExLog` | `true` | Also write command output to `LogOutput.log` |

## Known constraints

- **Raid-only:** `GameWorld` + `IBotGame` guard prevents spawning outside raids.
- **Boss side is fixed:** the game always spawns bosses as `Savage`. Explicit side arguments are ignored for boss/follower roles.
- **`bf boss` randomness:** picks from current raid waves first, then backend location config. Zone argument narrows the pool.
- **Build requires GamePath:** `dotnet build -p:GamePath="C:\Path\To\SPT"`. No game path = build error.
