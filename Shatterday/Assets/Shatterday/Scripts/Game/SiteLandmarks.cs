using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Voxel;
using Unity.Mathematics;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// Each landing site's own ground (pass 105). The generator keeps its landmarks 30 m off every pad, so all six
    /// sites were the same plain disc ("every shift starts at the same pad with similar views", eval20). Each site but
    /// Nose Ridge (which has the face and two landmarks on its skyline already) now gets something of its own, 11-24 m
    /// round the pad, named for the part of the face it's on:
    /// <list type="bullet">
    /// <item>Left Cheek: a big round mole and freckles, wide dimples showing the darker rock under the skin</item>
    /// <item>Frown Crater: a broken ring of boulders round the pad, a crater's rim to land inside</item>
    /// <item>Brow Peak: a crown of tall pinnacles round the back of the peak (behind the head from the hub)</item>
    /// <item>Chin Hollow: stubble, a field of blunt spikes</item>
    /// <item>Back Bumps: goosebumps, a field of big round boulders</item>
    /// </list>
    /// The landing shot looks across the pad at it (<see cref="Focus"/>), and Pip steps out facing it.
    /// Only the live game's world (WorldBuilder): the headless economy sim builds its own Grumble from the seed alone,
    /// so its numbers don't move. Every feature leaves gaps to walk through, and is the crust's own soft rock.
    /// </summary>
    public static class SiteLandmarks
    {
        public const float Clear = 10.5f;   // m of plain ground kept round each pad's centre

        public static List<Carve> Carves(GameSession session, float R, Vector3[] keepOut)
        {
            var list = new List<Carve>(128);
            Build(session, R, keepOut, list, null);
            return list;
        }

        static void Build(GameSession session, float R, Vector3[] keepOut, List<Carve> list, Vector3[] focus)
        {
            var plan = AsteroidGenerator.MakePlan(session.S.seed, R, keepOut);
            var sites = session.Data.sites;
            for (int i = 0; i < sites.Length; i++)
            {
                var rng = new System.Random(session.S.seed * 31 + i * 977 + 5);
                var d = (float3)sites[i].Dir;
                int from = list.Count;
                switch (sites[i].id)
                {
                    case "left_cheek": Freckles(rng, d, R, plan, list); break;
                    case "frown_crater": Rim(rng, d, R, plan, list); break;
                    case "brow_peak": Crown(rng, d, R, plan, list); break;
                    case "chin_hollow": Stubble(rng, d, R, plan, list); break;
                    case "back_bumps": Bumps(rng, d, R, plan, list); break;
                }
                if (focus == null || i >= focus.Length) continue;
                // the landing shot's background: the site's first (biggest) feature, at half its height
                if (list.Count > from)
                {
                    var c = list[from];
                    float3 up = math.normalize(c.center);
                    focus[i] = (Vector3)(c.kind == 3 ? c.center + up * c.shell * 0.5f : c.center);
                }
                else focus[i] = Vector3.zero;
            }
        }

        static int _focusSeed = int.MinValue;
        static Vector3[] _focus;

        /// <summary>Where site <paramref name="site"/>'s own landmark stands, in voxel-centred coordinates (add the
        /// world's centre), or false for a site without one. Replayed from the seed, so a loaded game has it too.</summary>
        public static bool Focus(GameSession session, int site, out Vector3 local)
        {
            local = default;
            var sites = session.Data.sites;
            if (site < 0 || site >= sites.Length) return false;
            if (_focus == null || _focusSeed != session.S.seed || _focus.Length != sites.Length)
            {
                var keep = new Vector3[sites.Length];
                for (int i = 0; i < sites.Length; i++) keep[i] = sites[i].Dir;
                _focus = new Vector3[sites.Length];
                Build(session, WorldBuilder.Radius, keep, new List<Carve>(128), _focus);
                _focusSeed = session.S.seed;
            }
            local = _focus[site];
            return local.sqrMagnitude > 1f;
        }

        /// <summary>The line the HUD calls out as Pip steps out of the Teacup (days 2 on: day 1 says one thing at a time).</summary>
        public static string Arrival(SiteDef site) => site.id switch
        {
            "left_cheek" => "LEFT CHEEK · the Grumble's mole and freckles",
            "frown_crater" => "FROWN CRATER · landed inside the rim",
            "brow_peak" => "BROW PEAK · under the Grumble's crown",
            "chin_hollow" => "CHIN HOLLOW · mind the stubble",
            "back_bumps" => "BACK BUMPS · goosebump country",
            _ => site.name.ToUpperInvariant(),
        };

        static float Rand(System.Random rng, float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());

        static void Basis(float3 d, out float3 t1, out float3 t2)
        {
            t1 = math.normalize(math.cross(d, math.abs(d.y) < 0.9f ? new float3(0, 1, 0) : new float3(1, 0, 0)));
            t2 = math.cross(d, t1);
        }

        /// <summary>The direction <paramref name="dist"/> m round the surface from the pad, at bearing <paramref name="ang"/>.</summary>
        static float3 Round(float3 d, float3 t1, float3 t2, float R, float ang, float dist)
        {
            float a = dist / R;
            return math.normalize(d * math.cos(a) + (t1 * math.cos(ang) + t2 * math.sin(ang)) * math.sin(a));
        }

        static float SurfaceR(float3 dd, float R, AsteroidGenerator.Plan plan) => R * (1f + AsteroidShape.Lump(dd, plan.seedOffset));

        /// <summary>Inside one of the seed's crater bowls (a spike there would stand over the floor, in the air).</summary>
        static bool InBowl(float3 p, AsteroidGenerator.Plan plan, float margin)
        {
            foreach (var c in plan.carves)
                if (c.kind == 0 && math.length(p - c.center) < c.radius + margin) return true;
            return false;
        }

        static bool Spaced(List<Carve> list, int from, float3 p, float gap)
        {
            for (int k = from; k < list.Count; k++)
                if (math.length(list[k].center - p) < gap) return false;
            return true;
        }

        /// <summary>The bearing from the pad away from the Grumble's face (things there stay off the hub's view).</summary>
        static float Away(float3 d, float3 t1, float3 t2)
        {
            var face = (float3)(Vector3)Shatterday.Visual.GrumbleFace.FaceDir;
            var away = -face - d * math.dot(-face, d);
            if (math.lengthsq(away) < 1e-4f) return 0f;
            away = math.normalize(away);
            return math.atan2(math.dot(away, t2), math.dot(away, t1));
        }

        // Left Cheek: a big round mole on the side away from the face, and wide freckle dimples 2-3 m deep. They cut
        // through the weathered skin, so each shows the darker rock under it (from the hub too: spots on the cheek)
        static void Freckles(System.Random rng, float3 d, float R, AsteroidGenerator.Plan plan, List<Carve> list)
        {
            Basis(d, out var t1, out var t2);
            int start = list.Count;
            float back = Away(d, t1, t2);
            for (int t = 0; t < 20 && list.Count == start; t++)
            {
                var dd = Round(d, t1, t2, R, back + Rand(rng, -0.9f, 0.9f), Rand(rng, 14f, 17f));
                float rs = SurfaceR(dd, R, plan);
                if (InBowl(dd * rs, plan, 2f)) continue;
                float br = Rand(rng, 3.6f, 4.1f);
                list.Add(new Carve { kind = 4, center = dd * (rs + br * 0.2f), radius = br });
            }
            int freckles = list.Count;
            for (int t = 0; t < 80 && list.Count - freckles < 7; t++)
            {
                var dd = Round(d, t1, t2, R, Rand(rng, 0f, 6.283f), Rand(rng, Clear + 2f, 22f));
                float rs = SurfaceR(dd, R, plan);
                if (InBowl(dd * rs, plan, 1f)) continue;
                float cr = Rand(rng, 4.2f, 5.2f), deep = Rand(rng, 2.0f, 2.8f);
                var c = dd * (rs + cr - deep);
                if (!Spaced(list, start, c, cr * 2f + 1.5f)) continue;
                list.Add(new Carve { kind = 0, center = c, radius = cr });
            }
        }

        // Frown Crater: a ring of boulders 16-19 m out (past the landing shot's lens) with three gaps to walk through
        static void Rim(System.Random rng, float3 d, float R, AsteroidGenerator.Plan plan, List<Carve> list)
        {
            Basis(d, out var t1, out var t2);
            float gap0 = Away(d, t1, t2) + 0.6f;
            int n = 30;
            for (int i = 0; i < n; i++)
            {
                // the first boulder sits opposite a gap, the rim's tallest
                float ang = gap0 + Mathf.PI / 3f + i / (float)n * 6.283f + Rand(rng, -0.05f, 0.05f);
                // three gaps, a third of the way round from each other
                float g = Mathf.Repeat(ang - gap0, 6.283f / 3f);
                if (g < 0.3f) continue;
                var dd = Round(d, t1, t2, R, ang, Rand(rng, 16f, 19f));
                float rs = SurfaceR(dd, R, plan);
                if (InBowl(dd * rs, plan, 1f)) continue;
                float br = i == 0 ? 3.2f : Rand(rng, 2.0f, 2.9f) * (rng.NextDouble() < 0.25 ? 1.2f : 1f);
                list.Add(new Carve { kind = 4, center = dd * (rs + br * 0.2f), radius = br });
            }
        }

        // Brow Peak: five tall pinnacles round the back of the peak, 18-24 m out (past where a curio dive starts its
        // ramp), away from the face: from the hub they stand behind the head
        static void Crown(System.Random rng, float3 d, float R, AsteroidGenerator.Plan plan, List<Carve> list)
        {
            Basis(d, out var t1, out var t2);
            float back = Away(d, t1, t2);
            int start = list.Count;
            for (int t = 0; t < 60 && list.Count - start < 5; t++)
            {
                float ang = back + Rand(rng, -1.5f, 1.5f);
                var dd = Round(d, t1, t2, R, ang, Rand(rng, 18f, 24f));
                float rs = SurfaceR(dd, R, plan);
                if (rs > R * 1.45f - 15f || InBowl(dd * rs, plan, 2f)) continue;
                var c = dd * (rs - 1.5f);
                if (!Spaced(list, start, c, 7f)) continue;
                bool first = list.Count == start;
                list.Add(new Carve { kind = 3, center = c, radius = first ? Rand(rng, 3.2f, 3.6f) : Rand(rng, 2.5f, 3.0f), shell = first ? Rand(rng, 12f, 12.8f) : Rand(rng, 8f, 11f), material = (byte)rng.Next(256) });
            }
        }

        // Chin Hollow: stubble, a field of blunt spikes 4-7 m tall, at least 5.5 m apart (room to walk between)
        static void Stubble(System.Random rng, float3 d, float R, AsteroidGenerator.Plan plan, List<Carve> list)
        {
            Basis(d, out var t1, out var t2);
            int start = list.Count;
            for (int t = 0; t < 200 && list.Count - start < 20; t++)
            {
                bool first = list.Count == start;
                var dd = Round(d, t1, t2, R, Rand(rng, 0f, 6.283f), first ? Rand(rng, 17f, 19f) : Rand(rng, Clear + 0.5f, 23f));
                float rs = SurfaceR(dd, R, plan);
                if (InBowl(dd * rs, plan, 1.5f)) continue;
                var c = dd * (rs - 1f);
                if (!Spaced(list, start, c, 5.5f)) continue;
                list.Add(new Carve { kind = 3, center = c, radius = first ? 2.7f : Rand(rng, 2.1f, 2.5f), shell = first ? 7.5f : Rand(rng, 4f, 7f), material = (byte)rng.Next(256) });
            }
        }

        // Back Bumps: goosebumps, a dozen-odd big round boulders
        static void Bumps(System.Random rng, float3 d, float R, AsteroidGenerator.Plan plan, List<Carve> list)
        {
            Basis(d, out var t1, out var t2);
            int start = list.Count;
            for (int t = 0; t < 140 && list.Count - start < 14; t++)
            {
                bool first = list.Count == start;
                var dd = Round(d, t1, t2, R, Rand(rng, 0f, 6.283f), first ? Rand(rng, 16f, 18f) : Rand(rng, Clear + 1f, 23f));
                float rs = SurfaceR(dd, R, plan);
                if (InBowl(dd * rs, plan, 1f)) continue;
                float br = first ? 3.8f : Rand(rng, 2.2f, 3.4f);
                var c = dd * (rs + br * 0.2f);
                if (!Spaced(list, start, c, br * 2f + 2.6f)) continue;
                list.Add(new Carve { kind = 4, center = c, radius = br });
            }
        }
    }
}
