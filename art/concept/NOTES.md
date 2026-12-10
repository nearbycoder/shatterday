# SHATTERDAY — Concept Art Pack Notes

All assets in this folder share a unified **Chunky Toon Low-Poly** 3D diorama-toy art direction designed for easy reconstruction in Unity using simple geometric primitives (spheres, capsules, boxes, cylinders, cones) with flat/toon shading, soft rim lighting, and emissive crystal accents.

- **Master Character / Style Anchor:** `pip_turnaround.png` and `grumble_expressions.png` were generated first and passed as visual style/character references into all subsequent renders.
- **Core Palette:**
  - Pip & Teacup Suit/Hull: Cream White `#F6F1E3`, Tangerine Orange `#FF7A2F`, Bright Teal `#24C6B7`
  - The Big Grumble Rock: Faceted Grey-Violet `#6E657E` / `#544C66`
  - Turnip Station & Accents: Plum-Lilac `#8D6EA8`, Leaf Solar Teal `#24C6B7` / `#38B889`, Mossby Apron `#4D8B55`
  - Pastel Nebula Sky: Warm Peach, Dusty Lilac, Seafoam Teal, Twilight Indigo
- **Format Note:** The Gemini image-generation pipeline outputs `.jpg`; every file below was converted losslessly to `.png` into `art/concept/`.

---

## Asset Manifest

### 1. `logo_wordmark.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Pure flat black (`#000000`, corners measure `#000000`–`#040404` due to initial JPEG encoding). Key cleanly with luma/screen blend or a small black-level tolerance (`<= 10/255`), preserving the soft outer glow around the orange/teal crystals.
- **Prompt / Brief:** 16:9 wordmark game logo reading `SHATTERDAY` in chunky faceted low-poly grey-violet asteroid rock 3D letters with glowing tangerine-orange (`#FF7A2F`) and electric teal (`#24C6B7`) crystal-ore cracks and protruding crystal shards, playful arched baseline, matching `grumble_expressions.png` style, on pure flat `#000000` black with generous margins and no extra text.
- **Issues / Notes:** Spelling verified (`S-H-A-T-T-E-R-D-A-Y`). Soft emissive bloom around the crystal tips fades into black; use additive/screen blending or unmult/alpha-from-luminance when compositing over dark/pastel backgrounds.

### 2. `logo_wordmark_alt.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Pure flat white (`#FFFFFF`, corners measure `#FDFDFD`–`#FFFFFF`). Easy to key out with a low white-threshold tolerance (`>= 248/255`) since the emblem has crisp hard edges with no outer glow.
- **Prompt / Brief:** 16:9 alternate cozy retro toy-space emblem wordmark reading `SHATTERDAY` in bold chunky beveled 3D warm cream (`#F6F1E3`) and tangerine-orange (`#FF7A2F`) letters across a faceted teal (`#24C6B7`) and dusty-violet (`#6E657E`) orbital mission patch with a glowing crystal star and tiny fractured rock pebbles, matching `pip_turnaround.png` style, on pure flat `#FFFFFF` white with generous margins.
- **Issues / Notes:** Spelling verified (`S-H-A-T-T-E-R-D-A-Y`). Very clean hard silhouette for UI headers, stickers, or light-mode promo materials.

### 3. `app_icon.png`
- **Resolution:** `1024 × 1024` (1:1)
- **Background (for keying):** Full-bleed dark-to-lilac starry space gradient (`#1C1D32` top-left to `#502D4E` bottom-right). Not meant to be keyed out; apply OS/platform rounded-square mask directly.
- **Prompt / Brief:** 1:1 square app icon, no text. Close-up of Pip's cheerful smiling face inside the clear bubble helmet with signature long floppy cream-and-tangerine ear-sleeves (referencing `pip_turnaround.png`), framed in front of a splitting faceted grey-violet asteroid rock with glowing tangerine, teal, and purple crystal cracks and shards (referencing `grumble_expressions.png`) over a lilac-to-deep-violet starry gradient.
- **Issues / Notes:** Zero text, strong silhouette readability at small icon sizes (64×64). Keep roughly 8–10% safe-area awareness near the very top ear tips if applying aggressive circular masks.

### 4. `pip_turnaround.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Flat neutral studio mid-grey (`#858585` average; `#818181` top corners to `#898989` bottom corners) with subtle contact shadow directly under the boots.
- **Prompt / Brief:** 16:9 character turnaround modeling sheet of Pip in 4 aligned full-body views (Front A-pose, Side profile, Back A-pose, Front 3/4 holding the chunky Pulverizer beam blaster): small round egg-shaped critter in cream-white (`#F6F1E3`) stubby spacesuit with tangerine-orange (`#FF7A2F`) shoulder pads/boots/trim, teal (`#24C6B7`) collar/cuffs, clear bubble helmet, two very long floppy ear-sleeves protruding from the helmet top, and compact backpack canister with coiled teal hose, rendered in chunky toon low-poly 3D diorama style on flat `#808080` neutral grey.
- **Issues / Notes:** Clean orthographic-friendly proportions across all four views. Minor studio shading gradient from top to bottom grey; intended as 3D modeling reference rather than a sprite cutout.

### 5. `pip_action.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Full scene — pastel peach-lilac-teal starry space sky (`#B596A8` / `#98BCBC` / `#E6BBA8`). Not intended for keying.
- **Prompt / Brief:** 16:9 dynamic 3/4 action illustration of Pip (referencing `pip_turnaround.png`) braced on a faceted grey-violet asteroid ledge under a pastel peach-lilac-teal sky, firing a glowing cyan-and-tangerine Pulverizer beam with both hands into a crystal-studded ore boulder (referencing `grumble_expressions.png`), sending faceted rock debris, glowing crystal chunks, low-poly dust puffs, and sparkles flying.
- **Issues / Notes:** Consistent suit, backpack hose, ear-sleeves, and Pulverizer geometry with `pip_turnaround.png`. Slight extra little moon/pebble floating at far left adds depth without crowding Pip.

### 6. `grumble_expressions.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Flat dark slate-violet (`#262334` average; `#242132`–`#282536`) with thin framed panel outlines and white labels below each panel.
- **Prompt / Brief:** 16:9 5-panel horizontal expression row for The Big Grumble rendered in the exact lineless 3D chunky faceted low-poly toy shader of `pip_turnaround.png`: lumpy grey-violet asteroid rock studded with glowing orange, cyan, and magenta crystal ores and bushy rock eyebrows across five captioned panels: `SMUG`, `ANNOYED`, `WORRIED`, `PANICKING`, and `TINY & HAPPY` (shrunk down into a cute tiny round pebble with sparkling happy eyes and rosy glow).
- **Issues / Notes:** First pass had 2D ink outlines; regenerated in v2 using `pip_turnaround.png` as shader reference so it matches the entire 3D low-poly pack seamlessly. All 5 panel captions verified clean and accurate.

### 7. `mossby_turnaround.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Flat neutral studio mid-grey (`#858584` average; `#7F7F7F` top to `#8B8B89` bottom) with soft floor contact shadows.
- **Prompt / Brief:** 16:9 character turnaround sheet of Mossby Mole matching `pip_turnaround.png`'s chunky faceted low-poly 3D style: aligned Front view and Front 3/4 view (holding a glowing teal ore crystal) of a plump warm-brown low-poly mole with pink nose, smugly pleased expression, round gold spectacles with a flip-up jeweller's loupe, cream shirt, brown boots, and moss-green (`#4D8B55`) apron with colorful crystal nuggets peeking out of the front pocket, on `#808080` neutral grey.
- **Issues / Notes:** Very clean primitive-friendly geometry and silhouette. Note that the loupe is flipped up on his right spectacle rim in both views, leaving both eyes clearly readable.

### 8. `clover_portrait.png`
- **Resolution:** `1024 × 1024` (1:1)
- **Background (for keying):** Muted teal-slate radio booth backdrop (`#31444B` corners) with a soft radial halo behind her head. Ready to drop directly into a circular or rounded-square dialogue portrait frame; if transparent cutout is needed, edge contrast is clean against the dark teal background.
- **Prompt / Brief:** 1:1 square dialogue-box bust portrait of Grandma Clover facing 3/4 right, matching `pip_turnaround.png`'s rabbit-like critter species and chunky faceted low-poly 3D style: older warm silvery-cream critter with floppy grey-tipped lop-ears, kind crinkly eyes behind half-moon spectacles, retro teal-and-tangerine radio headset with boom mic, chunky plum-lilac knitted cardigan over cream blouse with tangerine brooch, holding a steaming ceramic tea mug against a `#314852` teal-slate backdrop.
- **Issues / Notes:** Slightly higher geometric texture detail on the knitted cardigan pattern compared to Pip's smooth spacesuit, which reads great in a 2D UI portrait box; if rebuilt as a 3D mesh, replace the sculpted knit stitches with a simple painted texture or flat facets.

### 9. `teacup_lander.png`
- **Resolution:** `1152 × 864` (4:3)
- **Background (for keying):** Flat neutral studio mid-grey (`#868685` average; `#7B7B7B` top to `#90908E` bottom) with soft cyan thruster floor bounce underneath.
- **Prompt / Brief:** 4:3 hero 3/4 front view of The Teacup planetary lander matching `pip_turnaround.png`'s chunky faceted low-poly 3D style and cream/tangerine/teal palette: rounded cream-white teacup cabin with teal-rimmed glossy bubble porthole, tangerine trim stripes, striped chunky teacup side handle, domed lid with glowing teal antenna bulb, wide tangerine-and-cream saucer ring base, 4 stubby mechanical landing legs with round footpads, and a central thruster nozzle with soft teal glow on neutral `#808080` grey.
- **Issues / Notes:** Super clean modeling reference — every piece breaks down into basic Unity cylinders, spheres, cones, and a segmented torus handle.

### 10. `turnip_station.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Full orbital space scene — pastel peach, lilac, and teal nebula with twinkling stars and a corner glimpse of Hollyhock planet. Not intended for keying.
- **Prompt / Brief:** 16:9 3/4 exterior view of The Turnip orbital station in chunky faceted low-poly 3D style (referencing `pip_turnaround.png`): faceted plum-lilac (`#8D6EA8`) upper turnip bulb tapering to a cream-white (`#F6F1E3`) lower root tip with bottom docking beacon, crowned by four big faceted teal-green (`#24C6B7`) leaf-shaped solar panels on tangerine stems, surrounded by a tangerine-trimmed cream docking ring with glowing round portholes, dish antenna, viewing dome, and open warm-lit hangar bay, floating in pastel nebula space with Hollyhock garden planet and puffy white clouds in the lower-right corner.
- **Issues / Notes:** Minor detail note — the tiny parked ships inside the open hangar bay are generic mini-shuttles rather than miniature Teacup landers; easily swapped for the Teacup model in Unity.

### 11. `turnip_interior.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Flat neutral studio mid-grey (`#9F9E9D` average; `#8E8D8B` top to `#B5B5B3` bottom) isolating the cutaway diorama block.
- **Prompt / Brief:** 16:9 empty 3/4 interior cutaway diorama of The Turnip station's cozy hangar matching `pip_turnaround.png`'s chunky low-poly 3D style: curved cream-and-lilac faceted hull with three clear functional zones — (left) Moss & Mole trade counter in moss-green/wood with glowing teal crystal hologram, brass scale, and ore basket; (center-right) tangerine-and-teal upgrade workbench with low-poly tools, glowing power core, spare canister, and blueprint board; (far right) elevated built-in sleeping bunk nook with ladder, tangerine quilt, bedside lamp, and round porthole — plus a large angled viewport overlooking the pastel nebula, pendant lights, and round floor rug.
- **Issues / Notes:** Clean modular room layout with clear sightlines and walkable floor space for Unity camera framing. No characters or readable text clutter.

### 12. `ore_set.png`
- **Resolution:** `1152 × 864` (4:3)
- **Background (for keying):** Solid dark slate-navy (`#1D1D29` average; `#1C1C28`–`#1E1E2A`). Clean for slicing into a 3×3 icon/reference grid; soft outer glows around `Glowmoss`, `Starjam`, and `Grumbleheart` blend into the dark slate.
- **Prompt / Brief:** 4:3 3×3 sheet of 9 distinct chunky low-poly 3D ore crystal clusters on solid `#1A1826` dark slate-navy (matching `grumble_expressions.png` lineless 3D shader), each with distinct color and silhouette and exact white text label underneath: `Pebblite` (dull grey-brown rock lumps), `Frostcandy` (pale-blue faceted ice shards), `Rustroot` (orange-red iron veins & cubes on dark rock), `Glowmoss` (green glowing moss-crystal), `Sugarglass` (pink faceted glass), `Starjam` (gold gooey-shiny nuggets), `Voidberry` (deep purple berry-like orbs), `Moonmilk` (milky white opalescent glowing crystals), and `Grumbleheart` (rare pulsing crimson heart crystal).
- **Issues / Notes:** All 9 spellings and visual distinctions verified 100% accurate.

### 13. `key_art.png`
- **Resolution:** `1344 × 756` (16:9)
- **Background (for keying):** Full marketing hero composition — open pastel peach-lilac nebula sky in the top-left quadrant (`#DAB097`–`#8A7894`), transitioning to teal space on the upper right (`#617D92`). Not intended for keying.
- **Prompt / Brief:** 16:9 text-free marketing hero image combining `pip_turnaround.png`, `grumble_expressions.png`, and `the_turnip_station` references: Pip standing on the lumpy grey-violet horizon of The Big Grumble on the lower-left firing a glowing cyan-and-tangerine Pulverizer beam into glowing crystals with flying shards; Grumble's giant faceted face and grumpy glowing eyes peering up from the lower-right; Hollyhock garden planet (with flower-like white clouds) and The Turnip orbital station floating in the upper-right pastel sky; top-left quadrant left completely clean and uncluttered for logo placement.
- **Issues / Notes:** Verified clean top-left logo safe zone (fits either `logo_wordmark.png` or `logo_wordmark_alt.png` with strong contrast). Character designs match the turnarounds accurately.

### 14. `skybox_nebula.png`
- **Resolution:** `2048 × 1024` (exact 2:1 equirectangular skybox aspect ratio)
- **Background (for keying):** Full-bleed seamless pastel nebula space panorama (`#5C7792` top edges, `#678D97` bottom edges). Not intended for keying.
- **Prompt / Brief:** Wide pastel nebula space skybox panorama matching the palette of `turnip_station.png` (warm peach, dusty lilac, pastel seafoam teal, twilight indigo) with gentle undulating nebula clouds and crisp tiny dot & 4-point stars, strictly zero planets/moons/asteroids/ships/characters/text, designed for 360° horizontal wrap.
- **Issues / Notes:** Because the image model's widest native output is 16:9 (`1344 × 756`), this asset was post-processed via a 15% cosine horizontal overlap-blend, symmetrically cropped to exact 2:1, and Lanczos-upscaled to standard power-of-two `2048 × 1024`. Verified via a 50% horizontal roll check: left and right edges match within 1–2 RGB steps with no visible seam or doubled stars. For Unity `Skybox/Panoramic` (Latitude-Longitude), note that polar pinch at the exact zenith/nadir (`y=0` and `y=1023`) is mild thanks to the uniform soft sky tones at the top and bottom edges.
