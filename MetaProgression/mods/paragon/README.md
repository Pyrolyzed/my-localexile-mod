# Paragon

A Diablo III-style Paragon ledger for LocalExile (PoE 3.29). Endgame play earns **Paragon XP**, Paragon levels grant
points, and points buy small permanent bonuses that every character on your account gets.

## Earning Paragon XP

| Source | Default XP |
|---|---|
| A map completed (its boss objective done, the moment the Atlas marks it) | 20 + 3 per tier (68 for a tier 16) |
| A pinnacle boss: Shaper, Elder, Sirus, Maven, Searing Exarch, Eater of Worlds, Venarius, Atziri, the three Incarnations | 250 |
| The same boss as an uber: area level 85+, an uber fragment, Alluring Abyss Atziri, Uber Elder, the Incarnations' uber arenas | 750 (instead of 250) |

Each map instance and each boss kill pays once. Kills by your minions and in a party count. Uber Elder pays when both the
Elder and the Shaper are dead.

Paragon level N to N+1 costs `levelBaseXp × (N+1)^levelExponent`: 50 × (N+1)^0.6 by default, so level 10 takes about
20 tier 16 maps and level 100 about 735. There is no level cap by default.

## Points and bonuses

By default points **rotate** as in Diablo III: level 1 gives a Core point, level 2 Offense, 3 Defense, 4 Utility, then
Core again. Points spent in a category come from that category's pool. With `pointDistribution: pooled`, every point goes
into one pool you can spend anywhere.

| Category | Bonuses (default per point, default cap) |
|---|---|
| Core | +2 Strength, +2 Dexterity, +2 Intelligence, +5 maximum Life, 0.5% movement speed (cap 20) |
| Offense | 1% increased damage, 0.2% attack and cast speed, 2% increased critical strike chance, +1% critical strike multiplier (cap 50 each) |
| Defense | 0.4% increased maximum Life, 1% increased Armour/Evasion/Energy Shield, +0.4% all elemental resistances, 0.04% Life regenerated per second (cap 50 each) |
| Utility | 1% increased item rarity, 0.4% area of effect, 1% flask charges gained, 0.4% cooldown recovery (cap 50 each) |

The game uses whole numbers for stats, so a bonus rounds down: seven 0.2% speed points make 1%. The panel and
`/paragon stats` show the real value and what the next point gives.

The bonuses go into the character's own stats through `GameEvents.PlayerStatSources`, the hook items and passives feed,
so attributes, life and resistances are built from them as from gear.

## Respec

A full respec refunds every point for gold: 5,000 + 250 per allocated point by default. It's free when more points are
allocated than your level grants, for example after you change the curve or points per level.

## The panel (LECE)

With the LocalExile Client Extender, **Alt+P** opens the Paragon panel. It shows your level, XP bar, what earned it,
unspent points, a tab per category with +1/+5/Max buttons on each bonus, and the respec button, which asks you to confirm.
`/paragon ui` opens it too. Alt+P can be rebound in LECE's keybind settings. If the overlay mod is installed, Paragon also
gets a tab in its Mod-Tab Hub. A level-up shows a toast.

The panel needs LECE's DirectX 12 or Vulkan overlay. Everything also works from chat.

## Chat commands

| Command | What it does |
|---|---|
| `/paragon` | Your level, XP, unspent points and bonuses |
| `/paragon stats` | Every bonus with its key, points, cap and what the next point gives |
| `/paragon spend <bonus> [points\|max]` | Puts points into a bonus (one by default), e.g. `/paragon spend damage 5`, `/paragon spend life max` |
| `/paragon respec` | The price of a full respec; `/paragon respec confirm` pays it |
| `/paragon ui` | Opens the panel (needs the client half) |
| `/paragon help` | The commands |

Bonus keys: `strength`, `dexterity`, `intelligence`, `life`, `movement`, `damage`, `speed`, `critchance`, `critmulti`,
`lifepercent`, `defences`, `resistances`, `regen`, `rarity`, `area`, `flasks`, `cooldown`. Their names work too.

## Settings (Waypoint)

All of them apply the next time the mod loads.

| Setting | Default | What it does |
|---|---|---|
| `scope` | `account` | `account`: one Paragon profile for the account. `league`: one per account and league. |
| `mapBaseXp`, `mapXpPerTier` | 20, 3 | XP for a completed map: base + per tier. |
| `bossXp`, `uberBossXp` | 250, 750 | XP for a pinnacle boss and for its uber version. |
| `xpMultiplier` | 1 | Multiplies every award. |
| `levelBaseXp`, `levelExponent` | 50, 0.6 | The level curve: level N to N+1 costs base × (N+1)^exponent. 0 makes every level cost the same. |
| `pointsPerLevel` | 1 | Points each level grants. |
| `maxLevel` | 0 | The highest Paragon level; 0 for none. |
| `pointDistribution` | `rotating` | `rotating` (D3: Core, Offense, Defense, Utility in turn) or `pooled` (one pool). |
| `respecBaseCost`, `respecCostPerPoint` | 5000, 250 | Respec price in gold: base + per allocated point. 0 and 0 make it free. |
| `announceXp` | on | A chat line for every award. Level-ups are always announced. |
| `core`, `offense`, `defense`, `utility` | see above | Each bonus's power per point, and (advanced) its point cap, where 0 means no cap. |

Lowering a bonus's power or cap changes what existing points give at once. Points above a lowered cap are kept but add
nothing until a respec.

## Data

Profiles are saved in `data/mods/paragon/profiles/`, one JSON file per account (or account and league). They hold the XP,
what earned it, the allocated points, respecs made and gold spent on them. An unreadable file is kept as `.unreadable`
and logged, and that profile starts over.

## Installing

**Server half:** in Waypoint, **My Mods** → ⋮ → **Install from folder…**, and pick `mods/paragon`. Or copy `mod.json`,
`settings.json`, `ParagonContract.cs` and the `Server/` folder into `Mods/Binaries/paragon/`. The Gateway compiles the
scripts when it loads them; the chat and the Gateway log (`[mods]`) say whether it loaded.

**Client half (the panel):** build it with the .NET 10 SDK. The project finds `LocalExile.Client.Sdk.dll` in the
`LocalExile` folder beside this repository's folder, or pass `-p:LocalExileRoot=<your LocalExile folder>`. Build it
straight into the installed mod:

```powershell
dotnet build mods/paragon/Client/Paragon.Client.csproj -c Release -p:ModClientOutput=D:\Games\LocalExile\LocalExile\Mods\Binaries\paragon\
```

Without the client half, the mod works through `/paragon`.

## Making a release zip

The zip holds what goes into `Mods/Binaries/paragon/`: `mod.json`, `settings.json`, `ParagonContract.cs`, the
`Server/*.cs` scripts beside them, and `paragon.Client.dll`:

```powershell
$m = 'mods/paragon'; $s = 'out/paragon'; $v = (Get-Content "$m/mod.json" -Raw | ConvertFrom-Json).version
Remove-Item -Recurse -Force $s -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $s | Out-Null
Copy-Item "$m/mod.json", "$m/settings.json", "$m/*.cs", "$m/Server/*.cs" $s
dotnet build "$m/Client/Paragon.Client.csproj" -c Release "-p:ModClientOutput=$((Resolve-Path out).Path)\build\paragon.Client\"
Copy-Item out/build/paragon.Client/paragon.Client.dll $s
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$stage = (Resolve-Path $s).Path; $zip = Join-Path (Resolve-Path out).Path "paragon-$v.zip"; Remove-Item $zip -ErrorAction SilentlyContinue
$a = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
Get-ChildItem $stage -Recurse -File | ForEach-Object { [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($a, $_.FullName, $_.FullName.Substring($stage.Length + 1).Replace('\', '/')) }
$a.Dispose()
```

Tag the release `paragon-v<version>` with the asset `paragon-<version>.zip`.
