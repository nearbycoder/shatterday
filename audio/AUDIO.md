# SHATTERDAY — Audio

All audio in this folder was generated with the ElevenLabs REST API on 2026-12-09, then trimmed, normalised and loop-processed with ffmpeg.

- **Game files:** `Shatterday/Assets/Shatterday/Resources/Audio/{Music,SFX,VO}/*.mp3`
- **Manifest:** `Shatterday/Assets/Shatterday/Resources/Audio/audio_manifest.json`. Every `file` is relative to `Resources` and has no extension, so `Resources.Load<AudioClip>(entry.file)` works.
- **Raw API output:** `audio/raw/{music,sfx,vo}`. This folder is git-ignored. It lets you reprocess without paying for new generations.
- **Tools:** `tools/audio/` (python3 stdlib + ffmpeg). The scripts read the API key at runtime from the secrets file. The key is never stored.

| Script | Purpose |
|---|---|
| `spec.py` | Single source of truth: music prompts, SFX prompts/durations/variants/volumes, voice IDs, every VO line (with v3 audio tags) and its trigger |
| `gen.py music\|sfx\|vo [ids] [--force]` | Generates missing raw files and skips existing ones. Use `--force` with ids to regenerate specific assets |
| `process.py [music\|sfx\|vo]` | Trims, normalises and loops audio, then writes the files to Resources and rewrites the manifest |
| `el.py` | Small REST helper. Appends cost headers to `generation_log.jsonl` |
| `analyze.py`, `seamcheck.py` | Objective checks: duration, LUFS, peak, rough pitch, loop seam levels |

## Counts

| Category | Assets | Files |
|---|---|---|
| Music | 9 cues (7 looping) | 9 |
| SFX | 57 sound ids (5 seamless loops) | 74, including 2–4 variants for repeated sounds |
| VO | Clover 39, Grumble 30, Mossby 15, Pip 12 | 96 |
| **Total** | | **179 mp3 files, ~28 MB** |

## Music (`music_v1`, instrumental, 44.1 kHz / 192 kbps)

| id | loop | length | mood |
|---|---|---|---|
| title_theme | ✔ | 87 s | wonder, hopeful, playful (glockenspiel + toy synth + light strings) |
| turnip_morning | ✔ | 115 s | calm hub (ukulele, marimba, soft pad) |
| dig_calm | ✔ | ~120 s | calm exploring |
| dig_mid | ✔ | ~124 s | more drive |
| dig_tense | ✔ | ~90 s | low-air hurry, still playful |
| shop_jingle | ✔ | 17.5 s | cheerful merchant loop |
| victory_festival | — | 86 s | joyful flower-festival finale |
| impact_sad | — | 43 s | bittersweet, hopeful |
| menu_ambient_space | ✔ | 55 s | dreamy pad, no drums |

**How the loops were made.** Each looping cue was generated about 10 s longer than its target. `process.py` then searches ±6–8 s around the target length for the loop point L. It picks the point whose onset/energy envelope best matches the track's opening, which lands on a matching beat and bar position. The audio that follows L is crossfaded linearly into the head (2 s for music, 4 s for the ambient pad, 0.6 s for the shop jingle). Playback therefore wraps from the end straight into the crossfaded head with no seam. BPM values in the manifest are the tempos requested in the prompts and may be approximate.

## SFX (`eleven_text_to_sound_v2`, 44.1 kHz / 128 kbps)

Every SFX id in the brief was generated. Variants:

- pick_tap ×3, hammer_thump ×3, swarm_launch ×3, swarm_impact ×3
- rock_crumble ×3, ore_pickup ×3, moonmilk_pop ×2, footstep_rock ×4, land_thud ×2

The loops (drill_loop, laser_loop, plasma_loop, jetpack_loop, drone_hum_loop) use the API's `loop: true` option and are not trimmed. Cannon shots are named `cannon_<name>` (`cannon_pea_pop`, `cannon_acorn_rapid`, …). Each manifest entry has a suggested playback `volume`, a `loop` flag, and its `variants` (pick one at random each time it plays).

## VO (`eleven_v3`, 44.1 kHz / 128 kbps)

All four voices come from the ElevenLabs shared library. I auditioned several candidates per role on the same line before choosing.

| Speaker | voice_id | Library voice | Why |
|---|---|---|---|
| Grandma Clover | `0rEo3eAjssGDUCXHYENf` | Grandma Rachel – Wise Southern Senior | Warm, tall-tale cadence; very distinctive on the radio. Also tried Chieko and Carol |
| The Big Grumble | `6qtlupOXBYtv2nYY2VgL` | Grav – Deep, Dark & Sinister | Deep voice that "rumbles in your chest" and suits a talking asteroid. The comedy comes from the writing and v3 tags. Also tried Joe (Deep Villain) and Ancient Beast |
| Mossby Mole | `7cOBG34AiHrAzs842Rdi` | Tarquin – Posh & English RP | Landed-gentry RP, made delighted with v3 tags |
| Pip | `rBkiq5ZQ43ogwd6i4uIQ` | Peanut – Tiny & Peppy | Built for tiny garden creatures. Stability is 0 for expressive efforts, and the lines contain no real words |

The manifest's `voices` block and each VO entry record the voice_id. `text` is the subtitle with the v3 tags removed. Trigger keys:

- **Clover:** `clover.intro` (lines 1–4, play in order), `clover.morning`, `clover.request_offered`, `clover.request_complete`, `clover.air_low`, `clover.air_critical`, `clover.blackout_rescue`, `clover.cargo_full`, `clover.first_tool.{hammer,drill,laser}`, `clover.milestone.{10,25,50,75,90}`, `clover.ending.{win,lose}`
- **Grumble:** `grumble.land`, `grumble.dig_face`, `grumble.milestone.{10,25,50,75,90}`, `grumble.event.{pebble_shower,sun_sneeze}`, `grumble.diary.{1..4}`, `grumble.tiny`
- **Mossby:** `mossby.greet`, `mossby.big_sale`, `mossby.price_tip.{starjam,voidberry,frostcandy_low,moonmilk}`, `mossby.cant_afford`, `mossby.goodbye`
- **Pip:** `pip.jump`, `pip.wheee`, `pip.oof`, `pip.yay`, `pip.curious`, `pip.gasp`, `pip.yawn`, `pip.pant`, `pip.aww`

## Processing / loudness

Measured after processing:

| Category | Leading/trailing silence | Loudness | True peak |
|---|---|---|---|
| Music | Trimmed | −16.2…−16.3 LUFS integrated | ≤ −1.5 dBTP |
| VO | Trimmed; internal pauses over 0.75 s shortened to 0.6 s | ≈ −16 LUFS integrated | ≤ −1.9 dBTP |
| SFX | Trimmed, with 3 ms / 20 ms fades | Max momentary loudness ≈ −14 LUFS | ≤ −1.5 dBTP |

Integrated loudness can't be measured on very short clips, so SFX are normalised by maximum momentary loudness instead. Very transient sounds such as taps, thuds and the mortar sit a few dB under −14 because the true-peak ceiling limits them. The manifest `volume` field is the place to rebalance the mix.

## Problems / caveats

- **MP3 loop gaps in Unity.** MP3 encoding adds a few dozen milliseconds of encoder delay and padding. Unity re-encodes imported clips, but it may not remove that padding, so a looping AudioSource can hiccup at the wrap point. If you hear it, either set the clip's Load Type to *Decompress On Load* with Vorbis compression and check again, or ask for the 12 loop files to be re-exported as `.ogg`/`.wav` (`process.py` only needs its encoder line changed).
- **No listening QA.** The key has no speech-to-text permission and nobody listened to the files during generation. I checked them objectively instead: durations, speech rate, pause gaps, loudness and loop-seam levels. Lines worth a quick listen:
  - `grumble_dig_face_8` was regenerated once because the first take ran 11.8 s for a one-line quip. It is now 7.1 s, which is still a bit long.
  - `grumble_land_2` and `grumble_land_3` contain `[pause]` gags.
  - Pip's `pip_oof_*` takes are about 2.5 s each.
  - For any bad take, `python3 tools/audio/gen.py vo <id> --force && python3 tools/audio/process.py vo`.
- **Short ui_hover.** The sound-generation API's minimum duration is 0.5 s, so `ui_hover` comes out at about 0.5 s and is mostly tail. Play it at low volume (the manifest has 0.4) or trim it in-engine.
- **Process bugs fixed during the run.** The first processing pass over-amplified SFX because ffmpeg was not reporting momentary loudness. A bad fade made the non-loop music too quiet. Both were fixed and everything was reprocessed from raw. No assets needed regenerating because of these bugs.
- No API calls failed.

## Approximate credits used

Taken from the `character-cost` response headers, logged in `tools/audio/generation_log.jsonl`:

| What | Credits |
|---|---|
| VO (97 generations: 96 lines + 1 retake) | 2,860 |
| SFX (74 generations + 1 test) | ~1,250 |
| Voice auditions (8 short lines) | 310 |
| **Total from headers** | **≈ 4,420** |
| Music (9 tracks, ≈ 11.3 min requested) | not reported in headers; billed separately |

Library search and voice listing calls are free.
