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
            _palette = new NativeArray<Color32>(VoxelMaterials.MaxMaterials, Allocator.Persistent);
            RefreshPalette();
        }

        public void RefreshPalette()
        {
            for (int i = 0; i < VoxelMaterials.MaxMaterials; i++) _palette[i] = VoxelMaterials.Get((byte)i).color;
        }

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
            MarkDirtyRange(minX - 1, minY - 1, minZ - 1, maxX + 1, maxY + 1, maxZ + 1);
            if (raiseEvent) Dug?.Invoke(result, world);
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
            if (!IsReady) return;
            CompleteBakes();
            if (_dirty.Count > 0) ProcessDirty(maxChunksPerFrame, false);
        }

        void ProcessDirty(int budget, bool immediateCollider)
        {
            _dirtyList.Clear();
            _dirtyList.AddRange(_dirty);
            if (_focus != null && _dirtyList.Count > budget)
            {
                var f = _focus.position;
                _dirtyList.Sort((a, b) => (_chunks[a].Center - f).sqrMagnitude.CompareTo((_chunks[b].Center - f).sqrMagnitude));
            }
            int count = Mathf.Min(budget, _dirtyList.Count);
            var handles = new NativeArray<JobHandle>(count, Allocator.Temp);
            var jobs = new SurfaceNetsJob[count];
            for (int k = 0; k < count; k++)
            {
                int ci = _dirtyList[k];
                _dirty.Remove(ci);
                var ch = _chunks[ci];
                ch.EnsureBuffers();
                jobs[k] = new SurfaceNetsJob
                {
                    density = Density, material = Material, palette = _palette, size = Size,
                    chunkMin = ch.Min, voxelSize = voxelSize,
                    vertices = ch.Verts, normals = ch.Norms, colors = ch.Cols, indices = ch.Idx,
                    cellVerts = ch.CellVerts, cellValid = ch.CellValid
                };
                handles[k] = jobs[k].Schedule();
            }
            JobHandle.ScheduleBatchedJobs();
            JobHandle.CompleteAll(handles);
            handles.Dispose();

            var bakeList = new List<VoxelChunk>(count);
            for (int k = 0; k < count; k++)
            {
                var ch = _chunks[_dirtyList[k]];
                if (ch.ApplyMesh()) bakeList.Add(ch);
            }
            if (bakeList.Count == 0) return;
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
