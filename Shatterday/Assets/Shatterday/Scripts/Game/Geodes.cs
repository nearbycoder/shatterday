using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// Jackpot geodes: small hollow pockets lined with crystal, 2–5 m under the crust and a short walk from
    /// every landing pad. Breaking into the lining "cracks" the geode. It spills a cache of rarer ore into the pouch
    /// (Starjam near the surface, so a first-week player meets gold long before the drill), with a big moment.
    /// A rock hit next to an uncracked geode "sounds hollow", and the scanner pings them, so they can be found
    /// by ear or by eye. Geodes are stamped once per new asteroid and live in the save (<see cref="SaveState.geodes"/>).
    /// Used by the real game and by <c>EconomySim</c>, so the balance numbers include them.
    /// </summary>
    public static class Geodes
    {
        public const int PerSite = 2;
        public const float Shell = 1.0f;          // thickness of the crystal lining, metres
        public const float HollowHint = 2.6f;     // hits this close to the lining "sound hollow"

        /// <summary>Carves the geodes for a fresh asteroid (after the pads are stamped, before meshing).</summary>
        public static void Stamp(VoxelWorld w, SaveState s)
        {
            s.geodes.Clear();
            var rng = new System.Random(s.seed * 4481 + 17);
            float R() => (float)rng.NextDouble();
            for (int site = 0; site < s.pads.Count && site < s.padUps.Count; site++)
            {
                var up = s.padUps[site].normalized;
                var t0 = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                float az0 = R() * 360f;
                for (int k = 0; k < PerSite; k++)
                {
                    // the first landing's first geode is the day-1 jackpot (pass 104; eval20: "put the request geode in
                    // reach within about 20 s", where the bot reached it at 85 s): 7.5-9° out (≈ 7-9 m, a few steps
                    // past the pad's rim), on ground level with the pad, under a thin soft lid. The others: 11–24° round
                    // the rock (≈ 11–23 m), opposite sides, 2-4.5 m down. (The same rolls either way, so the rest don't move.)
                    bool first = site == 0 && k == 0;
                    float a01 = R();
                    float ang = (first ? Mathf.Lerp(7.5f, 9f, a01) : Mathf.Lerp(11f, 24f, a01)) * Mathf.Deg2Rad;
                    float az = az0 + k * 180f + Mathf.Lerp(-40f, 40f, R());
                    var tangent = Quaternion.AngleAxis(az, up) * t0;
                    var dir = (up * Mathf.Cos(ang) + tangent * Mathf.Sin(ang)).normalized;
                    var surf = w.SurfacePoint(dir);
                    if (first) LevelWithPad(w, s.pads[site] - up * 0.5f, up, t0, az, ang, ref dir, ref surf);
                    if ((surf - w.Center).sqrMagnitude < 1f) continue;
                    float r01 = R(), c01 = R();
                    float radius = first ? 2.5f : Mathf.Lerp(2.1f, 2.7f, r01);
                    // rock above the lining. Day 1's: bot_t1 (a 1.1-1.5 m lid, down a slope 5 m under the pad) hovered
                    // 4-7 m off it from t=29 to t=78 and cracked it with 19 s of air left
                    float cover = first ? Mathf.Lerp(0.6f, 0.9f, c01) : Mathf.Lerp(2.0f, 4.5f, c01);
                    var centre = surf - dir * (cover + radius);
                    byte lining = k == 0 ? VoxelMaterials.Pebblite : VoxelMaterials.Rustroot;
                    Carve(w, centre, radius, lining);
                    if (first)
                    {
                        SoftCover(w, centre, dir, radius, cover);
                        var padGround = s.pads[site] - up * 0.5f;
                        Debug.Log($"[SHATTERDAY] day-1 geode: {Vector3.Distance(surf, padGround):0.0} m from the pad, lid {cover:0.0} m, " +
                                  $"ground {(surf - w.Center).magnitude - (padGround - w.Center).magnitude:+0.0;-0.0} m against the pad");
                    }
                    s.geodes.Add(new GeodeState { pos = centre, radius = radius, material = lining, cache = VoxelMaterials.Starjam });
                }
            }
        }

        /// <summary>
        /// Swings day 1's geode round the pad to where the ground is level with it (bot_t1: the rolled spot lay down a
        /// slope, "GEODE 9m down" from beside the pad, and the walk in was a dig through the hillside). Tries twelve
        /// bearings from the rolled one; keeps the rolled one if it's already within 0.8 m of the pad's height. No
        /// random rolls, so nothing else moves.
        /// </summary>
        static void LevelWithPad(VoxelWorld w, Vector3 padGround, Vector3 up, Vector3 t0, float az, float ang, ref Vector3 dir, ref Vector3 surf)
        {
            float padR = (padGround - w.Center).magnitude;
            float best = float.MaxValue; Vector3 bDir = dir, bSurf = surf;
            for (int j = 0; j < 12; j++)
            {
                var tg = Quaternion.AngleAxis(az + j * 30f, up) * t0;
                var d = (up * Mathf.Cos(ang) + tg * Mathf.Sin(ang)).normalized;
                var sp = w.SurfacePoint(d);
                if ((sp - w.Center).sqrMagnitude < 1f) continue;
                // the spot itself, and no ridge or gully on the walk out to it
                var mid = w.SurfacePoint((up * Mathf.Cos(ang * 0.6f) + tg * Mathf.Sin(ang * 0.6f)).normalized);
                float score = Mathf.Abs((sp - w.Center).magnitude - padR) + 0.5f * Mathf.Abs((mid - w.Center).magnitude - padR);
                if (j == 0 && score < 0.8f) return;
                if (score < best) { best = score; bDir = d; bSurf = sp; }
            }
            dir = bDir; surf = bSurf;
        }

        static void Carve(VoxelWorld w, Vector3 centreWorld, float radius, byte lining)
        {
            var c = w.WorldToVoxel(centreWorld);
            float rv = radius / w.voxelSize, inner = rv - Shell / w.voxelSize;
            int r = Mathf.CeilToInt(rv) + 1;
            for (int z = (int)c.z - r; z <= (int)c.z + r; z++)
            for (int y = (int)c.y - r; y <= (int)c.y + r; y++)
            for (int x = (int)c.x - r; x <= (int)c.x + r; x++)
            {
                if (!w.InBounds(x, y, z)) continue;
                float d = Vector3.Distance(new Vector3(x, y, z), c);
                if (d > rv) continue;
                int i = w.Index(x, y, z);
                if (w.Material[i] == VoxelMaterials.Padstone) continue;
                if (d < inner + 0.5f)
                {
                    // the hollow: a smooth density ramp so the inner wall meshes round (iso at d = inner)
                    int want = Mathf.Clamp(Mathf.RoundToInt((0.5f + (d - inner)) * 255f), 0, 255);
                    if (want < w.Density[i]) w.Density[i] = (byte)want;
                }
                if (w.Density[i] == 0) { w.Material[i] = 0; continue; }
                w.Material[i] = lining;
            }
        }

        /// <summary>
        /// The day-1 geode's lid: nothing the Pebble Pick can't cut between the grass and the lining (a Starjam vein over
        /// eval20's day-1 geode read "Starjam: too hard!" and cost the bot 50 s), and a Rustroot vein with Frostcandy
        /// round it, so digging in pays all the way down. Deterministic: the sim stamps the same rock.
        /// </summary>
        static void SoftCover(VoxelWorld w, Vector3 centreWorld, Vector3 dir, float radius, float cover)
        {
            var top = centreWorld + dir * radius;
            var c = w.WorldToVoxel(top + dir * (cover * 0.5f));
            var axis = dir.normalized;
            float lat = 2.6f / w.voxelSize, half = (cover * 0.5f + 1.2f) / w.voxelSize;
            int r = Mathf.CeilToInt(Mathf.Max(lat, half)) + 1;
            var vein = w.WorldToVoxel(top + axis * (cover * 0.45f));
            var gc = w.WorldToVoxel(centreWorld);
            float keep = (radius + 0.2f) / w.voxelSize;
            for (int z = (int)c.z - r; z <= (int)c.z + r; z++)
            for (int y = (int)c.y - r; y <= (int)c.y + r; y++)
            for (int x = (int)c.x - r; x <= (int)c.x + r; x++)
            {
                if (!w.InBounds(x, y, z)) continue;
                var p = new Vector3(x, y, z);
                var d = p - c;
                float along = Vector3.Dot(d, axis);
                if (Mathf.Abs(along) > half || (d - axis * along).magnitude > lat) continue;
                int i = w.Index(x, y, z);
                byte m = w.Material[i];
                if (w.Density[i] == 0 || m == VoxelMaterials.Padstone || (p - gc).magnitude < keep) continue;   // (the lining stays the lining)
                if (VoxelMaterials.Get(m).hardness > 1) w.Material[i] = VoxelMaterials.IsOre(m) ? VoxelMaterials.Frostcandy : VoxelMaterials.Fluffstone;
                // a fat Rustroot vein in the lid, Frostcandy round its edge
                float dv = Vector3.Distance(p, vein) * w.voxelSize;
                if (dv < 1.5f) w.Material[i] = VoxelMaterials.Rustroot;
                else if (dv < 2.3f && ((x * 7 + y * 13 + z * 5) & 3) != 0) w.Material[i] = VoxelMaterials.Frostcandy;
            }
        }

        /// <summary>Units of cached ore a geode spills when it cracks.</summary>
        public static float CacheUnits(GeodeState g) => Mathf.Round(4f + g.radius * 2.5f);

        /// <summary>
        /// Call after a dig has been applied. If it bit into an uncracked geode's lining, marks the geode cracked,
        /// adds its cache to the pouch and returns its index (otherwise -1).
        /// </summary>
        public static int TryCrack(GameSession s, Vector3 point, DigResult r, out float cacheUnits)
        {
            cacheUnits = 0;
            var list = s.S.geodes;
            for (int k = 0; k < list.Count; k++)
            {
                var g = list[k];
                if (g.cracked) continue;
                float reach = g.radius + 1.6f;
                if ((point - g.pos).sqrMagnitude > reach * reach) continue;
                if (r.removedByMaterial[g.material] <= 0.01f) continue;
                g.cracked = true;
                cacheUnits = CacheUnits(g);
                // the first geode anyone cracks is a double cache: day 1's jackpot is the moment of the shift (pass 104)
                if (s.S.geodesCracked == 0) cacheUnits *= 2f;
                int ore = s.OreIndexOf(g.cache);
                if (ore >= 0) cacheUnits = s.CollectOre(ore, cacheUnits, false);
                s.S.geodesCracked++;
                s.UpdateRequestProgress();   // Clover's "crack open a hollow geode" completes on the crack itself
                return k;
            }
            return -1;
        }

        /// <summary>Index of an uncracked geode whose lining is within <see cref="HollowHint"/> of the point, or -1.</summary>
        public static int Hollow(GameSession s, Vector3 point)
        {
            var list = s.S.geodes;
            for (int k = 0; k < list.Count; k++)
            {
                var g = list[k];
                if (g.cracked) continue;
                float reach = g.radius + HollowHint;
                if ((point - g.pos).sqrMagnitude < reach * reach) return k;
            }
            return -1;
        }

        /// <summary>Uncracked geodes within range (scanner pings).</summary>
        public static void InRange(GameSession s, Vector3 from, float range, List<Vector3> into)
        {
            into.Clear();
            foreach (var g in s.S.geodes)
                if (!g.cracked && (g.pos - from).sqrMagnitude < range * range) into.Add(g.pos);
        }
    }
}
