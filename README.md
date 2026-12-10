# BotForge

Client-side **BepInEx 5** mod for **SPT 4.1.6** that adds an in-game console command for spawning bots with parameters.

- **GUID**: `com.q8b1q.botforge`
- **Command**: `bf` (alias: `botforge`)
- **Version**: 0.1.0 (MVP)
- **License**: MIT

## What it does

`bf` calls the live raid's `BotSpawner` directly:

- regular roles go through `SpawnAndActivateNowDebugServer(side, zone, role, difficulty, forced)`;
- boss/follower roles use a forced `BossLocationSpawn` so difficulty and zone are honored;
- `bf boss` selects a random named boss configured for the current map;
- spawning is raid-only (`GameWorld` + `IBotGame` guard);
- normal wave spawn control and bot limits are bypassed by forcing the spawn.

## Command syntax

The game console parser requires arguments to be either **comma-separated without spaces** or passed as **one quoted string**. `spawn` is optional.

```text
bf [spawn,]<role> [difficulty] [count] [side] [forced] [zone]
```

Examples:

```text
bf usec
bf bear
bf scav
bf boss
bf boss,killa
bf boss,hard,2
bf assault,normal,3
bf spawn,bossKilla,hard,1,bear,true
bf "spawn assault normal 3"
bf zones
bf roles
bf sides
bf difficulties
bf help
```

Use `-` (or `default`) to keep the configured default for any optional argument. When `side` is omitted, `usec`/`pmcUSEC` defaults to `Usec`, `bear`/`pmcBEAR` to `Bear`, and `scav`/`assault`/`cursed` to `Savage`. Other roles still use `Defaults:Side`. An explicitly supplied side always wins, so `bf usec,normal,1,bear` remains possible.

`bf boss` picks one random named boss available on the current map. It reads the live raid `BossSpawnScenario.BossSpawnWaves` first and falls back to the backend `LocationSettings` for the current `LocationId` when boss waves are empty. Bosses rolled to spawn in this raid are preferred, but a boss configured for the location stays selectable when this raid's roll skipped it — Factory's Tagilla at 30% is still available. If a zone is supplied, bosses configured for that zone are preferred; `bf boss,-,-,-,-,ZoneName` demonstrates the placeholder arguments. `bf boss,killa` (or the usual `bf killa`) spawns that exact boss, and `bf boss,hard,2` spawns two hard random map bosses.

For **PIT FireTeam Allegiance** recruitment, the short forms now work portably: `bf bear` is `bear,normal,1,bear` (role `pmcBEAR`, side `Bear`) and `bf usec` is `usec,normal,1,usec` (role `pmcUSEC`, side `Usec`). A Savage-side PMC is not treated as a same-faction candidate by Allegiance. PMC roles no longer use the boss spawner: the game marks them as boss/follower internally, which previously forced side `Savage`.

| Argument | Default | Notes |
|---|---|---|
| `role` | required | `WildSpawnType` name or number. Aliases: `scav`, `pmc`, `bear`, `usec`, `killa`, `tagilla`, `gluhar`, etc. `boss` is a pseudo-role for a random map boss; `boss,<name>` pins that boss. |
| `difficulty` | `normal` | `easy`, `normal`, `hard`, `impossible`. |
| `count` | `1` | Clamped by `MaxCount` (default 10, max 50). |
| `side` | role-based, else `Defaults:Side` | `Usec`, `Bear`, `Savage`. `usec/bear/scav` imply their side when omitted. Ignored for boss/follower roles — the game fixes boss side to Savage. |
| `forced` | `true` | `1/0`, `true/false`, `t/f`, `yes/no`. Bypasses spawn limits and spawn-point checks. |
| `zone` | random | Use `bf zones` to list names. |

## Does disabling raid bots affect it?

Setting raid bots to the disabled option (`NoBots`) disables normal bot waves and spawn control (`BotControllerSettings.IsEnabled` becomes `false`). BotForge does not use that path: it calls the spawner directly with `forcedSpawn`, and local raids still initialize bot profiles. The setting therefore does not gate BotForge's spawn call.

## Install

1. Build or download `BotForge.dll`.
2. Copy it to `<SPT game root>\BepInEx\plugins\`.
3. Start the game; press the in-game console key and run `bf help`.

Build from source:

```powershell
dotnet build -p:GamePath="C:\Path\To\SPT" -v q
```

Output: `bin/Debug/net472/BotForge.dll`.

## Config

Config is created at `BepInEx/config/com.q8b1q.botforge.cfg`:

- `General:MaxCount` — hard cap per command (1–50, default 10).
- `Defaults:Difficulty` — fallback difficulty.
- `Defaults:Side` — fallback side when the role does not imply one (shipped default `Savage`).
- `Defaults:Forced` — fallback forced flag.
- `Debug:MirrorToBepInExLog` — also write command output to `LogOutput.log`.

## Status

MVP. Repository: https://github.com/spair2k/BotForge. No GitHub release yet.
