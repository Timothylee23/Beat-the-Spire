# Beat-the-Spire: One HP Enemies

A Slay the Spire 2 mod that gives every enemy 1 max HP and at most 1 Block: normal fights, elites, bosses,
summoned or split-off enemies, and later boss phases. Your own allies are not affected.

## Build and install

Needs the .NET 9 SDK and Slay the Spire 2 installed through Steam.

```
dotnet build -c Release
```

The build copies `OneHpEnemies.dll` and `OneHpEnemies.json` into
`Slay the Spire 2/mods/OneHpEnemies/`. If the game is installed somewhere unusual,
set `Sts2Path` in `Sts2PathDiscovery.props`.

To turn the mod off, delete or move that `mods/OneHpEnemies` folder.

## Unlocking Dread, then playing it normally

1. Win a solo run at Ascension 10 with every character the game has loaded: the base six
   (Ironclad, Silent, Regent, Necrobinder, Defect, Fool) plus any character added by a mod
   (for example Medieval Spire's). Since v0.115 Dread needs a *win* at A10, not just
   reaching A10. The autopilot below can do this.
2. Dread unlocks at the end of the solo run that completes that. Reveal it on the
   Timeline in the main menu before the Dread button works.
3. In Settings > Mods, turn off One HP Enemies, but keep at least one other mod on so the
   game keeps using the `modded` profile, where your progress is.
4. Co-op: your friend needs Dread unlocked on their own save, and the same mods that
   affect gameplay. Visual and UI mods don't need to match.

## Autopilot

The mod can play solo runs by itself, using the game's built-in AutoSlay player
(normally only in developer builds). It's off unless `mods/OneHpEnemies/autopilot.txt`
exists. That file lists character ids, one per line (modded ones too, such as
`STS2MOD-BARD`):

```
SILENT
DEFECT
NECROBINDER
REGENT
FOOL
IRONCLAD
```

While it's on, each launch:

- logs which characters the game counts for Dread, with their max ascension
- picks the listed character with the lowest max ascension that hasn't won at
  Ascension 10 yet, and plays it at its max ascension
- wins each run instantly: it starts the run normally, then calls the game's own
  `RunManager.WinRun()` (what the developer console's `win run` does). That ends the run
  through the normal victory path, so ascension and unlocks update as for a real win.
  A run takes about 8 seconds.
- starts the next run in the same session, and quits after 10 runs, after a failed run,
  and once every listed character has won at A10
- runs muted, minimized and at Instant speed, without the game's background FPS cap
- writes one line per run to `mods/OneHpEnemies/autopilot-runs.txt`

To play one more run after everything is done (for example to re-trigger an
end-of-run unlock check), put a character id in `mods/OneHpEnemies/autopilot-extra.txt`.
The autopilot plays it once and deletes the file.

The code for playing runs out normally is still there (it skips rewards and shops,
picks the game's own Rest option at rest sites, and plays attacks first), but instant
wins replace it while the autopilot is on.

Warnings:

- It abandons any solo run in progress before it starts (counted as a loss).
- Run history shows these as runs won on the first floor.
- It leaves the game speed set to Fast and turns tutorial popups off.
- Remove or rename `autopilot.txt` to play normally again.

## Notes

- While any mod is loaded, the game saves progress to a separate `modded` profile.
  Ascension and Dread unlocks earned with this mod are stored there.
- Mods don't lock achievements or unlocks. Only daily and custom runs do.
- In co-op, every player needs the mod, because it changes gameplay.
