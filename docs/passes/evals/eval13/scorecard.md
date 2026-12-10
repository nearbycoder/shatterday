# Scorecard: eval13

**Total: 72.9 / 100** (rubric v1)

| Area | Points |
|---|---|
| performance | 20.0 / 20 |
| stability | 14.0 / 15 |
| feel | 15.0 / 15 |
| progression | 15.0 / 15 |
| visuals | 2.0 / 20 |
| fun | 6.9 / 15 |

| Area | Check | Points | Measured |
|---|---|---|---|
| performance | Average frame ≤ 8.3 ms (120 fps) | 6.0 / 6 | 3.85 ms |
| performance | 99th-percentile frame ≤ 16.7 ms | 5.0 / 5 | 6.8 ms |
| performance | No hitches over 33 ms | 4.0 / 4 | 0 (0.0 per 10 min) |
| performance | ≤ 1 garbage collection per 10 min | 2.0 / 2 | 0 (0.0 per 10 min) |
| performance | New game ready in ≤ 1.5 s | 1.5 / 1.5 | 0.18 s |
| performance | Landing cinematic ≤ 6 s | 1.5 / 1.5 | 2.2 s |
| stability | No errors or exceptions | 5.0 / 5 | 0 |
| stability | Never stuck | 3.0 / 3 | 0 |
| stability | No overlapping, clipped or off-screen text | 3.0 / 4 | 1 |
| stability | Camera never shows the inside of rock (≤ 0.5%) | 3.0 / 3 | 0.00% |
| feel | Every hit has particles and sound (≥ 98%) | 4.0 / 4 | fx 100%, sfx 100% |
| feel | Median time between rewards ≤ 5 s | 2.0 / 2 | 0.8 s |
| feel | 90% of reward gaps ≤ 15 s | 2.0 / 2 | 3.2 s |
| feel | Something worth buying (1–8 choices) on ≥ 75% of mornings | 3.0 / 3 | 4/4 mornings |
| feel | Digging within 4 s of touchdown | 2.0 / 2 | 0.5 s |
| feel | ≥ 6 different kinds of moments | 2.0 / 2 | 15: PebbleShower, Satellite, SunSneeze, achievement, haul, popup, purchase, sale, toast:BLESS YOU, SUN, toast:JACKPOT!, toast:MILESTONE!, toast:NEW CRACK!, toast:NEW ORE!, toast:REQUEST DONE!, toast:SHOWER'S OVER |
| progression | Balanced player wins on day 55–78 | 3.0 / 3 | won day 56 (99%) |
| progression | Casual player wins on day 62–88 | 3.0 / 3 | won day 79 (99%) |
| progression | Novice player wins | 3.0 / 3 | won day 80 (99%) |
| progression | Advice rescues a greedy player; ignoring it is a near miss (≥ 85%) | 3.0 / 3 | coached won day 57 (100%), greedy won day 54 (100%) |
| progression | Tough is winnable but later than Classic | 3.0 / 3 | won day 67 (99%) |
| visuals | visuals critic: mean 4.5/10 | 2.0 / 20 | lighting 5, materials 4, characters 5, vfx 4, ui 5, composition 4, world 5, overall 4 |
| fun | fun critic: mean 6.3/10 | 6.9 / 15 | clarity 7, core_feel 6, rewards 7, progression 5, variety 7, onboarding 6, retention 6 |

## Visual critic

SHATTERDAY has a likeable pastel palette, a charming Pip and Teacup, and a few surface vistas under the nebula sky (d2_s032, 12b_pebble_shower, 16_satellite_landed) that look like a good jam entry. Most of the playthrough is spent underground, though, and those frames are a murky purple wash where Pip is often hidden or cropped by the camera. Materials and effects are soft and smeared rather than crafted, the Grumble's face doesn't hold up as a character, and visible UI bugs and HUD clutter make it feel like a prototype, not a storefront-ready premium indie.

- Underground and pit frames turn into featureless purple soup: no light source, no cavity or AO darkening, no rock texture, and stacked translucent ring smears over everything, so depth and space can't be read and Pip floats in a void (d4_s054, d4_s056, d4_s058, d5_s075, d5_s078, 08_look_back, most of sheets/film_3.jpg). Fix: give Pip a headlamp with falloff and a rim light, darken tunnel walls with strong AO/cavity shading, add strata/colour variation by depth, and remove or tone down the overlapping circular decals.
- The camera fails often: terrain hides Pip completely (d3_s041, d4_s056), the flagpole spears through the centre of the frame (d1_s016), extreme close-ups crop Pip under the air bar (d3_s043, d4_s064, 13_sneeze_warning), and straight-down shots flatten everything (08_look_back, d4_s050). Fix: add camera collision with pull-in plus occluder fade, enforce a minimum distance and a pitch clamp, and keep Pip in the upper-middle third, clear of the bottom HUD.
- The Big Grumble, the game's mascot, doesn't read as a character. Its surface is a blurry, mushy noise blob, the facial features are tiny, off-centre and inconsistent (open cyan eyes in 01_title, grey closed lids in 11_grumble_face, mismatched eyes in 20a_ending_shatter), and the ending pebble is a plain pink ellipsoid (20_ending_win). The Clover portrait is a painterly image that clashes with the low-poly world (13_sneeze_warning, 02_hub). Fix: sculpt a large, clear face plane with bold brows, eyes and mouth on a crisp stylised rock material, rig a few consistent expressions, and render NPC portraits from the in-game models.
- The Workbench tab bar is broken: the 'Tools', 'Tool upgrades' and 'Poppers' labels draw on top of each other in every Workbench frame (02c_workbench, d1_workbench through d5_workbench). The 3D sun and dark pill shapes also bleed behind the money/header cards (18_curio_cabinet, d1_curios, d1_log). Fix: give the tabs real widths in the layout, and render the hub sky/sun behind the UI layer or clip it there.
- Surfaces lack material identity. The terrain is flat-shaded triangles with soft blotchy smears and no texture (05_mining, d3_s041, d4_s052). Pebblite chunks look like white paper scraps (04_on_pad, 16_satellite_landed, d1_s018). Crystals render as flat, unlit saturated colour (19_tunnel_cutaway). The backdrop planet uses a blocky low-res texture (12b_pebble_shower, d2_s030, 20c_shard_close). Fix: add stylised rock texturing (strata bands, edge highlights, cavity tint), give each ore a distinct shading model (rim, spec, emissive glints), and repaint the planet at higher resolution.
- Effects are weak and sometimes glitchy. The popper blast is a soft blurry yellow ball (07a_popper_blast) and its crater a dark smudge (07_popper). The scan pulse is a barely visible ring (06_scan). Mining debris shows up as dark dithered, screen-door cubes (d5_s077, d2_s022). The shatter shards are uniform coloured octahedra (20b_ending_pebble, 20c_shard_close). The sun is a flat beige disc (01b_sun, d2_s030, d2_s033), and the sneeze is a full-screen red tint (14_sneeze_active). Fix: build layered effects with a flash, shockwave, ore-coloured sparks, dust and chunky debris meshes, plus camera shake; give the sun a corona, bloom and god-rays; and model real fractured shards for the ending.
- The gameplay HUD is cluttered and competes with the scene, with 8-10 widgets on screen at once: request card, controls box, minimap, popper count, crack panel, tip banner, toast stack, air bar, pouch, groove text, and floating ore and compass labels (04_on_pad, d1_s010, 07_popper). Some world labels are tiny or illegible (16_satellite_landed 'SPROUT-1'), and the minimap is just unanchored dots. Fix: retire the controls box after the tutorial, merge the toasts into one queue, cut the centre-top panel to a slim bar, scale up the world-space labels, and give the minimap a terrain silhouette.
- The hub diorama is sparse and static. The camera angle is identical every day, the walls are flat purple, the paintings are coloured blobs, and the main window shows a stretched, smeared rock texture (02_hub, d1_hub to d5_hub, 21_ngplus_hub). The station close-ups frame the wrong props (Buddy Hutch shows a plant pot in d1_buddies, Garden Deck shows the launch console in d1_garden), the shopkeeper is hidden behind the scales (d1_trade), and the panels are mostly empty (02b_trade, d1_garden). Fix: dress the room with lived-in clutter, textures and practical lights, fix what the window renders, give each station its own staged prop and a visible NPC, and add gentle camera moves between stations.

## Fun critic

SHATTERDAY is charming and well signposted. Clover's request box, the crack bar, the next-tool progress bar and the itemised shift reports always tell you what to do next, and events, curios and Grumble quips turn up almost every day. But digging itself looks soft and hazy, and underground the screen turns into an unreadable purple tunnel. The 733,590 m³ Grumble is only 0.21% gone after five days and looks the same in the hub. The upgrades are +2% tweaks, and in the economy sim every player profile wins. So there's little tension and little visible growth: a polished prototype loop, not yet one you'd lose an evening to.

- The asteroid never visibly shrinks, so the main goal feels static. Evidence: telemetry shifts[].destroyedPct goes 0.009 -> 0.21 (percent) over 5 days, and the Logbook shows 733,590 m³ (d1_log). The Grumble in d1_hub and d5_hub looks the same. The crack proxy also slows down: the crack gap grows from 45 m³ to 157, 214, 355, 664 and then 'NEXT CRACK IN 996 m³' (d5_s078). Fix: in the first 10 days give one crack per day on a flat schedule, or count only the outer shell. Make each crack a hub moment: a chunk falls off, the face changes expression, and the shift report shows a before/after silhouette.
- Underground scenes can't be read: tunnels are flat purple surfaces with ghostly ring decals, and the frame gives no cue for depth, wall versus open space, or which way is up. Evidence: d4_s053 (Pip isn't even visible), d4_s058, d4_s064, d3_s046. Telemetry camInRockPct=0 misses this. Fix: tint rock layers by depth, add ambient occlusion and rim light to carved faces, give Pip a headlamp cone, and pull the camera back or fade walls near it. Mark dug faces with crisp, darker edges.
- Digging lacks crunch: a hit reads as a glowing blob plus soft rings, and craters stay smooth depressions. Evidence: tour/05_mining shows '27 m³ TODAY' on terrain that looks untouched; d1_s012 and d3_s039 look the same. Only the popper (tour/07_popper, 07a_popper_blast) makes a hole you can read. Telemetry hitsWithFx=734/734, so feedback is present but weak. Fix: use hard-edged voxel bites, heavier debris that bounces and stays a while, 2-3 frames of hit-stop on breaks, cracks that build up before a block pops, and a distinct break burst for each ore.
- There are no stakes. In sim/summary.md all six profiles win with 99%+ destroyed, including novice (day 80) and tough (day 67), and earnings reach $5-7M. Telemetry has blackouts=0 and blackout=false on every shift. Home is always '0-1s by bungee' (d2_s022 'HOME 3 m · 0s'), and Day 2 banked 11 times (d2_summary), so the air timer and pouch limit add no tension. Fix: scale bungee time with depth and distance, charge air or time for banking, make Tough actually beat balanced play sometimes, and slow money inflation so the late-game numbers stay meaningful.
- Morning choices are flat and upgrades don't visibly change play. Workbench upgrades are '+4% tool damage', '+2% hits per second' and '+1.5% dig radius' (d1_workbench, d3_workbench). On day 3 hubs[].affordableChoices is 1. The Pea Shooter cannon bought on day 4 appears in no shift frame or hub frame, and d5_summary gives no cannon line. Fix: offer fewer, bigger upgrades (around +20-25%) that you can see, such as a wider bite, a new swing animation or a cannon visibly firing at the Grumble through the hub window. Credit 'cannons dug X m³' on the shift report.
- Visible UI bugs on the most-used shop. The Workbench tab labels 'Tools / Tool upgrades / Poppers' render on top of each other as 'ToTobl upgradPoppers' in d1_workbench, d2_workbench, d3_workbench, d4_workbench and d5_workbench. Telemetry uiIssues also lists an offscreen 'SPROUT-1 12m' label, and the satellite marker in tour/16_satellite_landed is tiny. Fix: give the tabs proper widths in the layout, clamp world markers to the screen edge with an arrow, and make event targets bold.
- Day 1 overloads the player with text and shows a mostly-locked hub. Frame d1_s010 shows Clover's dialogue, a GROOVE tip, a 6-line controls list and a NEW ORE toast all at once. The day-1 hub opens 8 stations, but Garden Deck is 'Slot 1 empty' (d1_garden), Buddy Hutch is fully locked (d1_buddies) and Trade Post says 'Nothing to sell' (d1_trade). New Game jumps straight in (newGameSeconds=0.184) with no visible difficulty or assist choice. Fix: show one tip at a time, triggered by actions; reveal hub stations as they unlock; and add a difficulty or assist pick to New Game.
- Dead stretches and unclear goals within a shift. Telemetry rewardGapMax is 26.9 s, and 200 of 264 rewards are tiny 'haul' pickups worth $1-5. In d2_s030-d2_s033 Pip wanders the surface with pouch 0/56 while air drops from 32 to 11. In d4_s062-d4_s065 Pip sits with a full 56/56 pouch for about 20 s. Day 2's 'Reach 8 m below the pad' was missed while the HUD read 'Depth 0 m' all shift. 'A curio is nearby! Look for the sparkle' appears with no sparkle visible (d3_s042, d5_s069). Fix: when the pouch is full, auto-prompt the bungee home. Show depth relative to the pad as a target marker on the request bar, and make curio sparkles a strong beam.
