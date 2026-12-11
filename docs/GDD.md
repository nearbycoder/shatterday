# SHATTERDAY — Game Design Document

> *90 days. One Grumble. Bring a bigger beam.*

Shatterday is an original, family‑friendly 3D mining + incremental‑upgrade game. It is **inspired by the genre and loop** of asteroid‑mining incrementals (timed dig shifts → sell → upgrade → dig deeper), with its own world, characters, art, audio, economy tuning and quality‑of‑life fixes.

| | |
|---|---|
| Genre | 3D voxel mining + incremental upgrades, deadline run |
| Camera | Third‑person chase cam (over‑the‑shoulder), radial gravity |
| Art | Chunky toon low‑poly, glowing ores, pastel nebula |
| Platforms | Windows, macOS, Linux, Android, iOS |
| Engine | Unity 6.6 (URP), Burst/Jobs voxel terrain |
| Assets | Sculta (modeling) → Hullyeah (cleanup/LOD/hulls) → BoneDry (rig/anim); Gemini concept + 2D; ElevenLabs audio |

## 1. Story & world

- **Hollyhock** is a tiny garden planet of round, long‑eared critters (the Burrowfolk).
- **The Big Grumble** — a huge, grumpy, *talking* asteroid — will hit Hollyhock on **Shatterday 91**.
- **Pip**, a rookie Burrowfolk miner with a Pulverizer, volunteers. Pip lives aboard **the Turnip** (a turnip‑shaped orbital station) and commutes daily in **the Teacup** (lander).
- **Grandma Clover** (retired miner) is mission control on the radio and hands out daily *Requests*.
- **Mossby Mole** runs the **Moss & Mole Trading Post**, buys everything Pip digs.
- The Grumble heckles Pip over the radio. Its face (big crystal eyes, rock brows) gets more worried as it shrinks. **Grumble's Diary** pages (collectibles) reveal it was just lonely and wanted to see Hollyhock's flower festival. **Ending:** shattered down to a pebble, *Tiny Grumble* becomes Pip's pet and they go to the festival together.

## 2. Core loop

```
Morning on the Turnip ─► rituals (tea, cookie tin, water the leaf) ─► shop / sell / upgrade
        ▲                                                                   │
        │                                                                   ▼
 next Shatterday ◄── back in the Teacup (shift ends) ◄── dig, collect ore, find curios ◄── pick landing site + Request
```

- **One shift = one day.** The shift timer is Pip's **air**. Get back into the Teacup before it runs out.
- **Win**: reduce the Grumble's volume to zero before impact. **Lose** (Classic): impact day arrives → bittersweet ending + "Try again with your upgrades?" (New Game+ keeps museum).
- **Difficulty**: *Cozy* (Grumble drifts slower, no impact — play forever), *Classic* (90 days, recommended), *Tough* (harder rock and thinner air: hits dig 20% less, 15% less air, ore pays 10% less).

## 3. Controls

| Action | Keyboard/Mouse | Gamepad | Touch |
|---|---|---|---|
| Move | WASD | Left stick | Left virtual stick |
| Look | Mouse | Right stick | Drag right half |
| Mine (hold) | LMB | RT | Big MINE button (auto‑aim assist) |
| Jump / Jetpack (hold) | Space | A | JUMP button |
| Scanner ping | C | Y | SCAN button |
| Throw popper | G | RB | POP button |
| Bungee home | R (hold) | LB (hold) | HOME button |
| Interact | E | X | Tap prompt |
| Pause | Esc | Start | ❚❚ |

Accessibility: aim assist, hold‑to‑toggle options, colour‑blind ore icons (shape + colour), reduced flashing, subtitles for all VO, adjustable text size, camera sensitivity, invert Y, Cozy mode.

## 4. The asteroid

- Voxel grid 160³ at 1 m (asteroid radius 56), Surface Nets meshing with flat (faceted) shading, radial gravity toward the centre.
- ~0.73 M m³ of rock (Padstone excluded). The Grumble cracks apart at 99% dug away.
- **Layers** (hardness = minimum tool tier):

| Rock | Depth | Hardness | Sells |
|---|---|---|---|
| Fluffstone | surface 0–11% | 1 | $1 (rubble) |
| Grumblestone | 11–40% | 1 | $1 |
| Bramblerock | 40–61% | 2 | $2 |
| Sulkstone | 61–82% | 3 | $3 |
| Heartshell | core 82–100% | 4 | $4 |

Rubble sells from day 1, never takes cargo space (fixes "my digging doesn't matter").

- **Ores** (9) — deeper is pricier:

| Ore | Look | Depth | Hardness | Usual $ | Demand depth D |
|---|---|---|---|---|---|
| Pebblite | silver pebbles (the door seam, so everyone's first ore) | 3–50% | 1 | 3 | 2600 |
| Frostcandy | pale‑blue ice crystals | 0–42% | 1 | 5 | 3000 |
| Rustroot | orange roots in rock | 2–92% | 1 | 6 | 2400 |
| Starjam | gooey gold | 14–62% + pockets | 2 | 14 | 1500 |
| Sugarglass | pink crystal, hollow geodes | geodes 25–62% | 2 | 22 | 1800 |
| Glowmoss | green glowing moss‑crystal | 36–95% | 3 | 36 | 1600 |
| Voidberry | purple berry orbs | 38–88% | 3 | 110 | 700 |
| Moonmilk | white opal — **pops** when hit | 48–100% | 3 | 240 | 400 |
| Grumbleheart | pulsing red heart crystal | 74–100% + core | 4 | 420 | 250 |

- Landing pads are unbreakable Padstone discs. 6 landing sites: **Nose Ridge, Left Cheek, Frown Crater, Brow Peak, Chin Hollow, Back Bumps**.

## 5. Economy (Moss & Mole Trading Post)

- Each ore has a hidden *usual* price. Daily price = usual × swing (random walk, ±10–40%, mean‑reverting) × (1 − saturation) × (1 + Polish).
- **Slippage**: marginal price P(q) = P₀/(1+q/D). Revenue for Q units = P₀·D·ln(1+Q/D). The terminal shows today's price, ▲▼%, and "↘ price after selling all".
- **Saturation** from your own sales decays 6%/day.
- Ore **stock persists** — sell on good days.
- Skills: **Polish** (+6% ore price/level, 20 levels, $200×1.35ⁿ), **Word of Mouth** (+20% demand D/level, 10 levels, $20k×1.5ⁿ).
- "Next tool: X — $Y to go" goal bar on the terminal.

## 6. Upgrades

### Tools (Workbench → Tools) — the big power spikes

| # | Tool | Price | Tier | Damage | Radius | Rate/s | Reach |
|---|---|---|---|---|---|---|---|
| 1 | Pebble Pick | start | 1 | 0.6 | 1.25 m | 2.0 | 3.5 m |
| 2 | Thumper Hammer | $240 | 1 | 0.95 | 1.4 m | 2.4 | 4 m |
| 3 | Twirly Drill | $1,000 | 2 | 1.0 | 1.6 m | 3.0 | 5 m |
| 4 | Buzzy Saw | $4,000 | 2 | 1.1 | 1.7 m | 3.4 | 6 m |
| 5 | Sunbeam Laser | $22,000 | 3 | 1.15 | 1.7 m | 3.8 | 14 m |
| 6 | Plasma Whisk | $250,000 | 4 | 1.3 | 1.9 m | 3.8 | 18 m |
| 7 | Bumblebee Swarm | $850,000 | 4 | 1.0 | 1.6 m | 3.2 | 120 m |

Tool upgrades (global, 20 levels): **Oomph** +5% damage, **Zip** +2% rate, **Swoosh** +2% radius, **Lucky Clover** +1.25% triple‑hit chance. **Groove** combo: continuous mining ramps yield ×1.0 → ×1.5.

### Suit Closet
| Item | Levels | Effect |
|---|---|---|
| Bubble Tanks | 12 | air 60 s → 216 s (+13 s/level) |
| Puff Pack (jetpack) | 12 | fuel 2 s → 16 s, refills on ground |
| Bounce Boots | 10 | speed/jump +5%/level |
| Sniffer (scanner) | 6 | range 25 → 90 m; L2 labels ores; L6 shows curios |
| Bungee (tether) | 4 | reel speed 6 → 20 m/s (owned at L1 from day 1) |
| Headlamp | 3 | brighter/larger light in tunnels |

### Teacup Service
| Item | Levels | Effect |
|---|---|---|
| Cargo Pouch | 14 | 40 × 1.5ⁿ units |
| Squisher | 6 | common ores pack 1.5–4× smaller |
| Site Picker | 1 | choose landing site ($1,500) |
| Hop Thrusters | 1 | relocate the Teacup mid‑shift ($60,000) |

### Buddies (drones)
| Buddy | Price | Does | Upgrades |
|---|---|---|---|
| Digger Buddy | $4,000 | carves rock around Pip | Power, Speed, Swarm |
| Prospector Buddy | $20,000 | mines ore near Pip, through rock | Power, Range, Swarm |
| Puff Buddy | $20,000 | +8 s air every 60 s | Tank, Reload |
| Boomer Buddy | $50,000 | plants & pops poppers | Blast, Reload, Swarm |

### Garden Deck (Turnip cannons — automation that fires at the Grumble during your shift)
Slots: 1 free, then $5k, $26k, $100k, $320k, $650k. Duplicate cannon = 2.5× previous price.

| Cannon | Price | Feel |
|---|---|---|
| Pea Shooter | $700 | little pops |
| Acorn Autocannon | $8,000 | rapid nuts |
| Root Driller | $38,000 | burrows in, bursts from inside |
| Rhubarb Railgun | $75,000 | long straight shaft |
| Pumpkin Mortar | $115,000 | big round craters |
| Carrot Rockets | $190,000 | salvo |
| Sunflower Beam | $320,000 | sweeping orbital laser |
| Sky Rake | $500,000 | carpet bombardment |
| Seed of Night | $1,500,000 | mini black hole swallows a sphere |

Systems: **Tractor Vine** $20,000 (collects cannon ore + Teacup overflow into Turnip hold = 50% of cargo), **Air Sprout** $10,000 (+30 s air). Upgrades: Power +8%, Radius +5%, Rate +5% (all cannons). End‑of‑shift report shows exactly what automation dug (fixes "my drones do nothing").

### Poppers (consumables)
| Popper | Price | Stock | Effect |
|---|---|---|---|
| Popper | 3 for $400 | 12 | 4 m blast |
| Burrow Rocket | 3 for $1,200 | 6 | 14 m tunnel |
| Mole Machine | $12,000 | 3 | auto‑bores down 30 m |
| Gulp Seed | $25,000 | 3 | 15 m mini black hole |
| Breadcrumb Flag | $200 | 3 | beacon you can see through rock |

## 7. Daily structure & safety nets

- **Morning rituals** (each once per day): *Clover's Tea* (+10 s air), *Cookie Tin* (one emergency puff: +15 s when air hits 0), *Water the Leaf* (+1% air).
- **Clover's Requests**: choose 1 of 3 each morning (dig X m³, collect N of ore, reach depth, travel distance, dig a rock type). Failing pays nothing; easy/medium/hard rewards.
- **Air**: alerts at 30 s and 10 s, compass arrow to the Teacup always visible, Bungee home is always available (costs air while reeling).
- **Blackout** (air 0, no cookie): Clover's rescue rocket brings Pip home; **half the cargo is lost**; day ends.
- **Events**: Pebble Shower (hide underground), Sun Sneeze (15 s warning, get 4 m underground), Grumble Rumble (loose rocks), Falling Satellite (drops a curio), Fizz pockets.

## 8. Clover's Curio Cabinet (museum) — 36 finds, 7 sets

| Set | Items | Bonus |
|---|---|---|
| Lost Luggage (4) | Holey Sock, Rubber Chicken, Space Lunchbox, Helmet Gnome | +10 s air |
| Hollyhock History (6) | First Flag, Carrot Rocket Prototype, Clover's Old Helmet, Sprout‑1 Satellite, Moon Boot, First Landing Photo | +15% jetpack fuel |
| Space Junk (5) | TV Remote, Floppy Disk, Lava Lamp, Wobble Bot, Fax Machine | +20 m scanner range |
| Snacks (4) | Fossil Cookie, Moon Cheese, Glow Donut, Jar of Starjam | +10% cargo |
| Toys & Games (5) | Spinning Top, Yo‑yo, Dice of Destiny, Grumbleopoly, Comet Kite | +3% triple‑hit |
| From the Deep (8) | Frozen Snowman (Frostcandy), Rusty Key (Rustroot), Silver Thimble (Pebblite), Golden Spoon (Starjam), Crystal Beetle (Sugarglass), Glow Shroom (Glowmoss), Void Plum Pit (Voidberry), Moon Pearl (Moonmilk) | +5% Polish |
| Grumble's Diary (4) | Diary pages I–IV (lore) | +10% damage |

Surface/buried finds have hint text ("Chin Hollow, 20 m down"). From the Deep items drop randomly while mining their ore. **Grumble's Tooth** waits at the very core ($15,000).

## 9. HUD (in shift)

Top‑left: Request + progress. Top‑centre: rolling odometer (m³ left), "SHATTERDAY 12 · IMPACT IN 79", "−340 m³ this shift". Top‑right: toasts. Bottom‑left: radar (depth, ore pings, Teacup arrow). Bottom‑centre: air bar + mm:ss, jetpack bar. Bottom‑right: cargo (per‑ore icons), Turnip hold. Crosshair: target name + hardness check ("Too hard — need Sunbeam Laser") + Groove ×.

## 10. Audio (ElevenLabs)

Music: title theme, cozy Turnip morning loop, 3 dig‑shift loops (calm/mid/intense by air), ending theme. SFX: dig per tool, ore pickup per tier, Moonmilk pop, jetpack, bungee, alerts, UI clicks, cash register, cannon shots, popper blasts. VO: Grandma Clover (warm elderly), the Big Grumble (deep grumbly comedic), Mossby (posh, pleased), Pip (squeaks/efforts only).

## 11. Bot playtesting

1. **Economy simulator** (`Shatterday.Sim`, pure C#, shares GameData JSON) — plays 90 days with heuristic purchasing policies thousands of times; reports days‑to‑win, money curves, purchase timeline, dead zones (>3 days without an affordable meaningful upgrade).
2. **In‑engine bot** (`BotPilot`) — drives the real player controller via the input layer (dig toward ore, return on low air, sell, buy) at high timescale; catches stuck states, softlocks, nav failures; writes CSV + screenshots.

## 12. Iteration plan (10 iterations)

| # | Focus | Exit criteria |
|---|---|---|
| 1 | Core loop: voxel asteroid, Pip controller, mining, air, cargo, Teacup, Turnip hub UI, sell/buy, 90‑day clock, saves, desktop+touch+gamepad input | Can play day 1→5 |
| 2 | Full data: all tools/suit/teacup upgrades, market model, Requests; economy sim v1 | Sim finishes Classic in 70–88 days |
| 3 | 3D assets pass 1 (Pip rig+anims, tools, Teacup, Turnip interior) | Pip animated in game |
| 4 | Buddies, cannons, poppers, end‑of‑shift report | Automation visibly matters |
| 5 | Audio pass (music, SFX, VO) + Grumble face reactions | Every action has sound |
| 6 | Curios, museum, events, achievements | 36 finds placeable |
| 7 | In‑engine bot + balance pass 2 | Bot completes 20 days without softlock |
| 8 | Juice: VFX, screen shake, odometer, toasts, onboarding tutorial | First 10 min feel great |
| 9 | Mobile pass (touch UX, perf, quality tiers), accessibility, settings | 60 fps desktop / 30+ mobile |
| 10 | Ending, polish, builds for 5 platforms, site, release | Release candidate |
