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

        NativeArray<Color32> _palette;
        VoxelChunk[] _chunks;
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
            CompleteBakes();
            if (_dirty.Count > 0) ProcessDirty(maxChunksPerFrame, false);
        }

        // reused every remesh so digging doesn't feed the garbage collector
        SurfaceNetsJob[] _jobs;
        readonly List<VoxelChunk> _bakeList = new List<VoxelChunk>();
        System.Comparison<int> _byFocus;
        Vector3 _sortFocus;

        void ProcessDirty(int budget, bool immediateCollider, bool bake = true)
        {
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
                ch.EnsureBuffers();
                jobs[k] = new SurfaceNetsJob
                {
                    density = Density, material = Material, wear = Wear, palette = _palette, size = Size, closed = _closed ? 1 : 0,
                    chunkMin = ch.Min, voxelSize = voxelSize,
                    vertices = ch.Verts, normals = ch.Norms, colors = ch.Cols, indices = ch.Idx, uvs = ch.UVs, bary = ch.Bary,
                    crystals = ch.Crystals, crystalNormals = ch.CrystalNormals,
                    cellVerts = ch.CellVerts, cellValid = ch.CellValid, cellAO = ch.CellAO, cellNormals = ch.CellNormals, cellColors = ch.CellColors
                };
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
                if (ch.ApplyMesh()) bakeList.Add(ch);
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
            if (Density.IsCreated) Density.Dispose();
            if (Material.IsCreated) Material.Dispose();
            if (Wear.IsCreated) Wear.Dispose();
            if (_palette.IsCreated) _palette.Dispose();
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
