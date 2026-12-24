using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Voxel
{
    /// <summary>Result of a dig operation: removed volume per material (m³).</summary>
    public sealed class DigResult
    {
        public readonly float[] removedByMaterial = new float[VoxelMaterials.MaxMaterials];
        public float totalRemoved;
        public float blockedByHardness; // density that could not be removed (tool too weak)
        public byte hardestBlockedMaterial;
        public void Clear()
        {
            Array.Clear(removedByMaterial, 0, removedByMaterial.Length);
            totalRemoved = 0; blockedByHardness = 0; hardestBlockedMaterial = 0;
        }
    }

    /// <summary>
    /// The destructible asteroid. Owns a dense voxel grid (density + material),
    /// meshes it in 16³ chunks with Burst surface-nets jobs, and bakes colliders off-thread.
    /// </summary>
    public class VoxelWorld : MonoBehaviour
    {
        public const int ChunkSize = 16;
        public const byte Iso = 128;

        public int chunksPerAxis = 8;
        public float voxelSize = 1f;
        public Material terrainMaterial;
        public int maxChunksPerFrame = 24;

        public int Size { get; private set; }
        public NativeArray<byte> Density;
        public NativeArray<byte> Material;
        /// <summary>
        /// Fresh-break "wear" per voxel (0 = weathered, 255 = just broken): digs and blasts raise it around
        /// their hole, and the mesher darkens worn rock, so every crater has a dark, freshly-cut inside.
        /// </summary>
        public NativeArray<byte> Wear;
        public double InitialVolume { get; private set; }
        public double RemainingVolume { get; private set; }
        public Vector3 Center => transform.position;
        public bool IsReady { get; private set; }
        public event Action<DigResult, Vector3> Dug;
        /// <summary>Every dig that took rock away: where, and how many m³ (GrumbleBites keeps a map of the digging for
        /// the hub's view and the shift report). Allocation-free; listeners must stay cheap.</summary>
        public static Action<Vector3, float> DigTap;

        NativeArray<Color32> _palette;
        /// <summary>The Grumble's first surface (<see cref="AsteroidShape"/>): the mesher colours rock by its depth
        /// under it. All zero until the generator (or a loaded game) describes it; the mesher then reads depth 0.</summary>
        public NativeArray<float4> Shape;
        VoxelChunk[] _chunks;
        /// <summary>Goes up with every change to the rock, so a save can tell whether the voxels need writing again.</summary>
        public int Edits { get; private set; }

        /// <summary>
        /// The web build's way of meshing (a browser tab has one thread and little memory): chunks go one at a time
        /// through one shared set of buffers, nearest the focus first, until the frame's time is spent, and their
        /// colliders cook the same way behind them. -voxels-oneatatime tries it on a desktop build.
        /// </summary>
        public static readonly bool OneAtATime = Core.Web.On || Array.IndexOf(Environment.GetCommandLineArgs(), "-voxels-oneatatime") >= 0;
        const float MeshMs = 5f, BakeMs = 2.5f;     // per frame
        ChunkBuffers _shared;
        readonly List<VoxelChunk> _toBake = new List<VoxelChunk>();
        readonly HashSet<int> _dirty = new HashSet<int>();
        readonly List<int> _dirtyList = new List<int>();
        Transform _focus;

        // pending collider bakes
        JobHandle _bakeHandle;
        NativeArray<EntityId> _bakeIds;
        readonly List<VoxelChunk> _bakeChunks = new List<VoxelChunk>();

        public void SetFocus(Transform t) => _focus = t;

        public Vector3 VoxelToWorld(int3 v) => transform.position + ((Vector3)(float3)v - Vector3.one * (Size * 0.5f)) * voxelSize;
        public Vector3 VoxelToWorld(Vector3 v) => transform.position + (v - Vector3.one * (Size * 0.5f)) * voxelSize;
        public Vector3 WorldToVoxel(Vector3 w) => (w - transform.position) / voxelSize + Vector3.one * (Size * 0.5f);
        public int Index(int x, int y, int z) => (z * Size + y) * Size + x;
        public bool InBounds(int x, int y, int z) => x >= 0 && y >= 0 && z >= 0 && x < Size && y < Size && z < Size;

        public void Allocate(int chunks, float voxel)
        {
            Dispose();
            chunksPerAxis = chunks;
            voxelSize = voxel;
            Size = chunks * ChunkSize;
            int n = Size * Size * Size;
            Density = new NativeArray<byte>(n, Allocator.Persistent);
            Material = new NativeArray<byte>(n, Allocator.Persistent);
            Wear = new NativeArray<byte>(n, Allocator.Persistent);
            _palette = new NativeArray<Color32>(VoxelMaterials.MaxMaterials, Allocator.Persistent);
            Shape = new NativeArray<float4>(AsteroidShape.Slots, Allocator.Persistent);
            RefreshPalette();
        }

        /// <summary>A brand-new asteroid has no fresh breaks.</summary>
        public void ClearWear()
        {
            if (!Wear.IsCreated) return;
            // a native zero block, not a managed one: a 4 MB new byte[] per new game was pure garbage
            var zero = new NativeArray<byte>(Wear.Length, Allocator.TempJob, NativeArrayOptions.ClearMemory);
            Wear.CopyFrom(zero);
            zero.Dispose();
        }

        public void RefreshPalette()
        {
            for (int i = 0; i < VoxelMaterials.MaxMaterials; i++)
            {
                var c = VoxelMaterials.Get((byte)i).color;
                // ore faces are the vein in the rock (deeper, richer); the crystals on top carry the bright gem colour
                if (VoxelMaterials.IsOre((byte)i)) c = new Color32((byte)(c.r * 0.72f), (byte)(c.g * 0.72f), (byte)(c.b * 0.72f), c.a);
                _palette[i] = c;
            }
        }

        public System.Collections.Generic.IReadOnlyList<VoxelChunk> Chunks => _chunks;

        /// <summary>Called after the generator has filled the arrays.</summary>
        public void BuildAll()
        {
            if (_chunks != null) foreach (var c in _chunks) if (c) Destroy(c.gameObject);
            _toBake.Clear();
            Edits++;
            int cpa = chunksPerAxis;
            _chunks = new VoxelChunk[cpa * cpa * cpa];
            for (int cz = 0; cz < cpa; cz++)
            for (int cy = 0; cy < cpa; cy++)
            for (int cx = 0; cx < cpa; cx++)
            {
                int ci = (cz * cpa + cy) * cpa + cx;
                var go = new GameObject($"Chunk_{cx}_{cy}_{cz}");
                go.layer = gameObject.layer;
                go.transform.SetParent(transform, false);
                var min = new int3(cx, cy, cz) * ChunkSize;
                go.transform.position = VoxelToWorld(min);
                var ch = go.AddComponent<VoxelChunk>();
                ch.Init(min, terrainMaterial);
                _chunks[ci] = ch;
                _dirty.Add(ci);
            }
            RecountVolume();
            InitialVolume = RemainingVolume;
            // synchronous initial mesh
            while (_dirty.Count > 0) ProcessDirty(int.MaxValue, true);
            CompleteBakes();
            IsReady = true;
        }

        bool _closed;

        /// <summary>
        /// The ending: re-mesh every chunk as a closed solid piece (cut sides and all), so when the Grumble breaks
        /// apart the pieces are chunky rock, not hollow shells. Colliders stay as they were (the shatter turns them
        /// off). <see cref="RebuildSurface"/> puts the normal surface back.
        /// </summary>
        public void BuildShatterPieces()
        {
            if (_chunks == null || !Density.IsCreated) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            CompleteBakes();
            _closed = true;
            for (int i = 0; i < _chunks.Length; i++) _dirty.Add(i);
            ProcessDirty(int.MaxValue, false, false);
            Debug.Log($"[SHATTERDAY] shatter pieces meshed in {sw.ElapsedMilliseconds} ms");
        }

        // ─────────────────────────── the finale's shards ───────────────────────────
        readonly List<GameObject> _shards = new List<GameObject>();
        readonly List<MeshRenderer> _hiddenChunks = new List<MeshRenderer>();

        [Unity.Burst.BurstCompile]
        struct ShardMapJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> seeds;
            [ReadOnly] public NativeArray<byte> density;
            [WriteOnly] public NativeArray<byte> groups;
            public int size; public float jag;
            public void Execute(int i)
            {
                if (density[i] == 0) { groups[i] = 255; return; }
                int x = i % size, y = (i / size) % size, z = i / (size * size);
                var p = new float3(x, y, z);
                // a wobbly Voronoi split: the break lines wander like real fractures instead of slicing flat
                // (one broad octave: a finer one roughened the broken faces into a speckle of core and crust)
                var w = p + jag * new float3(noise.snoise(p * 0.045f), noise.snoise(p * 0.045f + 31.7f), noise.snoise(p * 0.045f + 71.3f));
                int best = 0; float bd = float.MaxValue;
                for (int k = 0; k < seeds.Length; k++) { float d = math.distancesq(w, seeds[k]); if (d < bd) { bd = d; best = k; } }
                groups[i] = (byte)best;
            }
        }

        [Unity.Burst.BurstCompile]
        struct ChunkShardsJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<byte> density;
            [ReadOnly] public NativeArray<byte> groups;
            [WriteOnly] public NativeArray<int> masks;
            public int size, cpa;
            public void Execute(int ci)
            {
                int cx = ci % cpa, cy = (ci / cpa) % cpa, cz = ci / (cpa * cpa);
                int x0 = cx * ChunkSize - 1, y0 = cy * ChunkSize - 1, z0 = cz * ChunkSize - 1;
                int m = 0;
                for (int z = math.max(0, z0); z <= math.min(size - 1, z0 + ChunkSize + 1); z++)
                for (int y = math.max(0, y0); y <= math.min(size - 1, y0 + ChunkSize + 1); y++)
                for (int x = math.max(0, x0); x <= math.min(size - 1, x0 + ChunkSize + 1); x++)
                {
                    int i = (z * size + y) * size + x;
                    if (density[i] > Iso && groups[i] < 31) m |= 1 << groups[i];
                }
                masks[ci] = m;
            }
        }

        /// <summary>
        /// The ending: the Grumble splits into a dozen solid shards along wandering fracture lines (one closed mesh
        /// each, its broken faces glowing like a hot core), replacing the chunk surface until <see cref="ClearShards"/>.
        /// Returns one renderer per non-empty shard, index = shard id (null when empty).
        /// </summary>
        public MeshRenderer[] BuildShards(Vector3[] seedsWorld, float jag = 6f)
        {
            var result = new MeshRenderer[seedsWorld.Length];
            if (_chunks == null || !Density.IsCreated || seedsWorld.Length > 31) return result;
            ClearShards();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            CompleteBakes();
            int n = Size * Size * Size, cpa = chunksPerAxis, chunks = cpa * cpa * cpa;
            var groups = new NativeArray<byte>(n, Allocator.TempJob);
            var seeds = new NativeArray<float3>(seedsWorld.Length, Allocator.TempJob);
            for (int k = 0; k < seedsWorld.Length; k++) seeds[k] = (float3)WorldToVoxel(seedsWorld[k]);
            var masks = new NativeArray<int>(chunks, Allocator.TempJob);
            var h = new ShardMapJob { seeds = seeds, density = Density, groups = groups, size = Size, jag = jag }.Schedule(n, 8192);
            new ChunkShardsJob { density = Density, groups = groups, masks = masks, size = Size, cpa = cpa }.Schedule(chunks, 4, h).Complete();

            var work = new List<(int ci, int g)>();
            for (int ci = 0; ci < chunks; ci++)
                for (int g = 0; g < seedsWorld.Length; g++)
                    if ((masks[ci] & (1 << g)) != 0) work.Add((ci, g));

            var V = new List<Vector3>[seedsWorld.Length]; var N = new List<Vector3>[seedsWorld.Length];
            var C = new List<Color32>[seedsWorld.Length]; var U = new List<Vector2>[seedsWorld.Length];
            var B = new List<Vector2>[seedsWorld.Length]; var I = new List<int>[seedsWorld.Length];
            var O = new List<Vector4>[seedsWorld.Length]; var F = new List<Vector4>[seedsWorld.Length];
            int cells = SurfaceNetsJob.CN * SurfaceNetsJob.CN * SurfaceNetsJob.CN;
            int Batch = OneAtATime ? 4 : 48;     // (each job's buffers take about 1.2 MB)
            var jobs = new SurfaceNetsJob[Batch];
            var handles = new NativeArray<JobHandle>(Batch, Allocator.Temp);
            for (int start = 0; start < work.Count; start += Batch)
            {
                int cnt = Mathf.Min(Batch, work.Count - start);
                for (int k = 0; k < cnt; k++)
                {
                    var (ci, g) = work[start + k];
                    jobs[k] = new SurfaceNetsJob
                    {
                        density = Density, material = Material, wear = Wear, palette = _palette, shape = Shape, size = Size, closed = 2,
                        groupMap = groups, group = g, chunkMin = _chunks[ci].Min, voxelSize = voxelSize,
                        vertices = new NativeList<float3>(2048, Allocator.TempJob), normals = new NativeList<float3>(2048, Allocator.TempJob),
                        colors = new NativeList<Color32>(2048, Allocator.TempJob), indices = new NativeList<int>(2048, Allocator.TempJob),
                        uvs = new NativeList<float2>(2048, Allocator.TempJob), bary = new NativeList<float2>(2048, Allocator.TempJob),
                        ores = new NativeList<float4>(2048, Allocator.TempJob), fields = new NativeList<float4>(2048, Allocator.TempJob),
                        crystals = new NativeList<float4>(16, Allocator.TempJob), crystalNormals = new NativeList<float3>(16, Allocator.TempJob),
                        cellVerts = new NativeArray<float3>(cells, Allocator.TempJob), cellValid = new NativeArray<byte>(cells, Allocator.TempJob),
                        cellAO = new NativeArray<float>(cells, Allocator.TempJob), cellNormals = new NativeArray<float3>(cells, Allocator.TempJob),
                        cellColors = new NativeArray<Color32>(cells, Allocator.TempJob),
                        cellOre = new NativeArray<float4>(cells, Allocator.TempJob), cellField = new NativeArray<float4>(cells, Allocator.TempJob),
                        cellExtra = new NativeArray<float2>(cells, Allocator.TempJob),
                    };
                    handles[k] = jobs[k].Schedule();
                }
                JobHandle.ScheduleBatchedJobs();
                JobHandle.CompleteAll(handles.GetSubArray(0, cnt));
                for (int k = 0; k < cnt; k++)
                {
                    var j = jobs[k];
                    int g = work[start + k].g;
                    if (j.vertices.Length > 0)
                    {
                        V[g] ??= new List<Vector3>(); N[g] ??= new List<Vector3>(); C[g] ??= new List<Color32>();
                        U[g] ??= new List<Vector2>(); B[g] ??= new List<Vector2>(); I[g] ??= new List<int>();
                        O[g] ??= new List<Vector4>(); F[g] ??= new List<Vector4>();
                        var off = (Vector3)_chunks[work[start + k].ci].transform.localPosition;
                        int b0 = V[g].Count;
                        for (int q = 0; q < j.vertices.Length; q++) { V[g].Add((Vector3)j.vertices[q] + off); N[g].Add(j.normals[q]); C[g].Add(j.colors[q]); U[g].Add(j.uvs[q]); B[g].Add(j.bary[q]); O[g].Add(j.ores[q]); F[g].Add(j.fields[q]); }
                        for (int q = 0; q < j.indices.Length; q++) I[g].Add(j.indices[q] + b0);
                    }
                    j.vertices.Dispose(); j.normals.Dispose(); j.colors.Dispose(); j.indices.Dispose(); j.uvs.Dispose(); j.bary.Dispose();
                    j.ores.Dispose(); j.fields.Dispose(); j.cellOre.Dispose(); j.cellField.Dispose(); j.cellExtra.Dispose();
                    j.crystals.Dispose(); j.crystalNormals.Dispose();
                    j.cellVerts.Dispose(); j.cellValid.Dispose(); j.cellAO.Dispose(); j.cellNormals.Dispose(); j.cellColors.Dispose();
                }
            }
            handles.Dispose();
            groups.Dispose(); seeds.Dispose(); masks.Dispose();

            for (int g = 0; g < seedsWorld.Length; g++)
            {
                if (V[g] == null || V[g].Count == 0) continue;
                var go = new GameObject("Shard " + g);
                go.layer = gameObject.layer;
                go.transform.SetParent(transform, false);
                var mesh = new Mesh { name = go.name, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(V[g]); mesh.SetNormals(N[g]); mesh.SetColors(C[g]); mesh.SetUVs(0, U[g]); mesh.SetUVs(1, B[g]); mesh.SetUVs(2, O[g]); mesh.SetUVs(3, F[g]);
                mesh.SetTriangles(I[g], 0);
                mesh.RecalculateBounds();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = terrainMaterial;
                mr.shadowCastingMode = ShadowCastingMode.On;
                result[g] = mr;
                _shards.Add(go);
            }
            // the open surface goes: the shards are the Grumble now
            foreach (var ch in _chunks)
            {
                if (!ch) continue;
                var mr = ch.GetComponent<MeshRenderer>();
                if (mr && mr.enabled) { mr.enabled = false; _hiddenChunks.Add(mr); }
            }
            Debug.Log($"[SHATTERDAY] {_shards.Count} shards meshed from {work.Count} chunk pieces in {sw.ElapsedMilliseconds} ms");
            return result;
        }

        /// <summary>
        /// The shard <see cref="BuildShards"/> puts the voxel at this world point in: the same wobbly Voronoi split as
        /// <c>ShardMapJob</c>, so things stuck on the rock (the Grumble's face) can ride the piece they sit on.
        /// </summary>
        public int ShardOf(Vector3 world, Vector3[] seedsWorld, float jag = 6f)
        {
            var v = WorldToVoxel(world);
            var p = new float3(Mathf.Round(v.x), Mathf.Round(v.y), Mathf.Round(v.z));
            var w = p + jag * new float3(noise.snoise(p * 0.045f), noise.snoise(p * 0.045f + 31.7f), noise.snoise(p * 0.045f + 71.3f));
            int best = -1; float bd = float.MaxValue;
            for (int k = 0; k < seedsWorld.Length; k++)
            {
                float d = math.distancesq(w, (float3)WorldToVoxel(seedsWorld[k]));
                if (d < bd) { bd = d; best = k; }
            }
            return best;
        }

        /// <summary>Back from the ending: the shards go and the chunk surface comes back.</summary>
        public void ClearShards()
        {
            foreach (var go in _shards)
            {
                if (!go) continue;
                var mf = go.GetComponent<MeshFilter>();
                if (mf && mf.sharedMesh) Destroy(mf.sharedMesh);
                Destroy(go);
            }
            _shards.Clear();
            foreach (var mr in _hiddenChunks) if (mr) mr.enabled = true;
            _hiddenChunks.Clear();
        }

        /// <summary>Back from the ending: the normal open surface, with colliders.</summary>
        public void RebuildSurface()
        {
            if (_chunks == null || !_closed) return;
            _closed = false;
            for (int i = 0; i < _chunks.Length; i++) _dirty.Add(i);
            while (_dirty.Count > 0) ProcessDirty(int.MaxValue, true);
            CompleteBakes();
        }

        /// <summary>Restores a previous remaining volume baseline (save games).</summary>
        public void SetInitialVolume(double v) => InitialVolume = v;

        public void RecountVolume()
        {
            long sum = 0;
            for (int i = 0; i < Density.Length; i++)
                if (Material[i] != VoxelMaterials.Padstone) sum += Density[i];
            RemainingVolume = sum / 255.0 * voxelSize * voxelSize * voxelSize;
        }

        NativeArray<byte> _floatVisited;
        NativeArray<int> _floatQueue, _floatComps, _floatCount;

        /// <summary>
        /// Clears every piece of rock that has come loose from the main body and is smaller than
        /// <paramref name="maxVoxels"/>: digging and blasts can cut a lump free, and it used to hang in the sky for
        /// the rest of the game. Run between shifts (a Burst flood fill over the grid, a few ms). Returns the m³ removed.
        /// </summary>
        public float RemoveFloaters(int maxVoxels = 40000)
        {
            if (!Density.IsCreated) return 0f;
            int n = Size * Size * Size;
            if (!_floatVisited.IsCreated)
            {
                _floatVisited = new NativeArray<byte>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _floatQueue = new NativeArray<int>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _floatComps = new NativeArray<int>(2 * 4096, Allocator.Persistent);
                _floatCount = new NativeArray<int>(1, Allocator.Persistent);
            }
            CompleteBakes();
            new FloaterJob
            {
                density = Density, size = Size, iso = Iso,
                visited = _floatVisited, queue = _floatQueue, comps = _floatComps, count = _floatCount,
            }.Schedule().Complete();
            int pieces = _floatCount[0];
            if (pieces <= 1) return 0f;
            int main = 0;
            for (int p = 1; p < pieces; p++) if (_floatComps[p * 2 + 1] > _floatComps[main * 2 + 1]) main = p;
            long removed = 0;
            int cleared = 0;
            for (int p = 0; p < pieces; p++)
            {
                int start = _floatComps[p * 2], len = _floatComps[p * 2 + 1];
                if (p == main || len > maxVoxels) continue;
                int minX = Size, minY = Size, minZ = Size, maxX = 0, maxY = 0, maxZ = 0;
                for (int k = start; k < start + len; k++)
                {
                    int i = _floatQueue[k];
                    if (Material[i] == VoxelMaterials.Padstone) continue;
                    int x = i % Size, y = (i / Size) % Size, z = i / (Size * Size);
                    // the piece's soft skin (density under the iso level around it) goes too, or it leaves a film
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy, zz = z + dz;
                        if (!InBounds(xx, yy, zz)) continue;
                        int j = Index(xx, yy, zz);
                        byte d = Density[j];
                        if (d == 0 || (d >= Iso && j != i)) continue;
                        removed += d;
                        Density[j] = 0;
                    }
                    if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
                    if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
                }
                if (minX <= maxX) { MarkDirtyRange(minX - 2, minY - 2, minZ - 2, maxX + 2, maxY + 2, maxZ + 2); cleared++; }
            }
            float m3 = (float)(removed / 255.0 * voxelSize * voxelSize * voxelSize);
            RemainingVolume -= m3;
            if (cleared > 0) Debug.Log($"[SHATTERDAY] world: cleared {cleared} loose pieces, {m3:0.0} m³");
            return m3;
        }

        /// <summary>True when the nearest voxel to a world point is solid rock (density at or above the iso level).</summary>
        public bool IsSolidAt(Vector3 world)
        {
            var v = WorldToVoxel(world);
            int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y), z = Mathf.RoundToInt(v.z);
            return InBounds(x, y, z) && Density[Index(x, y, z)] >= Iso;
        }

        /// <summary>Trilinear density (0..255) at a world point: smooth, so it agrees with the meshed surface.</summary>
        public float SampleDensity(Vector3 world)
        {
            var v = WorldToVoxel(world);
            int x = Mathf.FloorToInt(v.x), y = Mathf.FloorToInt(v.y), z = Mathf.FloorToInt(v.z);
            if (x < 0 || y < 0 || z < 0 || x + 1 >= Size || y + 1 >= Size || z + 1 >= Size) return 0f;
            float fx = v.x - x, fy = v.y - y, fz = v.z - z;
            float D(int i, int j, int k) => Density[Index(x + i, y + j, z + k)];
            float c00 = Mathf.Lerp(D(0, 0, 0), D(1, 0, 0), fx), c10 = Mathf.Lerp(D(0, 1, 0), D(1, 1, 0), fx);
            float c01 = Mathf.Lerp(D(0, 0, 1), D(1, 0, 1), fx), c11 = Mathf.Lerp(D(0, 1, 1), D(1, 1, 1), fx);
            return Mathf.Lerp(Mathf.Lerp(c00, c10, fy), Mathf.Lerp(c01, c11, fy), fz);
        }

        public byte MaterialAt(Vector3 world)
        {
            var v = WorldToVoxel(world);
            int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y), z = Mathf.RoundToInt(v.z);
            if (!InBounds(x, y, z)) return 0;
            int i = Index(x, y, z);
            return Density[i] >= 64 ? Material[i] : (byte)0;
        }

        /// <summary>Finds the most solid material in a small radius (for tooltips/aim feedback).</summary>
        public byte DominantMaterialNear(Vector3 world, float radius)
        {
            var v = WorldToVoxel(world);
            int r = Mathf.CeilToInt(radius / voxelSize);
            int bx = Mathf.RoundToInt(v.x), by = Mathf.RoundToInt(v.y), bz = Mathf.RoundToInt(v.z);
            byte best = 0; int bestD = 0;
            for (int z = bz - r; z <= bz + r; z++)
            for (int y = by - r; y <= by + r; y++)
            for (int x = bx - r; x <= bx + r; x++)
            {
                if (!InBounds(x, y, z)) continue;
                int i = Index(x, y, z);
                int d = Density[i];
                // prefer ores over rock when present
                int score = d + (VoxelMaterials.Get(Material[i]).isOre ? 200 : 0);
                if (d > 40 && score > bestD) { bestD = score; best = Material[i]; }
            }
            return best;
        }

        /// <summary>
        /// Removes material in a sphere. strength is density units removed at the centre
        /// (255 = one full voxel). Materials harder than toolTier are untouched.
        /// </summary>
        public void DigSphere(Vector3 world, float radius, float strength, int toolTier, DigResult result, bool raiseEvent = true)
        {
            if (!Density.IsCreated) return;
            var c = WorldToVoxel(world);
            float rv = radius / voxelSize;
            int minX = Mathf.Max(0, Mathf.FloorToInt(c.x - rv)), maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(c.x + rv));
            int minY = Mathf.Max(0, Mathf.FloorToInt(c.y - rv)), maxY = Mathf.Min(Size - 1, Mathf.CeilToInt(c.y + rv));
            int minZ = Mathf.Max(0, Mathf.FloorToInt(c.z - rv)), maxZ = Mathf.Min(Size - 1, Mathf.CeilToInt(c.z + rv));
            if (minX > maxX || minY > maxY || minZ > maxZ) return;
            float r2 = rv * rv;
            float vol = voxelSize * voxelSize * voxelSize / 255f;
            bool changed = false;
            float before = result.totalRemoved;
            for (int z = minZ; z <= maxZ; z++)
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float dx = x - c.x, dy = y - c.y, dz = z - c.z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 > r2) continue;
                int i = Index(x, y, z);
                byte d = Density[i];
                if (d == 0) continue;
                byte m = Material[i];
                var info = VoxelMaterials.Get(m);
                if (info.hardness > toolTier)
                {
                    result.blockedByHardness += d;
                    if (info.hardness > VoxelMaterials.Get(result.hardestBlockedMaterial).hardness) result.hardestBlockedMaterial = m;
                    continue;
                }
                float falloff = 1f - Mathf.Sqrt(d2) / Mathf.Max(0.001f, rv);
                float amount = strength * (0.35f + 0.65f * falloff) * info.digSpeed;
                int take = Mathf.Min(d, Mathf.Max(1, Mathf.RoundToInt(amount)));
                if (d - take < Iso) take = d; // below the surface threshold → gone completely
                Density[i] = (byte)(d - take);
                float removed = take * vol;
                result.removedByMaterial[m] += removed;
                result.totalRemoved += removed;
                changed = true;
            }
            if (!changed) return;
            RemainingVolume -= result.totalRemoved - before;
            DigTap?.Invoke(world, result.totalRemoved - before);
            int pad = Scar(c, rv);
            MarkDirtyRange(minX - pad, minY - pad, minZ - pad, maxX + pad, maxY + pad, maxZ + pad);
            if (raiseEvent) Dug?.Invoke(result, world);
        }

        /// <summary>
        /// Marks the rock around a fresh hole as newly broken: full wear inside the dig radius, fading out over
        /// ScarRim voxels past it. Returns how far (voxels) past the dig box it reached, for the remesh.
        /// </summary>
        int Scar(Vector3 c, float rv)
        {
            const float ScarRim = 1.6f;
            float ro = rv + ScarRim;
            int minX = Mathf.Max(0, Mathf.FloorToInt(c.x - ro)), maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(c.x + ro));
            int minY = Mathf.Max(0, Mathf.FloorToInt(c.y - ro)), maxY = Mathf.Min(Size - 1, Mathf.CeilToInt(c.y + ro));
            int minZ = Mathf.Max(0, Mathf.FloorToInt(c.z - ro)), maxZ = Mathf.Min(Size - 1, Mathf.CeilToInt(c.z + ro));
            float ro2 = ro * ro;
            for (int z = minZ; z <= maxZ; z++)
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float dx = x - c.x, dy = y - c.y, dz = z - c.z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 > ro2) continue;
                int i = Index(x, y, z);
                if (Density[i] == 0 || Material[i] == VoxelMaterials.Padstone) continue;
                float t = Mathf.Clamp01((ro - Mathf.Sqrt(d2)) / ScarRim);
                byte w = (byte)(t * 255f);
                if (w > Wear[i]) Wear[i] = w;
            }
            return 2;
        }

        /// <summary>
        /// Re-paints solid rock inside a sphere with another material (density untouched), e.g. a pebble
        /// shower seeding Pebblite into its craters. chance &lt; 1 speckles it. Never touches the landing pad
        /// or anything already ore. Returns how many voxels changed.
        /// </summary>
        public int PaintSphere(Vector3 world, float radius, byte material, float chance = 1f)
        {
            if (!Density.IsCreated) return 0;
            var c = WorldToVoxel(world);
            float rv = radius / voxelSize;
            int minX = Mathf.Max(0, Mathf.FloorToInt(c.x - rv)), maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(c.x + rv));
            int minY = Mathf.Max(0, Mathf.FloorToInt(c.y - rv)), maxY = Mathf.Min(Size - 1, Mathf.CeilToInt(c.y + rv));
            int minZ = Mathf.Max(0, Mathf.FloorToInt(c.z - rv)), maxZ = Mathf.Min(Size - 1, Mathf.CeilToInt(c.z + rv));
            if (minX > maxX || minY > maxY || minZ > maxZ) return 0;
            float r2 = rv * rv;
            int changed = 0;
            for (int z = minZ; z <= maxZ; z++)
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float dx = x - c.x, dy = y - c.y, dz = z - c.z;
                if (dx * dx + dy * dy + dz * dz > r2) continue;
                int i = Index(x, y, z);
                if (Density[i] < Iso) continue;
                byte m = Material[i];
                if (m == material || m == VoxelMaterials.Padstone || VoxelMaterials.IsOre(m)) continue;
                if (chance < 1f && UnityEngine.Random.value > chance) continue;
                Material[i] = material;
                changed++;
            }
            if (changed > 0) MarkDirtyRange(minX - 1, minY - 1, minZ - 1, maxX + 1, maxY + 1, maxZ + 1);
            return changed;
        }

        public void MarkDirtyRange(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            Edits++;
            int cpa = chunksPerAxis;
            int c0x = Mathf.Clamp(Mathf.FloorToInt((float)minX / ChunkSize), 0, cpa - 1), c1x = Mathf.Clamp(Mathf.FloorToInt((float)maxX / ChunkSize), 0, cpa - 1);
            int c0y = Mathf.Clamp(Mathf.FloorToInt((float)minY / ChunkSize), 0, cpa - 1), c1y = Mathf.Clamp(Mathf.FloorToInt((float)maxY / ChunkSize), 0, cpa - 1);
            int c0z = Mathf.Clamp(Mathf.FloorToInt((float)minZ / ChunkSize), 0, cpa - 1), c1z = Mathf.Clamp(Mathf.FloorToInt((float)maxZ / ChunkSize), 0, cpa - 1);
            for (int cz = c0z; cz <= c1z; cz++)
            for (int cy = c0y; cy <= c1y; cy++)
            for (int cx = c0x; cx <= c1x; cx++)
                _dirty.Add((cz * cpa + cy) * cpa + cx);
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("VoxelWorld.LateUpdate");
            if (!IsReady) return;
            if (OneAtATime)
            {
                if (_dirty.Count > 0) ProcessInTurn(MeshMs, true);
                BakeInTurn(BakeMs);
                return;
            }
            CompleteBakes();
            if (_dirty.Count > 0) ProcessDirty(maxChunksPerFrame, false);
        }

        // reused every remesh so digging doesn't feed the garbage collector
        SurfaceNetsJob[] _jobs;
        readonly List<VoxelChunk> _bakeList = new List<VoxelChunk>();
        System.Comparison<int> _byFocus;
        Vector3 _sortFocus;

        /// <summary>One chunk after another through the shared buffers, until <paramref name="ms"/> is spent.</summary>
        void ProcessInTurn(float ms, bool bake)
        {
            _dirtyList.Clear();
            _dirtyList.AddRange(_dirty);
            if (_dirtyList.Count > 1 && _focus != null)
            {
                _sortFocus = _focus.position;
                _byFocus ??= (a, b) => (_chunks[a].Center - _sortFocus).sqrMagnitude.CompareTo((_chunks[b].Center - _sortFocus).sqrMagnitude);
                _dirtyList.Sort(_byFocus);
            }
            _shared.Ensure();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int k = 0; k < _dirtyList.Count; k++)
            {
                if (k > 0 && MsSince(t0) > ms) break;
                int ci = _dirtyList[k];
                _dirty.Remove(ci);
                var ch = _chunks[ci];
                MeshJob(ch, _shared).Run();
                if (ch.ApplyMesh(_shared, true) && bake && !_toBake.Contains(ch)) _toBake.Add(ch);
            }
        }

        /// <summary>Cooks waiting colliders, nearest the focus first, until <paramref name="ms"/> is spent.</summary>
        void BakeInTurn(float ms)
        {
            if (_toBake.Count == 0) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            do
            {
                int best = _toBake.Count - 1;
                if (_focus != null)
                {
                    float bd = float.MaxValue; var f = _focus.position;
                    for (int i = 0; i < _toBake.Count; i++) { float d = (_toBake[i].Center - f).sqrMagnitude; if (d < bd) { bd = d; best = i; } }
                }
                var ch = _toBake[best];
                _toBake[best] = _toBake[_toBake.Count - 1];
                _toBake.RemoveAt(_toBake.Count - 1);
                if (ch) ch.ApplyCollider();
            }
            while (_toBake.Count > 0 && MsSince(t0) < ms);
        }

        /// <summary>Makes sure the rock around a point is solid to walk on right now (the landing site).</summary>
        public void SettleColliders(Vector3 around, float radius)
        {
            for (int i = _toBake.Count - 1; i >= 0; i--)
            {
                var ch = _toBake[i];
                if (ch && (ch.Center - around).sqrMagnitude > radius * radius) continue;
                _toBake.RemoveAt(i);
                if (ch) ch.ApplyCollider();
            }
        }

        static double MsSince(long t0) => (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        SurfaceNetsJob MeshJob(VoxelChunk ch, in ChunkBuffers b) => new SurfaceNetsJob
        {
            density = Density, material = Material, wear = Wear, palette = _palette, shape = Shape, size = Size, closed = _closed ? 1 : 0,
            groupMap = Wear, group = 0,
            chunkMin = ch.Min, voxelSize = voxelSize,
            vertices = b.verts, normals = b.norms, colors = b.cols, indices = b.idx, uvs = b.uvs, bary = b.bary,
            ores = b.ores, fields = b.fields,
            crystals = b.crystals, crystalNormals = b.crystalNormals,
            cellVerts = b.cellVerts, cellValid = b.cellValid, cellAO = b.cellAO, cellNormals = b.cellNormals, cellColors = b.cellColors,
            cellOre = b.cellOre, cellField = b.cellField, cellExtra = b.cellExtra
        };

        void ProcessDirty(int budget, bool immediateCollider, bool bake = true)
        {
            if (OneAtATime) { ProcessInTurn(float.MaxValue, bake); return; }
            _dirtyList.Clear();
            _dirtyList.AddRange(_dirty);
            if (_focus != null && _dirtyList.Count > budget)
            {
                _sortFocus = _focus.position;
                _byFocus ??= (a, b) => (_chunks[a].Center - _sortFocus).sqrMagnitude.CompareTo((_chunks[b].Center - _sortFocus).sqrMagnitude);
                _dirtyList.Sort(_byFocus);
            }
            int count = Mathf.Min(budget, _dirtyList.Count);
            var handles = new NativeArray<JobHandle>(count, Allocator.Temp);
            if (_jobs == null || _jobs.Length < count) _jobs = new SurfaceNetsJob[Mathf.Max(count, maxChunksPerFrame)];
            var jobs = _jobs;
            for (int k = 0; k < count; k++)
            {
                int ci = _dirtyList[k];
                _dirty.Remove(ci);
                var ch = _chunks[ci];
                ch.Buffers.Ensure();
                jobs[k] = MeshJob(ch, ch.Buffers);
                handles[k] = jobs[k].Schedule();
            }
            JobHandle.ScheduleBatchedJobs();
            JobHandle.CompleteAll(handles);
            handles.Dispose();

            var bakeList = _bakeList;
            bakeList.Clear();
            for (int k = 0; k < count; k++)
            {
                var ch = _chunks[_dirtyList[k]];
                if (ch.ApplyMesh(ch.Buffers, false)) bakeList.Add(ch);
            }
            if (bakeList.Count == 0 || !bake) return;
            _bakeIds = new NativeArray<EntityId>(bakeList.Count, Allocator.Persistent);
            for (int i = 0; i < bakeList.Count; i++) _bakeIds[i] = bakeList[i].Mesh.GetEntityId();
            _bakeChunks.AddRange(bakeList);
            _bakeHandle = new BakeColliderJob { meshIds = _bakeIds }.Schedule(bakeList.Count, 1);
            if (immediateCollider) CompleteBakes();
        }

        void CompleteBakes()
        {
            if (_bakeChunks.Count == 0) return;
            _bakeHandle.Complete();
            foreach (var ch in _bakeChunks) ch.ApplyCollider();
            _bakeChunks.Clear();
            if (_bakeIds.IsCreated) _bakeIds.Dispose();
        }

        void OnDestroy() => Dispose();

        void Dispose()
        {
            _bakeHandle.Complete();
            if (_bakeIds.IsCreated) _bakeIds.Dispose();
            if (_chunks != null) foreach (var c in _chunks) if (c) c.DisposeBuffers();
            _shared.Dispose(); _shared = default;
            _toBake.Clear();
            if (Density.IsCreated) Density.Dispose();
            if (Material.IsCreated) Material.Dispose();
            if (Wear.IsCreated) Wear.Dispose();
            if (_palette.IsCreated) _palette.Dispose();
            if (Shape.IsCreated) Shape.Dispose();
            if (_floatVisited.IsCreated) _floatVisited.Dispose();
            if (_floatQueue.IsCreated) _floatQueue.Dispose();
            if (_floatComps.IsCreated) _floatComps.Dispose();
            if (_floatCount.IsCreated) _floatCount.Dispose();
            IsReady = false;
        }

        /// <summary>Approximate solid-surface raycast through the voxel field (no physics needed).</summary>
        public bool RaycastVoxels(Vector3 origin, Vector3 dir, float maxDist, out Vector3 hit, out byte mat)
        {
            float step = voxelSize * 0.4f;
            for (float t = 0; t < maxDist; t += step)
            {
                var p = origin + dir * t;
                var v = WorldToVoxel(p);
                int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y), z = Mathf.RoundToInt(v.z);
                if (!InBounds(x, y, z)) continue;
                int i = Index(x, y, z);
                if (Density[i] >= Iso) { hit = p; mat = Material[i]; return true; }
            }
            hit = default; mat = 0; return false;
        }

        /// <summary>Highest solid point along a ray from outside toward the centre (for landing pads).</summary>
        public Vector3 SurfacePoint(Vector3 dirFromCenter)
        {
            dirFromCenter.Normalize();
            float r = Size * voxelSize * 0.5f;
            var origin = Center + dirFromCenter * r;
            if (RaycastVoxels(origin, -dirFromCenter, r, out var hit, out _)) return hit;
            return Center;
        }
    }
}
