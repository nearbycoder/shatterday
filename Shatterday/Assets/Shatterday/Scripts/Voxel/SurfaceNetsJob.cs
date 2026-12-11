using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Shatterday.Voxel
{
    /// <summary>
    /// Naive Surface Nets mesher for one chunk of the global voxel grid.
    /// Emits flat-shaded (faceted) triangles, which is what gives the asteroid its
    /// chunky low-poly look. Each quad gets the colour of the solid voxel it caps.
    /// Vertex colour alpha carries the emission mask (glowing ores).
    /// UV0.x = ambient occlusion baked from the density field (caves and tunnels go dark),
    /// UV0.y = material id (the shader picks a surface pattern per material).
    /// UV1 = fresh-break wear (0 weathered .. 1 just dug) and cavity at about 2.5 m (−1 ridge .. +1 hollow): the
    /// shader cuts the wear crisp, so a dug hole has a sharp rim and a fresh inside, and darkens the hollows.
    /// Vertex colour = the plain weathered rock (no province tint, no wear); alpha = the ore glow × ore weight.
    /// UV2 = ore colour (linear) × ore weight, ore weight; UV3 = province fields a and b, convexity (1/m: + ridge,
    /// − crease), depth under the Grumble's first surface (m). The Toon shader thresholds these per pixel, so
    /// veins, province borders and depth bands come out crisp instead of smeared across the facets.
    /// Exposed ore faces also drop "crystal anchors" where the renderer grows little gem clusters.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    public struct SurfaceNetsJob : IJob
    {
        public const int CS = VoxelWorld.ChunkSize;
        public const int CN = CS + 1; // cells per axis (one extra on the negative side)
        /// <summary>Material id on a shard's broken face (closed = 2): the Toon shader draws it as molten core.</summary>
        public const byte CoreMat = 250;
        const float Iso = 127.5f;

        [ReadOnly] public NativeArray<byte> density;
        [ReadOnly] public NativeArray<byte> material;
        [ReadOnly] public NativeArray<byte> wear;
        [ReadOnly] public NativeArray<Color32> palette;
        /// <summary>The first surface (<see cref="AsteroidShape"/> slots); radius 0 = unknown, depth reads 0.</summary>
        [ReadOnly] public NativeArray<float4> shape;
        public int size;
        public int3 chunkMin;
        /// <summary>
        /// 1 = mesh this chunk as a closed solid piece: voxels outside it count as air, so its cut sides get faces
        /// too, coloured as freshly broken inner rock. 2 = the finale's shards: only voxels of shard
        /// <see cref="group"/> (by <see cref="groupMap"/>) count, and the faces where it parted glow like a hot core.
        /// </summary>
        public int closed;
        [ReadOnly] public NativeArray<byte> groupMap;
        public int group;
        public float voxelSize;

        public NativeList<float3> vertices;
        public NativeList<float3> normals;
        public NativeList<Color32> colors;
        public NativeList<int> indices;
        public NativeList<float2> uvs;
        public NativeList<float2> bary;          // UV1: wear, cavity (per corner; the shader cuts them per pixel)
        public NativeList<float4> ores;          // UV2: ore colour (linear) × weight, weight
        public NativeList<float4> fields;        // UV3: province a, province b, convexity, depth
        public NativeList<float4> crystals;      // xyz = local position, w = material id
        public NativeList<float3> crystalNormals;
        public NativeArray<float3> cellVerts;
        public NativeArray<byte> cellValid;
        public NativeArray<float> cellAO;
        public NativeArray<float3> cellNormals;   // smooth (density-gradient) normal per surface cell
        public NativeArray<Color32> cellColors;   // rock colour per surface cell (alpha = ore glow × weight)
        public NativeArray<float4> cellOre;       // ore colour × weight, weight (the shader cuts the vein edge per pixel)
        public NativeArray<float4> cellField;     // province a, b, convexity, depth
        public NativeArray<float2> cellExtra;     // wear (0..1), cavity (−1 ridge .. +1 hollow)

        // how far vertex normals lean from the flat facet toward the smooth surface: the rock shades as one carved
        // form, and the triangles no longer show (0.74 left "triangle faceting everywhere", eval19); sharp edges
        // still keep their facet (Lean)
        const float Smooth = 0.93f;

        byte M(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) return 0;
            return material[(z * size + y) * size + x];
        }

        byte W(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) return 0;
            return wear[(z * size + y) * size + x];
        }

        byte D(int x, int y, int z)
        {
            if (closed == 1 && Outside(x, y, z)) return 0;
            if (closed == 2 && OtherShard(x, y, z)) return 0;
            return Raw(x, y, z);
        }

        byte Raw(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) return 0;
            return density[(z * size + y) * size + x];
        }

        bool OtherShard(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) return true;
            return groupMap[(z * size + y) * size + x] != group;
        }

        // a closed piece keeps voxels [min+1, min+CS-1]: the faces on both sides then fall inside its own cells
        bool Outside(int x, int y, int z)
            => x <= chunkMin.x || y <= chunkMin.y || z <= chunkMin.z
            || x >= chunkMin.x + CS || y >= chunkMin.y + CS || z >= chunkMin.z + CS;

        int CellIndex(int cx, int cy, int cz) => (cz * CN + cy) * CN + cx;

        public void Execute()
        {
            vertices.Clear();
            normals.Clear();
            colors.Clear();
            indices.Clear();
            uvs.Clear();
            bary.Clear();
            ores.Clear();
            fields.Clear();
            crystals.Clear();
            crystalNormals.Clear();

            // the first surface (radius 0: unknown, every cell reads depth 0)
            float R = shape[0].w;
            float3 seedOff = shape[0].xyz;

            // Pass 1: one vertex per cell that straddles the iso surface.
            for (int cz = 0; cz < CN; cz++)
            for (int cy = 0; cy < CN; cy++)
            for (int cx = 0; cx < CN; cx++)
            {
                int bx = chunkMin.x + cx - 1, by = chunkMin.y + cy - 1, bz = chunkMin.z + cz - 1;
                float d000 = D(bx, by, bz), d100 = D(bx + 1, by, bz), d010 = D(bx, by + 1, bz), d110 = D(bx + 1, by + 1, bz);
                float d001 = D(bx, by, bz + 1), d101 = D(bx + 1, by, bz + 1), d011 = D(bx, by + 1, bz + 1), d111 = D(bx + 1, by + 1, bz + 1);
                int mask = (d000 > Iso ? 1 : 0) | (d100 > Iso ? 2 : 0) | (d010 > Iso ? 4 : 0) | (d110 > Iso ? 8 : 0)
                         | (d001 > Iso ? 16 : 0) | (d101 > Iso ? 32 : 0) | (d011 > Iso ? 64 : 0) | (d111 > Iso ? 128 : 0);
                int ci = CellIndex(cx, cy, cz);
                if (mask == 0 || mask == 255) { cellValid[ci] = 0; continue; }

                float3 acc = 0; int n = 0;
                // 12 cube edges
                Edge(ref acc, ref n, d000, d100, new float3(0, 0, 0), new float3(1, 0, 0));
                Edge(ref acc, ref n, d010, d110, new float3(0, 1, 0), new float3(1, 1, 0));
                Edge(ref acc, ref n, d001, d101, new float3(0, 0, 1), new float3(1, 0, 1));
                Edge(ref acc, ref n, d011, d111, new float3(0, 1, 1), new float3(1, 1, 1));
                Edge(ref acc, ref n, d000, d010, new float3(0, 0, 0), new float3(0, 1, 0));
                Edge(ref acc, ref n, d100, d110, new float3(1, 0, 0), new float3(1, 1, 0));
                Edge(ref acc, ref n, d001, d011, new float3(0, 0, 1), new float3(0, 1, 1));
                Edge(ref acc, ref n, d101, d111, new float3(1, 0, 1), new float3(1, 1, 1));
                Edge(ref acc, ref n, d000, d001, new float3(0, 0, 0), new float3(0, 0, 1));
                Edge(ref acc, ref n, d100, d101, new float3(1, 0, 0), new float3(1, 0, 1));
                Edge(ref acc, ref n, d010, d011, new float3(0, 1, 0), new float3(0, 1, 1));
                Edge(ref acc, ref n, d110, d111, new float3(1, 1, 0), new float3(1, 1, 1));

                float3 local = new float3(cx - 1, cy - 1, cz - 1) + acc / math.max(1, n);
                cellVerts[ci] = local * voxelSize;
                cellValid[ci] = 1;
                // outward normal from the density gradient (solid = high density)
                float3 grad = new float3(
                    (d100 + d110 + d101 + d111) - (d000 + d010 + d001 + d011),
                    (d010 + d110 + d011 + d111) - (d000 + d100 + d001 + d101),
                    (d001 + d101 + d011 + d111) - (d000 + d100 + d010 + d110));
                float gl = math.length(grad);
                float3 nrm = gl > 1e-3f ? -grad / gl : new float3(0, 1, 0);
                float3 g = new float3(chunkMin.x, chunkMin.y, chunkMin.z) + local;
                cellAO[ci] = Occlusion(g, nrm);
                cellNormals[ci] = nrm;
                float3 pc = g - size * 0.5f;
                float rr = math.length(pc);
                float3 dirc = pc / math.max(rr, 1e-3f);
                // (exact, per cell: an 8 m lattice was a metre out in places, and spires' ice showed on plain ground)
                float depth = R > 0f ? AsteroidShape.FaceCarved(AsteroidShape.Depth(pc, rr, R * (1f + AsteroidShape.Lump(dirc, seedOff)), shape) * voxelSize, dirc) : 0f;
                cellColors[ci] = CellColor(bx, by, bz, mask, g, depth, out var oreW, out float wornF);
                cellOre[ci] = oreW;
                cellExtra[ci] = new float2(wornF, Cavity(g));
                cellField[ci] = new float4(noise.snoise(dirc * 1.25f + 3.1f), noise.snoise(dirc * 1.4f + 11.7f), 0f, depth);
            }

            // convexity per surface cell, from its six neighbours' vertices and smooth normals: the divergence of the
            // normal (1/m; + on a ridge, − in a crease). Neighbours outside this chunk's cells are evaluated from the
            // density itself, so both sides of a chunk seam agree.
            for (int cz = 0; cz < CN; cz++)
            for (int cy = 0; cy < CN; cy++)
            for (int cx = 0; cx < CN; cx++)
            {
                int ci = CellIndex(cx, cy, cz);
                if (cellValid[ci] == 0) continue;
                float3 pi = cellVerts[ci], ni = cellNormals[ci];
                float sum = 0f; int cnt = 0;
                for (int o = 0; o < 6; o++)
                {
                    int3 off = o == 0 ? new int3(1, 0, 0) : o == 1 ? new int3(-1, 0, 0) : o == 2 ? new int3(0, 1, 0)
                             : o == 3 ? new int3(0, -1, 0) : o == 4 ? new int3(0, 0, 1) : new int3(0, 0, -1);
                    int3 q = new int3(cx, cy, cz) + off;
                    float3 pj, nj;
                    if (q.x >= 0 && q.y >= 0 && q.z >= 0 && q.x < CN && q.y < CN && q.z < CN)
                    {
                        int qi = CellIndex(q.x, q.y, q.z);
                        if (cellValid[qi] == 0) continue;
                        pj = cellVerts[qi]; nj = cellNormals[qi];
                    }
                    else if (!EvalCell(chunkMin.x + q.x - 1, chunkMin.y + q.y - 1, chunkMin.z + q.z - 1, out pj, out nj)) continue;
                    else pj = (pj - new float3(chunkMin.x, chunkMin.y, chunkMin.z)) * voxelSize;
                    float3 d = pj - pi;
                    sum += math.dot(nj - ni, d) / math.max(math.dot(d, d), 0.25f);
                    cnt++;
                }
                var f = cellField[ci];
                f.z = cnt > 0 ? sum / cnt : 0f;
                cellField[ci] = f;
            }

            // Pass 2: one quad per grid edge (owned by this chunk) that crosses the surface.
            for (int z = 0; z < CS; z++)
            for (int y = 0; y < CS; y++)
            for (int x = 0; x < CS; x++)
            {
                int px = chunkMin.x + x, py = chunkMin.y + y, pz = chunkMin.z + z;
                byte d0 = D(px, py, pz);
                bool s0 = d0 > Iso;
                for (int axis = 0; axis < 3; axis++)
                {
                    int qx = px + (axis == 0 ? 1 : 0), qy = py + (axis == 1 ? 1 : 0), qz = pz + (axis == 2 ? 1 : 0);
                    bool s1 = D(qx, qy, qz) > Iso;
                    if (s0 == s1) continue;

                    // local cell coords of the edge base (cell index 0 == chunkMin - 1)
                    int lx = x + 1, ly = y + 1, lz = z + 1;
                    int3 eu, ev;
                    if (axis == 0) { eu = new int3(0, 1, 0); ev = new int3(0, 0, 1); }
                    else if (axis == 1) { eu = new int3(0, 0, 1); ev = new int3(1, 0, 0); }
                    else { eu = new int3(1, 0, 0); ev = new int3(0, 1, 0); }

                    int3 b = new int3(lx, ly, lz);
                    int3 c00 = b - eu - ev, c10 = b - ev, c11 = b, c01 = b - eu;
                    int i00 = CellIndex(c00.x, c00.y, c00.z), i10 = CellIndex(c10.x, c10.y, c10.z);
                    int i11 = CellIndex(c11.x, c11.y, c11.z), i01 = CellIndex(c01.x, c01.y, c01.z);
                    if (cellValid[i00] == 0 || cellValid[i10] == 0 || cellValid[i11] == 0 || cellValid[i01] == 0) continue;

                    float3 dir = axis == 0 ? new float3(1, 0, 0) : axis == 1 ? new float3(0, 1, 0) : new float3(0, 0, 1);
                    int sx = px, sy = py, sz = pz;
                    if (!s0) { dir = -dir; sx = qx; sy = qy; sz = qz; }
                    byte mat = material[(sz * size + sy) * size + sx];
                    // the "air" side is solid rock of another shard: this face is where the Grumble broke
                    if (closed == 2 && (s0 ? Raw(qx, qy, qz) : Raw(px, py, pz)) > Iso) mat = CoreMat;
                    Color32 k00 = cellColors[i00], k10 = cellColors[i10], k11 = cellColors[i11], k01 = cellColors[i01];
                    float4 o00 = cellOre[i00], o10 = cellOre[i10], o11 = cellOre[i11], o01 = cellOre[i01];
                    float4 f00 = cellField[i00], f10 = cellField[i10], f11 = cellField[i11], f01 = cellField[i01];

                    float3 v00 = cellVerts[i00], v10 = cellVerts[i10], v11 = cellVerts[i11], v01 = cellVerts[i01];
                    float a00 = cellAO[i00], a10 = cellAO[i10], a11 = cellAO[i11], a01 = cellAO[i01];
                    float3 n00 = cellNormals[i00], n10 = cellNormals[i10], n11 = cellNormals[i11], n01 = cellNormals[i01];
                    float2 e00 = cellExtra[i00], e10 = cellExtra[i10], e11 = cellExtra[i11], e01 = cellExtra[i01];
                    uint h = math.hash(new int3(sx, sy, sz));
                    float j1 = Jitter(h), j2 = Jitter(h * 747796405u + 2891336453u);
                    // (the facet's brightness jitter rides in the fraction of the material id, not baked into the colour:
                    // the shader keeps it up close and fades it out far away, where it read as a "sponge" of noise)
                    Tri(v00, v10, v11, a00, a10, a11, n00, n10, n11, e00, e10, e11, mat, JitFrac(j1), dir, k00, k10, k11, o00, o10, o11, f00, f10, f11);
                    Tri(v00, v11, v01, a00, a11, a01, n00, n11, n01, e00, e11, e01, mat, JitFrac(j2), dir, k00, k11, k01, o00, o11, o01, f00, f11, f01);
                    // gems: about one exposed ore face in three grows a crystal cluster
                    if (mat >= VoxelMaterials.FirstOre && mat <= VoxelMaterials.LastOre && (h % 3u) == 0u)
                    {
                        float3 c = (v00 + v10 + v11 + v01) * 0.25f;
                        float3 fn = math.normalize(math.cross(v10 - v00, v11 - v00));
                        if (math.dot(fn, dir) < 0) fn = -fn;
                        crystals.Add(new float4(c, mat));
                        crystalNormals.Add(fn);
                    }
                    // scatter: about one open-sky rock face in 45 keeps a few loose stones (or a half-buried boulder).
                    // w < 0 marks it, with the face's tinted colour packed in (24 bits fit a float exactly)
                    else if (mat >= VoxelMaterials.FirstRock && mat <= VoxelMaterials.LastRock && ((h >> 7) % 45u) == 3u)
                    {
                        float3 fn = math.normalize(math.cross(v10 - v00, v11 - v00));
                        if (math.dot(fn, dir) < 0) fn = -fn;
                        float3 radial = math.normalizesafe(new float3(sx, sy, sz) - size * 0.5f);
                        // (only on the first crust: a freshly dug pit floor doesn't sprout pebbles)
                        if (math.dot(fn, radial) > 0.72f && f00.w < 1.2f)
                        {
                            float3 c = (v00 + v10 + v11 + v01) * 0.25f;
                            Color32 col = palette[mat];
                            if (col.a == 0) col = Province(Weather(col, new float3(sx, sy, sz), size * 0.5f), new float3(sx, sy, sz), size * 0.5f);
                            crystals.Add(new float4(c, -1f - (col.r << 16 | col.g << 8 | col.b)));
                            crystalNormals.Add(fn);
                        }
                    }
                }
            }
        }

        static void Edge(ref float3 acc, ref int n, float da, float db, float3 a, float3 b)
        {
            if ((da > Iso) == (db > Iso)) return;
            float t = (Iso - da) / (db - da);
            acc += math.lerp(a, b, math.saturate(t));
            n++;
        }

        /// <summary>
        /// Plain rock weathers unevenly: a slow brightness and rose/slate drift with finer mottling inside it. The
        /// provinces (sand, sage, slate, home rose) are no longer baked in here: the shader cuts them per pixel from
        /// the fields in UV3, so a border is a crisp line instead of ten metres of colour bleed.
        /// </summary>
        static Color32 Weather(Color32 c, float3 p, float centre)
        {
            float big = noise.snoise(p * 0.032f);
            float fine = noise.snoise(p * 0.12f + 17.3f);
            float t = math.clamp(big + fine * 0.3f, -1f, 1f);
            float br = 1f + 0.05f * fine;
            float r = c.r * (1f + 0.08f * t) * br, g = c.g * (1f + 0.01f * t) * br, b = c.b * (1f - 0.06f * t) * br;
            return new Color32((byte)math.clamp(r, 0f, 255f), (byte)math.clamp(g, 0f, 255f), (byte)math.clamp(b, 0f, 255f), c.a);
        }

        /// <summary>The province tint, cut hard (same fields and thresholds as the Toon shader), for loose stones.</summary>
        static Color32 Province(Color32 c, float3 p, float centre)
        {
            float3 dir = math.normalize(p - centre + new float3(1e-3f, 0, 0));
            float ra = noise.snoise(dir * 1.25f + 3.1f);
            float rb = noise.snoise(dir * 1.4f + 11.7f);
            float3 tint = new float3(1f, 1f, 1f);
            if (ra > ProvA) tint = new float3(1.15f, 1.03f, 0.8f);      // sand
            if (-ra > ProvA) tint = new float3(0.8f, 1.06f, 0.86f);     // sage
            if (rb > ProvB) tint = new float3(0.78f, 0.88f, 1.16f);     // slate
            return new Color32((byte)math.clamp(c.r * tint.x, 0f, 255f), (byte)math.clamp(c.g * tint.y, 0f, 255f), (byte)math.clamp(c.b * tint.z, 0f, 255f), c.a);
        }

        // (keep in step with Toon.shader's province block)
        const float ProvA = 0.3f, ProvB = 0.42f;
        /// <summary>One cell's surface vertex (global voxel coords) and smooth normal, straight from the density.</summary>
        bool EvalCell(int bx, int by, int bz, out float3 pos, out float3 nrm)
        {
            pos = 0; nrm = 0;
            float d000 = D(bx, by, bz), d100 = D(bx + 1, by, bz), d010 = D(bx, by + 1, bz), d110 = D(bx + 1, by + 1, bz);
            float d001 = D(bx, by, bz + 1), d101 = D(bx + 1, by, bz + 1), d011 = D(bx, by + 1, bz + 1), d111 = D(bx + 1, by + 1, bz + 1);
            int mask = (d000 > Iso ? 1 : 0) | (d100 > Iso ? 2 : 0) | (d010 > Iso ? 4 : 0) | (d110 > Iso ? 8 : 0)
                     | (d001 > Iso ? 16 : 0) | (d101 > Iso ? 32 : 0) | (d011 > Iso ? 64 : 0) | (d111 > Iso ? 128 : 0);
            if (mask == 0 || mask == 255) return false;
            float3 acc = 0; int n = 0;
            Edge(ref acc, ref n, d000, d100, new float3(0, 0, 0), new float3(1, 0, 0));
            Edge(ref acc, ref n, d010, d110, new float3(0, 1, 0), new float3(1, 1, 0));
            Edge(ref acc, ref n, d001, d101, new float3(0, 0, 1), new float3(1, 0, 1));
            Edge(ref acc, ref n, d011, d111, new float3(0, 1, 1), new float3(1, 1, 1));
            Edge(ref acc, ref n, d000, d010, new float3(0, 0, 0), new float3(0, 1, 0));
            Edge(ref acc, ref n, d100, d110, new float3(1, 0, 0), new float3(1, 1, 0));
            Edge(ref acc, ref n, d001, d011, new float3(0, 0, 1), new float3(0, 1, 1));
            Edge(ref acc, ref n, d101, d111, new float3(1, 0, 1), new float3(1, 1, 1));
            Edge(ref acc, ref n, d000, d001, new float3(0, 0, 0), new float3(0, 0, 1));
            Edge(ref acc, ref n, d100, d101, new float3(1, 0, 0), new float3(1, 0, 1));
            Edge(ref acc, ref n, d010, d011, new float3(0, 1, 0), new float3(0, 1, 1));
            Edge(ref acc, ref n, d110, d111, new float3(1, 1, 0), new float3(1, 1, 1));
            pos = new float3(bx, by, bz) + acc / math.max(1, n);
            float3 grad = new float3(
                (d100 + d110 + d101 + d111) - (d000 + d010 + d001 + d011),
                (d010 + d110 + d011 + d111) - (d000 + d100 + d001 + d101),
                (d001 + d101 + d011 + d111) - (d000 + d100 + d010 + d110));
            float gl = math.length(grad);
            nrm = gl > 1e-3f ? -grad / gl : new float3(0, 1, 0);
            return true;
        }

        // subtle per-facet brightness jitter -> hand-painted faceted feel
        static float Jitter(uint h) => 0.91f + (h & 1023u) / 1023f * 0.18f;


        /// <summary>
        /// One surface cell: the plain rock from the solid voxels at its 8 corners (weathered, darker where freshly
        /// broken), and the ore by how much of the cell it fills. The ore rides separately (colour × weight, weight)
        /// so the shader can cut the vein's edge per pixel: a crisp, rounded vein, neither a voxel square nor the
        /// soft smear of a colour blended across the facets ("watercolour bleed", eval18).
        /// </summary>
        Color32 CellColor(int bx, int by, int bz, int mask, float3 p, float depth, out float4 oreOut, out float wornOut)
        {
            float3 ore = 0; float oreA = 0; int oreN = 0, solidN = 0; byte rock = 0; float worn = 0;
            bool cut = false;
            oreOut = 0;
            wornOut = 0;
            for (int k = 0; k < 8; k++)
            {
                int vx = bx + (k & 1), vy = by + ((k >> 1) & 1), vz = bz + ((k >> 2) & 1);
                if ((mask & (1 << k)) == 0)
                {
                    if (closed != 0 && Raw(vx, vy, vz) > Iso) cut = true;
                    continue;
                }
                byte m = M(vx, vy, vz);
                worn += W(vx, vy, vz);
                solidN++;
                if (m >= VoxelMaterials.FirstOre && m <= VoxelMaterials.LastOre)
                {
                    var oc = palette[m];
                    ore += new float3(oc.r, oc.g, oc.b); oreA += oc.a; oreN++;
                }
                else rock = m;
            }
            if (cut && closed == 2)
            {
                // where a shard parted from its neighbour: the Grumble's hot core, glowing, hottest deep inside
                float depthC = math.saturate(1f - math.length(p - size * 0.5f) / (size * 0.42f));
                uint h = math.hash(new int3(bx, by, bz));
                float j = 0.95f + (h & 255u) / 255f * 0.1f;
                float3 hot = math.lerp(new float3(232f, 96f, 52f), new float3(255f, 196f, 110f), depthC) * j;
                return new Color32((byte)math.min(255f, hot.x), (byte)math.min(255f, hot.y), (byte)math.min(255f, hot.z), (byte)math.lerp(70f, 150f, depthC));
            }
            // a cell that is all ore still needs a rock under it (the vein's edge is cut between this and its neighbours)
            if (rock == 0) rock = depth < 6f ? VoxelMaterials.Fluffstone : depth < 22f ? VoxelMaterials.Grumblestone
                                : depth < 34f ? VoxelMaterials.Bramblerock : depth < 46f ? VoxelMaterials.Sulkstone : VoxelMaterials.Heartshell;
            var rc = palette[rock];
            if (rc.a == 0) rc = Weather(rc, p, size * 0.5f);
            // freshly broken rock is no longer painted into the corners (that blend made every crater "a soft-edged
            // dent", eval19): the wear rides in UV1 and the shader cuts the hole's rim crisp
            wornOut = cut ? 1f : worn / (255f * math.max(1, solidN));
            rc.a = 0;
            if (oreN == 0) return rc;
            float w = oreN == solidN ? 1f : math.smoothstep(0f, 0.7f, oreN / (float)math.max(1, solidN));
            float3 o = math.pow(ore / oreN / 255f, 2.2f);
            oreOut = new float4(o * w, w);
            rc.a = (byte)math.clamp(oreA / oreN * w, 0f, 255f);
            return rc;
        }

        /// <summary>A facet jitter (0.91-1.09) as a fraction 0-0.9 to add to the material id (Toon decodes it).</summary>
        static float JitFrac(float j) => math.saturate((j - 0.91f) / 0.18f) * 0.9f;

        bool Tri(float3 a, float3 b, float3 c, float aa, float ab, float ac, float3 na, float3 nb, float3 nc, float2 ba, float2 bb, float2 bc, byte mat, float jit, float3 dir, Color32 ca, Color32 cb, Color32 cc,
                 float4 oa, float4 ob, float4 oc, float4 fa, float4 fb, float4 fc)
        {
            float3 n = math.cross(b - a, c - a);
            float len = math.length(n);
            if (len < 1e-6f) return false;
            bool flip = math.dot(n, dir) < 0;
            if (flip)
            {
                var t = b; b = c; c = t; n = -n; var ta = ab; ab = ac; ac = ta; var tb = bb; bb = bc; bc = tb; var tn = nb; nb = nc; nc = tn; var tc = cb; cb = cc; cc = tc;
                var to = ob; ob = oc; oc = to; var tf = fb; fb = fc; fc = tf;
            }
            n /= len;
            int i = vertices.Length;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(Lean(n, na)); normals.Add(Lean(n, nb)); normals.Add(Lean(n, nc));
            colors.Add(ca); colors.Add(cb); colors.Add(cc);
            float mj = mat + jit;
            uvs.Add(new float2(aa, mj)); uvs.Add(new float2(ab, mj)); uvs.Add(new float2(ac, mj));
            bary.Add(ba); bary.Add(bb); bary.Add(bc);
            ores.Add(oa); ores.Add(ob); ores.Add(oc);
            fields.Add(fa); fields.Add(fb); fields.Add(fc);
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
            return flip;
        }

        static float3 Lean(float3 face, float3 smooth)
        {
            if (math.dot(face, smooth) < 0.2f) return face;     // a sharp edge: keep the facet
            return math.normalize(math.lerp(face, smooth, Smooth));
        }

        /// <summary>
        /// How hollow the rock round a surface point is, at about 2.5 m: the share of solid rock in a shell round it.
        /// −1 on a ridge or a lone knob, 0 on flat ground, +1 down in a crease or the floor of a pit. The shader
        /// darkens the hollows and lights the ridges with it, so the colour follows the form.
        /// </summary>
        float Cavity(float3 p)
        {
            float solid = 0f; int n = 0;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0 && dz == 0) continue;
                float3 d = math.normalize(new float3(dx, dy, dz));
                int3 q0 = (int3)math.round(p + d * 1.6f);
                int3 q1 = (int3)math.round(p + d * 2.9f);
                solid += D(q0.x, q0.y, q0.z) + D(q1.x, q1.y, q1.z) * 0.8f;
                n++;
            }
            float f = solid / (n * 1.8f * 255f);
            return math.clamp((f - 0.5f) * 2.6f, -1f, 1f);
        }

        /// <summary>
        /// How open the sky is above a surface point: samples the density field along directions in the
        /// outward hemisphere at four distances. Open ground ≈ 1, a crease ≈ 0.6, a tunnel ≈ 0.2.
        /// </summary>
        float Occlusion(float3 p, float3 n)
        {
            float occ = 0, wsum = 0;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0 && dz == 0) continue;
                float3 d = math.normalize(new float3(dx, dy, dz));
                float cosw = math.dot(d, n);
                if (cosw < 0.15f) continue;
                for (int k = 0; k < 4; k++)
                {
                    float r = k == 0 ? 1.7f : k == 1 ? 3.2f : k == 2 ? 6f : 11f;
                    float w = cosw * (k == 0 ? 1f : k == 1 ? 0.85f : k == 2 ? 0.65f : 0.5f);
                    int3 q = (int3)math.round(p + d * r);
                    occ += w * (D(q.x, q.y, q.z) > Iso ? 1f : 0f);
                    wsum += w;
                }
            }
            float o = wsum > 0 ? occ / wsum : 0f;
            return math.saturate(1f - o * 1.55f);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public struct BakeColliderJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<EntityId> meshIds;
        public void Execute(int index) => Physics.BakeMesh(meshIds[index], false);
    }
}
