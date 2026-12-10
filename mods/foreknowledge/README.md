# Foreknowledge

A new unique amulet for LocalExile.

> **Foreknowledge**
> Lapis Amulet
> *(implicit)* +20 to 30 to Intelligence
> Ignore all level requirements
>
> *It remembers a future you have not yet lived,*
> *and lends you the strength of who you will become.*

- Base: **Lapis Amulet**, with its usual implicit.
- Art: the **Ashes of the Stars** icon.
- Drops: anywhere in the general unique drop pool, at chase-unique (T1) rarity: the same weight Headhunter and
  Mageblood have in LocalExile (`0.00112`; Ruthless `0.047`). Change it in the settings.
- Its own level requirement is always waived, so a character of any level can put it on.

## What "Ignore all level requirements" covers

While a character wears Foreknowledge, the level requirement of every item is treated as 0, both by the server and by
the level the client is told each item needs:

| Covered | Not covered |
|---|---|
| Weapons, armour, jewellery, quivers | Skill gems (and so the skills they grant) |
| Flasks, tinctures, charms | |
| Jewels and abyss jewels | |

**Skill gems are not covered.** A gem's level requirement is not sent by the server: the game client computes it from
its own gem data and refuses to socket a gem above your level by itself, before the server is asked. LocalExile has no
hook for that check, so lifting it would need a native client hook (an LECE `rawAccess` plugin), which this mod does not
include. Gems you already meet the requirement of work as usual.

Attribute requirements (Strength, Dexterity, Intelligence) are **not** waived: only level requirements.

Take Foreknowledge off and the items you could not otherwise use become inactive again, as when you lose the
attributes an item needs.

After you put Foreknowledge on or take it off, **change area** (or use a waypoint): the client keeps the level
requirement it was last sent for each item until the items are sent again.

## Chat commands

None of its own. To try it, `/item Foreknowledge` from the GM Commands mod puts one in your inventory.

## Settings

Editable in Waypoint or in `data/mods/foreknowledge.json`:

| Setting | Default | What it does |
|---|---|---|
| `dropWeight` | `0.0011221329841278865` | Its weight in the unique drop roll, 0 to 1 (Headhunter's and Mageblood's). `0` stops it dropping. |
| `ruthlessDropWeight` | `0.04703668811073172` | The same in Ruthless leagues. |
| `minDropLevel` | `0` | The lowest area level it can drop in; `0` is wherever a Lapis Amulet can drop. |

## Requirements

- LocalExile **0.7.3-beta**.
- The client extender (**LECE 1.6.0** or later) through **Waypoint**: the amulet's name, its modifier text, its art and
  its flavour text are new client data, which Waypoint merges into `Client/Mods/.merged-cache/` when it installs the
  mod (`client-assets/patches/foreknowledge.datpatch.json`). Without it the client does not know the item.
- Both client builds LocalExile supports (3.29.3c and 3.29.3d).

## How it is made

- **Client** (`client-assets/patches/foreknowledge.datpatch.json`): a `Words` row for the name, a `Mods` row whose stat
  is the dead stock stat row 2744 (`allocateDeadStat`, with the stat description "Ignore all level requirements"), an
  `ItemVisualIdentity` row that copies Ashes of the Stars' icon under its own hash, and the unused test flavour text
  row `TestUniqueRing1` re-pointed at that icon (Waypoint cannot append `FlavourText` rows).
- **Modifier text** (`client-assets/Metadata/...`): the stock `stat_descriptions.txt` already describes stat 2744 as
  "0% of Attack Damage Leeched as Life against Chilled Enemies", and the game never reads the description file the
  `allocateDeadStat` step generates. So the mod replaces `Metadata/Items/Equipment.it` (the stock file, with only its two
  description list paths changed) to point at `Metadata/StatDescriptions/Mods/foreknowledge/stat_descriptions.txt` and
  `.../advanced_mod_stat_descriptions.txt`. Each `include`s the stock file and redefines only stat 2744, the way GGG's
  own `advanced_mod_stat_descriptions.txt` overrides `stat_descriptions.txt`. Another client mod that also replaces
  `Equipment.it` would conflict with this one.
- **Server** (`Server/Foreknowledge.cs`, a script mod): registers the same name, icon and modifier with LocalExile's
  catalogs, adds the unique with its drop weights (`UniqueCatalog.RegisterOverlay`), and wraps
  `Item.LevelRequirementOf`, which LocalExile documents as the place a mod waives level requirements.
- The waiver is per player: it uses the player whose messages or view the server is handling, else the only player in
  game. With several players online, a stat rebuild the server does outside a player's own messages may not see the
  amulet until that player acts again.
