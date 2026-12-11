using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Voxel
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class VoxelChunk : MonoBehaviour
    {
        public int3 Min { get; private set; }
        public Mesh Mesh { get; private set; }
        public Vector3 Center { get; private set; }

        public NativeList<float3> Verts;
        public NativeList<float3> Norms;
        public NativeList<Color32> Cols;
        public NativeList<int> Idx;
        public NativeList<float2> UVs;
        public NativeList<float2> Bary;
        public NativeList<float4> Ores;
        public NativeList<float4> Fields;
        public NativeList<float4> Crystals;
        public NativeList<float3> CrystalNormals;
        public NativeArray<float3> CellVerts;
        public NativeArray<byte> CellValid;
        public NativeArray<float> CellAO;
        public NativeArray<float3> CellNormals;
        public NativeArray<Color32> CellColors;
        public NativeArray<float4> CellOre;
        public NativeArray<float4> CellField;
        public NativeArray<float2> CellExtra;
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

        public void EnsureBuffers()
        {
            if (Verts.IsCreated) return;
            Verts = new NativeList<float3>(4096, Allocator.Persistent);
            Norms = new NativeList<float3>(4096, Allocator.Persistent);
            Cols = new NativeList<Color32>(4096, Allocator.Persistent);
            Idx = new NativeList<int>(4096, Allocator.Persistent);
            UVs = new NativeList<float2>(4096, Allocator.Persistent);
            Bary = new NativeList<float2>(4096, Allocator.Persistent);
            Ores = new NativeList<float4>(4096, Allocator.Persistent);
            Fields = new NativeList<float4>(4096, Allocator.Persistent);
            Crystals = new NativeList<float4>(64, Allocator.Persistent);
            CrystalNormals = new NativeList<float3>(64, Allocator.Persistent);
            int cells = SurfaceNetsJob.CN * SurfaceNetsJob.CN * SurfaceNetsJob.CN;
            CellVerts = new NativeArray<float3>(cells, Allocator.Persistent);
            CellValid = new NativeArray<byte>(cells, Allocator.Persistent);
            CellAO = new NativeArray<float>(cells, Allocator.Persistent);
            CellNormals = new NativeArray<float3>(cells, Allocator.Persistent);
            CellColors = new NativeArray<Color32>(cells, Allocator.Persistent);
            CellOre = new NativeArray<float4>(cells, Allocator.Persistent);
            CellField = new NativeArray<float4>(cells, Allocator.Persistent);
            CellExtra = new NativeArray<float2>(cells, Allocator.Persistent);
        }

        /// <summary>Uploads the job output. Returns true if a collider bake is needed.</summary>
        public bool ApplyMesh()
        {
            Mesh.Clear();
            CrystalVersion++;
            if (Verts.Length == 0)
            {
                _hasGeometry = false;
                if (_mc) _mc.enabled = false;
                _mr.enabled = false;
                // free memory for empty chunks (most of the outer grid once mined)
                DisposeBuffers();
                return false;
            }
            Mesh.SetVertices(Verts.AsArray());
            Mesh.SetNormals(Norms.AsArray());
            Mesh.SetColors(Cols.AsArray());
            Mesh.SetUVs(0, UVs.AsArray());
            Mesh.SetUVs(1, Bary.AsArray());
            Mesh.SetUVs(2, Ores.AsArray());
            Mesh.SetUVs(3, Fields.AsArray());
            Mesh.SetIndices(Idx.AsArray(), MeshTopology.Triangles, 0, false);
            Mesh.RecalculateBounds();
            _mr.enabled = true;
            _hasGeometry = true;
            return true;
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
            if (Verts.IsCreated) Verts.Dispose();
            if (Norms.IsCreated) Norms.Dispose();
            if (Cols.IsCreated) Cols.Dispose();
            if (Idx.IsCreated) Idx.Dispose();
            if (CellVerts.IsCreated) CellVerts.Dispose();
            if (CellValid.IsCreated) CellValid.Dispose();
            if (UVs.IsCreated) UVs.Dispose();
            if (Bary.IsCreated) Bary.Dispose();
            if (Ores.IsCreated) Ores.Dispose();
            if (Fields.IsCreated) Fields.Dispose();
            if (Crystals.IsCreated) Crystals.Dispose();
            if (CrystalNormals.IsCreated) CrystalNormals.Dispose();
            if (CellAO.IsCreated) CellAO.Dispose();
            if (CellNormals.IsCreated) CellNormals.Dispose();
            if (CellColors.IsCreated) CellColors.Dispose();
            if (CellOre.IsCreated) CellOre.Dispose();
            if (CellField.IsCreated) CellField.Dispose();
            if (CellExtra.IsCreated) CellExtra.Dispose();
        }

        public bool HasCrystals => Crystals.IsCreated && Crystals.Length > 0 && _hasGeometry;

        void OnDestroy()
        {
            DisposeBuffers();
            if (Mesh) Destroy(Mesh);
        }
    }
}
