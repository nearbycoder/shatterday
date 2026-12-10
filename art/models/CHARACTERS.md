# SHATTERDAY — Character models

All files live in `Shatterday/Assets/Shatterday/Models/Characters/`. Sources are in `art/models/src/characters/` and previews in `art/models/previews/`.
Pipeline: **sculta** (model) → **hullyeah** (weld / repair_non_manifold / fix_normals / `assert watertight` / tri budget / `lod(0.5)`) → **bonedry** (`bind_skin` geodesic-voxel LBS, BVH clips + `retarget`, `.unity.glb` addon) → stdlib post-pass (`rigfix.py` for rigged files, `static_fix.py` for static ones) → `verify.py` re-inspection.
No Blender was used. C# and scene files were not touched.

Rebuild:

```
python3 art/models/src/characters/pip_build.py          # Pip.unity.glb + avatar + previews
python3 art/models/src/characters/mossby_build.py       # Mossby.unity.glb + avatar + previews
python3 art/models/src/characters/tiny_grumble_build.py # TinyGrumble.glb + avatar + previews
python3 art/models/src/characters/grumble_build.py      # GrumbleEye / GrumbleBrow / GrumbleMouth .glb + previews
```

Intermediates go to `art/models/build/<Name>/` (git-ignored). Each build regenerates its `*_rig.generated.bd` BoneDry script in the source folder.

## Files

| File | Tris | Bones | Clips (30 fps; L = loop) | Notes |
|---|---|---|---|---|
| `Pip.unity.glb` | LOD0 **3976**, LOD1 **1988** | 26: Root, Hips, Spine, Chest, Neck, Head, Ear_L_1..3, Ear_R_1..3, UpperArm/LowerArm/Hand _L/_R, ToolSocket (child of Hand_R), UpperLeg/LowerLeg/Foot _L/_R, Backpack (child of Chest) | Idle 2.4 L, Run 0.6 L, Jump 0.5, Fall 1.2 L, Hover 1.0 L, Mine 0.5 L, Celebrate 1.3, Wave 1.8, Sleep 3.0 L | 1.02 m wide, 1.59 m tall to the ear tips (body/helmet top ≈1.06 m). The helmet bubble is ≈45 % of body height. 8 materials: Pip_Suit, Pip_Orange, Pip_Teal, Pip_Fur, Pip_FurLight, Pip_Eyes, Pip_EyeShine (emissive), Pip_Visor (alpha 0.25 BLEND). Ears use spring follow-through (2nd-order springs on 3 ear bones). ToolSocket rest is at (−0.445, 0.365, 0.10) with world rotation identity, so +Z is the tool barrel forward. Mine holds the R hand forward with recoil jiggle. |
| `Pip.unity_avatar.json` | – | – | – | BoneDry Unity avatar description (Generic). |
| `Mossby.unity.glb` | LOD0 **3806**, LOD1 **1890**, `Mossby_HeldGem` 24 | 17: Root, Hips, Spine, Chest, Head, UpperArm/LowerArm/Hand _L/_R, UpperLeg/LowerLeg/Foot _L/_R | Idle 2.8 L, Cheer 1.2, Polish 1.2 L, Wave 1.6 | 1.0 m tall, plump. Has round gold spectacles, a jeweller's loupe on the right rim, a moss apron (#4D8B55) and a pocket of glowing gems. 11 materials (Mossby_Lens alpha 0.3; gems emissive). `Mossby_HeldGem` is a static child of `Hand_L` (extras `toggle: true`): show it for Polish and hide it otherwise. |
| `Mossby.unity_avatar.json` | – | – | – | Generic avatar description. |
| `TinyGrumble.glb` | **930** | 3: Root, Body, Top | Idle 1.0 L (soft bounce), Happy 1.2 L (wiggle hop + big hop with a 360° spin) | 0.42 × 0.47 × 0.42 m pebble pet. Rock body with teal emissive crystals, big eyes, smile and coral blush. `Top` carries the face and crystals and lags `Body` for squash-like overlap. Single mesh `TinyGrumble_LOD0` (no LOD1 at this size). |
| `TinyGrumble.unity_avatar.json` | – | – | – | Generic avatar description. |
| `GrumbleEye.glb` | **1036** (Sclera 288, Iris 62, Pupil 110, Lid_Upper 288, Lid_Lower 288) | – | – | ~3 m faceted eyeball (sclera Ø 3.0 m, lids Ø 3.44 m). Root `GrumbleEye` has children `Sclera`, `Iris` (teal emissive), `Pupil` (includes the emissive glint), `Lid_Upper` and `Lid_Lower` (rock). **Every child is pivoted at the eye centre** (origin). The lids are exported **open**. To close them, rotate local X: `Lid_Upper` +58° and `Lid_Lower` −62° both reach fully shut (the lids meet at the equator). Use about half that for a squint. |
| `GrumbleBrow.glb` | **422** | – | – | Chunky rock eyebrow slab, 4.14 × 0.96 × 0.72 m (X × Y × Z), arched with tapered ends. Root `GrumbleBrow` → `Brow`, with both pivots at the slab centre. |
| `GrumbleMouth.glb` | **2278** (Smug 370, Frown 358, Worried 1282, Panic 268) | – | – | Root `GrumbleMouth` holds 4 sibling meshes centred on the origin, facing +Z: `Mouth_Smug` (lopsided smirk), `Mouth_Frown`, `Mouth_Worried` (wavy grimace + teeth + dark inside), `Mouth_Panic` (open oval scream + jagged teeth + dark inside). Enable one at a time. Each is about 3.4 m wide. Materials: Grumble_Rock, Grumble_MouthInside, Grumble_Teeth. |

Shared Grumble materials: `Grumble_Rock` (#6E657E, roughness 0.85), `Grumble_Sclera`, `Grumble_Iris` (teal #24C6B7, emissive), `Grumble_Pupil`, `Grumble_Glint` (emissive), `Grumble_MouthInside`, `Grumble_Teeth`.

### Previews (`art/models/previews/`)

- **Pip:**
  - `Pip_model_4view.png`
  - `Pip_poses.png` / `Pip_poses_iso.png` (final file, baked poses)
  - `Pip_gamecam.png` (Run, from the game camera about 4 m behind)
  - `Pip_<Clip>_8f.png` × 9 (BoneDry contact sheets)
- **Mossby:**
  - `Mossby_model_4view.png`
  - `Mossby_poses.png` / `_poses_iso.png`
  - `Mossby_<Clip>_8f.png` × 4
- **TinyGrumble:**
  - `TinyGrumble_model_4view.png`
  - `TinyGrumble_poses.png` / `_poses_iso.png`
  - `TinyGrumble_Idle_8f.png`, `TinyGrumble_Happy_8f.png`
- **Grumble kit:**
  - `GrumbleEye_4view.png`
  - `GrumbleBrow_4view.png`
  - `GrumbleMouth_4view.png` (the four mouths are spread along X for the preview only)

## Conventions (verified on the exported files by `verify.py`)

- Metres, glTF Y-up, characters face **+Z**, pivot at the feet centre on the ground (`y_min = 0.0`, XZ centre within 2 cm).
  - The Grumble face pieces are pivoted at their own centre instead.
- Faceted look: per-face flat normals, segment counts 5–16, flat-colour named PBR materials (roughness 0.3–0.9, metallic 0 except Mossby's gold at 0.3), no textures.
  - Emissive is used only on eye shines, gems, crystals and the Grumble iris and glints.
- Every rigged file stores per-clip `extras: {loop, fps: 30}` on its animations.
  - The FK of the rebuilt hierarchy matches BoneDry's world tracks: position error 0.0 m, rotation error ≤ 0.02°.

## Deviations / things to know

1. **BoneDry has no 3D keyframe operator.** Every clip is authored in Python (`art/models/src/tools/anim.py`: FK, 2-bone IK, ear spring dynamics) and written as BVH. BoneDry then applies it with `load_bvh` → `clean_mocap(loop_blend)` → `retarget` → `pack_clips`.
2. **BoneDry's `.unity.glb` exporter** writes a flat bone list (the parent is only stored in extras), one mesh per part, smoothed normals, and drops alpha and emissive. `rigfix.py` post-processes the BoneDry file:
   - rebuilds the bone hierarchy and converts all keys to local;
   - re-orients ToolSocket;
   - applies per-part weight rules (rigid head pieces, leg and arm zones that stop belly and shirt creasing);
   - re-flattens normals;
   - merges parts into `<Name>_LOD0` / `<Name>_LOD1` with one shared skin;
   - restores alpha BLEND and emissive.
3. **The LODs are two sibling skinned meshes** (`*_LOD0`, `*_LOD1`) under the root. Unity needs a LODGroup set up at import, or by code.
4. **The avatar json is BoneDry's Generic avatar**, which has a single `loop_time` flag. Use the per-clip loop flags in the glb animation extras (or the table above) for Animator loop settings.
5. **Mossby has more bones than asked for.** It has leg bones (UpperLeg/LowerLeg/Foot) beyond the requested Root/Hips/Spine/Chest/Head/arms, so its feet stay planted. It also has the extra toggleable `Mossby_HeldGem` node.
6. **The face kit and TinyGrumble differ from the Pip/Mossby pattern.**
   - The face kit glbs are static: they have no LOD and hullyeah only does cleanup, with no decimation needed because they are already under budget.
   - `static_fix.py` re-applies Sculta's node pivots, because hullyeah flattens the node hierarchy.
   - TinyGrumble is a skinned `.glb` (named as briefed) with no LOD1.
7. **Rigged files carry no UVs** (BoneDry drops them). This doesn't matter for the flat-colour materials.
8. **`art/models/previews/` is shared with the props pipeline.** Rerun the build scripts if any character previews go missing.
