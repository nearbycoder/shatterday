using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// What one tool hit looks and sounds like (pass 83). Every tool has its own signature, so an upgrade shows in a
    /// still and is heard, not only read in the numbers (eval18: "the hammer frames dig the same as the pick"):
    /// <list type="bullet">
    /// <item>Pebble Pick: a sharp tap. A spray of white-hot sparks, small chips, a little dust.</item>
    /// <item>Thumper Hammer: a slam. Big chunks, a crisp dust ring racing over the face, a dust cloud that hangs.</item>
    /// <item>Twirly Drill: a grind. A spiral of hot sparks and a cone of fine grit, an orange friction glow.</item>
    /// <item>Sunbeam Laser / Plasma Whisk: a burn. A white-hot (or violet) molten spot, embers, smoke curling up.</item>
    /// <item>Bumblebee Swarm: little pops. Orange flashes, puffs and shards where each bee lands.</item>
    /// </list>
    /// Every hit, whatever the tool, throws lit chips in the face's own colour, a rock-dust puff that hangs for about a
    /// second, and leaves a fresh mark (FX.DigScar). Everything is pooled: no allocation per hit.
    /// </summary>
    public static class HitFx
    {
        /// <param name="n">toward the muzzle (chips fly back at the tool and the lens)</param>
        /// <param name="face">the rock face's normal (rings and the dust lie on the face)</param>
        public static void Play(VoxelWorld world, ThirdPersonCamera rig, GameSession session, Vector3 point, Vector3 n, Vector3 face,
            Vector3 muzzle, bool crit, byte rockMat, float rockRemoved, float totalRemoved, byte richOre, float oreUnits)
        {
            if (face.sqrMagnitude < 0.5f || Vector3.Dot(face, n) < 0f) face = n;
            var tool = session.CurrentTool;
            string kind = tool.kind, id = tool.id;
            bool hammer = id == "thumper_hammer";
            bool drill = kind == "drill", beam = kind == "beam", swarm = kind == "swarm";
            bool plasma = id == "plasma_whisk";
            float radius = session.ToolRadius;

            // the face's own colour, as the mesher painted it (province tint and wear), not the bare palette colour
            Color32 baseRock = VoxelMaterials.Get(rockMat != 0 ? rockMat : VoxelMaterials.Grumblestone).color;
            Color32 rc = FX.RockTint(world, point, baseRock, out float ao);
            Color rcol = rc;
            // dust is unlit, so it takes the spot's light here, roughly as the terrain shader lights the rock round it:
            // the cell's baked openness (pits and tunnels go dark), whether the sun reaches it (one voxel ray per hit),
            // and the cool violet of the shade where it doesn't. The rock's painted colour alone, unlit, read as a
            // glowing peach blob in tunnels in the bot film, brighter and warmer than the walls round it.
            bool sun = !world.RaycastVoxels(point + face * 0.6f, -SceneDressing.SunDir, 40f, out _, out _);
            float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.85f, ao));
            var shade = new Color(0.52f, 0.5f, 0.72f) * Mathf.Lerp(0.55f, 1f, open);
            var light = Color.Lerp(shade, new Color(0.84f, 0.8f, 0.76f), sun ? open : 0f);
            var dust = new Color(rcol.r * light.r, rcol.g * light.g, rcol.b * light.b, 1f);

            // ── what every hit throws ──
            if (rockMat != 0 || oreUnits > 0f)
            {
                int chips = Mathf.Clamp((int)(totalRemoved * 6) + 5, 5, 16);
                if (hammer) FX.Debris(point + n * 0.2f, n, rc, chips + 4, 3.8f, 0.28f);
                else if (drill) FX.Grit(point + n * 0.15f, n, rc, chips + 4, 4.6f, 6f, 0.12f);
                else if (beam) FX.Debris(point + n * 0.2f, n, rc, Mathf.Max(3, chips / 2), 2.4f, 0.11f);
                else FX.Debris(point + n * 0.2f, n, rc, chips, 3.1f, 0.2f);
                // ...and real stones knocked out of the face that tumble and settle (chips alone were "a few specks")
                FX.Chunks(point + n * 0.15f, n, rc, hammer ? 4 : beam || drill ? 1 : 2, hammer ? 0.46f : drill ? 0.24f : 0.3f);
            }
            // a rock-dust puff that billows and hangs (thin near the lens: thick dust over Pip turned the hero into a ghost)
            if (!beam || Random.value < 0.4f)
            {
                var d = dust; d.a = hammer ? 0.5f : 0.38f;
                var dn = (face + n).normalized;
                FX.Dust(point + dn * 0.3f, dn, d, hammer ? 5 : drill ? 2 : 3, hammer ? 0.9f : drill ? 0.5f : 0.55f,
                        hammer ? 1.5f : 1.15f, hammer ? 1.6f : 1.0f);
            }
            // the bite leaves a fresh mark: a darker hollow and, for a second, a cooling ember at its heart
            FX.DigScar(point, radius);

            // ── each tool's own signature ──
            if (hammer)
            {
                // a slam: a crisp dust ring races over the face, a low dust ring rolls out, the view jolts
                // (on the face, not facing the muzzle: turned toward the tool the rings stood up round Pip as halos)
                // (the ring is additive, so it keeps a pale dust colour: the shaded puff colour added almost nothing)
                var ring = Color.Lerp(rcol, new Color(0.95f, 0.91f, 0.86f), 0.5f) * Mathf.Lerp(0.6f, 1f, open); ring.a = 0.55f;
                FX.ShockRing(point + face * 0.18f, face, 0.25f, radius * 1.35f, ring, 0.35f);
                ring.a = 0.5f;
                FX.Ring(point + face * 0.1f, face, radius * 1.3f, ring, 12);
                FX.Flash(point + n * 0.2f, new Color(1f, 0.85f, 0.65f, 0.5f), 1.2f, 0.08f);
                FX.HotStreaks(point + n * 0.1f, n, 3, 7f, 0.08f);
                FX.DigGlow(point, new Color(1f, 0.6f, 0.3f), 0.55f);
                Sfx.Play("hammer_thump", 0.9f, Random.Range(0.84f, 0.95f));
                Sfx.Play("rock_crumble", 0.55f, Random.Range(0.75f, 0.9f), 0.12f);
                rig.Kick(-n, 0.09f); rig.Shake(0.12f);
            }
            else if (drill)
            {
                // a grind: a spiral of hot sparks round the bit, an orange friction glow
                FX.Swirl(point + n * 0.12f, n, new Color32(255, 196, 92, 255), 8, 3.6f, 6.5f);
                FX.DigGlow(point, new Color(1f, 0.52f, 0.2f), 0.6f);
                Sfx.Play("rock_crumble", 0.32f, Random.Range(1.45f, 1.7f), 0.18f);
                rig.Kick(-n, 0.015f); rig.Shake(0.02f);
            }
            else if (beam)
            {
                // a burn: a molten spot, embers spitting, smoke curling up off the cut
                var hot = plasma ? new Color(0.8f, 0.55f, 1f, 0.7f) : new Color(1f, 0.78f, 0.4f, 0.7f);
                FX.Flash(point + n * 0.1f, hot, 1.0f, 0.1f);
                FX.Swirl(point + n * 0.08f, n, plasma ? new Color32(214, 150, 255, 255) : new Color32(255, 150, 70, 255), 4, 2.6f, 1.4f);
                FX.DigGlow(point, plasma ? new Color(0.75f, 0.45f, 1f) : new Color(1f, 0.8f, 0.45f), 0.5f);
                if (Random.value < 0.5f)
                {
                    var smoke = plasma ? new Color(0.36f, 0.3f, 0.44f, 0.5f) : new Color(0.3f, 0.27f, 0.28f, 0.5f);
                    FX.Smoke(point + n * 0.3f, n, smoke, 0.55f, 1.3f, 1.1f);
                }
                if (plasma) FX.Flash(point + n * 0.25f + Random.insideUnitSphere * 0.3f, new Color(0.85f, 0.6f, 1f, 0.6f), 0.45f, 0.25f);
                Sfx.Play("rock_crumble", 0.22f, Random.Range(1.8f, 2.1f), 0.22f);
                rig.Shake(0.015f);
            }
            else if (swarm)
            {
                // little pops where the bees land
                FX.Flash(point + n * 0.2f, new Color(1f, 0.62f, 0.28f, 0.8f), 1.1f, 0.12f);
                FX.HotStreaks(point + n * 0.1f, n, 4, 8f, 0.07f);
                Sfx.Play("swarm_launch", 0.5f, Random.Range(0.94f, 1.07f));
                Sfx.Play("swarm_impact", 0.6f, Random.Range(0.94f, 1.07f));
                rig.Shake(0.03f);
            }
            else
            {
                // the pick: a sharp tap, metal on stone, a spray of white-hot sparks that streak off the strike
                FX.Flash(point + n * 0.15f, new Color(1f, 0.92f, 0.75f, 0.6f), 0.75f, 0.08f);
                FX.HotStreaks(point + n * 0.1f, n, 8, 9.5f, 0.08f);
                FX.DigGlow(point, new Color(1f, 0.62f, 0.32f), 0.4f);
                Sfx.Play("pick_tap", 0.8f, Random.Range(0.98f, 1.12f));
                rig.Kick(-n, 0.035f); rig.Shake(0.03f);
            }
            if (beam || swarm)
                FX.Shot(muzzle, point, plasma ? new Color(0.8f, 0.5f, 1f) : new Color(1f, 0.92f, 0.45f), 0.06f, beam ? 0.14f : 0.12f, null);
            if (totalRemoved > 1.2f && !hammer) Sfx.Play("rock_crumble", 0.5f, 1f, 0.15f);

            // ── a vein breaking open: glowing splinters in the ore's colour, a flash, a little kick ──
            if (richOre != 0 && oreUnits > 0.2f)
            {
                var oc = VoxelMaterials.DisplayColor(richOre);
                Color32 oc32 = oc;
                FX.Shards(point + n * 0.2f, n, oc32, Mathf.Clamp(Mathf.RoundToInt(oreUnits * 2f) + 2, 3, 9), hammer ? 4.2f : 3.4f, 0.15f);
                if (oreUnits >= 1.5f)
                {
                    oc.a = 0.75f;
                    FX.Flash(point + n * 0.25f, oc, Mathf.Lerp(1.2f, 2.2f, Mathf.InverseLerp(1.5f, 6f, oreUnits)), 0.16f);
                    rig.Kick(-n, 0.05f);
                }
            }
            if (crit)
            {
                FX.Puff(point, new Color(1f, 0.85f, 0.4f, 0.9f), 5, 0.3f, 2f, 0.4f, 0.3f);
                FX.Flash(point + n * 0.2f, new Color(1f, 0.8f, 0.35f, 1f), 1.8f, 0.12f);
                FX.ShockRing(point + face * 0.18f, face, 0.2f, radius * 1.3f, new Color(1f, 0.85f, 0.45f, 0.8f), 0.3f);
                rig.Kick(-n, 0.08f);
            }
        }
    }
}
