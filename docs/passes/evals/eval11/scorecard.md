# Scorecard: eval11

**Total: 67.9 / 100** (rubric v1)

| Area | Points |
|---|---|
| performance | 16.0 / 20 |
| stability | 15.0 / 15 |
| feel | 14.6 / 15 |
| progression | 15.0 / 15 |
| visuals | 3.0 / 20 |
| fun | 4.3 / 15 |

| Area | Check | Points | Measured |
|---|---|---|---|
| performance | Average frame ≤ 8.3 ms (120 fps) | 6.0 / 6 | 4.94 ms |
| performance | 99th-percentile frame ≤ 16.7 ms | 5.0 / 5 | 10.4 ms |
| performance | No hitches over 33 ms | 0.0 / 4 | 40 (71.2 per 10 min) |
| performance | ≤ 1 garbage collection per 10 min | 2.0 / 2 | 0 (0.0 per 10 min) |
| performance | New game ready in ≤ 1.5 s | 1.5 / 1.5 | 0.20 s |
| performance | Landing cinematic ≤ 6 s | 1.5 / 1.5 | 2.2 s |
| stability | No errors or exceptions | 5.0 / 5 | 0 |
| stability | Never stuck | 3.0 / 3 | 0 |
| stability | No overlapping, clipped or off-screen text | 4.0 / 4 | 0 |
| stability | Camera never shows the inside of rock (≤ 0.5%) | 3.0 / 3 | 0.00% |
| feel | Every hit has particles and sound (≥ 98%) | 4.0 / 4 | fx 100%, sfx 100% |
| feel | Median time between rewards ≤ 5 s | 2.0 / 2 | 0.8 s |
| feel | 90% of reward gaps ≤ 15 s | 2.0 / 2 | 3.1 s |
| feel | Something worth buying (1–8 choices) on ≥ 75% of mornings | 3.0 / 3 | 3/4 mornings |
| feel | Digging within 4 s of touchdown | 1.6 / 2 | 6.1 s |
| feel | ≥ 6 different kinds of moments | 2.0 / 2 | 14: PebbleShower, Satellite, SunSneeze, achievement, haul, popup, purchase, sale, toast:JACKPOT!, toast:MILESTONE!, toast:NEW CRACK!, toast:NEW ORE!, toast:REQUEST DONE!, toast:SHOWER'S OVER |
| progression | Balanced player wins on day 55–78 | 3.0 / 3 | won day 56 (99%) |
| progression | Casual player wins on day 62–88 | 3.0 / 3 | won day 77 (99%) |
| progression | Novice player wins | 3.0 / 3 | won day 82 (99%) |
| progression | Advice rescues a greedy player; ignoring it is a near miss (≥ 85%) | 3.0 / 3 | coached won day 63 (99%), greedy won day 59 (100%) |
| progression | Tough is winnable but later than Classic | 3.0 / 3 | won day 63 (99%) |
| visuals | visuals critic: mean 4.8/10 | 3.0 / 20 | lighting 5, materials 4, characters 5, vfx 4, ui 6, composition 4, world 5, overall 5 |
| fun | fun critic: mean 5.4/10 | 4.3 / 15 | clarity 6, core_feel 5, rewards 6, progression 4, variety 6, onboarding 6, retention 5 |

## Visual critic

SHATTERDAY has a coherent pastel space palette, a lovely nebula skybox, a charming logo and a clean, consistent UI kit, and a few shots (13_sneeze_warning, 08_look_back, 20c_shard_close) hint at a real look. But most gameplay frames are top-down views into holes, made of identical flat-shaded mauve, orange or brown triangles with no material identity, and the underground camera often clips, loses Pip or shows half a frame of empty void. It reads as a competent prototype with a strong UI pass, not a storefront-ready premium indie.

- Underground camera and cutaway are broken. Pip disappears entirely and the frame is just brown polygons (d5_s063). The camera pushes into extreme close-ups (d2_s028, d4_s048) or sits under the lander (d2_s029). The cutaway mask leaves half the screen as flat purple void with floating chips (d5_s059, d5_s067, d4_s051) or big dark semicircles (d4_s050, d4_s052). Fix: add camera collision with a minimum distance and a 3/4 over-the-shoulder fallback in tunnels, and render the cutaway as a capped cross-section (rock-interior colour plus a rim line) rather than an empty hole.
- The rock has no material identity. Every surface is uniform flat-shaded triangles with faint blotches, and inside tunnels the whole frame becomes one flat tone (05_mining, 06_scan, 07_popper, d4_s047, d4_s049, d5_s062). Fix: use triplanar toon rock textures with strata and cracks, cavity AO and edge highlights, per-material vertex colour breakup, and less regular facet sizes, so rock, dust and crystal each read differently.
- The hero asteroid (the Grumble) looks muddy. From orbit its surface is high-frequency dithered noise with blue square blotches, like a sponge, and the face is two decal eyes and brows with no readable mouth or expression (01_title, 11_grumble_face, 20a_ending_shatter, 20b_ending_pebble, the hub window in d1_hub, the dialogue portrait in d2_s025). Fix: author the face as sculpted geometry (brow ridge, mouth, cheeks), paint large clean cel-shaded colour zones instead of noise, and render a readable portrait.
- Effects are weak or unreadable. The pebble shower shows only faint orange rings and no falling pebbles (12b_pebble_shower, d2_s027, d5_s066). The popper blast is a few orange blobs (07a_popper_blast). The scan pulse is nearly invisible (06_scan). The sun sneeze is just a red screen vignette, and the sun is a flat beige disc (14_sneeze_active, 01b_sun). Mining debris is pale paper-flat chunks plus screen-door dithered squares (d2_s022, d2_s024, d3_s037, d3_s042, d4_s046). Fix: falling pebble meshes with trails, impact puffs and ground decals; a real blast with flash, shockwave, smoke and ejecta; a sun corona and flare with a light ramp; and soft particles in place of dithered alpha.
- Ore doesn't stand out. Rustroot crystals are the same orange as the rock they sit in (d1_s015, d1_s016, d1_s017, d1_s018, d5_s059), and Frostcandy is barely distinguishable from the white debris (d2_s024, d3_s037), so the floating price labels do all the work. Fix: give each ore a hue and value contrasting with its host biome, plus emissive or rim glow, sparkle and embedded vein decals.
- The gameplay HUD is crowded. Eight to ten separate boxes (request, dialogue, controls list, minimap, crack meter, tip, toasts, pouch, air, world labels) cover roughly 40% of the frame (03_landing, 04_on_pad, d1_s010, d3_s042), and world labels sit on top of Pip. The hub is almost fully covered by request and boost lists, nine tabs and a dialogue box (02_hub, d5_hub, 21_ngplus_hub). Fix: tuck elements into the corners, fade passive panels when idle, shrink the crack meter, merge air and pouch, and show tips only in context.
- Hub station screens look placed, not designed. Trade Post and Garden Deck are huge empty slabs with one line of content (02b_trade, d1_trade, d1_garden). Station cameras frame the wrong prop: Buddy Hutch shows a plant pot (d1_buddies) and Garden Deck shows the console (d1_garden). Mossby is hidden behind the scales (d1_trade). The curio cabinet is dark, unlit silhouettes (18_curio_cabinet, d1_curios). Fix: size panels to their content with illustrated empty states, give each station a camera framing its prop or NPC, and light the cabinet and show found curios in colour.
- The world and props are primitive. Hub furniture is basic box primitives, the paintings are flat ellipse decals and the wall lights are yellow discs, and Pip is tiny in the wide hub shot (02_hub, d1_hub, d1_suit). The home planet has a blocky, pixelated texture (12b_pebble_shower, 20c_shard_close). The turnip station reads as a purple UFO rather than a turnip (12_turnip_deck). The asteroid's 'biomes' are just recoloured versions of the same faceted hills (d3_s038, d5_s058). Fix: add bevelled, detailed props with clutter and soft interior lighting, repaint the planet, push the turnip silhouette, and give each surface region signature landmarks and features.

## Fun critic

SHATTERDAY is charming and well presented: the cozy hub, Grandma Clover's voice, the grumpy asteroid face, three well-telegraphed events and a heartfelt ending show real craft, and every hit gives feedback. But the minute-by-minute play is short, shallow surface scraping through hazy, low-contrast rock, with hitches at the busiest moments. The long-term pull is weak: the asteroid barely changes, helpers never appear, and the tool price ladder jumps 15x after day 3. As it stands it is a polished prototype, not an evening-eater.

- Upgrades stop changing play almost immediately. Tool prices go $240 -> $1,000 -> $15,000 (d5_workbench; d5_summary shows 'Next: Sunbeam Laser $1,445 / $15,000'), while a good day earns about $300-900. Cannons and buddies never show up: Garden Deck 'Slot 1 empty', the Pea Shooter was affordable on day 4 but never used, and the ending reads '0 m3 dug by helpers' (20_ending_win). Fix: smooth the curve (e.g. $240 / $900 / $2.5k / $6k), add tool tiers in between, and make the first cannon or buddy cheap or free on day 2-3 so automation is visible early.
- The asteroid does not visibly shrink. destroyedPct is 0.204 (about 0.2%) after 5 days, the Logbook counts against 733,590 m3, and the hub window view is the same from d2_hub to d5_hub; only the crack pips move. Fix: put persistent craters and scars on the hub and title Grumble model, show a silhouette or mass meter that visibly drops, and retune total volume so a good player removes about 5% in the first hour.
- Shifts are 50-92 s of shallow scraping. Depth readouts stay at 0-6 m across the whole filmstrip (d4_s049 'Depth 6 m'), the 'Reach 8 m below the pad' request failed (d2_summary), and the digging-down fantasy never happens. Fix: lengthen base shifts to about 2-3 min, make depth pay off clearly (distinct strata, bigger multipliers than x1.25, depth-gated ore), and give an early tool or popper that drives a vertical shaft.
- Digging looks muddy. Heavy bloom and fog, see-through fading of nearby rock that leaves ghosted layers, and flat faceted rock with no strata make holes hard to read. Tunnels turn into abstract purple planes (d4_s050, d4_s051, d2_s028, d3_s034), and the popper blast is just a faint glow at the frame edge (07a_popper_blast). Hammer and drill frames look the same as pick frames. Fix: cut fog and bloom while underground, darken fresh cut edges, add strata textures that change with depth, use a different hole shape and debris style per tool, add a bright popper flash plus a crater decal, and pull the camera back in tunnels.
- Frame hitches land right on the action. There are 40 hitches of up to 608 ms, clustered during heavy digging (hitchList: 77.6 s 586 ms, 122.2 s 608 ms, 185.2 s 365 ms, slow:VoxelWorld.LateUpdate). Half-second freezes during a dig burst kill punchiness. Fix: spread voxel remeshing and collider sync across frames with a per-frame budget, and bake colliders asynchronously.
- Full-pouch dead stretch. On day 4 the pouch hits 40/40 by d4_s049, then about 20 s are spent hacking worthless Grumblestone and Fluffstone (d4_s050 to d4_s052). That shift logged only 14 rewards and no bank trips, and rewardGapMax is 26.6 s. Fix: when the pouch fills, prompt a one-key bungee-bank; make plain rock pay visibly (rubble cash ticking live, crack progress bar pulsing); or let overflow sell at a shown discount.
- Rewards and HUD are noisy rather than meaningful. 173 of 224 rewards are 'haul' tick popups (rewardKinds). Up to six text panels compete at once (d2_s026: milestone toast, BANKED banner, pebble-shower card, cracks panel, pouch, depth tags). The top widget mixes '1 OF 14 CRACKS', 'NEXT Nose Pick · 150 m3' and the hub's 'next crack in 155 m3', three different targets. The day-1 hub opens 9 stations, mostly full of locked rows (d1_buddies, d1_suit, d1_teacup). Fix: one primary progress bar (fold milestones into cracks), queue toasts with at most two on screen, batch haul popups, and unlock hub stations over days 1-3.
- Daily choices repeat and are low-stakes. Requests come from three templates (dig X m3 / travel X m / bring back X ore) and boosts cycle Tea / Cookie Tin / Lunchbox (d1_hub, d5_hub, 21_ngplus_hub, which is identical even in NG+). On day 3 the bot left with 7 affordable items unbought (hubs[2].affordableAfter = 7), so purchases feel like small stat bumps. No difficulty picker appears in the new-game flow (newGameSeconds 0.2; 'Classic' shows only in the Logbook). Fix: tie requests to places, events and curios ('grab Sprout-1 before the sneeze'), make boosts that change rules (ore magnet, double geodes, no fall damage), add sidegrades with trade-offs, and show a difficulty choice on New Game.
