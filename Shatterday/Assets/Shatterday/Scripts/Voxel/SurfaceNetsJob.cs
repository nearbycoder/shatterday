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
    /// </summary>
    [BurstCompile]
    public struct SurfaceNetsJob : IJob
    {
        public const int CS = VoxelWorld.ChunkSize;
        public const int CN = CS + 1; // cells per axis (one extra on the negative side)
        const float Iso = 127.5f;

        [ReadOnly] public NativeArray<byte> density;
        [ReadOnly] public NativeArray<byte> material;
        [ReadOnly] public NativeArray<Color32> palette;
        public int size;
        public int3 chunkMin;
        public float voxelSize;

        public NativeList<float3> vertices;
        public NativeList<float3> normals;
        public NativeList<Color32> colors;
        public NativeList<int> indices;
        public NativeArray<float3> cellVerts;
        public NativeArray<byte> cellValid;

        byte D(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) return 0;
            return density[(z * size + y) * size + x];
        }

        int CellIndex(int cx, int cy, int cz) => (cz * CN + cy) * CN + cx;

        public void Execute()
        {
            vertices.Clear();
            normals.Clear();
            colors.Clear();
            indices.Clear();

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
                    Color32 col = palette[mat];
                    if (col.a == 0) col = Drift(col, new float3(sx, sy, sz));

                    float3 v00 = cellVerts[i00], v10 = cellVerts[i10], v11 = cellVerts[i11], v01 = cellVerts[i01];
                    uint h = math.hash(new int3(sx, sy, sz));
                    Tri(v00, v10, v11, dir, Shade(col, h));
                    Tri(v00, v11, v01, dir, Shade(col, h * 747796405u + 2891336453u));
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
        /// Plain rock drifts between dusty rose and slate blue in big soft patches (plus finer mottling),
        /// so a whole hillside of Fluffstone isn't one flat lavender.
        /// </summary>
        static Color32 Drift(Color32 c, float3 p)
        {
            float big = noise.snoise(p * 0.032f);
            float fine = noise.snoise(p * 0.12f + 17.3f);
            float t = math.clamp(big + fine * 0.3f, -1f, 1f);
            float br = 1f + 0.05f * fine;
            float r = c.r * (1f + 0.10f * t) * br, g = c.g * (1f + 0.01f * t) * br, b = c.b * (1f - 0.08f * t) * br;
            return new Color32((byte)math.clamp(r, 0f, 255f), (byte)math.clamp(g, 0f, 255f), (byte)math.clamp(b, 0f, 255f), c.a);
        }

        static Color32 Shade(Color32 c, uint h)
        {
            // subtle per-facet brightness jitter -> hand-painted faceted feel
            float j = 0.95f + (h & 1023u) / 1023f * 0.10f;
            return new Color32((byte)math.min(255, c.r * j), (byte)math.min(255, c.g * j), (byte)math.min(255, c.b * j), c.a);
        }

        void Tri(float3 a, float3 b, float3 c, float3 dir, Color32 col)
        {
            float3 n = math.cross(b - a, c - a);
            float len = math.length(n);
            if (len < 1e-6f) return;
            if (math.dot(n, dir) < 0) { var t = b; b = c; c = t; n = -n; }
            n /= len;
            int i = vertices.Length;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(n); normals.Add(n); normals.Add(n);
            colors.Add(col); colors.Add(col); colors.Add(col);
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
        }
    }

    [BurstCompile]
    public struct BakeColliderJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<EntityId> meshIds;
        public void Execute(int index) => Physics.BakeMesh(meshIds[index], false);
    }
}
