# Beat-the-Spire: One HP Enemies

A Slay the Spire 2 mod that gives every enemy 1 max HP: normal fights, elites, bosses,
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

1. Get every base character (Ironclad, Silent, Regent, Necrobinder, Defect, Fool) to
   Ascension 10 with this mod on.
2. Turn off any mod that adds characters (for example StS2ModBeta). While one is on,
   Dread also needs its characters at A10.
3. Finish one solo run. Dread unlocks at the end of a solo run, not a co-op one.
4. In Settings > Mods, turn off One HP Enemies, but keep at least one other mod on so the
   game keeps using the `modded` profile, where your progress is.
5. Co-op: your friend needs Dread unlocked on their own save, and the same mods that
   affect gameplay. Visual and UI mods don't need to match.

## Notes

- While any mod is loaded, the game saves progress to a separate `modded` profile.
  Ascension and Dread unlocks earned with this mod are stored there.
- Mods don't lock achievements or unlocks. Only daily and custom runs do.
- In co-op, every player needs the mod, because it changes gameplay.
