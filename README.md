# csm-skyve

Skyve-style mod manager, compatibility checker, log auditor, and playset launcher for **Citystate Metropolis** (CSM).

Built as a standalone .NET 8 tool (`CsmSkyve.Cli` + `CsmSkyve.Core`) for read-only diagnosis and safe playset management.

## What it does

- **`scan`**: inventories Workshop (`workshop/content/2828020/*/mod.json`) and local (`Mods/*/mod.json`) mods, reads `Mods/disabled.txt`, and reports enabled/disabled state, disk size, and compatibility/overlap findings.
- **`log-audit`**: parses `Player.log` / `Player-prev.log` for game version/GPU/VRAM, startup load stages, active mod/content counts, repeated exception storms (grouped by signature), Harmony patch pressure, and CSMFrameGen rendered-vs-displayed FPS (flags synthetic frame-gen illusions).
- **`playset`**: save/list/diff/apply named playsets stored as JSON (default `%LOCALAPPDATA%Low\Andy Sztark\Citystate Metropolis\SkyvePlaysets`). `apply` is transactional: timestamped `.bak` backup of `disabled.txt`, write, verify, rollback on failure. Supports `--dry-run`.
- **`launch`**: prints/opens safe Steam launch (`steam://rungameid/2828020`) with optional recovery flags (`--mode normal|no-code-mods|nomods`). Supports `--dry-run`.

## Build

```bash
dotnet build -c Release --disable-build-servers -m:1
dotnet test -c Release --no-build --disable-build-servers -m:1
```

## CLI examples

```bash
csm-skyve scan --json
csm-skyve log-audit --log "C:\Users\koosh\AppData\LocalLow\Andy Sztark\Citystate Metropolis\Player.log"
csm-skyve playset save VanillaSafe
csm-skyve playset diff VanillaSafe OptimalityDLC
csm-skyve playset apply VanillaSafe --dry-run
csm-skyve launch --mode no-code-mods --dry-run
```

## Safety

- Read-only by default. Only `playset apply` (without `--dry-run`) mutates `Mods/disabled.txt`, and it always creates a timestamped backup first.
- Never touches saves except the explicit `save-clone` helper API (not wired to destructive CLI by default).
- No game executable is launched unless you pass `launch` without `--dry-run`.

## License

MIT
