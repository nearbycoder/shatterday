using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Shatterday.Voxel
{
    public struct OreBand
    {
        public byte material;
        public float depthMin, depthMax; // 0 = surface, 1 = centre
        public float frequency;          // noise frequency (1/voxels)
        public float threshold;          // higher = rarer
        public float3 offset;
    }

    public struct Carve
    {
        public float3 center;  // voxel space
        public float radius;
        public byte kind;      // 0 crater (air), 1 geode shell, 2 pocket of material, 3 spire (shell = height), 4 boulder
        public byte material;
        public float shell;
    }

    [BurstCompile(CompileSynchronously = true)]
    public struct AsteroidGenJob : IJobParallelFor
    {
        public int size;
        public float radius;
        public float3 seedOffset;
        [ReadOnly] public NativeArray<OreBand> ores;
        [ReadOnly] public NativeArray<Carve> carves;
        /// <summary>Directions (from the centre) kept clear of rims and landmarks: the landing sites.</summary>
        [ReadOnly] public NativeArray<float3> keepOut;
        /// <summary>The potato's lumps baked over the six faces of a cube (<see cref="LumpMapJob"/>), or empty: then every
        /// voxel works them out. The web build bakes them (one thread; this halves the time and moves the surface by a few
        /// hundredths of a voxel).</summary>
        [ReadOnly] public NativeArray<float> lumps;
        [NativeDisableParallelForRestriction] public NativeArray<byte> density;
        [NativeDisableParallelForRestriction] public NativeArray<byte> material;

        public void Execute(int z)
        {
            float3 c = new float3(size * 0.5f);
            // the carves that reach this slice. (4 voxels past its edge a carve only makes solid rock less deep, which
            // the clamp below hides, so leaving it out changes nothing.)
            var near = new NativeList<Carve>(carves.Length, Allocator.Temp);
            for (int k = 0; k < carves.Length; k++)
                if (carves[k].kind < 3 && math.abs(z - c.z - carves[k].center.z) < carves[k].radius + 4f) near.Add(carves[k]);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = (z * size + y) * size + x;
                float3 p = new float3(x, y, z) - c;
                float r = math.length(p);
                if (r > radius * 1.45f || x == 0 || y == 0 || z == 0 || x == size - 1 || y == size - 1 || z == size - 1)
                { density[i] = 0; material[i] = 0; continue; }
                float3 dir = r > 1e-3f ? p / r : new float3(0, 1, 0);

                // lumpy potato silhouette
                float rs = radius * (1f + (lumps.Length > 0 ? LumpMapJob.Sample(lumps, dir) : AsteroidShape.Lump(dir, seedOffset)));
                float sdf = r - rs;
                byte mat = 0;      // the plain rock of its depth, worked out below for the voxels that turn out solid

                // craters wear a raised rim (a ring of thrown-out rock round the lip), except round the landing sites
                if (sdf > -4f && sdf < 6f)
                    sdf -= AsteroidShape.Rims(p, dir, carves, keepOut);

                for (int k = 0; k < near.Length; k++)
                {
                    var cv = near[k];
                    float dc = math.length(p - cv.center);
                    if (cv.kind == 0)
                    {
                        sdf = math.max(sdf, cv.radius - dc); // crater subtraction
                    }
                    else if (cv.kind == 1)
                    {
                        if (dc < cv.radius - cv.shell) sdf = math.max(sdf, (cv.radius - cv.shell) - dc); // hollow
                        else if (dc < cv.radius && sdf < 0) mat = cv.material;                         // crystal lining
                    }
                    else if (cv.kind == 2 && dc < cv.radius && sdf < 0)
                    {
                        mat = cv.material;
                    }
                }

                // landmarks stand on the crust: spires and boulder fields (only near the surface, so this stays cheap)
                if (sdf > -3f && sdf < 14f)
                {
                    for (int k = 0; k < carves.Length; k++)
                    {
                        var cv = carves[k];
                        if (cv.kind == 3) sdf = math.min(sdf, AsteroidShape.Spire(p, cv));
                        else if (cv.kind == 4) sdf = math.min(sdf, AsteroidShape.Boulder(p, cv));
                    }
                }

                if (sdf > 0.01f) { density[i] = 0; material[i] = 0; continue; }
                if (mat == 0) mat = Grumblestone(r, rs, p);

                float depth01 = math.saturate(1f - r / math.max(1f, rs));
                if (sdf < 0 && !VoxelMaterials_IsOre(mat))
                {
                    for (int k = 0; k < ores.Length; k++)
                    {
                        var o = ores[k];
                        if (depth01 < o.depthMin || depth01 > o.depthMax) continue;
                        float edge = math.min(depth01 - o.depthMin, o.depthMax - depth01);
                        float t = o.threshold + math.saturate(0.06f - edge) * 4f;
                        float n = noise.snoise(p * o.frequency + o.offset);
                        if (n + 0.42f < t) continue;      // the fine octave (at most 0.35 of about ±1) can't lift it over
                        n += 0.35f * noise.snoise(p * o.frequency * 2.7f + o.offset.zxy);
                        if (n > t) mat = o.material;
                    }
                }

                float d = 128f - sdf * 110f;
                // sub-iso density is invisible; keep it at zero so the volume count only sees real rock
                density[i] = d < 128f ? (byte)0 : (byte)math.clamp(d, 128, 255);
                material[i] = density[i] > 0 ? mat : (byte)0;
            }
        }

        static bool VoxelMaterials_IsOre(byte m) => m >= 7 && m <= 15;

        byte Grumblestone(float r, float rs, float3 p)
        {
            float depth01 = 1f - r / math.max(1f, rs);
            depth01 += noise.snoise(p * 0.07f + seedOffset.yzx) * 0.035f;
            if (depth01 < 0.11f) return 1;  // Fluffstone
            if (depth01 < 0.40f) return 2;  // Grumblestone
            if (depth01 < 0.61f) return 3;  // Bramblerock
            if (depth01 < 0.82f) return 4;  // Sulkstone
            return 5;                       // Heartshell
        }
    }

    /// <summary>The Grumble's lumps (five noises a direction) over the faces of a cube, for a quick lookup.</summary>
    [BurstCompile(CompileSynchronously = true)]
    public struct LumpMapJob : IJob
    {
        public const int N = 192;
        public float3 seedOffset;
        public NativeArray<float> map;

        public void Execute()
        {
            for (int f = 0; f < 6; f++)
            for (int v = 0; v < N; v++)
            for (int u = 0; u < N; u++)
                map[(f * N + v) * N + u] = AsteroidShape.Lump(math.normalize(Dir(f, u * (2f / (N - 1)) - 1f, v * (2f / (N - 1)) - 1f)), seedOffset);
        }

        static float3 Dir(int f, float u, float v)
        {
            float s = (f & 1) == 0 ? 1f : -1f;
            return f < 2 ? new float3(s, u, v) : f < 4 ? new float3(u, s, v) : new float3(u, v, s);
        }

        public static float Sample(NativeArray<float> map, float3 dir)
        {
            float3 a = math.abs(dir);
            int f; float2 q;
            if (a.x >= a.y && a.x >= a.z) { f = dir.x > 0f ? 0 : 1; q = dir.yz / a.x; }
            else if (a.y >= a.z) { f = dir.y > 0f ? 2 : 3; q = dir.xz / a.y; }
            else { f = dir.z > 0f ? 4 : 5; q = dir.xy / a.z; }
            q = (q * 0.5f + 0.5f) * (N - 1);
            int2 c = math.min((int2)q, N - 2);
            q -= c;
            int i = (f * N + c.y) * N + c.x;
            return math.lerp(math.lerp(map[i], map[i + 1], q.x), math.lerp(map[i + N], map[i + N + 1], q.x), q.y);
        }
    }

    /// <summary>
    /// The Grumble's first shape, shared by the generator and the mesher. The mesher colours rock by how far under
    /// that first surface it lies (the crust, then bands that darken and change hue with depth), so a hole you dig
    /// shows its depth at a glance, and the provinces stay on the weathered crust.
    /// </summary>
    public static class AsteroidShape
    {
        /// <summary>Slots in <see cref="VoxelWorld.Shape"/>: [0] = seed offset, radius; [1] = crater count, keep-out
        /// count; then the craters (centre, radius) and the keep-out directions.</summary>
        public const int Slots = 32;

        public static float Fbm(float3 p)
        {
            float a = 0.5f, s = 0;
            for (int i = 0; i < 4; i++) { s += a * noise.snoise(p); p *= 2.03f; a *= 0.5f; }
            return s;
        }

        /// <summary>The potato's radius at a direction, as a fraction over the nominal radius.</summary>
        public static float Lump(float3 dir, float3 seedOffset)
            => Fbm(dir * 1.15f + seedOffset) * 0.32f + noise.snoise(dir * 3.7f + seedOffset * 1.7f) * 0.05f;

        /// <summary>1 out in the open, 0 within ~18 m of a landing site (pads stay on plain ground).</summary>
        public static float Keep(float3 dir, NativeArray<float3> keepOut)
        {
            float best = -1f;
            for (int k = 0; k < keepOut.Length; k++) best = math.max(best, math.dot(dir, keepOut[k]));
            return 1f - math.smoothstep(0.87f, 0.95f, best);
        }

        /// <summary>A crater's thrown-out rim: a bump peaking just outside the bowl, a fifth of the bowl's radius tall.</summary>
        public static float Rim(float dLip, float cr)
        {
            float u = (dLip - cr * 0.06f) / (cr * 0.32f);
            return cr * 0.19f * math.exp(-u * u) * math.step(-0.5f, dLip);
        }

        public static float Rims(float3 p, float3 dir, NativeArray<Carve> carves, NativeArray<float3> keepOut)
        {
            float h = 0f;
            for (int k = 0; k < carves.Length; k++)
            {
                var cv = carves[k];
                if (cv.kind != 0) continue;
                float dLip = math.length(p - cv.center) - cv.radius;
                if (dLip < cv.radius * 1.4f) h += Rim(dLip, cv.radius);
            }
            return h > 0.01f ? h * Keep(dir, keepOut) : 0f;
        }

        /// <summary>A leaning pinnacle: centre = foot (sunk into the crust), radius = foot radius, shell = height,
        /// material byte = lean seed. Returns its distance estimate (negative inside).</summary>
        public static float Spire(float3 p, Carve cv)
        {
            float3 q = p - cv.center;
            if (math.lengthsq(q) > (cv.shell + cv.radius + 3f) * (cv.shell + cv.radius + 3f)) return 1e3f;
            float3 up = math.normalize(cv.center);
            // a lean of up to ~12 degrees, its way picked by the seed
            float a = cv.material * 0.0245f;
            float3 t1 = math.normalize(math.cross(up, math.abs(up.y) < 0.9f ? new float3(0, 1, 0) : new float3(1, 0, 0)));
            float3 t2 = math.cross(up, t1);
            float3 axis = math.normalize(up + (t1 * math.cos(a) + t2 * math.sin(a)) * 0.2f);
            float h = math.dot(q, axis);
            float lat = math.length(q - axis * h);
            float t = math.saturate(h / cv.shell);
            // a flared foot, a waist, then a blunt tip that still reads at one voxel to the metre
            float rr = cv.radius * (0.24f + 0.76f * math.pow(1f - t, 1.15f)) + math.max(0f, -h) * 0.25f;
            float side = (lat - rr) * 0.85f;
            return math.max(side, math.max(h - cv.shell, -h - 3f));
        }

        /// <summary>A half-buried, slightly squashed boulder (centre, radius).</summary>
        public static float Boulder(float3 p, Carve cv)
        {
            float3 q = p - cv.center;
            if (math.lengthsq(q) > cv.radius * cv.radius * 2.5f) return 1e3f;
            float3 up = math.normalize(cv.center);
            float hv = math.dot(q, up);
            q += up * hv * 0.25f;   // a touch flatter than a ball
            return math.length(q) - cv.radius;
        }

        /// <summary>How far under the Grumble's first surface a point lies (m; negative above it, as on a spire).
        /// <paramref name="rs"/> is the potato's radius at the point's direction.</summary>
        public static float Depth(float3 p, float r, float rs, NativeArray<float4> shape)
        {
            float3 dir = p / math.max(r, 1e-3f);
            int craters = (int)shape[1].x, keeps = (int)shape[1].y;
            float rim = 0f;
            float bowl = 1e3f;
            for (int k = 0; k < craters; k++)
            {
                var cv = shape[2 + k];
                float dLip = math.length(p - cv.xyz) - cv.w;
                bowl = math.min(bowl, dLip);
                if (dLip < cv.w * 1.4f) rim += Rim(dLip, cv.w);
            }
            if (rim > 0.01f)
            {
                float best = -1f;
                for (int k = 0; k < keeps; k++) best = math.max(best, math.dot(dir, shape[2 + craters + k].xyz));
                rim *= 1f - math.smoothstep(0.87f, 0.95f, best);
            }
            return math.min(rs + rim - r, bowl);
        }

        /// <summary>
        /// Depth (m) with the face that <c>GrumbleSculpt</c> carves after this first surface is laid down counted as
        /// crust. Its brows and cheeks stand up to about 5 m proud and its sockets and scowl sink up to about 6 m, so
        /// they coloured as spires and as dug rock: lilac and slate patches round the eyes and mouth from the hub
        /// (passes 84 and 85 merged). Only the carved features are masked; the nose ridge between them, where a
        /// landing pad sits, keeps its depth bands. Face-local degrees, as <c>GrumbleSculpt.Dir</c> (1° ≈ 1 m).
        /// </summary>
        public static float FaceCarved(float depth, float3 dir)
        {
            float3 f = math.normalize(new float3(0f, 0.25f, 1f));   // GrumbleFace.FaceDir
            float3 right = new float3(1f, 0f, 0f);
            float3 up = math.cross(f, right);
            float fz = math.dot(dir, f);
            if (fz < 0.6f) return depth;
            float ax = math.degrees(math.atan2(math.dot(dir, right), fz));
            float ay = math.degrees(math.asin(math.clamp(math.dot(dir, up), -1f, 1f)));
            float x = math.abs(ax);
            // sockets (GrumbleSculpt.EyeX/EyeY, radius 7.4)
            float m = 1f - math.smoothstep(8f, 11f, math.length(new float2(x - 15f, ay - 18f)));
            // brow ridges: from 4.5° to 26° across, 23-30° up, logs up to 4.4 m thick
            float bx = math.max(3f - x, x - 29f), by = math.max(19f - ay, ay - 33f);
            m = math.max(m, 1f - math.smoothstep(0f, 3f, math.max(bx, by)));
            // the scowl and its lips (GrumbleSculpt.MouthLine across ±15°)
            float mx = math.clamp(ax / 15f, -1f, 1f);
            float mouthY = -20.5f + 3.4f * (1f - mx * mx) + 0.7f * mx;
            m = math.max(m, (1f - math.smoothstep(16f, 20f, x)) * (1f - math.smoothstep(6f, 9f, math.abs(ay - mouthY))));
            // cheeks: capsules from (13.5°, 4°) to (22.5°, 7.5°)
            float2 a = new float2(13.5f, 4f), b = new float2(22.5f, 7.5f), q = new float2(x, ay);
            float h = math.saturate(math.dot(q - a, b - a) / math.dot(b - a, b - a));
            m = math.max(m, 1f - math.smoothstep(7f, 10f, math.length(q - a - (b - a) * h)));
            return depth > 0f ? math.max(0f, depth - 7f * m) : math.min(0f, depth + 6f * m);
        }
    }

    public static class AsteroidGenerator
    {
        public struct Settings
        {
            public int seed;
            public float radius; // voxels
            /// <summary>Landing-site directions kept clear of crater rims and landmarks (null: the sites in gamedata).</summary>
            public Vector3[] keepOut;
        }

        /// <summary>Ore bands: tuned so value rises with depth; rarer ores later in the list win.</summary>
        public static List<OreBand> DefaultOres(System.Random rng)
        {
            float3 Off() => new float3((float)rng.NextDouble() * 1000f, (float)rng.NextDouble() * 1000f, (float)rng.NextDouble() * 1000f);
            return new List<OreBand>
            {
                new OreBand { material = VoxelMaterials.Frostcandy, depthMin = 0.00f, depthMax = 0.42f, frequency = 0.060f, threshold = 0.52f, offset = Off() },
                new OreBand { material = VoxelMaterials.Pebblite,   depthMin = 0.03f, depthMax = 0.50f, frequency = 0.090f, threshold = 0.62f, offset = Off() },
                new OreBand { material = VoxelMaterials.Rustroot,   depthMin = 0.02f, depthMax = 0.92f, frequency = 0.085f, threshold = 0.60f, offset = Off() },
                new OreBand { material = VoxelMaterials.Starjam,    depthMin = 0.07f, depthMax = 0.62f, frequency = 0.110f, threshold = 0.66f, offset = Off() },
                new OreBand { material = VoxelMaterials.Glowmoss,   depthMin = 0.34f, depthMax = 0.95f, frequency = 0.095f, threshold = 0.62f, offset = Off() },
                new OreBand { material = VoxelMaterials.Voidberry,  depthMin = 0.38f, depthMax = 0.92f, frequency = 0.120f, threshold = 0.70f, offset = Off() },
                new OreBand { material = VoxelMaterials.Moonmilk,   depthMin = 0.46f, depthMax = 1.00f, frequency = 0.140f, threshold = 0.74f, offset = Off() },
                new OreBand { material = VoxelMaterials.Grumbleheart, depthMin = 0.62f, depthMax = 1.00f, frequency = 0.120f, threshold = 0.70f, offset = Off() },
            };
        }

        /// <summary>Everything a seed decides about the Grumble's first shape.</summary>
        public struct Plan
        {
            public List<OreBand> ores;
            public List<Carve> carves;     // craters, geodes, pockets, then the landmarks
            public float3 seedOffset;
            public Vector3[] keepOut;
        }

        /// <summary>Replays a seed. Generate uses it, and a loaded game calls it to recover the first surface (the
        /// mesher's depth bands), so the random draws must stay in this order.</summary>
        public static Plan MakePlan(int seed, float R, Vector3[] keepOut)
        {
            var rng = new System.Random(seed);
            var plan = new Plan { ores = DefaultOres(rng), carves = new List<Carve>() };
            var carves = plan.carves;

            // craters on the surface
            int craterCount = 9;
            for (int k = 0; k < craterCount; k++)
            {
                var d = RandomDir(rng);
                float cr = Mathf.Lerp(R * 0.12f, R * 0.32f, (float)rng.NextDouble());
                carves.Add(new Carve { kind = 0, center = d * (R * 1.08f + cr * 0.55f), radius = cr });
            }
            // Sugarglass geodes you can stand in
            int geodes = 7;
            for (int k = 0; k < geodes; k++)
            {
                var d = RandomDir(rng);
                float depth = Mathf.Lerp(0.25f, 0.62f, (float)rng.NextDouble());
                float gr = Mathf.Lerp(4.5f, 8.5f, (float)rng.NextDouble());
                carves.Add(new Carve { kind = 1, center = d * (R * (1f - depth)), radius = gr, shell = 1.6f, material = VoxelMaterials.Sugarglass });
            }
            // Grumbleheart pocket at the very core + a couple of ore-rich pockets
            carves.Add(new Carve { kind = 2, center = float3.zero, radius = R * 0.13f, material = VoxelMaterials.Grumbleheart });
            for (int k = 0; k < 5; k++)
            {
                var d = RandomDir(rng);
                float depth = Mathf.Lerp(0.15f, 0.5f, (float)rng.NextDouble());
                carves.Add(new Carve { kind = 2, center = d * (R * (1f - depth)), radius = Mathf.Lerp(2.5f, 4.5f, (float)rng.NextDouble()), material = VoxelMaterials.Starjam });
            }
            plan.seedOffset = new float3((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f);

            if (keepOut == null)
            {
                var sites = Shatterday.Core.GameData.Load().sites;
                keepOut = new Vector3[sites.Length];
                for (int i = 0; i < sites.Length; i++) keepOut[i] = sites[i].Dir;
            }
            plan.keepOut = keepOut;
            Landmarks(seed, R, plan, carves);
            return plan;
        }

        /// <summary>
        /// A sense of place: a few clusters of landmarks on open crust, each kind where its province is. Leaning
        /// spires stand in the cool slate and sage country, boulder fields lie on the warm sand and rose. None within
        /// ~30 m of a landing site (the pad and the first walk stay plain), none on the Grumble's face, none in a
        /// crater bowl (it would float over the floor). Its own random stream, so the seed's other draws don't move.
        /// </summary>
        static void Landmarks(int seed, float R, Plan plan, List<Carve> carves)
        {
            var rng = new System.Random(seed * 7919 + 101);
            float Rand(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            var face = (float3)(Vector3)Shatterday.Visual.GrumbleFace.FaceDir;
            var centres = new List<float3>();
            int craters = 9;
            int spires = 0, fields = 0;

            void Spires(float3 d, float rs, float scale)
            {
                spires++;
                var t1 = math.normalize(math.cross(d, math.abs(d.y) < 0.9f ? new float3(0, 1, 0) : new float3(1, 0, 0)));
                var t2 = math.cross(d, t1);
                int n = 3 + rng.Next(3);
                for (int i = 0; i < n; i++)
                {
                    float ang = Rand(0f, 6.283f), off = i == 0 ? 0f : Rand(4f, 9f);
                    var dd = math.normalize(d * rs + (t1 * math.cos(ang) + t2 * math.sin(ang)) * off);
                    float rss = R * (1f + AsteroidShape.Lump(dd, plan.seedOffset));
                    if (InBowl(dd * rss, carves, craters, 2f)) continue;
                    float h = (i == 0 ? Rand(9f, 12f) : Rand(5.5f, 9f)) * scale;
                    carves.Add(new Carve { kind = 3, center = dd * (rss - 1.5f), radius = Rand(2.2f, 3.0f) * (i == 0 ? 1.15f : 1f), shell = h, material = (byte)rng.Next(256) });
                }
            }
            void Boulders(float3 d, float rs)
            {
                fields++;
                var t1 = math.normalize(math.cross(d, math.abs(d.y) < 0.9f ? new float3(0, 1, 0) : new float3(1, 0, 0)));
                var t2 = math.cross(d, t1);
                int n = 10 + rng.Next(7);
                for (int i = 0; i < n; i++)
                {
                    float ang = Rand(0f, 6.283f), off = Mathf.Sqrt((float)rng.NextDouble()) * 10f;
                    var dd = math.normalize(d * rs + (t1 * math.cos(ang) + t2 * math.sin(ang)) * off);
                    float rss = R * (1f + AsteroidShape.Lump(dd, plan.seedOffset));
                    if (InBowl(dd * rss, carves, craters, 1f)) continue;
                    float br = Rand(0.9f, 2.1f) * (rng.NextDouble() < 0.2 ? 1.3f : 1f);
                    carves.Add(new Carve { kind = 4, center = dd * (rss + br * 0.05f), radius = br });
                }
            }
            bool FarFromSites(float3 d, float lim)
            {
                foreach (var k in plan.keepOut)
                    if (math.dot(d, math.normalize((float3)k)) >= lim && math.dot(math.normalize((float3)k), face) < 0.99f) return false;
                return true;
            }

            // two landmarks in sight of Nose Ridge, where every shift starts: a spire cluster past the right corner of
            // the mouth and a boulder field past the left one, 30-36 degrees out (on the skyline from the pad, clear
            // of the eyes, brows and mouth, which sit within 30 degrees of the nose). Placed in the face's own frame.
            var basis = Quaternion.LookRotation(Shatterday.Visual.GrumbleFace.FaceDir, Vector3.up);
            for (int a = 0; a < 2; a++)
            {
                for (int t = 0; t < 6; t++)
                {
                    float ax = a == 0 ? 36f + t * 2f : -30f - t * 1.5f, ay = a == 0 ? -6f + t * 2f : -4f + t * 2f;
                    var d = math.normalize((float3)(basis * (Quaternion.Euler(-ay, ax, 0) * Vector3.forward)));
                    if (!FarFromSites(d, 0.87f)) continue;
                    float rs = R * (1f + AsteroidShape.Lump(d, plan.seedOffset));
                    if (rs > R * 1.45f - 15f || InBowl(d * rs, carves, craters, 3f)) continue;
                    centres.Add(d);
                    if (a == 0) Spires(d, rs, 0.85f); else Boulders(d, rs);
                    break;
                }
            }

            for (int tries = 0; tries < 600 && centres.Count < 8; tries++)
            {
                var d = RandomDir(rng);
                bool ok = math.dot(d, face) < 0.72f;
                foreach (var k in plan.keepOut) ok &= math.dot(d, math.normalize((float3)k)) < 0.86f;
                foreach (var c in centres) ok &= math.dot(d, c) < 0.8f;
                if (!ok) continue;
                float rs = R * (1f + AsteroidShape.Lump(d, plan.seedOffset));
                if (rs > R * 1.45f - 15f) continue;   // a spire must fit inside the grid
                if (InBowl(d * rs, carves, craters, 4f)) continue;
                float ra = noise.snoise(d * 1.25f + 3.1f), rb = noise.snoise(d * 1.4f + 11.7f);
                bool cool = rb > 0.25f || ra < -0.15f;
                if (cool ? spires >= 4 : fields >= 4) continue;
                centres.Add(d);
                if (cool) Spires(d, rs, 1f); else Boulders(d, rs);
            }
        }

        static bool InBowl(float3 p, List<Carve> carves, int craters, float margin)
        {
            for (int k = 0; k < craters && k < carves.Count; k++)
                if (carves[k].kind == 0 && math.length(p - carves[k].center) < carves[k].radius + margin) return true;
            return false;
        }

        public static void Generate(VoxelWorld world, Settings s, List<Carve> extraCarves = null)
        {
            float R = s.radius;
            var plan = MakePlan(s.seed, R, s.keepOut);
            var carves = plan.carves;
            if (extraCarves != null) carves.AddRange(extraCarves);
            Describe(world, plan, R);

            var oreArr = new NativeArray<OreBand>(plan.ores.ToArray(), Allocator.TempJob);
            var carveArr = new NativeArray<Carve>(carves.ToArray(), Allocator.TempJob);
            var keepArr = new NativeArray<float3>(plan.keepOut.Length, Allocator.TempJob);
            for (int i = 0; i < plan.keepOut.Length; i++) keepArr[i] = math.normalize((float3)plan.keepOut[i]);
            var lumps = new NativeArray<float>(VoxelWorld.OneAtATime ? 6 * LumpMapJob.N * LumpMapJob.N : 0, Allocator.TempJob);
            if (lumps.Length > 0) new LumpMapJob { seedOffset = plan.seedOffset, map = lumps }.Run();
            var job = new AsteroidGenJob
            {
                size = world.Size, radius = R, seedOffset = plan.seedOffset, lumps = lumps,
                ores = oreArr, carves = carveArr, keepOut = keepArr, density = world.Density, material = world.Material
            };
            job.Schedule(world.Size, 1).Complete();
            oreArr.Dispose();
            carveArr.Dispose();
            keepArr.Dispose();
            lumps.Dispose();
        }

        /// <summary>Hands the mesher the first surface of a seed's Grumble (for a loaded game too), so rock is
        /// coloured by its depth under it.</summary>
        public static void Describe(VoxelWorld world, int seed, float R, Vector3[] keepOut = null)
            => Describe(world, MakePlan(seed, R, keepOut), R);

        static void Describe(VoxelWorld world, Plan plan, float R)
        {
            var shape = world.Shape;
            if (!shape.IsCreated) return;
            int craters = 0, keeps = 0;
            for (int k = 0; k < plan.carves.Count && 2 + craters < AsteroidShape.Slots; k++)
                if (plan.carves[k].kind == 0) { shape[2 + craters] = new float4(plan.carves[k].center, plan.carves[k].radius); craters++; }
            for (int k = 0; k < plan.keepOut.Length && 2 + craters + keeps < AsteroidShape.Slots; k++)
                { shape[2 + craters + keeps] = new float4(math.normalize((float3)plan.keepOut[k]), 0f); keeps++; }
            shape[0] = new float4(plan.seedOffset, R);
            shape[1] = new float4(craters, keeps, 0f, 0f);
        }

        static float3 RandomDir(System.Random rng)
        {
            float z = (float)rng.NextDouble() * 2f - 1f;
            float a = (float)rng.NextDouble() * Mathf.PI * 2f;
            float r = Mathf.Sqrt(1f - z * z);
            return new float3(r * Mathf.Cos(a), r * Mathf.Sin(a), z);
        }

        /// <summary>Stamps an unbreakable landing pad disc into the surface.</summary>
        /// <summary>
        /// Ore right round a landing pad is mostly worked out already: thin it (the nearest veins become the rock
        /// round them), so the rich ground is a walk away and the air on the way back matters. (eval10: the pouch
        /// filled within 10 m of the lander, home was always 3-10 m away, and the air never ran short.)
        /// </summary>
        public static void ThinOreNear(VoxelWorld w, Vector3 padWorld, float inner = 7f, float outer = 17f, float most = 0.8f)
        {
            var c = w.WorldToVoxel(padWorld);
            int r = Mathf.CeilToInt(outer / w.voxelSize);
            for (int z = (int)c.z - r; z <= (int)c.z + r; z++)
            for (int y = (int)c.y - r; y <= (int)c.y + r; y++)
            for (int x = (int)c.x - r; x <= (int)c.x + r; x++)
            {
                if (!w.InBounds(x, y, z)) continue;
                int i = w.Index(x, y, z);
                byte m = w.Material[i];
                if (!VoxelMaterials.IsOre(m)) continue;
                float d = (new Vector3(x, y, z) - c).magnitude * w.voxelSize;
                float k = most * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inner, outer, d)));
                if (k <= 0f) continue;
                // whole veins go together (a coarse 3-voxel cell decides), so what's left is still a vein, not a sieve
                uint h = (uint)(((x / 3) * 73856093) ^ ((y / 3) * 19349663) ^ ((z / 3) * 83492791));
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                if ((h & 1023u) / 1023f >= k) continue;
                w.Material[i] = RockAround(w, x, y, z);
            }
        }

        static byte RockAround(VoxelWorld w, int x, int y, int z)
        {
            for (int rr = 1; rr <= 4; rr++)
                for (int dz = -rr; dz <= rr; dz += rr)
                for (int dy = -rr; dy <= rr; dy += rr)
                for (int dx = -rr; dx <= rr; dx += rr)
                {
                    int ax = x + dx, ay = y + dy, az = z + dz;
                    if (!w.InBounds(ax, ay, az)) continue;
                    byte m = w.Material[w.Index(ax, ay, az)];
                    if (VoxelMaterials.IsRock(m)) return m;
                }
            return VoxelMaterials.Grumblestone;
        }

        public static void StampPad(VoxelWorld w, Vector3 surfacePointWorld, Vector3 up, float padRadius)
        {
            var c = w.WorldToVoxel(surfacePointWorld);
            int r = Mathf.CeilToInt(padRadius / w.voxelSize) + 2;
            var upv = up.normalized;
            for (int z = (int)c.z - r; z <= (int)c.z + r; z++)
            for (int y = (int)c.y - r; y <= (int)c.y + r; y++)
            for (int x = (int)c.x - r; x <= (int)c.x + r; x++)
            {
                if (!w.InBounds(x, y, z)) continue;
                var p = new Vector3(x, y, z) - c;
                float h = Vector3.Dot(p, upv);
                var lateral = p - upv * h;
                if (lateral.magnitude > padRadius / w.voxelSize) continue;
                int i = w.Index(x, y, z);
                if (h > 0.5f) { w.Density[i] = 0; w.Material[i] = 0; }                  // clear above pad
                else if (h > -2.5f) { w.Density[i] = 255; w.Material[i] = VoxelMaterials.Padstone; }
            }
        }
    }
}
