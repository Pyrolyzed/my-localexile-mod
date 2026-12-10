# my-localexile-mod

Mods for [LocalExile](https://github.com/LocalExile/LocalExile), laid out like
[LocalExile-Mods](https://github.com/LocalExile/LocalExile-Mods) so Waypoint can read this repository's `mods.json`.

| Mod | What it does |
|---|---|
| [foreknowledge](mods/foreknowledge/) | Adds Foreknowledge, a T1 unique Lapis Amulet in the general drop pool that lets its wearer ignore all level requirements. |

## Installing in Waypoint

- **From this repository:** in Waypoint's **Browse**, add `https://github.com/Pyrolyzed/my-localexile-mod` from the ⋮
  menu. A LocalExile *release* installs a mod from its GitHub release: the tag `<id>-v<version>` (for example
  `foreknowledge-v1.0.0`) with the asset `<id>-<version>.zip` (`foreknowledge-1.0.0.zip`), holding what goes into
  `Mods/Binaries/<id>/`.
- **From a folder:** **My Mods** → ⋮ → **Install from folder…**, and pick `mods/foreknowledge`.

Either way, Waypoint merges the mod's client data (`.datpatch.json`) into the client extender's cache, which this mod
needs.

## Making a release zip

A script mod's zip is its `mod.json`, `settings.json`, its `Server/*.cs` beside them and its `client-assets/` folder:

```powershell
$m = 'mods/foreknowledge'; $s = 'out/foreknowledge'
Remove-Item -Recurse -Force $s -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $s | Out-Null
Copy-Item "$m/mod.json", "$m/settings.json", "$m/Server/*.cs" $s; Copy-Item -Recurse "$m/client-assets" $s
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$stage = (Resolve-Path $s).Path; $zip = Join-Path (Resolve-Path out).Path 'foreknowledge-1.0.0.zip'; Remove-Item $zip -ErrorAction SilentlyContinue
$a = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
Get-ChildItem $stage -Recurse -File | ForEach-Object { [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($a, $_.FullName, $_.FullName.Substring($stage.Length + 1).Replace('\', '/')) }
$a.Dispose()
```

(Windows PowerShell's `Compress-Archive` writes `\` into entry names, so the zip is built entry by entry.)
