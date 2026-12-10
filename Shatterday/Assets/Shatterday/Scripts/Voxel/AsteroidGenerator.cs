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
        public byte kind;      // 0 crater (air), 1 geode shell, 2 pocket of material
        public byte material;
        public float shell;
    }

    [BurstCompile]
    public struct AsteroidGenJob : IJobParallelFor
    {
        public int size;
        public float radius;
        public float3 seedOffset;
        [ReadOnly] public NativeArray<OreBand> ores;
        [ReadOnly] public NativeArray<Carve> carves;
        [NativeDisableParallelForRestriction] public NativeArray<byte> density;
        [NativeDisableParallelForRestriction] public NativeArray<byte> material;

        static float Fbm(float3 p)
        {
            float a = 0.5f, s = 0;
            for (int i = 0; i < 4; i++) { s += a * noise.snoise(p); p *= 2.03f; a *= 0.5f; }
            return s;
        }

        public void Execute(int z)
        {
            float3 c = new float3(size * 0.5f);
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
                float lump = Fbm(dir * 1.15f + seedOffset) * 0.32f + noise.snoise(dir * 3.7f + seedOffset * 1.7f) * 0.05f;
                float rs = radius * (1f + lump);
                float sdf = r - rs;

                byte mat = Grumblestone(r, rs, p);

                for (int k = 0; k < carves.Length; k++)
                {
                    var cv = carves[k];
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

                float depth01 = math.saturate(1f - r / math.max(1f, rs));
                if (sdf < 0 && !VoxelMaterials_IsOre(mat))
                {
                    for (int k = 0; k < ores.Length; k++)
                    {
                        var o = ores[k];
                        if (depth01 < o.depthMin || depth01 > o.depthMax) continue;
                        float edge = math.min(depth01 - o.depthMin, o.depthMax - depth01);
                        float n = noise.snoise(p * o.frequency + o.offset) + 0.35f * noise.snoise(p * o.frequency * 2.7f + o.offset.zxy);
                        float t = o.threshold + math.saturate(0.06f - edge) * 4f;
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

    public static class AsteroidGenerator
    {
        public struct Settings
        {
            public int seed;
            public float radius; // voxels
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

        public static void Generate(VoxelWorld world, Settings s, List<Carve> extraCarves = null)
        {
            var rng = new System.Random(s.seed);
            var ores = DefaultOres(rng);
            var carves = new List<Carve>();
            float R = s.radius;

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
            if (extraCarves != null) carves.AddRange(extraCarves);

            var oreArr = new NativeArray<OreBand>(ores.ToArray(), Allocator.TempJob);
            var carveArr = new NativeArray<Carve>(carves.ToArray(), Allocator.TempJob);
            var job = new AsteroidGenJob
            {
                size = world.Size, radius = R,
                seedOffset = new float3((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f),
                ores = oreArr, carves = carveArr, density = world.Density, material = world.Material
            };
            job.Schedule(world.Size, 1).Complete();
            oreArr.Dispose();
            carveArr.Dispose();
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
