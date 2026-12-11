using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// What one tool hit looks and sounds like (pass 83, made punchy in pass 95). Every hit knocks chunky lit stones out
    /// of the face that bounce and settle round the hole, pops cel-shaded dust billows, and leaves a fresh mark
    /// (FX.DigScar); each tool has its own signature on top, and the stones and billows grow with every tool up the
    /// ladder (eval19: "typical frames show Pip against huge smooth purple walls with a soft glow and a handful of
    /// shards", "scale debris count and size with tool tier, give each tool its own impact signature"):
    /// <list type="bullet">
    /// <item>Pebble Pick: a sharp tap. A white starburst, a spray of sparks, a few stones and small puffs.</item>
    /// <item>Thumper Hammer: a slam. A big warm starburst, a shock ring and a ring of dust billows rolling out over the
    /// face, big stones, the biggest kick.</item>
    /// <item>Twirly Drill: a grind. A spiral of hot sparks and a cone of grit, pebbles spat out, an orange friction glow.</item>
    /// <item>Buzzy Saw: a shear. A flat rooster tail of sparks thrown sideways off the blade, slabs sliced off the face,
    /// a jet of dust along the cut.</item>
    /// <item>Sunbeam Laser / Plasma Whisk: a burn. Molten slag that glows and cools where it lands, embers, smoke.</item>
    /// <item>Bumblebee Swarm: little pops. Orange stars and stones where each bee lands.</item>
    /// </list>
    /// A breakthrough (the bite opens into a cave, a tunnel or a hollow, or one hit brings down a big chunk) lands
    /// harder: a burst of rubble and dust both ways, a big star, a shock ring, a strong kick and shake.
    /// Everything is pooled: no allocation per hit.
    /// </summary>
    public static class HitFx
    {
        static string _rankId;
        static int _rank;
        static float _lastBreak = -10f;
        static Vector3 _lastBreakAt = new Vector3(1e6f, 1e6f, 1e6f);
        // the tool in hand's usual bite (m³, a running average): a "big chunk" is measured against it
        static string _biteId;
        static float _bite;
        static int _biteN;

        /// <summary>Where the tool in hand sits on the ladder (0 the pick ... 6 the swarm).</summary>
        static int Rank(GameSession session, string id)
        {
            if (ReferenceEquals(id, _rankId)) return _rank;
            _rankId = id; _rank = 0;
            var tools = session.Data.tools;
            for (int k = 0; k < tools.Length; k++) if (tools[k].id == id) { _rank = k; break; }
            return _rank;
        }

        /// <param name="n">toward the muzzle (stones fly back at the tool and the lens)</param>
        /// <param name="face">the rock face's normal (rings and the dust lie on the face)</param>
        public static void Play(VoxelWorld world, ThirdPersonCamera rig, GameSession session, Vector3 point, Vector3 n, Vector3 face,
            Vector3 muzzle, bool crit, byte rockMat, float rockRemoved, float totalRemoved, byte richOre, float oreUnits)
        {
            if (face.sqrMagnitude < 0.5f || Vector3.Dot(face, n) < 0f) face = n;
            FX.Bind(world);
            var tool = session.CurrentTool;
            string kind = tool.kind, id = tool.id;
            bool hammer = id == "thumper_hammer";
            bool saw = id == "buzzy_saw";
            bool drill = kind == "drill" && !saw, beam = kind == "beam", swarm = kind == "swarm";
            bool plasma = id == "plasma_whisk";
            float radius = session.ToolRadius;
            int rank = Rank(session, id);
            // every tool up the ladder throws bigger stones and more of them
            float grow = 1f + 0.12f * rank, more = 1f + 0.15f * rank;
            var up = world ? (point - world.Center).normalized : face;
            var cam = rig ? rig.transform : null;

            // the face's own colour, as the mesher painted it (province tint and wear), not the bare palette colour
            Color32 baseRock = VoxelMaterials.Get(rockMat != 0 ? rockMat : VoxelMaterials.Grumblestone).color;
            Color32 rc = FX.RockTint(world, point, baseRock, out float ao);
            Color rcol = rc;
            // the soft dust is unlit, so it takes the spot's light here, roughly as the terrain shader lights the rock
            // round it: the cell's baked openness, whether the sun reaches it (one voxel ray per hit), and the cool violet
            // of the shade where it doesn't (pass 83: the painted colour alone read as a glowing peach blob in tunnels).
            // The toon billows and the stones are lit by the shader itself.
            bool sun = !world.RaycastVoxels(point + face * 0.6f, -SceneDressing.SunDir, 40f, out _, out _);
            float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.85f, ao));
            // (pass 101: the drawn dust takes the same light as the billows, handed on so they cost no second ray)
            var light = FX.LightOf(ao, sun);
            FX.PrimeLight(point, light);
            var billow = FX.DustOf(rcol);
            var dust = new Color(billow.r * light.r, billow.g * light.g, billow.b * light.b, 1f);
            var dn = (face + n).normalized;
            // the blade's sweep: across the face, toward the lens's right (a sheet of sparks seen edge-on is a line)
            var across = Vector3.ProjectOnPlane(cam ? cam.right : Vector3.Cross(up, n), face);
            across = across.sqrMagnitude > 0.01f ? across.normalized : Vector3.Cross(face, up).normalized;
            bool rock = rockMat != 0 || oreUnits > 0f;

            // ── what every hit throws: small chips (fast specks) and stones that bounce and settle ──
            if (rock)
            {
                int chips = Mathf.Clamp((int)(totalRemoved * 6) + 5, 5, 16);
                if (hammer) FX.Debris(point + n * 0.2f, n, rc, chips + 4, 3.8f, 0.28f);
                else if (drill || saw) FX.Grit(point + n * 0.15f, n, rc, chips + 2, 4.6f, saw ? 2f : 6f, 0.12f);
                else if (beam) FX.Debris(point + n * 0.2f, n, rc, Mathf.Max(3, chips / 2), 2.4f, 0.11f);
                else FX.Debris(point + n * 0.2f, n, rc, chips, 3.1f, 0.2f);

                if (hammer) FX.Rubble(point + n * 0.2f, dn, up, rc, Mathf.RoundToInt(4 * more), 0.34f * grow, 4.4f);
                else if (saw) FX.Rubble(point + n * 0.15f, (across + n * 0.6f).normalized, up, rc, Mathf.RoundToInt(2 * more), 0.36f * grow, 4.8f, 2.4f, 0f, 0.32f, 0.4f);
                else if (drill) FX.Rubble(point + n * 0.15f, n, up, rc, Mathf.RoundToInt(1.4f * more), 0.2f * grow, 3.4f, 2.2f);
                else if (beam) FX.Rubble(point + n * 0.15f, n, up, plasma ? new Color32(214, 140, 255, 255) : new Color32(255, 150, 60, 255),
                                         2, 0.2f * grow, 3f, 2.4f, plasma ? 0.55f : 0.7f);
                else if (swarm) FX.Rubble(point + n * 0.2f, n, up, rc, 2, 0.24f * grow, 3.8f);
                else FX.Rubble(point + n * 0.2f, dn, up, rc, 2, 0.24f, 3.8f);
            }
            // a rock-dust haze that hangs a moment (thin near the lens: thick dust over Pip turned the hero into a ghost)
            if (!beam || Random.value < 0.4f)
            {
                var d = dust; d.a = hammer ? 0.4f : 0.28f;
                FX.Dust(point + dn * 0.3f, dn, d, hammer ? 4 : 2, hammer ? 0.85f : 0.5f, hammer ? 1.4f : 1.0f, hammer ? 1.6f : 1.0f);
            }
            // the bite leaves a fresh mark: a darker hollow and, for a second, a cooling ember at its heart
            FX.DigScar(point, radius);

            // ── each tool's own signature ──
            if (hammer)
            {
                // a slam: a big warm star, a crisp ring racing over the face, dust billows rolling out, the view jolts
                // (on the face, not facing the muzzle: turned toward the tool the rings stood up round Pip as halos)
                var ring = Color.Lerp(rcol, new Color(0.95f, 0.91f, 0.86f), 0.5f) * Mathf.Lerp(0.6f, 1f, open); ring.a = 0.5f;
                FX.ShockRing(point + face * 0.18f, face, 0.25f, radius * 1.35f, ring, 0.35f);
                FX.Star(point + n * 0.35f, new Color(1f, 0.88f, 0.66f, 0.95f), 1.25f * grow, 0.12f);
                FX.PuffRing(point + face * 0.1f, face, billow, Mathf.RoundToInt(6 * more), 0.5f * grow, 3.4f, 0.8f);
                FX.HotStreaks(point + n * 0.1f, n, 4, 7f, 0.08f);
                FX.DigGlow(point, new Color(1f, 0.6f, 0.3f), 0.22f);
                Sfx.Play("hammer_thump", 0.9f, Random.Range(0.84f, 0.95f));
                Sfx.Play("rock_crumble", 0.55f, Random.Range(0.75f, 0.9f), 0.12f);
                rig.Kick(-n, 0.1f); rig.Shake(0.13f);
            }
            else if (saw)
            {
                // a shear: a flat rooster tail of sparks thrown off the blade, slabs sliced off, a jet of dust along the cut
                FX.SparkFan(point + n * 0.12f, n, across, Mathf.RoundToInt(12 * more), 13f, 0.09f, new Color(1f, 0.9f, 0.6f, 1f));
                FX.Star(point + n * 0.25f, new Color(1f, 0.95f, 0.82f, 0.9f), 0.6f * grow, 0.08f);
                FX.PuffBalls(point + n * 0.25f, (across + n * 0.5f).normalized, billow, 2, 0.42f * grow, 3.6f, 0.65f, 0.35f);
                FX.DigGlow(point, new Color(1f, 0.62f, 0.3f), 0.2f);
                Sfx.Play("rock_crumble", 0.3f, Random.Range(1.25f, 1.4f), 0.18f);
                Sfx.Play("pick_tap", 0.22f, Random.Range(1.5f, 1.7f), 0.2f);
                rig.Kick(-n, 0.025f); rig.Shake(0.04f);
            }
            else if (drill)
            {
                // a grind: a spiral of hot sparks round the bit, grit and pebbles spat out, an orange friction glow
                FX.Swirl(point + n * 0.12f, n, new Color32(255, 196, 92, 255), 8, 3.6f, 6.5f);
                if (Random.value < 0.6f) FX.Star(point + n * 0.2f, new Color(1f, 0.72f, 0.4f, 0.85f), 0.5f * grow, 0.08f);
                FX.PuffBalls(point + n * 0.2f, n, billow, 2, 0.32f * grow, 2.2f, 0.6f, 0.6f);
                FX.DigGlow(point, new Color(1f, 0.52f, 0.2f), 0.3f);
                Sfx.Play("rock_crumble", 0.32f, Random.Range(1.45f, 1.7f), 0.18f);
                rig.Kick(-n, 0.015f); rig.Shake(0.025f);
            }
            else if (beam)
            {
                // a burn: a molten spot, slag that glows and cools where it lands, embers spitting, smoke curling up
                var hot = plasma ? new Color(0.8f, 0.55f, 1f, 0.6f) : new Color(1f, 0.78f, 0.4f, 0.6f);
                FX.Flash(point + n * 0.1f, hot, 0.8f, 0.1f);
                FX.Swirl(point + n * 0.08f, n, plasma ? new Color32(214, 150, 255, 255) : new Color32(255, 150, 70, 255), 5, 2.6f, 1.4f);
                FX.DigGlow(point, plasma ? new Color(0.75f, 0.45f, 1f) : new Color(1f, 0.8f, 0.45f), 0.45f);
                if (Random.value < 0.5f)
                    FX.PuffBalls(point + n * 0.35f, (n + up).normalized, plasma ? new Color(0.42f, 0.36f, 0.5f) : new Color(0.4f, 0.36f, 0.36f), 1, 0.45f * grow, 1.4f, 1.1f, 0.3f);
                if (plasma) FX.Flash(point + n * 0.25f + Random.insideUnitSphere * 0.3f, new Color(0.85f, 0.6f, 1f, 0.6f), 0.45f, 0.25f);
                Sfx.Play("rock_crumble", 0.22f, Random.Range(1.8f, 2.1f), 0.22f);
                rig.Shake(0.015f);
            }
            else if (swarm)
            {
                // little pops where the bees land
                FX.Star(point + n * 0.25f, new Color(1f, 0.66f, 0.32f, 0.9f), 0.7f * grow, 0.1f);
                FX.PuffBalls(point + n * 0.2f, n, billow, 2, 0.4f * grow, 2.4f, 0.6f);
                FX.HotStreaks(point + n * 0.1f, n, 4, 8f, 0.07f);
                Sfx.Play("swarm_launch", 0.5f, Random.Range(0.94f, 1.07f));
                Sfx.Play("swarm_impact", 0.6f, Random.Range(0.94f, 1.07f));
                rig.Shake(0.03f);
            }
            else
            {
                // the pick: a sharp tap, metal on stone: a white starburst and a spray of sparks off the strike
                FX.Star(point + n * 0.3f, new Color(1f, 0.95f, 0.8f, 0.9f), 0.8f, 0.1f);
                FX.HotStreaks(point + n * 0.1f, n, 8, 9.5f, 0.08f);
                FX.PuffBalls(point + n * 0.2f, dn, billow, 2, 0.28f, 2f, 0.6f);
                FX.DigGlow(point, new Color(1f, 0.62f, 0.32f), 0.16f);
                Sfx.Play("pick_tap", 0.8f, Random.Range(0.98f, 1.12f));
                rig.Kick(-n, 0.04f); rig.Shake(0.035f);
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
                    var os = Color.Lerp(oc, Color.white, 0.45f); os.a = 0.9f;
                    FX.Star(point + n * 0.4f, os, 1.1f * grow, 0.12f);
                    rig.Kick(-n, 0.05f);
                }
            }
            if (crit)
            {
                FX.Star(point + n * 0.4f, new Color(1f, 0.85f, 0.45f, 1f), 1.6f * grow, 0.14f);
                FX.Flash(point + n * 0.2f, new Color(1f, 0.8f, 0.35f, 0.8f), 1.4f, 0.12f);
                FX.ShockRing(point + face * 0.18f, face, 0.2f, radius * 1.3f, new Color(1f, 0.85f, 0.45f, 0.8f), 0.3f);
                rig.Kick(-n, 0.08f);
            }

            // ── a breakthrough: the bite opens into a cave, a tunnel or a hollow, or one hit brings down a big chunk ──
            if (!ReferenceEquals(id, _biteId)) { _biteId = id; _bite = totalRemoved; _biteN = 0; }
            if (rock && world && Time.time - _lastBreak > 2.5f)
            {
                // big for this tool: well over its usual bite (the saw's ordinary cut is over 2.2 m³, and a fixed
                // threshold fired 62 "breakthroughs" in a 2-day saw run, pass 95's third bot film)
                bool bigChunk = _biteN >= 6 && totalRemoved >= Mathf.Max(BigChunk, _bite * 2.6f);
                bool cavity = false;
                if (!bigChunk && rockRemoved > 0.1f && (point - _lastBreakAt).sqrMagnitude > 3.5f * 3.5f)
                {
                    // open air just behind the bite, along the dig, for a metre or more, with rock over it: a cave, a
                    // tunnel or a geode's hollow, not the sky (sampled at three depths: a 1 m hollow is a hollow too)
                    var into = -n;
                    int air = 0; Vector3 first = point;
                    for (int k = 0; k < 3; k++)
                    {
                        var q = point + into * (radius + 0.35f + 0.55f * k);
                        if (world.SampleDensity(q) < VoxelWorld.Iso * 0.5f) { if (air == 0) first = q; air++; }
                        else if (air > 0) break;
                    }
                    if (air >= 2) cavity = world.RaycastVoxels(first, (first - world.Center).normalized, 9f, out _, out _);
                }
                if (bigChunk || cavity)
                {
                    _lastBreak = Time.time; _lastBreakAt = point;
                    Telemetry.Count(cavity ? "breakCavity" : "breakChunk");
                    Breakthrough(rig, point, n, face, up, rc, billow, radius, grow, cavity);
                }
            }
            if (rock) { _bite = _biteN == 0 ? totalRemoved : Mathf.Lerp(_bite, totalRemoved, 0.08f); _biteN++; }
        }

        /// <summary>One hit that removes at least this much (m³), and 2.6 times the tool's usual bite, is a big chunk coming down.</summary>
        public const float BigChunk = 2.2f;

        static void Breakthrough(ThirdPersonCamera rig, Vector3 point, Vector3 n, Vector3 face, Vector3 up, Color32 rc, Color billow,
            float radius, float grow, bool cavity)
        {
            // rubble bursts out of the face, and (into a cave) tumbles in on the far side too
            FX.Rubble(point + n * 0.3f, n, up, rc, 6, 0.38f * grow, 5.4f, 3f, 0f, 1f, 1.1f);
            if (cavity) FX.Rubble(point - n * (radius + 0.4f), -n, up, rc, 4, 0.34f * grow, 3.2f, 3f);
            // (fewer and smaller than the first build's: round Pip's feet on a dig down they hid the hero, 05_mining)
            FX.PuffBalls(point + n * 0.4f, (n + up * 0.4f).normalized, billow, 4, 0.55f * grow, 3.4f, 0.9f, 0.7f);
            FX.PuffRing(point + face * 0.15f, face, billow, 7, 0.45f * grow, 4.4f, 0.8f);
            FX.Star(point + n * 0.5f, new Color(1f, 0.9f, 0.7f, 1f), 1.6f * grow, 0.16f);
            FX.ShockRing(point + face * 0.2f, face, 0.3f, radius * 2.4f, new Color(1f, 0.93f, 0.82f, 0.75f), 0.45f);
            Sfx.Play("rock_crumble", 0.9f, Random.Range(0.62f, 0.72f));
            Sfx.Play("hammer_thump", 0.7f, 0.7f, 0.05f);
            Sfx.Play("grumble_rumble", 0.3f, 1.35f);
            if (rig) { rig.Kick(-n, 0.22f); rig.Shake(0.3f); }
        }
    }
}
