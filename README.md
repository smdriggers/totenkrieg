# Totenkrieg — Milestone 1 (greybox)

Godot 4.7.2 **.NET** build + C# (.NET 8 SDK). Spec: `Totenkrieg — Design Document.md`.

## Open it

1. Run `Godot_v4.7.2-stable_mono_win64.exe` (the **mono/.NET** build, in `Downloads\Godot_v4.7.2-stable_mono_win64\`). The standard build cannot run C#.
2. Import this folder (`project.godot`). On first open Godot builds the C# project (a few seconds).
3. Press **F5** to play (main scene is `scenes/levels/level_gen.tscn`, a map made from a new seed each game; the seed is shown at the top, and `-- --seed=N` repeats a map), or open that scene to edit it.

From a terminal: `dotnet build` then `Godot_..._mono_win64.exe --path .`

## Controls

| | |
|---|---|
| LMB / drag box (Shift adds) | select units. Ctrl+A selects all |
| RMB on ground | move. **RMB on a trench = occupy it. RMB on a building = garrison it** (infantry and MG teams; the whole unit must fit, see Buildings below) |
| F, then LMB (or drag) | fire at that point; drag a circle to fire at an area (guns land shells all over it, MGs spray it) |
| R, then LMB (or drag) | **fire and advance** to that place (infantry): a walking skirmish line, each man stopping to shoot |
| V, then LMB (or drag) | **fire and withdraw** to that place (infantry), the same way, falling back and facing the enemy |
| H | fire at will at anything visible in range |
| X | cease fire (hold fire) |
| J, then LMB on a hub, then on a hub or ground | selected trucks haul from the first hub to the second |
| Z | rest the selected units / stand them to again |
| Select one unit | its card (bottom right): picture, strength, how many are fit / wounded / infected / lost, supplies left (bar and numbers; a supply truck shows its cargo instead), position and fire order |
| Unit card: **Rejoin** | on a detachment's card: march back to its company and merge with it |
| Unit card: **Split** | select one infantry company to see its card; Split opens a slider for the share to break off as a detachment (Confirm / Cancel, Esc cancels) |
| B, then LMB | mark a forward supply hub (on an empty hub: remove it) |
| L, then LMB | selected trucks and distribution teams work for the clicked hub (open ground: start one there) |
| K, then LMB on a hub | reserve the hub for the selected units; with units already on it, take them off |
| U | selected trucks unload where they stand |
| C, then LMB drag | **barbed wire** (pioneers), costs supplies |
| G | dig in (digs a trench across the unit's front over time; guns and trucks can't) |
| WASD / screen edges | pan (Shift = faster) |
| Q / E | rotate |
| Wheel | zoom |
| MMB drag | orbit |
| Space, 1-5 | pause, sim speed x1 x2 x4 x8 x16 |
| F1 / F2 / F3 / F4 | hide help / show occlusion areas / debug: reveal everything (fog off) / toggle sound-wavefront rings |

Units start holding fire and zombies stand still until they hear something. There are no prepared trenches: dig in (G) or occupy a trench you dug.

**Day and night.** A whole day takes 24 minutes at x1 (a game hour a minute); a battle opens at 07:00, dusk is 18:00-20:00 and dawn 05:00-07:00. At night soldiers see 30% as far, and a zombie must be closer to spot a man (40%). `-- --hour=N` starts at another hour. Numbers PLACEHOLDER (`scripts/sim/DayNight.cs`).

**Fatigue and watches.** Fighting units tire on duty, faster when marching, digging or fighting, and half as fast again at night. Past about a third, tiredness cuts aim (up to 40%), marching pace (30%), sight (20%) and slows guns and mortars. **Z** rests the selected units: they halt (or finish going into their trench or building) and sleep, seeing 40 m and firing nothing, so another unit has to hold the place. A full night's rest (about 7 game hours) takes all of it away. Zombies within 40 m of the flank wake them, as does a move or fire order, and a roused unit needs 10 s. All numbers PLACEHOLDER (`scripts/units/UnitFatigue.cs`).

**Hub-to-hub routes.** Select trucks, press **J**, click the hub to load from, then the hub (or open ground) to take it to. They haul until the pile is bare, then wait there for more. A move order ends the route.

**Position and fire order are separate.** Where a unit is (open ground, a trench, a building) and when it shoots (hold fire / fire at will / fire at point) are set independently: occupying a trench or garrisoning a building leaves the fire order as it was, and F / H / X don't take a unit out of its trench or building. A fire order given to a unit marching in the open still halts it where it is. Units don't shoot on the march or while still filing into a trench or building.

**Companies.** The generated level starts with three rifle companies and one each of the others (`level_01` keeps six rifle squads for the tests). All four can split, garrison, dig and skirmish. Stats in `data/stats_*.tres`, PLACEHOLDER apart from what the unit is for.

| Company | Men | Weapon | Rounds a man a minute | Carried | What sets it apart |
|---|---|---|---|---|---|
| Rifle | 200 | Gewehr 98, 450 m | 10 | 120 | the baseline |
| Stormtroopers | 120 | MP18, 200 m | 60, in bursts of 6 | 250 | only a third of zombie attacks get through; march at 2.6 m/s, skirmish at 2.4 |
| Pioneers | 150 | Gewehr 98 | 10 | 240 | dig twice as fast; lay barbed wire |
| Militia | 200 | old rifle, 400 m | 6, less accurate | 60 | down after 2 wounds, not 3 |

**Mounted recon.** The generated level starts with one troop of 16 riders. They ride at 6 m/s (about 8 on a road), see 1,500 m over open ground (infantry 600) and shoot carbines out to 600 m, 10 rounds a man a minute. They shoot only while halted. They don't dig, occupy trenches, garrison, split or skirmish. All PLACEHOLDER (`data/stats_recon.tres`).

**Snipers and mortars.** The generated level starts with two teams of each. A sniper team (2 men) sees 1,800 m and shoots out to 1,200 m, 4 shots a minute that nearly always kill, with a rifle the horde hears only about 300 m off; it carries 2 supplies. Once there are special zombies it should pick them first. A mortar team (two mortars, 6 men) lobs 6 bombs a minute per mortar from 100 to 1,500 m (**F** and drag an area, or fire at will), needs 15 s to set up after moving and carries 100 supplies (2 bombs each). Its bombs leave little craters but don't knock buildings down. All PLACEHOLDER (`data/stats_sniper.tres`, `data/stats_mortar.tres`).

**Flamethrowers.** Two teams of two. The flame reaches 10 m in a narrow cone, kills every zombie in it and burns away the corpse mounds there. **H** burns whatever comes close; **F** on a spot within reach holds the flame on it. 100 supplies is a minute of flame.

**Going down, and forward hospitals.** Of the men who go down, 40% are dead (PLACEHOLDER). The rest lie where they fell, half of them infected (shown green): an infected man gets up a zombie after 1 minute, an uninfected one dies after 5, unless he is carried to a hospital. Two ambulances start behind the line. Drive one up and press **U**: it deploys where it stands, and three stretcher parties of two go out on their own to men within 400 m, passing over those they can't get in in time. Infected men brought in are put down; the others are healed in 4 minutes and go back to their unit. An ambulance carries 200 supplies: healing a man costs 5, putting one down 1. Trucks and hub teams refill it as they do the companies; when it is empty men are still brought in, but healing waits. **U** again, or a move order, packs it up (patients ride along).

**Barbed wire.** Select pioneers, press **C** and drag a line. Each selected company takes a stretch, walks to the near side of it and puts it up: 1 m a second for a full company, 2 supplies a metre, taken from the supplies the men carry (the same store they shoot from; the cost shows by the cursor as you drag). If they run short the work waits for more; any other order drops it, leaving what is built. Zombies in the 10 m belt make 15% of their pace; soldiers and vehicles pass freely. The wire stays for the rest of the battle. All PLACEHOLDER (`scripts/world/Wire.cs`).

**Fire and advance, fire and withdraw.** Infantry companies and detachments only. The unit spreads into three staggered rows, men 4 m apart (a 200-man company about 265 m wide). Each man walks at 2 m/s, stops for 2 s to take one aimed shot, and walks on, in his own time, so a man stops about every 6 s and the line gains about 1.3 m/s; with nothing in range he just walks on. On the move men shoot at zombies within 250 m. Advancing, no man goes closer than 50 yards (46 m) to a zombie ahead of him: the line halts and shoots, and goes on when the way is clear (stretches that are not blocked get at most a little ahead). Withdrawing, the line goes back to the clicked place facing the enemy; zombies (2.5 m/s) can run it down. A unit that was holding fire starts firing at will; one with a point to fire at keeps it under fire until it is out of range or has been passed. F, H and X on the way change the fire without stopping the unit; a move, trench, dig or building order ends it and the men close up. On arrival the line stays spread, each man firing at anything in range, until another order. **Drag** instead of clicking and the selected companies share the dragged line, facing square to it toward the way they are going (withdrawing: back the way they came). Narrower than three rows need, a company forms as many rows as it takes; wider, the men spread further apart. With a plain click, several companies keep their spacing, so their lines can overlap. Numbers: "Skirmish line" in `UnitStats`; spacing and the 250 m are PLACEHOLDER.

**Buildings.** Right-click a building with infantry or MG teams selected to garrison it. Only a click on the building itself (walls or roof, as drawn) counts; a click on the ground beside it is a plain move, and units marching past or through a village never step inside a building they weren't sent into. Each building has a capacity (`Building.Capacity` in the inspector; 0 = automatic: one soldier per metre of wall per 3 m storey, PLACEHOLDER). A unit only goes in whole, so a 200-man squad needs a big building (the church holds 210) or must split off a detachment that fits; the toast says which units didn't fit. Soldiers stand at the windows round the walls; only those on the walls facing the target shoot, and shots and tracers leave from the window facing it. Zombies that reach the walls (within 6 m, PLACEHOLDER) attack the defenders through doors and windows, and the walls negate half their hits (`Building.Protection`, PLACEHOLDER). A shelled-flat building throws its garrison out. Any move order brings the unit back out by the door it went in.

**Getting round buildings.** Every march (move, rejoin, going to a building's door or to a trench) follows a route planned round the buildings in the way (`NavPath`: A* on the 5 m `NavGrid`, finished on a 1.5 m grid against the true walls where the coarse grid closes a gap), so units, MG teams and trucks no longer press into a wall and stop. Soldiers walk against the true walls and slide along them; one with a building between him and his place takes a short route of his own round it, and a place in the formation that falls inside a building moves in toward the unit's centre to just outside the walls.

**Roads.** Every unit, and every runner, moves faster on a road: 1.4 times as fast on foot, 1.5 for guns and distribution teams, 1.6 for trucks (`RoadSpeed` in the unit stats, PLACEHOLDER). March orders take the quickest way, so a unit goes by road when that saves time, joining, leaving or cutting between roads wherever it pays, and straight across country when it doesn't (`RoadNet`, built from the level's Road nodes). Infantry in a line more than 12 m wide marches in column, four abreast, on road stretches of 100 m or more, and spreads into its line again where it leaves the road. Fire and advance / withdraw ignores roads: it goes straight, at its own speed.

**Worn ground.** Open ground that men and vehicles cross again and again slowly turns light brown. 800 men or 20 truck passes over the same spot wear it fully (`Wear.FullPasses`; a vehicle counts as `GroundWear` men: truck 40, gun 25, handcart 8; all PLACEHOLDER). It only changes the look, not speeds. Roads and the stream don't wear, zombies don't wear the ground, and worn ground doesn't grow back.

**Splitting companies.** Infantry companies (`RifleSquad`) split by percentage of their living soldiers from the unit card; MG teams and guns don't split. The detachment is a full unit named after its company ("Squad 1 Det 1"), is selected at once, and can itself be split. It takes the men on the side it forms up on, keeps the company's fire order and facing, and stands in the open: beside the company, behind its trench, or outside its building. The company keeps its own orders and position (a marching company marches on), and windows the detachment leaves are free again. A split that would leave either side empty is refused.

**Rejoining.** A detachment's card has a Rejoin button: it marches back to its company, wherever that is, and falls in on arrival (at once if it is already within 15 m of the company, PLACEHOLDER). Soldiers bring their wounds and infection; the company keeps its own orders, position and fire order. Any order that moves or halts the detachment cancels it. If the company is in a building, everyone must fit, checked both when ordered and on arrival; a trench takes any number, in extra ranks. If the company was wiped out, the detachment joins the nearest other detachment of it.

**Ammunition.** Every shot uses one round (guns: one shell). A unit that runs out stops firing but keeps its fire order, so it starts again by itself once it is resupplied; its card and the selection list say OUT OF SUPPLIES. Infantry ammunition counts per living soldier: when men fall, the survivors take over as much as they can carry. A detachment takes its share of the company's ammunition and brings it back when it rejoins.

**Supply trucks.** Six trucks start at the supply depot between the batteries, on the safe (west) edge. Select and move them like any unit (right-click; they take roads where that is quicker, see Roads above). Trucks have no weapon and can't dig in, occupy trenches or garrison; right-clicking a trench drives them up to it. A truck is lost for use if its crew is killed. Nothing is ever handed out, loaded or unloaded while a truck moves.

* **Loop.** Select trucks, press **L** (or the button) and click a hub, or open ground to start one there. Each truck then loads at the depot, drives to the hub, unloads everything onto the pile, drives back and repeats until it gets a move order. What is on board goes first, unless the truck stands at the depot and can fill up.
* **Unload here (U).** The truck puts its whole load on the ground where it stands: onto a hub within 25 m, else as a new hub.
* **By hand.** A truck without a hub that is stopped hands supply to every unit within its gold ring that is short of ammunition, the emptiest (by percentage) first. To load, park it inside the depot's ring (shown while a truck or team is selected); the depot never runs out for now.

**Forward supply hubs.** A hub is a pile of supplies on open ground; its label shows how much is on it and how many trucks and teams work for it, and the crates pile up with the stock. Press **B** and click to mark an empty one (green preview = allowed, red = not: in a building, off the map or beside the depot); B on an empty hub removes it and stops whoever worked for it. A pile holds any amount. It does nothing by itself: distribution teams take the supplies to the units. Hubs can also be placed in the level (`SupplyHub` node, `StartStock`).

**Hubs for particular units.** A hub supplies every unit in its area until units are tied to it: select them, press **K** and click the hub, and its teams supply only those. Tie more the same way at any time. K with units that are all on it already takes them off, and with none left the hub is for everyone again. The hub's label lists its units, and blue lines show them while tying or when a tied unit is selected. Tying restricts the hub, not the unit: another hub that is open, or also has the unit on its list, still supplies it. The 400 m area still applies. A detachment stays on its company's hubs. If every tied unit is wiped out the hub stays reserved until another unit is tied (and untied, to open it).

**Runners.** A unit that is completely out of ammunition sends runners to the nearest hub that has supplies and isn't tied to others, at any distance: a third of its living men, at most 12, at least 1, and never the last man. Unhurt men go first. Each runs at 4 m/s, takes what he can carry (rifleman 5 supplies, which is 300 rounds; MG crewman 8, 480 rounds; gunner 2, 4 shells) and runs back to wherever the unit is by then, so a rifle squad gets up to 3,600 rounds, an MG team 480 and a gun 8 shells. They can be attacked on the way, without the cover of the unit's trench or building, and a man who falls loses his load. They go round zombies (see below). No hub with supplies: nobody goes until there is one. They go again only once the unit is empty again. The card shows how many are out. Numbers: `SupplySettings` and `RunnerLoad` in the unit stats.

**Distribution teams.** Every hub you mark or start gets two teams (6 men and a handcart, unarmed) who step out beside it, already working for it; removing the hub takes them with it (`TeamsPerHub`). `level_01` also keeps six teams at its depot. A team can be moved to another hub with **L**. Each loads from the pile, walks to the unit in the hub's area (400 m, the big amber circle) with the smallest share of its ammunition left, counting what other teams are already bringing it, hands over, and goes on to the next or back for more. Only units below 80% get a delivery. Teams follow a unit that moves, go to the door of a garrisoned building, and wait at the hub when nobody is short or the pile is empty. They go round zombies (see below). A move order ends the work; without a hub a team works by hand like a truck (15 m ring), and loads when stopped at a hub or the depot.

**Trucks, teams, runners and zombies.** On the move they go round zombies that somebody can see, keeping about 85 m away where they can and never choosing to pass within 12 m (`ZombieMarginM`, `ZombieCloseM`, `ZombieDanger` in `SupplySettings`, PLACEHOLDER). If every way on leads through zombies they wait at a safe distance, say so, and go on once it clears; a team kept from a unit for 10 s sees to another one first. If they are surrounded they break out where the zombies are thinnest. Runners on the way home go in even if zombies are right on top of their unit. One that is standing still (parked, loading, unloading, handing over) doesn't run away. Zombies that see any of them within 60 m go after them, and a driving truck's engine is heard over open ground up to about 300 m away (`data/sound_truck_engine.tres`, 95 dB at 1 m, PLACEHOLDER), so a truck can lead zombies back to where it stops. Trucks (8 m/s) and runners (4 m/s) are faster than zombies (2.5 m/s); a distribution team (2.2 m/s) isn't.

Ctrl+A and box selection leave out trucks and teams that are working for a hub (unless the box holds nothing else), so moving the army doesn't stop its supply. Click one to pick it out.

**Numbers.** The first level starts with 50,000 zombies spaced evenly east of the troops, about one to every 40 m square, then bent by smooth noise so some stretches are thicker and others thinner (`DistortM`, `DistortScaleM`, PLACEHOLDER). Towards the west it thins out gradually, the nearest starting about 900 m from the troops (`WestFadeM`). About 1,000 more a minute walk in one by one along the east edge and the eastern halves of the north and south edges, head straight in for a few minutes and then wander (`InflowPerMinute` and `InflowWalkS` on the `ZombieSpawner`, PLACEHOLDER).

**Marching.** Men on foot are heard while they walk: a 200-man squad about 200 m off over open ground, a handful little further than zombies can see (60 m). Woods and villages cut both short. `data/sound_footsteps.tres`, PLACEHOLDER.

**Crawlers.** A zombie killed the first time falls and crawls on at half its pace, and takes three times as many hits to kill. Only a dead crawler leaves a corpse, so that is when the mounds grow. A shell that would kill a standing zombie only knocks it down too, but fire kills outright: a flamethrower leaves no crawlers. `CrawlerHitsMul` and `CrawlerSpeedMul` in `ZombieStats`.

**How zombies move.** They lurch, veering up to 35 degrees either side of their way and quickening and slowing as they go. They take up room: none stand closer than 0.7 m, so crowds spread, clog gaps and press round walls, and only so many can get at one soldier. Far from a noise each slants off the direct way, so a crowd closes on a wide front, and those that started near each other press on and hang back together, so it arrives in waves. Numbers: "gait and crowding" in `ZombieStats`, all PLACEHOLDER.

**Fog of war:** units see up to their vision range (600 m placeholder) unless terrain relief, forest (12 m), buildings or hedges (1.8 m) block the line. Zombies you can't see are hidden and units won't shoot them; unseen ground is darkened. Sight is swept from several viewpoints per unit on a worker thread.

## What's where (everything is a normal node or Resource)

* `scenes/levels/level_gen.tscn` — the generated level. `MapGen` (its first node) lays a river from the seed, in any direction or on some seeds none, with two bridges and three fords. Deep water stops everybody; men, handcarts and zombies cross at either, trucks and guns only by bridge (`scripts/world/River.cs`, sizes PLACEHOLDER). The land falls one way and every watercourse runs downhill all its length, cutting through what stands in the way. Four streams join the river (three run off the map when there is none); they can be waded anywhere, at 0.45 of the usual pace (vehicles 0.3), as can fords. Bridges are likelier downstream, fords upstream. Woods slow men and zombies to 0.7 of their pace (vehicles 0.4), block sight and muffle sound; orchards slow and muffle a little and hide nothing; fields lie in groups, most hedged on three sides (`WoodClumps`, `OrchardCount`, `FieldCount`, `MaxTrees` on `MapGen`, PLACEHOLDER). The open ground between is painted as a patchwork of unhedged fields. Seven villages (one set back from each bridge) with a main street, a cross street and a church, and about 45 farmsteads, joined by roads that cross the river only at its bridges (`Villages`, `Farms` on `MapGen`; `scripts/world/MapGenTowns.cs`). The land is long smooth hills, in regions of flat lowland and of hill country, with ridges, broad knolls, plateaus with one side to drive up, and scarps with two ways up the face, none across a watercourse (`scripts/world/Topography.cs`, sizes and effects PLACEHOLDER). On every map, climbing slows men and more so vehicles; off the roads vehicles can't cross very steep ground and go round; a unit standing above its surroundings sees and shoots farther, firing downhill hits more often, and its noise carries farther, while ground in the way muffles it. One village is largely in ruins, others have the odd burnt house, and six wrecked clusters stand by themselves; rubble blocks the way and can't be garrisoned. Check: `res://scenes/levels/level_gen.tscn -- --autotest --mode=river --seed=3 --scale=16 --limit=900`.
* `scenes/levels/level_01.tscn` — the hand-built level, which the other scripted checks run on (put `res://scenes/levels/level_01.tscn` before the `--` in the commands below). Terrain, roads (Path3D), hedgerows (Path3D), trenches (Path3D), houses, forests, field patches, occlusion areas, 5 `ZombieSpawner` nodes, 6 squads, 4 MG teams, 2 batteries (4 guns each), 6 supply trucks, 6 distribution teams, a `SupplyDepot`. Move, resize and reshape any of it in the 3D editor; the Path3D curve points drag like normal.
* `data/*.tres` — editable stats: `stats_*.tres` (units), `zombie_stats.tres`, `sound_settings.tres` (45 dB floor, 343 m/s, 1 s fade, flow-field cell size) `supply_settings.tres` (forward hubs) and one `sound_*.tres` per sound source with its dB at 1 m and a note on where the number came from.
* `scripts/sim` — `SoundSystem` (combined flow field), `Horde` (50,000 individuals at the start of the first level and about 1,000 more a minute, room for 150,000; they think in parallel on all cores; MultiMesh, two levels of detail), `SoldierPool`, `Battle`.
* `scripts/units` — `Unit` base + `RifleSquad`, `MgTeam`, `ArtilleryGun`, `SupplyTruck` and `SupplyTeam` (both `SupplyCarrier`).
* `scripts/world` — terrain and level furniture, including `SupplyDepot` and `SupplyHub`.
* `tools/build_level.gd` — regenerates the level scene and the .tres files from scratch. **Running it overwrites hand edits to the scene and data files.**

## Testing without a window

`Godot..._console.exe --headless --path . res://scenes/levels/level_01.tscn -- --autotest --scale=16 --limit=3000 --mode=guns|melee|silent`
prints a status line every 20 sim-seconds. `--mode=trenchfire` (limit 130), `--mode=garrison` (limit 900), `--mode=split`, `--mode=merge`, `--mode=card`, `--mode=supply`, `--mode=hubs`, `--mode=runners` and `--mode=bounds` (limit 20000), `--mode=avoid` (limit 20000; trucks, teams and runners against zombies, with and without avoiding), `--mode=roads` (limit 20000; road speeds, choice of way, marching in column, worn ground), `--mode=rifles` (limit 3000; hit rate by distance, rate of fire, and a crowd of 600 zombies, for one rifle squad and then one MG team), `--mode=load --zombies=120000 --limit=25` (the horde packed in front of the troops with everyone firing, for timing; run it in a window with `--perflog`), `--mode=command` (the clock, fatigue, resting and waking, a hub-to-hub route), `--mode=companies` (on `level_gen.tscn` with `--seed=3`; the four company types), `--mode=medics` (on `level_gen.tscn` with `--seed=3`; flamethrowers, casualties and the hospital), `--mode=movement` (limit 300, at `--scale=4`; crowding, front, weaving and pace), `--mode=walkpast` and `--mode=snag` (limit 3000, quit when done; snag needs `--limit=100000`) run scripted checks of trench fire orders, building garrisons, company splitting and rejoining, ammunition and supply trucks, hubs with truck loops and distribution teams, fire and advance / withdraw, units getting round buildings (`snag`: squads, small groups, MG teams, trucks and distribution teams march past and through 453 buildings from 8 directions; it fails if a unit doesn't arrive, a soldier away from his place moves under 2 m in 10 s, or soldiers are still adrift 60 s after their unit arrives), and the unit card (including simulated clicks on the unit card) and print `[Check] PASS/FAIL` lines. `--shot=path.png --shotframe=120 --shotquit --cam=x,z,dist,yawDeg,pitchDeg` takes a screenshot. Pitch is negative looking down (the game uses -52); a positive one puts the camera under the ground.

`--perflog=file.csv` writes one row per frame (frame time, time per part of the sim and drawing, garbage collection, shots and impacts in that frame) when the game closes. With `--autotest --mode=gunsonly --scale=1` (only the guns fire, 700 m ahead) it shows what a volley costs. Run it in a window: headless hides stalls on the drawing side.

## Placeholders (not in the design doc — all editable)

Everything marked PLACEHOLDER in `UnitStats`/`ZombieStats`: weapon ranges, rates of fire, hit chances, soldier wounds-to-down (3), chance a first wound infects (35%) and delay before rising (12 s), dig time (300 s) and trench protection, artillery range/reload/flight/blast, crew sizes (MG 4, gun 6), forest/village occlusion (-12 / -8 dB), per-zombie speed spread and target scatter. Dug-in/trench protection is "chance a zombie hit is negated".

Rifle fire (`data/stats_rifleman.tres`): 10 aimed rounds a minute per man, 120 rounds carried. Chance that a shot hits: 90% point blank, 65% at 100 m, 43% at 200 m, 25% at 300 m, 10% at the 450 m limit (`HitChanceNear`, `HitChanceFar`, `HitFalloff`). Checked against the 1952 US Army rifle trials (ORO-T-160), where experts and ordinary marksmen firing at man-sized targets averaged about 69% at 100 m and 30% at 280 m. A zombie takes 3 hits (`ZombieStats.HitPoints`).

Machine-gun fire (`data/stats_mg_team.tres`): 450 rounds a minute, 5,500 rounds carried. Chance that a round hits: 70% point blank, 55% at 100 m, 42% at 200 m, 31% at 300 m, 19% at 450 m, 11% at 600 m, 3% at the 1,200 m limit. PLACEHOLDER estimates for a gun on a heavy mount: less sure than an aimed rifle shot close in, steadier far out. One gun makes as many hits as about 38 riflemen at 100 m and 56 at 300 m; period estimates run from 22 to 80 riflemen a gun.

Ammunition and supply (`UnitStats`, in `data/stats_*.tres`; hub values in `data/supply_settings.tres`, depot values on the `SupplyDepot` node):

| | Full load | Lasts (firing non-stop) | One supply is | Supplies to fill it |
|---|---|---|---|---|
| Rifle squad | 120 rounds per soldier (200 men: 24,000) | 12 min | 60 rounds | 400 |
| MG team | 5,500 rounds | 12 min | 60 rounds | 92 |
| Light field gun | 50 shells | 5 min | 2 shells | 25 |

Supply truck: 1,000 supplies (60,000 rounds), 8 m/s, crew of 2, hands out 10 supplies/s in total to units within 60 m, unloads 50/s onto a hub. Distribution team: 100 supplies (6,000 rounds), 2.2 m/s, 6 men, hands out 10/s within 15 m, delivers to units below 80% (`DeliverBelow`), goes back for more when under 20% of its load is left (`ReloadBelow`). Hub: 400 m area, 30 m reach for loading and unloading, 20 supplies/s loaded per team, drops within 25 m join it. Depot: loads 100 supplies/s per truck within 60 m, endless.

Light field gun scatter: shells land anywhere within 40 m of the aim point at maximum range (5,500 m), shrinking with range to no less than 16 m (`ScatterM`, `ScatterNearShare`). A fire-at-area order adds this on top of the circle.

## Not in milestone 1

Miasma, runners, ambulances, strategic map, special zombies, friendly fire, line of sight, heavy artillery, tanks, zeppelins, flamethrowers, Blender assets/animation.

## Relief (topography)

`scripts/world/Relief.cs` is a 2 m grid of height layers (stored sparsely in 240 m chunks, so only edited ground uses memory) on top of the base terrain: trench cuts, ramparts (about 1 m, on the zombie side), shell craters and corpse piles. `Terrain.HeightAt` includes them, so units, tracers, camera and the terrain mesh all follow. Vision and direct fire (`Vision.ShotClear`) read the same numbers: relief, ramparts, piles, trees and buildings block shots; trenches do not, and a shooter fires over his own trench's works (first 8 m). Shells dig craters and destroy buildings and trees in the blast. Tuning constants are marked PLACEHOLDER in `TrenchNet`, `Vision` and `Battle.Devastate`.
