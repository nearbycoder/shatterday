using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Voxel
{
    /// <summary>What one meshing job writes. Desktop and phone builds keep a set per surface chunk (about 700 KB each) so
    /// chunks mesh in parallel; the web build, one thread in a browser tab, meshes them in turn through one shared set.</summary>
    public struct ChunkBuffers
    {
        public NativeList<float3> verts, norms;
        public NativeList<Color32> cols;
        public NativeList<int> idx;
        public NativeList<float2> uvs, bary;
        public NativeList<float4> ores, fields, crystals;
        public NativeList<float3> crystalNormals;
        public NativeArray<float3> cellVerts;
        public NativeArray<byte> cellValid;
        public NativeArray<float> cellAO;
        public NativeArray<float3> cellNormals;
        public NativeArray<Color32> cellColors;
        public NativeArray<float4> cellOre, cellField;
        public NativeArray<float2> cellExtra;

        public bool IsCreated => verts.IsCreated;

        public void Ensure()
        {
            if (verts.IsCreated) return;
            verts = new NativeList<float3>(4096, Allocator.Persistent);
            norms = new NativeList<float3>(4096, Allocator.Persistent);
            cols = new NativeList<Color32>(4096, Allocator.Persistent);
            idx = new NativeList<int>(4096, Allocator.Persistent);
            uvs = new NativeList<float2>(4096, Allocator.Persistent);
            bary = new NativeList<float2>(4096, Allocator.Persistent);
            ores = new NativeList<float4>(4096, Allocator.Persistent);
            fields = new NativeList<float4>(4096, Allocator.Persistent);
            crystals = new NativeList<float4>(64, Allocator.Persistent);
            crystalNormals = new NativeList<float3>(64, Allocator.Persistent);
            int cells = SurfaceNetsJob.CN * SurfaceNetsJob.CN * SurfaceNetsJob.CN;
            cellVerts = new NativeArray<float3>(cells, Allocator.Persistent);
            cellValid = new NativeArray<byte>(cells, Allocator.Persistent);
            cellAO = new NativeArray<float>(cells, Allocator.Persistent);
            cellNormals = new NativeArray<float3>(cells, Allocator.Persistent);
            cellColors = new NativeArray<Color32>(cells, Allocator.Persistent);
            cellOre = new NativeArray<float4>(cells, Allocator.Persistent);
            cellField = new NativeArray<float4>(cells, Allocator.Persistent);
            cellExtra = new NativeArray<float2>(cells, Allocator.Persistent);
        }

        public void Dispose()
        {
            if (verts.IsCreated) verts.Dispose();
            if (norms.IsCreated) norms.Dispose();
            if (cols.IsCreated) cols.Dispose();
            if (idx.IsCreated) idx.Dispose();
            if (cellVerts.IsCreated) cellVerts.Dispose();
            if (cellValid.IsCreated) cellValid.Dispose();
            if (uvs.IsCreated) uvs.Dispose();
            if (bary.IsCreated) bary.Dispose();
            if (ores.IsCreated) ores.Dispose();
            if (fields.IsCreated) fields.Dispose();
            if (crystals.IsCreated) crystals.Dispose();
            if (crystalNormals.IsCreated) crystalNormals.Dispose();
            if (cellAO.IsCreated) cellAO.Dispose();
            if (cellNormals.IsCreated) cellNormals.Dispose();
            if (cellColors.IsCreated) cellColors.Dispose();
            if (cellOre.IsCreated) cellOre.Dispose();
            if (cellField.IsCreated) cellField.Dispose();
            if (cellExtra.IsCreated) cellExtra.Dispose();
        }
    }

    /// <summary>The few cells of a chunk that hold surface (a few hundred of 4,913), packed for <see cref="VoxelChunk.TryTint"/>.</summary>
    [BurstCompile]
    struct PackTintJob : IJob
    {
        [ReadOnly] public NativeArray<byte> valid;
        [ReadOnly] public NativeArray<Color32> colors;
        [ReadOnly] public NativeArray<float> ao;
        public NativeList<ushort> cells;
        public NativeList<Color32> tints;     // alpha = openness
        public void Execute()
        {
            cells.Clear(); tints.Clear();
            for (int i = 0; i < valid.Length; i++)
            {
                if (valid[i] == 0) continue;
                var c = colors[i];
                c.a = (byte)math.round(math.saturate(ao[i]) * 255f);
                cells.Add((ushort)i); tints.Add(c);
            }
        }
    }

    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class VoxelChunk : MonoBehaviour
    {
        public int3 Min { get; private set; }
        public Mesh Mesh { get; private set; }
        public Vector3 Center { get; private set; }

        /// <summary>This chunk's own meshing buffers (empty when the world shares one set).</summary>
        public ChunkBuffers Buffers;
        // what outlives the meshing when the set is shared: the crystals, and the surface cells' colours
        NativeList<float4> _crystals;
        NativeList<float3> _crystalNormals;
        NativeList<ushort> _tintCells;
        NativeList<Color32> _tints;

        public NativeList<float4> Crystals => Buffers.IsCreated ? Buffers.crystals : _crystals;
        public NativeList<float3> CrystalNormals => Buffers.IsCreated ? Buffers.crystalNormals : _crystalNormals;
        public int CrystalVersion { get; private set; }

        MeshFilter _mf;
        MeshRenderer _mr;
        MeshCollider _mc;
        bool _hasGeometry;

        public void Init(int3 min, Material mat)
        {
            Min = min;
            _mf = GetComponent<MeshFilter>();
            _mr = GetComponent<MeshRenderer>();
            _mr.sharedMaterial = mat;
            _mr.shadowCastingMode = ShadowCastingMode.On;
            Mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            Mesh.MarkDynamic();
            _mf.sharedMesh = Mesh;
            Center = transform.position + Vector3.one * (VoxelWorld.ChunkSize * 0.5f) * transform.lossyScale.x;
        }

        /// <summary>Uploads the job output (the chunk's own buffers, or the shared set). Returns true if a collider bake
        /// is needed.</summary>
        public bool ApplyMesh(in ChunkBuffers b, bool shared)
        {
            Mesh.Clear();
            CrystalVersion++;
            if (b.verts.Length == 0)
            {
                _hasGeometry = false;
                if (_mc) _mc.enabled = false;
                _mr.enabled = false;
                // free memory for empty chunks (most of the outer grid once mined)
                DisposeBuffers();
                return false;
            }
            Mesh.SetVertices(b.verts.AsArray());
            Mesh.SetNormals(b.norms.AsArray());
            Mesh.SetColors(b.cols.AsArray());
            Mesh.SetUVs(0, b.uvs.AsArray());
            Mesh.SetUVs(1, b.bary.AsArray());
            Mesh.SetUVs(2, b.ores.AsArray());
            Mesh.SetUVs(3, b.fields.AsArray());
            Mesh.SetIndices(b.idx.AsArray(), MeshTopology.Triangles, 0, false);
            Mesh.RecalculateBounds();
            _mr.enabled = true;
            _hasGeometry = true;
            if (shared) Keep(b);
            return true;
        }

        void Keep(in ChunkBuffers b)
        {
            if (!_tintCells.IsCreated)
            {
                _crystals = new NativeList<float4>(16, Allocator.Persistent);
                _crystalNormals = new NativeList<float3>(16, Allocator.Persistent);
                _tintCells = new NativeList<ushort>(512, Allocator.Persistent);
                _tints = new NativeList<Color32>(512, Allocator.Persistent);
            }
            _crystals.CopyFrom(b.crystals.AsArray());
            _crystalNormals.CopyFrom(b.crystalNormals.AsArray());
            new PackTintJob { valid = b.cellValid, colors = b.cellColors, ao = b.cellAO, cells = _tintCells, tints = _tints }.Run();
        }

        /// <summary>The colour the mesher gave a surface cell, and how open the sky is above it; false where the cell
        /// holds no surface.</summary>
        public bool TryTint(int cell, out Color32 color, out float openness)
        {
            color = default; openness = 1f;
            if (Buffers.IsCreated)
            {
                if (cell < 0 || cell >= Buffers.cellValid.Length || Buffers.cellValid[cell] == 0) return false;
                color = Buffers.cellColors[cell]; openness = Buffers.cellAO[cell];
                return true;
            }
            if (!_tintCells.IsCreated) return false;
            int lo = 0, hi = _tintCells.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1, at = _tintCells[mid];
                if (at == cell) { color = _tints[mid]; openness = color.a / 255f; return true; }
                if (at < cell) lo = mid + 1; else hi = mid - 1;
            }
            return false;
        }

        public void ApplyCollider()
        {
            if (!_hasGeometry) return;
            if (!_mc) _mc = gameObject.AddComponent<MeshCollider>();
            _mc.enabled = true;
            _mc.sharedMesh = null;
            _mc.sharedMesh = Mesh;
        }

        public void DisposeBuffers()
        {
            Buffers.Dispose();
            Buffers = default;
            if (_crystals.IsCreated) _crystals.Dispose();
            if (_crystalNormals.IsCreated) _crystalNormals.Dispose();
            if (_tintCells.IsCreated) _tintCells.Dispose();
            if (_tints.IsCreated) _tints.Dispose();
        }

        public bool HasCrystals => _hasGeometry && Crystals.IsCreated && Crystals.Length > 0;

        void OnDestroy()
        {
            DisposeBuffers();
            if (Mesh) Destroy(Mesh);
        }
    }
}
