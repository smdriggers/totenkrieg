# Totenkrieg — Milestone 1 (greybox)

Godot 4.7.2 **.NET** build + C# (.NET 8 SDK). Spec: `Totenkrieg — Design Document.md`.

## Open it

1. Run `Godot_v4.7.2-stable_mono_win64.exe` (the **mono/.NET** build, in `Downloads\Godot_v4.7.2-stable_mono_win64\`). The standard build cannot run C#.
2. Import this folder (`project.godot`). On first open Godot builds the C# project (a few seconds).
3. Press **F5** to play (main scene is `scenes/levels/level_01.tscn`), or open that scene to edit it.

From a terminal: `dotnet build` then `Godot_..._mono_win64.exe --path .`

## Controls

| | |
|---|---|
| LMB / drag box (Shift adds) | select units. Ctrl+A selects all |
| RMB on ground | move. **RMB on a trench = occupy it. RMB on a building = garrison it** (infantry and MG teams; the whole unit must fit, see Buildings below) |
| F, then LMB (or drag) | fire at that point; drag a circle to fire at an area (guns land shells all over it, MGs spray it) |
| H | fire at will at anything visible in range |
| X | cease fire (hold fire) |
| Select one unit | its card (bottom right): picture, strength, how many are fit / wounded / infected / lost, ammo bar (always full for now: firing doesn't drain it), position and fire order |
| Unit card: **Rejoin** | on a detachment's card: march back to its company and merge with it |
| Unit card: **Split** | select one infantry company to see its card; Split opens a slider for the share to break off as a detachment (Confirm / Cancel, Esc cancels) |
| G | dig in (digs a trench across the unit's front over time; guns can't) |
| WASD / screen edges | pan (Shift = faster) |
| Q / E | rotate |
| Wheel | zoom |
| MMB drag | orbit |
| Space, 1-5 | pause, sim speed x1 x2 x4 x8 x16 |
| F1 / F2 / F3 / F4 | hide help / show occlusion areas / debug: reveal everything (fog off) / toggle sound-wavefront rings |

Units start holding fire and zombies stand still until they hear something. There are no prepared trenches: dig in (G) or occupy a trench you dug.

**Position and fire order are separate.** Where a unit is (open ground, a trench, a building) and when it shoots (hold fire / fire at will / fire at point) are set independently: occupying a trench or garrisoning a building leaves the fire order as it was, and F / H / X don't take a unit out of its trench or building. A fire order given to a unit marching in the open still halts it where it is. Units don't shoot on the march or while still filing into a trench or building.

**Buildings.** Right-click a building with infantry or MG teams selected to garrison it. Only a click on the building itself (walls or roof, as drawn) counts; a click on the ground beside it is a plain move, and units marching past or through a village never step inside a building they weren't sent into. Each building has a capacity (`Building.Capacity` in the inspector; 0 = automatic: one soldier per metre of wall per 3 m storey, PLACEHOLDER). A unit only goes in whole, so a 200-man squad needs a big building (the church holds 210) or must split off a detachment that fits; the toast says which units didn't fit. Soldiers stand at the windows round the walls; only those on the walls facing the target shoot, and shots and tracers leave from the window facing it. Zombies that reach the walls (within 6 m, PLACEHOLDER) attack the defenders through doors and windows, and the walls negate half their hits (`Building.Protection`, PLACEHOLDER). A shelled-flat building throws its garrison out. Any move order brings the unit back out by the door it went in.

**Splitting companies.** Infantry companies (`RifleSquad`) split by percentage of their living soldiers from the unit card; MG teams and guns don't split. The detachment is a full unit named after its company ("Squad 1 Det 1"), is selected at once, and can itself be split. It takes the men on the side it forms up on, keeps the company's fire order and facing, and stands in the open: beside the company, behind its trench, or outside its building. The company keeps its own orders and position (a marching company marches on), and windows the detachment leaves are free again. A split that would leave either side empty is refused.

**Rejoining.** A detachment's card has a Rejoin button: it marches back to its company, wherever that is, and falls in on arrival (at once if it is already within 15 m of the company, PLACEHOLDER). Soldiers bring their wounds and infection; the company keeps its own orders, position and fire order. Any order that moves or halts the detachment cancels it. If the company is in a building, everyone must fit, checked both when ordered and on arrival; a trench takes any number, in extra ranks. If the company was wiped out, the detachment joins the nearest other detachment of it.

**Fog of war:** units see up to their vision range (600 m placeholder) unless terrain relief, forest (12 m), buildings or hedges (1.8 m) block the line. Zombies you can't see are hidden and units won't shoot them; unseen ground is darkened. Sight is swept from several viewpoints per unit on a worker thread.

## What's where (everything is a normal node or Resource)

* `scenes/levels/level_01.tscn` — the level. Terrain, roads (Path3D), hedgerows (Path3D), trenches (Path3D), houses, forests, field patches, occlusion areas, 5 `ZombieSpawner` nodes, 6 squads, 4 MG teams, 2 batteries (4 guns each). Move, resize and reshape any of it in the 3D editor; the Path3D curve points drag like normal.
* `data/*.tres` — editable stats: `stats_*.tres` (units), `zombie_stats.tres`, `sound_settings.tres` (45 dB floor, 343 m/s, 1 s fade, flow-field cell size) and one `sound_*.tres` per sound source with its dB at 1 m and a note on where the number came from.
* `scripts/sim` — `SoundSystem` (combined flow field), `Horde` (10,000 individuals, MultiMesh, two levels of detail), `SoldierPool`, `Battle`.
* `scripts/units` — `Unit` base + `RifleSquad`, `MgTeam`, `ArtilleryGun`.
* `scripts/world` — terrain and level furniture.
* `tools/build_level.gd` — regenerates the level scene and the .tres files from scratch. **Running it overwrites hand edits to the scene and data files.**

## Testing without a window

`Godot..._console.exe --headless --path . -- --autotest --scale=16 --limit=3000 --mode=guns|melee|silent`
prints a status line every 20 sim-seconds. `--mode=trenchfire` (limit 130), `--mode=garrison` (limit 900), `--mode=split`, `--mode=merge`, `--mode=card` and `--mode=walkpast` (limit 3000, quit when done) run scripted checks of trench fire orders, building garrisons, company splitting and rejoining, and the unit card (including simulated clicks on the unit card) and print `[Check] PASS/FAIL` lines. `--shot=path.png --shotframe=120 --shotquit --cam=x,z,dist,yawDeg,pitchDeg` takes a screenshot.

`--perflog=file.csv` writes one row per frame (frame time, time per part of the sim and drawing, garbage collection, shots and impacts in that frame) when the game closes. With `--autotest --mode=gunsonly --scale=1` (only the guns fire, 700 m ahead) it shows what a volley costs. Run it in a window: headless hides stalls on the drawing side.

## Placeholders (not in the design doc — all editable)

Everything marked PLACEHOLDER in `UnitStats`/`ZombieStats`: weapon ranges, rates of fire, hit chances, soldier wounds-to-down (3), chance a first wound infects (35%) and delay before rising (12 s), dig time (300 s) and trench protection, artillery range/reload/flight/blast, crew sizes (MG 4, gun 6), forest/village occlusion (-12 / -8 dB), per-zombie speed spread and target scatter. Dug-in/trench protection is "chance a zombie hit is negated".

## Not in milestone 1

Fog of war, miasma, supply lines, strategic map, special zombies, friendly fire, line of sight, heavy artillery, trucks, tanks, zeppelins, flamethrowers, Blender assets/animation.

## Relief (topography)

`scripts/world/Relief.cs` is a 2 m grid of height layers (stored sparsely in 240 m chunks, so only edited ground uses memory) on top of the base terrain: trench cuts, ramparts (about 1 m, on the zombie side), shell craters and corpse piles. `Terrain.HeightAt` includes them, so units, tracers, camera and the terrain mesh all follow. Vision and direct fire (`Vision.ShotClear`) read the same numbers: relief, ramparts, piles, trees and buildings block shots; trenches do not, and a shooter fires over his own trench's works (first 8 m). Shells dig craters and destroy buildings and trees in the blast. Tuning constants are marked PLACEHOLDER in `TrenchNet`, `Vision` and `Battle.Devastate`.
