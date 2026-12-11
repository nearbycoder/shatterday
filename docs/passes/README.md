# Quality passes: toward "AAA indie"

After v1.0.0 the goal moved up: the game should look, run and feel like a top-tier indie. This is done in **20 focused passes**, each about one theme: fidelity, feel, performance or clarity. **After every 4 passes, a bot plays the game** and the result is scored out of 100. Work continues past pass 20 until the score is perfect.

## How a score is made

`tools/playtest/evaluate.sh <label>` runs these steps one after another, so nothing competes with the timing:

1. **Linux build:** a fresh build of the current project.
2. **Play bot** (`Scripts/Testing/PlayBot.cs`): plays 5 real in-game days in the built player.
   - **In the hub:** picks a request, sells ore, opens every shop, and buys the next tool or the cheapest useful upgrade.
   - **On the asteroid:** scans for ore, steers the camera, walks over and digs down to it, and bungees home before the air runs out.
   - **What it records:**
     - frame times at 1920×1080 on High, with every frame rendered and synced, so this is stricter than a real pipelined frame;
     - hitches and garbage collections;
     - feedback on every hit, using counters in `FX`, `AudioManager` and the camera shake;
     - time between rewards;
     - how many things are affordable each morning;
     - getting stuck, and the camera inside rock;
     - overlapping, clipped or off-screen text (`UIAudit.cs`);
     - errors.
   - **Filmstrip:** one frame every 7 s, plus every hub screen.
3. **Smoke tour:** scripted screenshots of every screen, event, ending and New Game+.
4. **Economy sim:** six player profiles play 90 days each.
5. **Critics:** two independent critic agents, each started fresh with a fixed brief and nothing about what changed:
   - **visual:** an art director rates 8 categories (`tools/playtest/critic_visual.md`);
   - **fun:** a game designer rates 7 categories from the filmstrip and telemetry (`tools/playtest/critic_fun.md`).
6. **Score:** `tools/playtest/score.py` totals it all.

| Area | Points | Source |
|---|---|---|
| Performance | 20 | Average frame ≤ 8.3 ms, p99 ≤ 16.7 ms, no hitches over 33 ms, ≤ 1 GC per 10 min, fast new game and landing |
| Stability | 15 | No errors, never stuck, no text problems, camera never inside rock |
| Game feel | 15 | Every hit has particles and sound, rewards every ≤ 5 s (p90 ≤ 15 s), something to buy most mornings, digging within 4 s of touchdown, ≥ 6 kinds of moments |
| Progression | 15 | The economy sim's windows for balanced, casual, novice, greedy/coached and Tough |
| Visuals | 20 | Visual critic: each 1–10 rating earns its full share at 9+, nothing at 4 or below |
| Fun | 15 | Fun critic: same mapping |

**A perfect score** needs every automated check met, and both critics rating every category at 9 or 10. The rubric and both briefs are **frozen at v1**: if one ever has to change, the change and the reason go in the pass log, and the baseline is re-scored.

**What the score can't prove:** it can't prove the game is fun. It's a strict, repeatable proxy for the things a playtester and an art director would flag.

## Scoreboard

| Evaluation | After pass | Total | Perf | Stability | Feel | Progression | Visuals | Fun |
|---|---|---|---|---|---|---|---|---|
| baseline | – | **58.5** | 15.8 | 11.0 | 15.0 | 15.0 | 0.5 | 1.3 |
| eval1 | 4 (+ hit feel from 5, milestones from 6 in the sim) | **60.2** | 17.8 | 11.0 | 14.6 | 15.0 | 0.5 | 1.3 |
| eval2 | 8 (+ Grumble crown and rock normals from 9) | **64.6** | 17.3 | 11.7 | 14.8 | 15.0 | 1.5 | 4.3 |
| eval3 | 16 (+ the bank-at-the-Teacup loop and the staged finale from 17) | **63.6** | 15.6 | 15.0 | 13.5 | 15.0 | 1.5 | 3.0 |
| eval4 | 21 | **65.1** | 15.9 | 15.0 | 13.4 | 15.0 | 2.0 | 3.9 |
| eval5 | 25 | **71.6** | 19.4 | 15.0 | 15.0 | 15.0 | 2.0 | 5.1 |
| eval6 | 29 | **72.5** | 20.0 | 14.0 | 15.0 | 15.0 | 2.5 | 6.0 |
| eval7 | 33 | **70.5** | 20.0 | 14.7 | 13.5 | 15.0 | 3.0 | 4.3 |
| eval8 | 37 | **65.4** | 16.0* | 13.6 | 15.0 | 15.0 | 1.5 | 4.3 |
| eval9 | 41 | **70.2** | 20.0 | 14.0 | 14.9 | 15.0 | 2.0 | 4.3 |
| eval10 | 43 | **71.0** | 20.0 | 14.0 | 15.0 | 15.0 | 1.0 | 6.0 |
| eval11 | 51 | **67.9** | 16.0† | 15.0 | 14.6 | 15.0 | 3.0 | 4.3 |
| eval12 | 55 | **69.0** | 16.0‡ | 15.0 | 14.9 | 15.0 | 3.0 | 5.1 |
| eval13 | 59 | **72.9** | 20.0 | 14.0 | 15.0 | 15.0 | 2.0 | 6.9 |
| eval14 | 63 | **73.6** | 20.0 | 15.0 | 15.0 | 15.0 | 3.0 | 5.6 |
| eval15 | 67 | **74.4** | 20.0 | 15.0 | 15.0 | 15.0 | 2.5 | 6.9 |
| eval16 | 71 | **70.8** | 20.0 | 15.0 | 15.0 | 15.0 | 1.5 | 4.3 |
| eval17 | 75 | **74.5** | 20.0 | 15.0 | 15.0 | 15.0 | 3.5 | 6.0 |
| eval18 | 81 | **75.3** | 20.0 | 15.0 | 15.0 | 15.0 | 3.0 | 7.3 |
| eval19 | 88 | **75.4** | 20.0 | 15.0 | 15.0 | 15.0 | 3.5 | 6.9 |
| eval20 | 97 | **74.7** | 18.8 | 15.0 | 15.0 | 15.0 | 4.0 | 6.9 |

\* eval8: an outside ffmpeg job at 900% CPU during the bot run. † eval11: hitch bursts that a re-run reproduced (pass 53). ‡ eval12: 27 hitches in five bursts, with an outside Chromium at about 1000% CPU and no memory stalls in vmstat.

## Where the campaign ended

The campaign stopped on 2026-12-11 at the user's request, partway through block T and before eval21. It had aimed for 80, and later for 73. The best score is **eval19, 75.4** (after pass 88); the latest is **eval20, 74.7** (after pass 97).

- **On main after eval20:** passes 98 (rock grain), 100 (inside the rock) and 103 (a calm HUD and short reports). No eval has scored them. A final integration build and smoke tour checked them (see below).
- **Stopped unmerged:** passes 99, 101, 102, 104 and 105. Each branch keeps its work, with a final work-in-progress commit:

| Pass | Branch |
|---|---|
| 99 A clear view | `t3/camera-occlusion-event-framing` |
| 101 Effects with a shape language | `t3/toon-effects-shape-language` |
| 102 The Grumble's finish and shrink | `t3/grumble-shrink-finish` |
| 104 Stakes and the first shift | `t3/stakes-first-shift` |
| 105 Events and places | `t3/bot-adapts-events-sites` |

**Final check of main (43a4152):** the Linux build succeeded with 0 errors (1144 MB). The smoke tour took all 32 shots in 119.5 s, with no exceptions and no errors in the player log. The title, mining, report, hub, tunnel cutaway and ending frames look right.

## What the baseline said

- **Visual critic, 3.6/10:** the asteroid is one flat lavender hue with no material identity or depth. The lighting is a pastel haze. Effects barely register, and the camera looks down at a wall of triangles. The Grumble's 3D face doesn't match its portrait. The HUD is cluttered, and the landscape has no landmarks.
- **Fun critic, 4.1/10:**
  - progress you can't see (0.03% after 5 days) and a wall before the first big tool;
  - 60-second shallow shifts, and digging that doesn't read on screen;
  - rewards that are all small change, and random events that never fired in normal play;
  - chores instead of choices in the morning.
- **Bot:**
  - 31 text problems, mostly world markers drawn over HUD panels;
  - 371 garbage collections per 10 minutes.

## What eval1 said (after pass 4)

The automated half moved (performance 15.8 → 17.8: 371 → 1.9 GCs per 10 min, one hitch left), but both critics stayed near 4/10. Their frames were taken mostly before the feel work landed, and they agree on what is still missing:

- **Rendering artifacts read as "broken":** stipple fades on props, strata rings that draw concentric discs on the surface, a facet-edge highlight that looks like wireframe, and shadow that floods everything one purple. These are shader problems and are fixed first in pass 5b.
- **Events without effects** (being fixed in pass 7), a **sparse hub** (pass 12), and a **Grumble that doesn't match its portrait** (pass 9).
- **The loop doesn't pay off early:** the first tool is out of reach for 5 days, shifts are 60 s on the surface, and the % goal looks futile. Passes 6 and 8 answer this with a cheaper hammer, longer air, richer shallow ore, milestones and jackpots.

## What eval2 said (after pass 8)

Both critics moved up for the first time: visuals 3.5 → 4.4 (lighting 5, characters 5, UI 5) and fun 4.3 → 5.4 (clarity, rewards, variety and onboarding at 6). The bot is clean: 3.7 ms average frame, 0 errors, 0 stuck, 1 GC. Every progression window still passes. What's still short:

- **The pouch, not the air, ends every shift** (29–39 s on days 3–5, with air to spare), so there's no air or bungee tension and no reason to tunnel. **Answer:** a pouch you can bank at the Teacup, so a shift becomes several trips and the air decides when it ends (pass 10).
- **The goal never visibly moves** (0.07% after 5 days), and there's a dead stretch between the hammer and the drill. **Answer:** a visible "+X% today" with a breakdown of where it came from, an earlier first cannon or buddy, and a cheaper mid-tier step (passes 10 and 16).
- **Effects still read as thin:** a blurry popper blast, a white-out sun sneeze, a one-line pebble shower and a modal ending. **Answer:** chunky debris, a real sun flare, pebble trails and a staged final shatter (passes 11, 15 and 17).
- **Terrain is monotonous facets** with ore as tinted slabs. **Answer:** scattered crystal clusters, boulders and landmarks (pass 11).
- **The HUD is crowded** (3 overlaps left, and too many banners at once). **Answer:** a single banner queue, controls that hide after the tutorial, and a Groove explainer (pass 15).
- **The camera is high** and fades big sheets of rock. **Answer:** a lower boom and a tighter fade circle (pass 13).
- **Camera-in-rock 0.99%** (limit 0.5%), and one 57 ms hub hitch from the first SFX load.
- The hub critique used a build from before the pass 12 decor and the in-game portraits landed.

## What eval3 said (after pass 16)

The automated half is nearly closed: stability went to 15/15 (camera in rock 0.99% → 0%, no text problems, no errors) and every progression window still passes. But the total slipped a point, because a burst of five 194–263 ms frames on day 4 cost the hitch check, and because neither critic moved: visuals 4.4 → 4.3, fun 5.4 → 5.0. (A first eval3 run crashed at boot: a low-pass filter added before its AudioSource. Pass 14's muffling had never worked in a player. It was fixed and rerun.) What they agree on:

- **Events still happen off screen.** In the frames, the pebble shower has no pebbles, the sneeze is only a tint because the sun is behind the camera, and the satellite lands 31 m away out of shot. The fix isn't more particles but **framing**: a camera beat for every event, a heat-wash that reads whichever way you face, and a smoke plume and beacon you can see from anywhere (pass 18).
- **The finale is a confetti puff far away**, not an asteroid breaking. It should break the real asteroid apart, close up (pass 20).
- **Too many voices at once:** a red pad error, the event card, a curio hint, the board prompt and the controls list share the centre of the screen. The pad soaks up 27 swings, and there's still a purse overlap, grey scrollbars and an edge-clipped marker (pass 19).
- **Progress you can't see, and no tension:** 0.13% after 5 days, a hub Grumble that never changes, and every sim profile wins 13–31 days early with millions left over (passes 20 and 21).
- **Too many invisible stat bumps:** 11 upgrade lines open at once after the hammer, so 2 of 4 mornings fail the 1–8 choices check (pass 21).
- **Materials:** ore still reads as flat translucent slabs, and the Grumble's skin and face look unfinished (later passes).

## What eval4 said (after pass 21)

Both critics moved up a little: visuals 4.3 → 4.5 (vfx and world +1) and fun 5.0 → 5.3 (variety and retention +1). Progression, stability and the text audit are all full marks, and the sim now finishes a novice on day 85 and Tough on day 86. The total rose 1.5 points, held back by two automated misses:

- **Hitch bursts:** three clusters of 5–15 frames at 150–320 ms (35 hitches, 0 of 4 points). Nothing else heavy was running, but the machine is shared, and a 54 ms `PipVisual.LateUpdate` inside one burst points at the whole process stalling rather than at one script. These need proper evidence first: the bot will split each slow frame into script time and render time, and the game will warm up its shaders at boot.
- **Day 1 took 10.9 s to the first swing**, because the nearest ore was far from the door.

What the critics agree on:

- **The camera looks down at the ground.** There's no horizon, Pip is small and seen from behind, and the camera clips into the Teacup.
- **Ore looks like a rendering bug:** cyan checkerboards and orange slabs on the slopes, instead of crystals you'd want to touch.
- **Digging and blasts still don't read.** There's no dark crater, no crack, no visible scan pulse, and the popper blast is a blurry smudge.
- **The hub and HUD are still crowded.** Tips don't retire, the controls list stays up, and the station menus are walls of text with no icons.
- **The goal still doesn't move.** It's 0.08% after 5 days, the first crack isn't visible from the hub, and a $2,000 drill wall sits behind the $240 hammer.
- **Glitches:** a long spike across the sky in the sneeze shots, paper-thin shatter pieces, and a pad on a pillar.

## What eval5 said (after pass 25)

The biggest jump yet, +6.5. Every automated check passes except one: two garbage collections in 7 minutes (1.4 of 2).

- **No hitches at all.** The slowest frame was 20 ms, p99 6.8 ms. Eval4 had 35 hitches up to 324 ms.
- **First swing at 3.0 s**, down from 10.9 s.
- **Reward gaps:** the 90th percentile is 3.0 s.

The fun critic went up 5.3 → 5.7, with core feel, rewards, progression and retention each +1. The visual critic held at 4.4: vfx dropped a point and everything else stayed the same.

What the critics agree on:

- **A new glitch, "terrain tears".** Over open ground, a hill behind Pip made the camera park inside the hill and cut a window through it. The asteroid has no faces on the inside, so the frame showed floating sheets of ground with space underneath. This came from the lower camera in pass 22, and it hid most of the block's visual work.
- **The effects still don't register in stills.** The scan band and the blast shockwave hug the ground, so a wall in front of the camera hides them, and the dig flash lasts 70 ms.
- **Flat materials and haze:** one hue of triangles per zone, a repeated dimple pattern, a green-cyan band bleeding through the fog, and Pip turning ghostly in it.
- **The HUD still talks over itself.** Two banners at once, 15+ ore labels after a scan, "BANKED! The pouch is empty" staying up while you refill, and the pad error firing again and again.
- **The goal is only in the hub.** The shift HUD still headlines a 3-decimal percentage.
- **Shifts have no tension.** Players dig close to the pad and never black out. The deadline has no teeth either: every sim profile wins by day 81, and the novice by day 67.

## What eval6 said (after pass 29)

+0.9. The automated half is now 64 of 65: performance is full marks for the first time (no garbage collections at all, after saves stopped making 12 MB of garbage a day), and the first swing is back to 3.1 s. The one point lost is a single overlap: the "POUCH FULL!" callout over the reticle's ore label.

The critics moved a little: visuals 4.4 → 4.6 (vfx 3 → 4, overall 4 → 5) and fun 5.7 → 6.0 (clarity and onboarding 6 → 7). Neither critic reported terrain tears. What they agree on:

- **Pip gets lost.** The camera ends up inside crystal clusters and under the landing pad, and Pip fades to a purple ghost when the lens is close. White debris chips fill the foreground "like paper scraps".
- **The centre of the HUD still collides.** During an event, the event card, the Groove tag, the ore price, a callout and the crosshair stack up. Scan labels float in empty sky over ore hidden behind hills. "A curio is nearby!" shows in a large share of frames, and "Your air is running low!" fires at 84.
- **Small UI bugs:** the shift report's last row is cut off behind the purse, the minimap is an oval, Clover's portrait shows as a dot, and the title asteroid overlaps the logo.
- **Events and blasts are washes, not objects.** The sun sneeze is a full-screen tint, the sun a flat disc, the pebble shower thin lines, the satellite never visibly lands, and a popper is "a handful of chunks with no flash".
- **The asteroid never visibly shrinks.** The hub Grumble only gains a thin crack line, the cracks look like a striped ribbon, and the % on the HUD is microscopic.
- **No stakes and a stall.** Everything worth digging is at the surface, so shifts have no risk (0 blackouts). After the drill on day 4 the next tool costs $26,000, and the Buddy Hutch and Garden Deck stay closed for the first hour.

## What eval7 said (after pass 33)

−2.0. The automated half held at 63.2 of 65, losing two small amounts:
- **Camera inside rock: 1.0%** against a 0.5% limit.
- **Morning choices:** 2 of 4 mornings offered 9 things to buy, against a limit of 8.

The visual critic moved up a little (4.6 → 4.8: UI 5 → 6). The fun critic fell from 6.0 to 5.4: progression 5 → 4, and core feel, clarity and onboarding each down 1. What they said:

- **Pip still gets lost,** behind ridges, the Teacup and crystal clusters.
- **Flat cream slabs fill the frame.** These turned out to be the ore gems Pip tosses into the Teacup when banking, sailing past the lens.
- **Digging is the same with every tool.** The $1,600 drill looks exactly like the hammer.
- **Ore pickups show up at the screen edge,** away from the dig.
- **From space the asteroid looks like smeary camouflage**: the title, the hub window and the face close-up.
- **Events are still washes,** not objects in the world.
- **Nothing pulls you downward.** The bot stayed 0–4 m deep, and deep ore pays the same as surface ore.
- **No stakes.** Every sim profile wins comfortably.
- **Clover's subtitles run past their box** at 1920×1080, and the bot's text audit misses it.
- **Characters look unfinished.** Pip's helmet reads as an opaque beige ball, and the Grumble has no readable mouth.

Then the brief changed: "Do 10 more rounds of performance and quality optimizing. Check all the models for correctness. Play the game for pacing and fix anything that feels off." Passes 34–43 are those 10 rounds, with an evaluation after 37, 41 and 43.

## What eval8 said (after pass 37)

−5.1. Two causes: the visual critic and performance.

**Performance (\*).** The play bot measured 53 hitches of up to 449 ms, and 6.3 ms average frames against eval7's 4.0 ms. During the run another job on the machine was encoding video with ffmpeg at about 900% CPU. The hitches show it: even trivial scripts took 30–126 ms in a single frame (`SunBillboard.LateUpdate 126`). Re-running the bot on the same build once the machine was quiet gave 4.2 ms average, 7.9 ms p99, 0 hitches, max 23 ms and no UI issues (`evals/eval8/telemetry_quiet_rerun.json`). The score above stays as measured, but performance did not regress: on a quiet machine it is 20/20, and the total would be about 69.4.

**Visual critic: 4.8 → 4.25** (vfx 3, materials, composition, world and overall 4):
- **Camera.** Lens inside a hill (Pip not visible), tunnels that are "flat purple murk", a ghosted Teacup with hazard stripes filling half the frame, and stars showing through the walls of the tunnel cut-away.
- **Effects are still washes.** No visible blast on a popper, a sun sneeze that is only a colour grade, pebble warnings as a red blob, and low air as a hard pink rectangle.
- **The Grumble.** A muddy face with an invisible mouth, cropped by the hub's top bar and covered by the NEW CRACK banner.
- **A buried hub.** Panels cover half the diorama.
- **Pale ores** that are hard to tell apart.
- **Endings that shatter into cubes.**

**Fun critic: 5.4 → 5.4** (progression 4):
- **The asteroid never visibly shrinks.** The hub looked identical from day 1 to day 5, and the HUD showed "0.150% DUG".
- **Purchases rarely change play.** After the hammer, the $1,600 drill was still out of reach on day 5.
- **Clover's request was missed on days 2–4.** It was all or nothing, and the bot ignored it.
- **Dead stretches** at the end of a shift.
- **A satellite pickup label** ran past its box.
- **Day 1** gives a newcomer a lot at once.

## What eval9 said (after pass 41)

+4.8. The automated half is 64.2 of 65.
- **Performance 20/20:** 3.9 ms average and 0 hitches, with nothing else loading the machine (outside CPU load is now logged during the run).
- **Camera inside rock: 0%** (it was 1.1%). The new guard's counters show where the cases came from: all 1,071 frames were scripted shots (event beats and landings), and the guard cleared every one.
- **One overlap:** the HOME marker sat on the Groove tag.

**Visual critic: 4.25 → 4.5** (vfx 3 → 4, world 4 → 5). Remaining:
- **The finale's glowing core** reads as flat orange planes.
- **Screen-door dither** on crystals near the lens and around Pip.
- **A Teacup that vanishes** and leaves the pad's grid filling the frame.
- **Low air floods the screen pink.**
- **A pebble passing the lens** is a giant flat polygon with a yellow smear.
- **Labels collide,** and the pouch lists ores with a count of 0.

**Fun critic: 5.4 → 5.4** (progression 4 → 5, variety 6 → 5). Remaining:
- **The Grumble still looks the same from the hub.**
- **Play stays near the surface.**
- **Haul pop-ups pad the reward count.**
- **There is a cliff after the drill** (the laser costs $15,000).
- **Nothing is at stake:** being caught in an event "has no visible cost".
- **Numbers contradict each other:** the hub's "+416 m³ yesterday" against the report's "Rock dug by Pip 161 m³", and 110 units brought home against 55 banked.

## What eval20 said (after pass 97)

−0.7. Block S (89–97, nine parallel passes) moved the visual critic from 4.9 to 5.0 and left the fun critic at 6.3; one 221 ms stall on the very first hub frame cost 1.2 automated points. The target is still 80.

**The automated half, 63.8 of 65:** 4.96 ms average frame (eval19 4.32: the nine passes together cost about 0.6 ms), 8.4 ms p99, one hitch (the first hub frame, 214 ms of main-thread work), 0 garbage collections, 0 errors. The bot finished all five requests, one of each kind (geode, curio, satellite race, a 16.5 m curio dive, riding out the shower), with no blackouts; it now takes the dive when it didn't do a curio job the day before. The sim: balanced 72, casual 80, novice 80, greedy 71, coached 76, Tough 85.

**Visual critic: 4.9 → 5.0** (lighting 5, materials 4, characters 6, effects 5 (up from 4), ui 6, composition 4, world 5).
- **Rock still has no material read:** smooth pastel lumps with blurry blotches, and dug walls are flat brown planes with soft smudges. Pass 91 removed the facets eval19 disliked; the critic now wants grain, strata and crisp cel bands.
- **The camera is still buried:** inside rock in d3_s053, the pad's black-and-yellow plinth filling a third of d5_s077, the Teacup cut by the near plane, near cliffs covering a side.
- **Events off screen:** the sneeze's sun behind the top panel, the satellite peeking under the HUD and not in frame once landed, "GEODE JACKPOT!" with no geode in view.
- **Underground and cutaway views** read as abstract slabs in purple noise; a stray grid mesh in d4_s067.
- **Effects lack a shape language:** cotton-ball spheres for dust and smoke, a green capsule for the cannon shot.
- **The Grumble's finish:** smeary face, blocky eyelids, a flat purple mouth, stepped noisy shard interiors in the finale.
- **Hub and reports:** panels cut lists mid-row, reports are spreadsheets over a blurred void, Mossby hidden behind the scales, a plain Turnip exterior.

**Fun critic: 6.3 → 6.3** (clarity 7, up from 6; core feel 6, rewards 6, down from 7; progression 6, variety 6, onboarding 7, retention 6).
- **The Grumble doesn't visibly shrink:** 0.32% gone after five days; the new "% gone" readout works against the cracks. Drop it and make each crack take a big visible piece.
- **No stakes:** every profile wins (casual and novice on day 80), 0 bonks, no sun air lost, events solved by standing in a hole.
- **Day 1 is the weakest shift:** 70 s at 11/120 on plain rock, "Starjam: too hard!", a 36 s reward gap.
- **Underground reads poorly** in a fifth of play (cutPct 20%), and close pulls hide the dig face.
- **The pouch, not air, ends almost every shift.**
- **Thin variety:** three event types, all seen by day 4; the satellite never seen falling; every shift starts at the same pad.
- **Numbers pile up:** four progress metrics in the hub bar, a 12-line report, money inflating to millions.
- **The morning choice goes flat** while money piles up; cheap achievements pad the rewards.

## What eval19 said (after pass 88)

+0.1. **The target is now 80** (the user, 2026-12-11), not a perfect score; blocks continue until an eval reaches it.

**How the run was measured.** The first run (`builds/eval/eval19a`) shared the GPU with another project's game and a screen-capture tool, which started a minute after the quiet check: 6.68 ms average, 47 hitches, 15.6/20 for performance. The eval now runs under a watchdog that waits for a quiet machine and retries if a foreign game, screen capture or video encoder appears; its first retry (`eval19_try1`) was flagged and had 8 hitches, and the second was clean. Before the eval, the economy sim was made deterministic: the editor ran the first profile's voxel jobs in managed code until Burst finished compiling, so classic_balanced came out on day 69 or 75 on one seed (b37b291).

**The automated half held at 65 of 65:** 4.32 ms average frame (eval18 4.06; about 0.25 ms is this block's shaders and effects), 7.8 ms p99, 0 hitches, 0 garbage collections. The bot finished 5 of 5 requests (curio, satellite, depth and ore among them), dug to 10.6 m, and the longest gap between rewards fell from 45 s to 17 s.

**Visual critic: 4.8 → 4.9** (lighting 5, materials 4, characters 6 (up from 5), effects 4, ui 6, composition 4, world 5).
- **Rock and ore look unfinished:** big blotchy colour zones that ignore the form, visible facets, near-camera rock washing into a milky haze, ore veins as flat painted slabs.
- **The underground is a flat purple void,** and hard straight shading seams cut across rock (shadow cascades).
- **Camera and HUD:** a circular cutaway behind a blurred foreground (d5_s083), some top-down frames, and HUD panels over Pip and the lander. The HUD takes a third of the screen.
- **Effects lack weight:** a glow and a few shards per hit, pebble rings with no pebbles, no satellite wreck, a clip-art sun whose rays are cut off along a line in the sneeze.
- **The Grumble's brows and mouth still read as flat black paper cut-outs;** the ending shatter is orange lumps.
- **The hub's props are placeholders** (ellipse paintings, flat lamps, silhouette curios) and the room never changes.
- **Aliasing:** jagged edges on Pip's outline and blocky sign lettering.

**Fun critic: 6.4 → 6.3** (clarity 6, core_feel 6, rewards 7, progression 6, variety 6, onboarding 7, retention 6).
- **Ordinary digging doesn't read as breaking rock;** only the popper and crystal bursts are punchy.
- **No stakes:** every profile wins with 13+ days to spare, the bungee home is 0–4 s away, nobody blacks out.
- **The Grumble doesn't visibly shrink:** 0.41% gone after five days, and the report has to draw the craters big.
- **Mornings are shopping sprees:** nothing left to afford on 4 of 5 mornings, and the $4,000 Buzzy Saw is only 1.3× the drill.
- **An overloaded HUD with unexplained multipliers** (Groove, Deep ×1.25).
- **Numbers contradict each other:** "A chunk breaks off at dawn!" over "No chunks knocked off", 5 cracks beside 4 chunks, two prices for one ore.
- **Events underdeliver visually,** and the satellite came on days 3 and 5.
- **Play stays shallow** (1–11 m) in one palette, while curios 12–24 m down are advertised.

## What eval18 said (after pass 81)

+0.8, a new best. This is a re-run. The first run, kept as `builds/eval/eval18a`, scored 60.9 because pass 80's depth ramp in the play bot steered by a fixed world heading. As Pip walked round the rock, that heading tipped toward "up", so the bot walked 84 m away, blacked out, and logged 8,696 lines. That run also had 13 hitches, a garbage collection and a 1.5 s stall on day 3. Commit 096e84d anchors the ramp where it starts, adds give-up rules and throttles the log; the stall didn't come back.

**The automated half held at 65 of 65:**
- **Performance:** 0 hitches, 4.06 ms average frame, 7.4 ms at the 99th percentile, 0 garbage collections.
- **Stability:** 0 errors, the camera never inside rock, no overlapping text.
- **Feel:** a median 0.8 s between rewards; Pebble Shower, Satellite and Sun Sneeze all in the run.

**Visual critic: 5 → 4.8** (lighting 5, materials 4, characters 5, effects 4, ui 6, composition 4 (down from 5), world 5).
- **The dig camera is high, close and top-down into walls:** big triangles, purple murk, no horizon, Pip a white blob (d1_s013–d1_s025, d2_s032, d4_s058).
- **Clipping:** the cutaway shows flat blue planes and a camouflage smear (d3_s050, d3_s051); the pad pole and lander cut across the lens (12b, 13, 14, d2_s037).
- **One rock, two styles:** watercolour tint stains on the terrain, a noisy dough texture on the Grumble from orbit.
- **Debris is near-black and unlit; ore crystals are flat and blown out,** with no facets or glints.
- **Effects lack punch:** a soft popper blob, thin sparks, no geode burst, a pebble shower you can't see in play, a blurry sun, a small shatter.
- **The Grumble's face looks pasted on;** its portrait is muddy next to Clover's.
- **HUD:** 10+ panels and labels clustered round Pip, the dialogue box against the request card, see-through hub panels, a faint curio toast, the Back button over the modal's edge (01c_new_game), oversized empty panels.
- **Thin sense of place:** the same hills everywhere, uniform purple underground, a bare hub, an unlit curio cabinet.

**Fun critic: 6 → 6.4** (clarity 7, core_feel 6, rewards 7, progression 6, variety 6, onboarding 7, retention 6).
- **Digging looks soft and samey:** each hit is a tiny spark and two dark chips; only the popper and ore bursts feel punchy.
- **The Grumble doesn't visibly shrink:** d1_hub and d5_hub differ only in cracks.
- **Upgrades don't change play:** the hammer digs like the pick, the Pea Shooter never appears, and the sim has an 8-day tool drought (Twirly Drill day 3, Sunbeam Laser day 11).
- **The deadline has no teeth:** every profile wins 16–38 days early, and Tough (63) beats casual (70) and novice (74).
- **Too much HUD and too many micro-rewards:** 0.8 s between rewards drowns the real highlights; the minimap is an unlabeled cloud.
- **The depth request is confusing:** "Depth 0 m" inside a deep tunnel; day 2 failed at 2 m of 6.
- **Requests repeat** (geode, depth, geode, depth, geode), and shifts end on a full pouch, not on air or drama.
- **Events are a corner card:** standing exposed in a shower costs nothing, and the satellite isn't worth racing for.

## What eval17 said (after pass 75)

+3.7, a new best (eval15 had 74.4). **The automated half held at 65 of 65:**
- **Performance:** 0 hitches, 4.01 ms average frame, 8.1 ms at the 99th percentile, 0 garbage collections.
- **Stability:** 0 errors, the camera never inside rock, no overlapping text.
- **Feel:** a median 0.8 s between rewards, and something worth buying on 4 of 4 mornings.

Both critics scored higher.

**Visual critic: 4.25 → 5** (lighting 5, materials 4, characters 5, effects 4, ui 6, composition 5, world 5).
- **The terrain is washed out:** haze, bloom and flat ambient light, no occlusion in pits, and caves as flat purple as the surface.
- **The rock is flat facets with blurry tint splotches.** The planet's texture is blocky.
- **Debris renders as dark dithered blocks** (07_popper, 07a, d2_s028).
- **Effects are soft blobs:** the popper blast, a sun that reads as a fuzzy sprite, a shatter with no flash.
- **Scripted cameras still fail:** in rock (08_look_back), Pip hidden (07a, 13, 14, 15c, 16), a ghostly lander (04_on_pad).
- **The HUD is crowded,** marker text is tiny (SPROUT-1 yellow on yellow), and the minimap has no terrain.
- **The hub is sparse.** Buddy Hutch, Logbook and Garden Deck frame a plant, a telescope and a console instead of their own props.

**Fun critic: 5.4 → 6** (clarity 7, core_feel 6, rewards 6, progression 5, variety 6, onboarding 7, retention 5).
- **The fantasy of digging deep never happens:** Pip stays 0–5 m down by the pad, and the pouch fills in 15 s.
- **The Grumble doesn't visibly shrink,** and every sim profile wins with weeks to spare: the clock has no teeth.
- **Mornings offer about one small stat bump.**
- **Dead stretches on worthless rock:** the longest gap between rewards is 21.6 s, and day 3 earned $44.
- **Events rarely threaten:** the bot is sheltered in almost every event frame.
- **Numbers disagree:** 230 m³ in the shift report against "+1,906 m³ yesterday" the next morning.
- **The shift report is a spreadsheet,** with the Grumble hidden behind it.

Passes 76–81 already cover most of this. They ran in parallel, one child thread per pass, and got eval17's points while they worked.

## What eval16 said (after pass 71)

−3.6. **The automated half held at 65 of 65:**
- **Performance:** 0 hitches, 3.96 ms average frame, 7.9 ms at the 99th percentile.
- **Pacing:** the longest gap between rewards fell from 45.7 s to 26.3 s.
- **Progression:** every sim window passes on the new upgrade tiers (sim71).

Both critics scored lower. Some of that is the usual swing on similar frames, but the frames also showed real faults, and several of them are bugs.

**Visual critic: 4.6 → 4.25** (lighting 4, materials 3, characters 5, vfx 4, ui 6, composition 4, world 4, overall 4).
- **Pebblite is "paper-white cutouts"** that also wash out the AIR readout.
- **Lumps cut loose by digging float in the sky** as white islands (d5_s077–s080).
- **The sky has a visible pinch** where the stars converge (07_popper, 13, 14, d3_s049).
- **The sun is still "a flat beige paper-plate disc".**
- **Event cameras still aim at empty sky** with Pip under the AIR bar.
- **Wrong or doubled HUD text:** "POUCH FULL" twice, and ore tags overlapping.
- **Placeholder-grade VFX**, bare hub props and a floating eye in the ending.

**Fun critic: 6.3 → 5.4** (clarity 6, core_feel 5, rewards 6, progression 5, variety 5, onboarding 6, retention 5).
- **The Grumble never visibly loses:** d1_hub to d5_hub show the same rock.
- **Digging reads as glowing smudges and paper chips.**
- **"POUCH FULL!" shows beside a 0/40 pouch** (d1_s020, d2_s030).
- **On day 4 the bot stood 28 s against a wall** by the Teacup with a full pouch, and telemetry said stuck=0.
- **The same few metres every day,** and only two event types.
- **Upgrades are bought but not felt.** There's a long gap between the drill ($1,000) and the laser ($15,000).
- **Frostcandy, the "NEW ORE!", pays $2,** less than Pebblite.

What the frames showed, and what pass 75 does about it:
- **The sun.** A misused `Mathf.SmoothStep` (Unity's interpolates between its first two arguments; it isn't GLSL's smoothstep) had held the sun's whole halo mesh at about 85% alpha since it was made. The flat beige disc was that halo; the real disc was a dot in its middle.
- **The sky pinch.** The pole of the panorama.
- **The floating islands.** Nothing removed rock that digging had cut loose.

## What eval15 said (after pass 67)

+0.8, a new best. **The automated half is perfect again: 65 of 65.**
- **Performance:** 0 hitches, 3.76 ms average frame, 7.2 ms at the 99th percentile.
- **Stability:**
  - 0 UI issues;
  - camera in rock 0%;
  - no errors, never stuck.
- **Progression:** every sim window passes. The economy is unchanged since eval13, so the sim was carried over from eval14.

**Visual critic: 4.75 → 4.6** (lighting 5, materials 4, characters 5, vfx 4, ui 5, composition 4, world 5, overall 5). The critic named four frames that "hint at something lovely" (d4_s075, 15c_satellite_warning, d3_s054, d4_s070). Remaining:
- **The Grumble is still "smeared sponge".** The mouth is almost invisible, an eye floats free in 20b, and the dialogue portrait is a muddy thumbnail.
- **Terrain is flat pastel facets** washed out by bloom and haze. Stripe and stain artifacts show in d2_s029, d3_s052, d5_s086 and d2_s034.
- **VFX payoffs are weak:**
  - the blast reads as a 2D ring, and debris shows a screen-door dither;
  - meteors read as rising beams;
  - the sun is a flat disc with no corona;
  - the satellite landing is just a label;
  - the geode jackpot has no fanfare.
- **Event cameras still miss Pip** (13, 14, 12b). Walls pin the camera, the Teacup fills the frame, and hub tab cameras frame a plant pot.
- **Pebblite looks like white paper scraps,** and the crystals are matte.
- **Wrong or doubled labels:**
  - "Rustroot" on Pebblite;
  - "POUCH FULL" shown twice at once;
  - "1 units" on the summary;
  - an unreadable minimap.
- **A sparse hub,** curios shown as dark silhouettes, and empty panels.

**Fun critic: 5.9 → 6.3** (clarity 7, core_feel 6, rewards 7, progression 5, variety 6, onboarding 7, retention 6). Remaining:
- **The shrinking can't be seen:** 0.221% gone after day 5, and the Logbook says 0.000%.
- **The deadline has no teeth:** all six sim profiles win, novice on day 80.
- **Digging looks soft,** and the target label sits away from the swing.
- **Upgrade drips** of +2–4%. Pass 70 already answers this.
- **A dead tail at the end of shifts:** an empty pouch, low air and a 45.7 s reward gap. It wants a bungee prompt or a bonus for unused air.
- **Every shift is in the same patch** near the pad.
- **Label noise:** GROOVE is never explained, and a target tag floats over empty sky during beats.
- **The curio cabinet doesn't light found curios,** and the day-1 Garden Deck has no cannon preview.

## What eval14 said (after pass 63)

+0.7, a new best. **The automated half is perfect: 65 of 65.**
- **Performance:** 0 hitches, max frame 27 ms, average 3.8 ms.
- **Stability:**
  - 0 UI issues;
  - camera in rock 0%;
  - no errors, never stuck.
- **Feel:** first hit 0.006 s after landing.
- **Progression:** every sim window passes (the economy hasn't changed since eval13).

A first run of this eval was thrown away. Pass 60's first squeezed-text audit measured wrapped height, and it flagged 23 labels that looked fine. The audit now tests the widest word, and the re-run had 0 issues.

**Visual critic: 4.5 → 4.75** (lighting 5, materials 4, characters 5, vfx 4, ui 6, composition 4, world 5, overall 5). Remaining:
- **The Grumble from orbit** is a smeared noise blob with blue blotches and decal-like features.
- **The terrain reads as untextured facets** with camouflage-like colour zones and heavy haze.
- **Digging, the popper blast and the scan barely show.**
- **Murky frames where the camera meets rock** (d2_s030, d4_s054).
- **Pebblite looks like dirt:** "Pebblite · $4" over plain ground. Ore crystals clip through Pip.
- **Events are hidden:**
  - no pebbles in the pebble-shower frame;
  - the sneezing sun sits behind the crack panel;
  - "Something's falling!" shows while the camera faces the ground.
- **The hub HUD covers half the screen,** and the hub set is sparse.

**Fun critic: 6.3 → 5.9** (clarity 7, core_feel 5, rewards 6, progression 5, variety 6, onboarding 7, retention 5). Remaining:
- **The Grumble's shrinking can't be seen in the first hour.** Wants a landmark chunk knocked off with each crack.
- **Digging isn't punchy.**
- **The camera hides the action.**
- **A full pouch wastes time:** 39/40 while Pip digs Fluffstone.
- **Tiny payouts and a $5,000 wall right after the drill,** then runaway late-game money.
- **+2–4% micro-upgrades.**
- **Events with no stakes,** and a "Danger money +0 ore" line in the report.
- **Crowded screens, and the depth game never shows up.**

## What eval13 said (after pass 59)

+3.9, the best total so far (eval6 was 72.5). The automated half is 64 of 65:
- **Performance 20/20:**
  - 0 hitches (eval12: 27), max frame 22.5 ms, average 3.8 ms, p99 6.8 ms;
  - the GPU peaked at 57% busy;
  - the landing probes never fired.
- **Feel 15/15:** first hit 0.5 s after landing (eval12: 4.5 s); the bot now digs the seam at the door.
- **Stability 14/15:** one UI issue. The Sprout-1 marker hung off the bottom edge: it reserves 46 px but stands about 60 px tall. This is the stricter audit from pass 57 doing its job, and it is fixed for the next build.
- **Every sim window passes:** balanced 56, casual 79, novice 80, greedy 54, coached 57, Tough 67.

**Visual critic: 4.8 → 4.5** (lighting 5, materials 4, characters 5, vfx 4, ui 5, composition 4, world 5, overall 4). Remaining:
- **A regression from pass 56:** the Workbench tabs drew on top of each other in every Workbench frame. A UI Toolkit button with a child element (the new tab dot) stops sizing to its text. Fixed for the next build: the dot now sits in a wrapper beside the button. The audit now flags wrapping text that spills out of its box.
- **Underground frames are still purple soup,** with "stacked translucent ring smears", no AO and no light source.
- **The camera still loses Pip:**
  - terrain hides Pip (d3_s041, d4_s056);
  - a flagpole spears the frame (d1_s016);
  - close-ups crop Pip under the air bar.
- **The Grumble doesn't read as a character:** small, inconsistent features on a noisy blob.
- **Flat materials, weak effects, a cluttered HUD and a sparse hub.** Station close-ups frame the wrong props (the Buddy Hutch shows a plant pot).

**Fun critic: 5.7 → 6.3** (clarity 7, core_feel 6, rewards 7, progression 5, variety 7, onboarding 6, retention 6). Remaining:
- **The asteroid never visibly shrinks,** and the gaps between cracks grow: 45, 157, 214, 355, 664, then 996 m³.
- **Unreadable tunnels.**
- **Soft digging** with no crunch.
- **No stakes:** every sim profile wins, the bungee home takes 0–1 s, and no shift ever blacks out.
- **Upgrade steps too small to feel** (+2–4%).
- **Day 1 piles text on the player at once.**
- **A full pouch left idle for 20 s.**
- **"A curio is nearby!" with no sparkle in sight.**

## What eval12 said (after pass 55)

+1.1. The automated half is 60.9 of 65:
- **Stability 15/15:** camera inside rock 0.00%, no errors, no UI issues.
- **Every sim window still passes:** balanced 56, casual 77, novice 82, coached 63, greedy 59, Tough 63.
- **Performance 16/20 (‡):** 27 hitches, down from 40 and 63. They come in five bursts:
  - day 1 at 58 s, the first bank-full (up to 701 ms);
  - day 3 at 42 s (813 ms);
  - one landing frame where `ShiftController.Update` took 203 ms;
  - 15 frames of 40–138 ms as the sun sneeze ends;
  - two frames at a bank.
  The vmstat log shows no compaction or swap stalls. An outside headless Chromium was using about 1000% CPU on the same machine, so most of the "sync" time is likely contention. The landing frame and the sneeze tail are ours, though.
- **Feel 14.9:** first hit at 4.5 s after landing (target 4 s).
- **The bot now buys like a player:** the Pea Shooter on day 4 and the Twirly Drill on day 5.

**Visual critic: 4.75 → 4.8** (lighting 5, materials 4, characters 5, vfx 4, ui 6, composition 4, world 5). The molten shards and the clearer cracks landed. Remaining:
- **Fading terrain** gives double exposures and ghost rings in dig shots. The sun disc shows through faded rock (d2_s032/s033), and Pip dithers when faded.
- **A top-down dig camera** that looks at the helmet, not the dig face.
- **The Grumble** as a melted clay ball with sticker eyes, no mouth or nose.
- **Flat materials and smeary ore:** the maroon slab in d4_s060, blue smears.
- **Thin effects:** dithered debris, oversized popper cubes, a flat shower and sun.
- **World markers clipped at the screen edge** ("URIO 7m", "DE 4m down", "ollite"), and a crowded HUD.
- **A sparse hub** with primitive props, and Pip's hidden face.

**Fun critic: 5.4 → 5.7** (clarity 6, core_feel 5, rewards 6, progression 5, variety 6, onboarding 7, retention 5). Remaining:
- **Macro progress you can't see:** 0.23% gone after five days.
- **Tools that feel the same.**
- **A 28 s dead stretch before the first ore on day 1.** Pass 50's thinning went too far near the pad.
- **Pouch shuttling.**
- **The $1k → $15k wall.**
- **The Workbench dot is lit when nothing is affordable.**
- **Numbers that don't match:**
  - "next crack in 44 m³" against "NEXT First Dent 60 m³";
  - hub "Next cannon" against summary "Next: Twirly Drill";
  - a $226 haul popup against $194 sold;
  - "+1 Rustroot $4" beside a $6 label.
- **Thin events,** and no difficulty choice on New Game.

## What eval11 said (after pass 51)

−3.1. The automated half is 60.6 of 65:
- **Stability 15/15:** camera inside rock 0.00% (eval10: 1.9%), no errors, no UI issues.
- **Every sim window passes:** balanced 56, casual 77, novice 82, coached 63, greedy 59, Tough 63.
- **Performance 16/20 (†):** 40 hitches over 33 ms, against 0 in eval10. They came in three ~2 s bursts of 100–600 ms frames, at first digs and first events. A re-run of the same build had 63 in three bursts too. That rules out outside load and points at pass 46's chunk debris (see pass 53).

**Visual critic: 4.1 → 4.75** (lighting 5, materials 4, characters 5, vfx 4, ui 6, composition 4, world 5). It singles out the sneeze warning, the look-back and the new shard close-up as "hints at a real look". Remaining:
- **The underground camera:** "half the screen flat purple void" (d5_s059), dark semicircles (d4_s050), Pip lost behind brown polygons (d5_s063). Pass 44's "cut a window in the open" did that; the camInRock metric skips cut-away frames, so it read 0%.
- **Rock with no material identity**, the same flat facets everywhere.
- **The Grumble from orbit** looks like a noisy sponge with blue square blotches, and the cracks still read as tape on the title.
- **Weak effects:** the shower, the popper blast, the scan pulse, and dithered debris.
- **Ore that doesn't stand out:** Rustroot is the colour of the sand it sits in.
- **A crowded HUD and hub**, empty station panels, and primitive props.

**Fun critic: 6.0 → 5.4** (clarity 6, core_feel 5, rewards 6, progression 4, variety 6, onboarding 6, retention 5). Remaining:
- **Upgrades stop changing play:** the bot never bought a cannon or a helper, so the critic saw "Slot 1 empty" and "0 m³ dug by helpers".
- **The asteroid doesn't visibly shrink** (0.2% after five days).
- **Shallow scraping:** depth 0–6 m.
- **Hitches on the action.**
- **The full-pouch walk back.**
- **Noisy haul ticks.**
- **Daily choices that repeat**, and no difficulty choice on New Game.

## What eval10 said (after pass 43)

+0.8. The automated half is 64.0 of 65:
- **Performance 20/20:** 3.9 ms average and 0 hitches, with no outside load.
- **No UI issues.**
- **Every sim window passes:** balanced 57, casual 81, novice 83, coached 61, greedy 51, Tough 66.
- **Camera inside rock: 1.9%** (eval9 had 0%). This time most cases were the rig's own spot (`lens` 1,877, against 0 in eval9) rather than scripted shots, and the guard cleared 1,173 of 2,891. When Pip is inside a tight tunnel there is no clear point between the lens and Pip to slide to.

**Fun critic: 5.4 → 6.0** (clarity and onboarding 7, retention 6), its best of this block. It credits the signposting, Clover, the request and boost choices, and the shift report. Remaining:
- **The Grumble is still "a smidge" smaller after five days.**
- **A hit is a soft glow on pastel facets.**
- **The air pressure never bites** (0 blackouts, home within 10 m).
- **There is a wall after the drill** ($15,000 for the laser).
- **Nothing is at risk over 90 days:** every profile wins.

**Visual critic: 4.5 → 4.1** (characters 5 → 4, vfx 4 → 3, world 5 → 4). The two critics have swung between 4.1 and 4.8 on similar material. Remaining:
- **The open-shell ending** reads as "paper-thin shells".
- **The screen-door dither** on near crystals reads as a fault.
- **The Teacup and its pad still ghost** across the frame.
- **The HUD and the hub panels crowd the scene.**
- **Pip's face can't be seen** behind the helmet.

### Block I in sum (passes 34–43)

| Evaluation | Total | Automated (of 65) | Visual critic | Fun critic |
|---|---|---|---|---|
| eval7 (before) | 70.5 | 63.2 | 4.8 | 5.4 |
| eval8 | 65.4 (≈69.4 on a quiet machine) | 59.6 | 4.25 | 5.4 |
| eval9 | 70.2 | 64.2 | 4.5 | 5.4 |
| eval10 | 71.0 | 64.0 | 4.1 | 6.0 |

## Plan for 98–105 (from eval20)

Eight passes, run in parallel on three shared Unity slots. The target was an eval of 80. The campaign stopped before the block finished: 98, 100 and 103 were merged, and the rest stayed on their branches (see *Where the campaign ended*).

| Pass | Theme |
|---|---|
| 98 | Rock with grain: a painted 3 m stone tile (plates, chips, cracks, worn edges, pits) in world space at two scales out to 65 m, chip tilt breaking the cel bands crisply, hollows in 2–3 crisp steps instead of smudges, carved cuts with a chipped pale lip, a darker interior and strata; boulders share the grain (+0.05–0.1 ms) |
| 99 | A clear view: no near occluders or near-plane cuts, pull back while digging down, capped close pulls, events framed (the sneeze's sun, the satellite's fall and wreck, the geode jackpot) — *stopped unmerged, on `t3/camera-occlusion-event-framing`* |
| 100 | Inside the rock: a cut opens onto a flat face of stone (stencil-parity cap) in ragged strata with angular stones and a crisp dark outline; no purple void, no pad grid; the face fades in over 0.3 s (no flash); depth fog past Pip and a longer lamp tail in tunnels; median cost −0.16 ms against the old cut |
| 101 | Effects with a shape language: toon smoke and dust instead of spheres, stretched sparks and impact flashes, a ground-hugging scan wave, a cannon shell with a trail — *stopped unmerged, on `t3/toon-effects-shape-language`* |
| 102 | The Grumble's finish and its shrink: each crack takes a big visible piece from the hub view, front-loaded cracks and a dawn beat, a smooth sculpted face, a glowing-core finale, a detailed Turnip — *stopped unmerged, on `t3/grumble-shrink-finish`* |
| 103 | A calm HUD, short reports and an honest hub: one toast lane; cracks are the only progress metric (the "% gone" readout is gone); the shift report is a four-tile card beside the cracked Grumble, with Details on demand; Mossby in view; 17 grind achievements retired; AudioManager.FinishWarm before the first hub frame (stall not yet proven fixed). HUD cover 15.9% to 11.5% |
| 104 | Stakes and the first shift: casual and novice finishing near the deadline, bonks and sun that cost visible ore and air, a strong day 1, air and pouch both mattering, a morning choice that stays alive — *stopped unmerged, on `t3/stakes-first-shift`* |
| 105 | Events and places: a different landing site each day, two or three new events by day 10, the satellite seen falling, a hard request tier, the bot coping with all of it — *stopped unmerged, on `t3/bot-adapts-events-sites`* |

## Plan for 89–97 (from eval19)

Nine passes, run in parallel, sharing three Unity slots (at most three editors or players at once) instead of one GPU lock. The target is now an eval of 80.

| Pass | Theme |
|---|---|
| 89 | A clean image: 2× MSAA keeps Pip's ears and outline whole (captures too), the rock's straight seams (hard cel-band edges, not shadows) soften within 30 m, a layered storybook sun whose sneeze rays are never cut. The near-rock haze turned out to be the terrain rim and fill lights, not fog (left to 90) |
| 90 | Light in the deep: a warm lamp pool round Pip (4.5 m) that falls off to cool dark, shade that darkens and cools with depth under the first surface, ore that glows on the rock round it, Pip's rim kept on in shade, warm light flooding shelters during the sun sneeze, a dim cool floor so no frame goes black; the near-rock haze tamed (rim and fill on shaded rock down to 0–3 levels) and the faceted diamond shadows on grazing slopes removed (+0.05–0.16 ms) |
| 91 | Rock and ore that read: dug faces show terracotta rock under the crust with a crisp pale lip; a new rock colour every 5 m below the first 1.2 m, with glowing seams between bands; hollows darker and crests lighter from a 2.5 m cavity the mesher measures; smoother normals (0.74 → 0.93) and no per-facet jitter; ore veins as cut gems set in host rock, crystal clusters glowing along their facet edges; a steel pad plinth with hazard trim (+0.2–0.4 ms). Smooth shading now shows angular shadow-map patches on grazing slopes (sent to 90) |
| 92 | Pip framed clear of the HUD, no top-down views, no holes: Pip's whole body held inside one tunable safe-zone rect in play and in event beats (99.4% of frames, was 59%), the view held to 40° down (0.1% over, was 2.6%), under rock the boom drops, lifts or shortens before it cuts, and a cut is a section plane just behind Pip instead of a cone porthole; the lander tipped out from under the top panels, a 4° wider lens while digging |
| 93 | A calm HUD and honest numbers: in shifts one goal strip (cracks, % gone, the request) with Clover's line beside it, one toast at a time, the pouch list, minimap legend and multipliers shown only on change (HUD cover 15.7%); one-time cards for Groove, Deep, Close call, ore that didn't fit and the rubble sale; one live price with its drift arrow everywhere, "yours after selling ore" where it applies; world labels kept off Pip; one-line report rows with a toast band; a hub with one top bar and a dock that grows from 5 buttons on day 1 to 8 |
| 94 | Mornings with a choice, and a deadline with teeth: Clover's bench offers three fittings a morning (tool, suit, Teacup) and Pip takes one; ladders with half the levels and double the step; each tool digs its own shape (hammer crater, drill bore, saw slot with spin-up, swarm rockets) and every step up is a gain (Drill $800 1.95×, Saw $3,000 1.66×); "At this pace: day N of 90" in the hub, red when late; the bungee reels slower and burns air from depth; a 15 m curio dive offered on days 3–5. Sim: balanced 72, casual 80, novice 80, greedy 71, coached 76, Tough 85 (≥ 6 days from every window edge). Parent follow-up: the bot takes the dive when offered |
| 95 | Rock that breaks, and events that land: chunky stones that bounce and settle, three-ball dust clouds and a comic star per hit, bigger with each tool tier and a signature per tool, a camera kick on breakthroughs, the dig glow cut to 40%; real pebbles with smoke trails, shadows and craters (60% land in frame); a toy-style satellite wreck that crashes in view, smokes, sparks and throws parts, its salvage glowing on the crater rim; no event kind repeats within three days |
| 96 | The Grumble shrinks and shatters: the whole Grumble sits in the hub dome (315 m out), so each crack's chunk shows on its outline; a 27-crack ladder (first five thresholds unchanged) so a chunk comes every 3–4 days at most; one crack-and-chunk vocabulary ("Crack 1 of 27: a chunk broke off!"); sockets, lit brows, frown lines and a crevice mouth with fangs instead of ink; a zoomed wince beat per crack; an ending where shards fly metres apart with gold light in the gaps, and a happy-pebble portrait on the win card. Sim unchanged |
| 97 | A crafted hub room that keeps the score: modelled lamps, jars, pegboard, monitor and rebuilt stations; painted pictures (a WANTED poster of the Grumble, a travel poster); crisp TRADE and PIP signs; a calendar that gains an X a day, sprouts that bud and bloom, a trophy shelf with one Grumble chunk per crack, rosettes for awards, ROUND 2 bunting in New Game+; Pip turned to the camera in every station close-up; a lit curio cabinet. Pip in the overview is still the same size |

## Plan for 82–88 (from eval18)

Seven passes, run in parallel as in block Q.

| Pass | Theme |
|---|---|
| 82 | The dig camera looks out of the hole: the view tilts up to keep the rim or skyline three-quarters up (skyline in 75% of frames, was 35%), a longer, lower, more side-on boom that tries the other shoulder before lifting, cut-window walls lit as rock, upright props within 2.8 m of the lens hidden, Pip turned toward the dig. 82b, after the integration tour: a scripted shot cuts to the follow lens if its glide loses Pip, a wall behind Pip cuts a window instead of collapsing the lens, the beat lens is capped at 84° and edge props fade during beats |
| 83 | Hits you can see: chips no longer double-decoded to near-black and lit like the rock round them, a dust puff and a cooling bite mark per hit, a hit signature per tool, ore splinters with a 40–60 ms hit-stop, a geode burst and gold column, faceted glinting crystals, a layered popper blast |
| 84 | One rock, cut crisp: the shader cuts veins, crust regions and depth bands per pixel with hard edges; ridge highlights and crease shade; terracotta-to-ember bands underground; the same rock on the hub Grumble; raised crater rims, spire clusters and boulder fields (+0.3 ms) |
| 85 | A Grumble that shrinks and scowls: brows, sockets, cheeks and a scowl carved into the voxels, one connected frown with fangs and four expressions; bigger bites that keep off the face, each chunk hanging by its notch, your digging shown as exaggerated craters; a "Day 1 → tonight" picture in the report; a clean glowering portrait |
| 86 | A calm HUD and tidy panels: six fixed zones and a quiet centre, a modal hides the menu under it, an audit for panels over panels, solid hub panels sized to content, the pouch pulsing instead of "+N ore" plates, day 1 one thing at a time, a minimap legend, depth in metres to go |
| 87 | A clock with teeth: balanced wins on day 69 (was 56), Tough on 77 with hits that dig 20% less and 15% less air, a new $4,000 Buzzy Saw between the drill and a $22,000 laser, a 120-unit pouch so air ends most shifts, pricier early automation, three economy-sim fixes |
| 88 | Requests and events that bite: nine request kinds with no repeat inside three days (curio digs, satellite grabs, shelter), pebble-shower target rings that cost air and ore when exposed, cannons and buddies actually running in shifts (nothing had ever started them), hot satellite salvage that cools, events more often after day 5 |

## Plan for 76–81 (from eval16 and eval17)

Six passes, run in parallel: one child thread and git worktree each, taking turns on the shared GPU through a lock.

| Pass | Theme |
|---|---|
| 76 | Pip and the trouble in one frame: event two-shots, a camera that cranes up before it loses Pip, a lift over ore gems, a Teacup that switches off at the lens |
| 77 | Labels that keep their distance: world labels placed one by one around a safe zone for Pip, floating text on dark chips, one callout per milestone, banners that clear on pickup |
| 78 | Rock, not haze: wall strata, cool crevices, a lantern beam in tunnels, less bloom; the hub Grumble loses the pad square and burn smudges; debris shrinks instead of dithering; crisp Hollyhock coasts |
| 79 | A face that holds together, a helmet with a face: the Grumble's face rides one boulder through the ending with a flash and shock rings; Pip turns to wave on landing and looks back over a shoulder |
| 80 | A new ore is a step up, a step to save for, somewhere new each day: Frostcandy above Pebblite, a Trade Post price board, a one-page Workbench with a NEXT STEP card, a first-week request plan and event schedule |
| 81 | A station you can see: dressed props, a new Buddy Hutch and logbook lectern, and every station camera framing its own prop beside a narrower panel |

## Plan for 72–75 (from eval15)

| Pass | Theme |
|---|---|
| 72 | Labels that tell the truth: no aim tags in camera beats, one pouch-full message, "1 unit", a cannon in the empty Garden slot, lit curios |
| 73 | Every crack takes a bite out of the Grumble's rim |
| 74 | End on a high: bank trips only when there's air for another load |
| 75 | Payoffs you can see in a still: the sun, the satellite crash, the geode jackpot (plus eval16's sun, sky, Pebblite and floater bugs) |

## Plan for 68–71 (from eval14)

| Pass | Theme |
|---|---|
| 68 | A hero rock, not a sponge: calmer far ore, a cleaner cave shade, an inked mouth |
| 69 | A room, not a dashboard: no side columns on the hub, a plan before launch, a small "today" pill |
| 70 | Upgrades you can feel: fewer, larger steps with the dig rate shown before and after |
| 71 | Always a next step: the goal bar points at the next upgrade when no tool is near |

## Plan for 64–67 (from eval14)

| Pass | Theme |
|---|---|
| 64 | A full pouch says so: warn at 97%, keep a standing prompt, no "+0" close calls |
| 65 | Pebblite that reads as ore, not dirt |
| 66 | Strikes you can see in a still: stretched white-hot shards, a blast shot from the side, pebbles with short burning tails |
| 67 | Look where the trouble is: level-boom sky beats, the sun beside the panels, a satellite you see coming, headlines on the rail |

## Plan for 60–63 (from eval13)

| Pass | Theme |
|---|---|
| 60 | Fix eval13's regressions (tabs, marker), show the difficulty picker, remove the scar rings |
| 61 | Make each crack visible on the Grumble's face |
| 62 | Never lose Pip behind a ridge or under the HUD; a lamp that shows tunnel shape |
| 63 | Day 1: one message at a time |

## Plan for 56–59 (from eval12)

| Pass | Theme |
|---|---|
| 56 | One set of numbers: crack countdown on the HUD, one next goal, sale-true prices, tab dots |
| 57 | Labels whole on screen, and ghosting only what blocks |
| 58 | The first ore within seconds of the door, and find the landing hitch |
| 59 | A dig camera that keeps the horizon, and no lamp rings |

## Plan for 52–55 (from eval11)

| Pass | Theme |
|---|---|
| 52 | Over the rim, not into the hill: the boom checks the voxels, a lens in rock in the open lifts and slides before it cuts, cross-sections in the rock's own colour |
| 53 | No stalls, and the buys a player would make: dig chunks without world collision, a bot that follows the goal bar |
| 54 | A Grumble you can read from orbit: facet jitter that fades with distance, calmer ore from far away, cracks laid on the rock |
| 55 | Ore you can pick out: rust-red Rustroot on paler sand |

## Plan for 44–51 (from eval10)

| Pass | Theme |
|---|---|
| 44 | The lens in tunnels: a pivot that ducks under the ceiling, rock overhead read from the voxels, a cut-away window instead of a helmet close-up, Teacup parts that fade one by one |
| 45 | No more screen door: crystals, stones, pebbles and shed chunks shrink away from the lens instead of dithering |
| 46 | Bites you can see: tumbling chunks in the struck colour, fresh-cut scars with a pale lip, a kick when a vein breaks |
| 47 | One voice at a time: Groove pops then goes, centre messages queue, fewer and nearer world labels |
| 48 | Solid shards: the ending breaks the Grumble into 13 closed pieces with a hot core where they parted |
| 49 | A crack you watch open: a hub cinematic for each new crack, and paths that hug the face instead of hazard tape |
| 50 | Worth the walk: ore thinned round the pad, danger money for close calls (re-checked with the sim) |
| 51 | The next buy, not the next tool: a goal bar that points at the nearest buy, no second slot while the first is empty |

## Plan for 42–43 (from eval9)

| Pass | Theme |
|---|---|
| 42 | Clean frames, honest numbers: a gentler low-air vignette, slim pebble streaks that dissolve at the lens, the crosshair cluster claimed before labels, no zero rows in the pouch, a veined molten core, and the report in m³ split by source |
| 43 | Something at stake: a pebble hit spills ore from the pouch, the sneeze closes the edges in red while you're exposed, and shed chunks drift round the crown where the hub can see them |

## Plan for 38–41 (from eval8)

| Pass | Theme |
|---|---|
| 38 | A lamp and a clean lens: a real headlamp in tunnels, rock cross-sections instead of stars through cut-aways, a last-word lens guard (with cause counters in the bot), a Teacup that all but vanishes when it hides Pip, a soft low-air vignette, pop-ups that fit long names |
| 39 | Progress you can see: cracks wide enough to read from the hub, chunks drifting off the face, m³ instead of microscopic %, half pay for a half-done request, a $1,000 drill (re-checked with the sim) |
| 40 | Events as objects: a sun that swells and flares, falling-pebble shadows instead of a red blob, a popper blast you can see, endings that break into rock, not cubes |
| 41 | A hub you can see: requests and boosts folded away from the diorama, the face framed whole, banners off the face |

Each evaluation's scorecard, critic verdicts and telemetry are kept in `docs/passes/evals/<label>/`.

## Plan

Evaluations run after passes 4, 8, 12 and 16, then after every 4 passes until the score is perfect, and the plan is revised after each one.

| Block | Pass | Theme |
|---|---|---|
| **A: Look** | 1 | Lighting and post: warm key and cool ambient, SSAO, depth fog, grading, dark tunnels and a helmet lamp, clean shadows |
| | 2 | Rock and ore materials: per-material palettes, triplanar detail, cavity darkening, edge light, ore as glowing crystal |
| | 3 | Camera and framing: over-the-shoulder digging view, keep the horizon, fade occluders, hub station shots |
| | 4 | HUD declutter: fading control hints, markers that respect HUD panels, stacked outlined pop-ups, a calmer hub, and the garbage hunt |
| **B: Feel** | 5 | Mining juice: chunky debris, dust, hit-stop, ore gems flying into the pouch, camera kick |
| | 6 | Early pacing and visible progress: longer first shifts, a stronger starter, an earlier hammer, milestones you can see (re-balanced with the sim) |
| | 7 | Events in the world: guaranteed early events, falling pebbles with shadows, satellite streak and crater, sun rays not white-out, popper shockwave, scan wave |
| | 8 | Big reward moments: cash-in count-up toward the next unlock, geodes and jackpot veins, morning boosts as real choices |
| **C: Characters and world** | 9 | The Grumble's face rebuilt to match its portrait, plus the hub window view |
| | 10 | *(revised after eval2)* Trips, not a full pouch: bank at the Teacup, a report that credits every dent, and the eval2 fixes |
| | 11 | *(revised)* Sky and events: a starfield panorama, a visible sun that sneezes, falling rocks with trails, loose stones on the ground |
| | 12 | Hub diorama: clutter, warm practical lights, wood wainscot, a curio cabinet of silhouettes |
| **D: Polish** | 13 | Camera and Pip: never inside rock, a closer boom, a glass glint on the helmet |
| | 14 | Audio: mix, ducking, layered digging, ambience |
| | 15 | UI motion and type: transitions, count-ups, press states, at most one banner line during events |
| | 16 | Onboarding and clarity: first-hour flow, explaining Groove, "+X% yesterday" on the hub |
| **E: Close the gaps** | 17 | A staged final shatter, the happy pebble and fireworks |
| | 18 | *(revised after eval3)* Events you can see: a camera beat for every event, a sun-sneeze heat wash, a satellite plume and beacon, a sky full of pebbles, and the day-4 hitch |
| | 19 | One voice at a time: a single centre slot, the event card in a side rail, controls that leave after the tutorial, a pad you can't swing at, and the eval3 UI bugs |
| | 20 | The real shatter: the finale breaks the asteroid's own chunks apart up close, and the hub Grumble cracks as you make progress |
| | 21 | Tension and choices: a deadline that bites (casual and Tough finish in the 80s), shelves that open with each tool, and an earlier first cannon |
| **F: Until it's perfect** | 22 | *(planned after eval4)* The view: a lower, wider camera that keeps the horizon, pushes in smoothly instead of clipping, and frames Pip from the side; less haze, more contrast |
| | 23 | Ore you want to touch: veins as glowing crystal clusters that stand out from the rock, and soft vein edges instead of voxel squares |
| | 24 | Hits that land: dark craters, crack marks, chunkier debris, a scan pulse across the ground, a popper shockwave, and the eval4 glitches |
| | 25 | The first hour: a starter seam by the door, steps between the hammer and the drill, request rewards by difficulty, tips that retire, and the cracks as the headline progress |
| **G: Read it in a still** | [26](26.md) | Tears and pulses: the boom swings up over hills (cut-away only under rock), and the scan, blasts and digging light up every surface they touch |
| | [27](27.md) | Light and material: more facet and region contrast, less dimple noise, darker pits and creases |
| | [28](28.md) | One voice, one goal: the crack meter on the shift HUD, at most 5 ore labels, a silent pad edge, callouts that match the pouch |
| | [29](29.md) | The hero and the frame: a Grumble that glowers, subtitles off Pip, a tamer scan light, no garbage at day's end |
| **H: Nothing in the way** | [30](30.md) | Clean frames: the crosshair waits under event cards, scan labels as chips and only for ore you can see, a round minimap, Clover's portrait, a report that fits, hints that don't nag, and the title layout |
| | [31](31.md) | Never lose Pip: crystals, rocks and debris dissolve at the lens, no pulling in onto Pip's back, a cool rim light, thinner dust, debris that reads as stone |
| | [32](32.md) | Things you can see: a blast with a fireball and sparks, a smoking satellite wreck, a sun with a corona, cracks as fissures, and chunks the Grumble sheds |
| | [33](33.md) | Steps, not a wall: a $60 starter purse, the first cannon at $700, the laser at $15,000 (re-checked with the sim) |
| **I: Ten more rounds** | [34](34.md) | Every model checked: an offline geometry audit and an in-engine render of all 92 models, axles for the floating cannon barrels, a clear glass visor for Pip, no cream slabs at the lens, subtitles that fit |
| | [35](35.md) | A reason to dig down: deep veins pay ×1.25/×1.5, a bot that weighs depth, cannon upgrades that need a cannon, a dearer late game (re-checked with the sim) |
| | [36](36.md) | Hits you can tell apart: a hammer ring, drill sparks and beam embers, vein flashes, a haul counter on the pouch, streaks that climb in pitch |
| | [37](37.md) | Clean from far away: toon bands and grit that don't alias from space, a calmer crust palette, scan labels pinned to their veins |
| | [38](38.md) | A lamp and a clean lens: a real headlamp in tunnels, rock cross-sections instead of stars through cut-aways, a last-word lens guard, a Teacup that all but vanishes when it hides Pip, a soft low-air vignette |
| | [39](39.md) | Progress you can see: wider cracks, chunks drifting off the face, m³ instead of microscopic %, half pay for a half-done request, a $1,000 drill (re-checked with the sim) |
| | [40](40.md) | Events as objects: a heat front for the sneeze, pebbles you can see coming with target rings, a bigger sun, bigger fireballs, an ending that breaks into boulders with a glowing core |
| | [41](41.md) | A shift report in two columns that never scrolls, and a hub tilted so the Grumble's face clears the top bar |
| | [42](42.md) | Clean frames, honest numbers: a gentler low-air vignette, slim pebble streaks, the crosshair claimed before labels, no zero rows, a veined molten core, the report in m³ |
| | [43](43.md) | Something at stake: pebble hits spill ore, red edges while exposed to the sneeze, chunks round the Grumble's crown |
| **J: Keep going** | [44](44.md) | The lens in tunnels: a pivot under the ceiling, rock overhead from the voxels, a cut-away window instead of a close-up, a Teacup that fades in parts |
| | [45](45.md) | No more screen door: near crystals, stones and pebbles shrink toward their anchor instead of dithering |
| | [46](46.md) | Bites you can see: chunks in the struck colour, fresh-cut scars, a kick on a vein |
| | [47](47.md) | One voice at a time: a Groove pop, queued callouts, fewer labels |
| | [48](48.md) | Solid shards: 13 closed pieces with a hot core |
| | [49](49.md) | A crack you watch open, and cracks that hug the face |
| | [50](50.md) | Worth the walk: ore thinned by the pad, danger money for close calls (re-checked with the sim) |
| | [51](51.md) | The next buy, not the next tool: a nearer goal bar, no early second slot |
| **K: Clear frames** | [52](52.md) | Over the rim, not into the hill: a voxel-aware boom, lift-then-slide before a cut in the open, rock-coloured cross-sections |
| | [53](53.md) | No stalls: dig chunks without world collision; a bot that buys what the goal bar points at |
| | [54](54.md) | A Grumble you can read from orbit: facet jitter that fades with distance, calmer far ore, cracks laid on the rock |
| | [55](55.md) | Ore you can pick out: rust-red Rustroot on paler sand |
| **L: One story** | [56](56.md) | One set of numbers: the HUD counts down to the next crack, one shared next goal, ore priced the way it sells, dots that lead to the deal |
| | [57](57.md) | Whole labels, honest ghosts: world labels kept on screen, an audit that sees clipped text, the Teacup ghosts only when it really blocks |
| | [58](58.md) | Ore at the door: the bot digs the door seam first; landing-frame probes; GPU busy in the load log |
| | [59](59.md) | Off the helmet: a dig camera that tilts less and pulls in instead of craning up; a smooth headlamp, no rings |
| **M: Readable** | [60](60.md) | Fix what eval13 found: Workbench tabs, the Sprout-1 marker, an audit for squeezed text, the difficulty picker on the tour, no scar rings |
| | [61](61.md) | A face that keeps score: every crack moves the Grumble's expression; features 30% bigger |
| | [62](62.md) | Keep Pip in the picture: pull in when a ridge hides Pip, tip the view on close-ups, a headlamp from behind the lens |
| | [63](63.md) | One voice at a time: tips wait for subtitles and never repeat the controls card |
| **N: Look up** | [64](64.md) | A full pouch says so: a 97% warning, a standing prompt until you bank, no "+0" close calls |
| | [65](65.md) | Pebblite that isn't dirt: a pale, warm vein against the rock |
| | [66](66.md) | Strikes you can see in a still: stretched white-hot shards on every hit and blast, a side-on blast shot, pebbles with short burning tails |
| | [67](67.md) | Look where the trouble is: sky beats from a level boom, the sun beside the panels, a satellite glint before the fall, headlines on the rail |
| **O: A room and a rock** | [68](68.md) | A hero rock, not a sponge: far ore held calm, crystals that shrink away at distance, a softer cave shade, a mouth inked like the brows |
| | [69](69.md) | A room, not a dashboard: the hub's side columns move into a plan shown before launch; a small "today" pill |
| | [70](70.md) | Upgrades you can feel: Oomph, Zip, Swoosh and Lucky in 4–5 big steps, with the dig rate before and after on each card |
| | [71](71.md) | Always a next step: when no tool is in reach, the goal bar points at the cheapest upgrade |
| **P: Payoffs** | [72](72.md) | Labels that tell the truth: no aim tags while the camera looks up, one pouch-full message, "1 unit", a cannon in the empty Garden slot, lit curios |
| | [73](73.md) | Every crack takes a bite: a notch carved in the Grumble's rim, with the boulder left hanging beside it |
| | [74](74.md) | End on a high: a bank trip only when there's air for half another load; otherwise bungee home |
| | [75](75.md) | Payoffs you can see in a still: a real sun (a SmoothStep bug had made it a flat disc), a satellite crater, a jackpot fountain, no sky pinch, silver Pebblite, no floating islands |

## Pass logs

Each pass has a short log in this folder (`01.md` …).
