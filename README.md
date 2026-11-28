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
- spawning is raid-only (`GameWorld` + `IBotGame` guard);
- normal wave spawn control and bot limits are bypassed by forcing the spawn.

## Command syntax

The game console parser requires arguments to be either **comma-separated without spaces** or passed as **one quoted string**. `spawn` is optional.

```text
bf [spawn,]<role> [difficulty] [count] [side] [forced] [zone]
```

Examples:

```text
bf assault,normal,3
bf spawn,bossKilla,hard,1,bear,true
bf "spawn assault normal 3"
bf zones
bf roles
bf sides
bf difficulties
bf help
```

Use `-` (or `default`) to keep the configured default for any optional argument.

| Argument | Default | Notes |
|---|---|---|
| `role` | required | `WildSpawnType` name or number. Aliases: `scav`, `pmc`, `bear`, `usec`, `killa`, `tagilla`, `gluhar`, etc. |
| `difficulty` | `normal` | `easy`, `normal`, `hard`, `impossible`. |
| `count` | `1` | Clamped by `MaxCount` (default 10, max 50). |
| `side` | `Savage` | `Usec`, `Bear`, `Savage`. Ignored for boss/follower roles — the game fixes boss side to Savage. |
| `forced` | `true` | `1/0`, `true/false`, `t/f`, `yes/no`. Bypasses spawn limits and spawn-point checks. |
| `zone` | random | Use `bf zones` to list names. |

## Does raid bot setting “Выключено” affect it?

Setting raid bots to **Выключено / NoBots** disables normal bot waves and spawn control (`BotControllerSettings.IsEnabled` becomes `false`). BotForge does not use that path: it calls the spawner directly with `forcedSpawn`, and local raids still initialize bot profiles. So BotForge is expected to work with bots disabled.

Owner-confirmed in raid on 2026-11-29: spawn succeeds with bot settings disabled.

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
- `Defaults:Side` — fallback side.
- `Defaults:Forced` — fallback forced flag.
- `Debug:MirrorToBepInExLog` — also write command output to `LogOutput.log`.

## Status

MVP. Installed in `BepInEx\plugins`, owner-tested, and published to https://github.com/spair2k/BotForge. No GitHub release yet.
