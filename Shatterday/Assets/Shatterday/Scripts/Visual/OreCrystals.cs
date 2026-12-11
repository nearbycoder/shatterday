using System.Collections.Generic;
using Shatterday.Voxel;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// Grows glowing gem clusters on exposed ore faces (the mesher drops an anchor on about one ore face in three).
    /// Each chunk gets one combined, vertex-coloured crystal mesh, rebuilt only when that chunk re-meshes,
    /// so mining a vein makes its crystals vanish with the rock.
    /// </summary>
    public class OreCrystals : MonoBehaviour
    {
        public VoxelWorld world;

        int[] _versions;
        MeshFilter[] _filters, _rockFilters;
        Material _mat, _rockMat;
        static Vector3[][] _rockV; static Vector3[][] _rockN;
        readonly List<Vector3> _rv = new List<Vector3>();
        readonly List<Vector3> _rn = new List<Vector3>();
        readonly List<Color32> _rc = new List<Color32>();
        readonly List<Vector2> _ruv = new List<Vector2>();
        readonly List<Vector4> _ranc = new List<Vector4>();   // near-shrink anchor (chunk space) + radius, per vertex
        readonly List<int> _rt = new List<int>();
        static Vector3[][] _gemV; static Vector3[][] _gemN; static int[][] _gemT;
        static float[][] _gemH, _gemJ;   // per vertex: height up the crystal (0 root .. 1 tip), per-facet shade
        static Vector4[][] _gemE;        // per vertex: distance to each of its facet's real edges (Toon CrystalRims)
        readonly List<Vector3> _v = new List<Vector3>();
        readonly List<Vector3> _n = new List<Vector3>();
        readonly List<Color32> _c = new List<Color32>();
        readonly List<Vector2> _uv = new List<Vector2>();
        readonly List<Vector4> _anc = new List<Vector4>();
        readonly List<Vector4> _edge = new List<Vector4>();
        readonly List<int> _t = new List<int>();

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("OreCrystals.LateUpdate");
            if (world == null || !world.IsReady || world.Chunks == null) return;
            var chunks = world.Chunks;
            if (_versions == null || _versions.Length != chunks.Count)
            {
                _versions = new int[chunks.Count];
                _filters = new MeshFilter[chunks.Count];
                _rockFilters = new MeshFilter[chunks.Count];
            }
            for (int i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                int v = c ? c.CrystalVersion : 0;
                if (v == _versions[i]) continue;
                _versions[i] = v;
                RebuildChunk(i, c);
            }
        }

        void RebuildChunk(int i, VoxelChunk c)
        {
            var mf = _filters[i];
            if (!c || !c.HasCrystals)
            {
                if (mf) mf.gameObject.SetActive(false);
                if (_rockFilters[i]) _rockFilters[i].gameObject.SetActive(false);
                return;
            }
            if (!mf)
            {
                var go = new GameObject("Crystals");
                go.layer = c.gameObject.layer;
                go.transform.SetParent(c.transform, false);
                mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = Material;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mf.sharedMesh = new Mesh { name = "Crystals " + c.name };
                _filters[i] = mf;
            }
            mf.gameObject.SetActive(true);
            EnsureGem();
            EnsureRocks();
            _v.Clear(); _n.Clear(); _c.Clear(); _uv.Clear(); _anc.Clear(); _edge.Clear(); _t.Clear();
            _rv.Clear(); _rn.Clear(); _rc.Clear(); _ruv.Clear(); _ranc.Clear(); _rt.Clear();
            var cr = c.Crystals; var cn = c.CrystalNormals;
            for (int k = 0; k < cr.Length; k++)
            {
                var a = cr[k];
                if (a.w < 0f) { AddRocks(a, cn[k], i); continue; }
                byte mat = (byte)a.w;
                var pos = new Vector3(a.x, a.y, a.z);
                var n = new Vector3(cn[k].x, cn[k].y, cn[k].z);
                uint h = math.hash(new float3(a.x, a.y, a.z) * 13.1f + i);
                float yaw = (h & 1023u) / 1023f * 360f;
                float rare = mat >= VoxelMaterials.Starjam ? 1.25f : 1f;
                float s = (0.75f + ((h >> 10) & 255u) / 255f * 0.5f) * rare;
                int shape = ShapeFor(mat);
                var rot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(0, yaw, 0);
                var m = Matrix4x4.TRS(pos - n * 0.12f, rot, new Vector3(s, s, s));
                var info = VoxelMaterials.Get(mat);
                // gems glow: brighter for the rare ones, never dark
                // pale ores (Pebblite) glow less, or the emission washes them out to flat white paper
                Color.RGBToHSV(info.color, out _, out float sat, out _);
                float glow = Mathf.Clamp(Mathf.Lerp(40f, 110f, Mathf.Clamp01(sat * 2.5f)) + info.color.a * 0.6f, 0, 255);
                Color baseC = info.color;
                // silver Pebblite: a low glow and a shade darker, or the lit facets bloom to white "paper scraps" (eval16)
                if (mat == VoxelMaterials.Pebblite) { baseC = new Color(baseC.r * 0.82f, baseC.g * 0.84f, baseC.b * 0.9f); glow = 18f; }
                // a gradient up each crystal: deep and saturated at the root, the ore's own colour up the body, a pale
                // bright tip; the glow lives in the tip. With a shade per facet, a cluster reads as cut gems and not
                // "flat, blown-out shapes in one colour" (eval18 19_tunnel_cutaway, d4_s059)
                var deep = new Color(baseC.r * baseC.r * 0.7f + baseC.r * 0.12f, baseC.g * baseC.g * 0.7f + baseC.g * 0.12f, baseC.b * baseC.b * 0.7f + baseC.b * 0.12f);
                var tipC = Color.Lerp(baseC, Color.white, 0.3f);
                int baseIdx = _v.Count;
                var gv = _gemV[shape]; var gn = _gemN[shape]; var gt = _gemT[shape]; var gh = _gemH[shape]; var gj = _gemJ[shape]; var ge = _gemE[shape];
                var anchor = new Vector4(pos.x - n.x * 0.12f, pos.y - n.y * 0.12f, pos.z - n.z * 0.12f, 0.55f * s);
                for (int g = 0; g < gv.Length; g++)
                {
                    _v.Add(m.MultiplyPoint3x4(gv[g]));
                    _n.Add(m.MultiplyVector(gn[g]).normalized);
                    float hh = gh[g];
                    var cc = hh < 0.6f ? Color.Lerp(deep, baseC, hh / 0.6f) : Color.Lerp(baseC, tipC, (hh - 0.6f) / 0.4f);
                    float j = gj[g];
                    _c.Add(new Color32((byte)Mathf.Clamp(cc.r * j * 255f, 0f, 255f), (byte)Mathf.Clamp(cc.g * j * 255f, 0f, 255f),
                                       (byte)Mathf.Clamp(cc.b * j * 255f, 0f, 255f), (byte)Mathf.Clamp(glow * Mathf.Lerp(0.15f, 1.1f, hh * hh), 0f, 255f)));
                    _uv.Add(new Vector2(1f, 0f));
                    _anc.Add(anchor);
                    _edge.Add(ge[g]);
                }
                for (int g = 0; g < gt.Length; g++) _t.Add(baseIdx + gt[g]);
            }
            var mesh = mf.sharedMesh;
            mesh.Clear();
            mesh.indexFormat = _v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(_v);
            mesh.SetNormals(_n);
            mesh.SetColors(_c);
            mesh.SetUVs(0, _uv);
            mesh.SetUVs(2, _anc);
            mesh.SetUVs(3, _edge);
            mesh.SetTriangles(_t, 0);
            mesh.RecalculateBounds();
            BuildRockMesh(i, c);
        }

        void BuildRockMesh(int i, VoxelChunk c)
        {
            var rf = _rockFilters[i];
            if (_rv.Count == 0) { if (rf) rf.gameObject.SetActive(false); return; }
            if (!rf)
            {
                var go = new GameObject("Rocks");
                go.layer = c.gameObject.layer;
                go.transform.SetParent(c.transform, false);
                rf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = RockMaterial;
                mr.shadowCastingMode = ShadowCastingMode.On;
                rf.sharedMesh = new Mesh { name = "Rocks " + c.name };
                _rockFilters[i] = rf;
            }
            rf.gameObject.SetActive(true);
            var mesh = rf.sharedMesh;
            mesh.Clear();
            mesh.indexFormat = _rv.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(_rv);
            mesh.SetNormals(_rn);
            mesh.SetColors(_rc);
            mesh.SetUVs(0, _ruv);
            mesh.SetUVs(2, _ranc);
            mesh.SetTriangles(_rt, 0);
            mesh.RecalculateBounds();
        }

        /// <summary>Loose stones on open ground: a little cluster of pebbles, or now and then one half-buried boulder.</summary>
        void AddRocks(float4 a, float3 nrm, int chunk)
        {
            int packed = -(int)a.w - 1;
            var baseCol = new Color32((byte)(packed >> 16 & 255), (byte)(packed >> 8 & 255), (byte)(packed & 255), 0);
            var pos = new Vector3(a.x, a.y, a.z);
            var n = new Vector3(nrm.x, nrm.y, nrm.z);
            uint h = math.hash(new float3(a.x, a.y, a.z) * 7.3f + chunk);
            var t1 = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var t2 = Vector3.Cross(n, t1);
            bool boulder = (h % 7u) == 0u;
            int count = boulder ? 1 : 2 + (int)((h >> 3) % 3u);
            for (int s = 0; s < count; s++)
            {
                uint hs = math.hash(new uint2(h, (uint)s * 2654435761u + 17u));
                float r01(int sh) => ((hs >> sh) & 255u) / 255f;
                float size = boulder ? Mathf.Lerp(1.5f, 2.6f, r01(0)) : Mathf.Lerp(0.38f, 0.85f, r01(0)) * (s == 0 ? 1f : 0.7f);
                float ang = r01(8) * Mathf.PI * 2f, rad = boulder ? 0f : Mathf.Lerp(0.3f, 1.1f, r01(16)) * (s == 0 ? 0f : 1f);
                var p = pos + (t1 * Mathf.Cos(ang) + t2 * Mathf.Sin(ang)) * rad - n * size * (boulder ? 0.14f : 0.08f);
                var rot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(r01(4) * 30f - 15f, r01(12) * 360f, r01(20) * 30f - 15f);
                var scl = new Vector3(size * Mathf.Lerp(0.9f, 1.3f, r01(24)), size * Mathf.Lerp(0.6f, 0.9f, r01(2)), size);
                var m = Matrix4x4.TRS(p, rot, scl);
                float shade = boulder ? 0.86f : 0.7f + r01(6) * 0.14f;
                var col = new Color32((byte)(baseCol.r * shade), (byte)(baseCol.g * shade), (byte)(baseCol.b * shade), 0);
                int variant = (int)(hs % (uint)_rockV.Length);
                var vv = _rockV[variant]; var nn = _rockN[variant];
                int b0 = _rv.Count;
                var mn = m.inverse.transpose;
                var anchor = new Vector4(p.x, p.y, p.z, Mathf.Max(scl.x, scl.z) * 0.5f);
                for (int g = 0; g < vv.Length; g++)
                {
                    _rv.Add(m.MultiplyPoint3x4(vv[g]));
                    _rn.Add(mn.MultiplyVector(nn[g]).normalized);
                    _rc.Add(col);
                    _ruv.Add(new Vector2(1f, 0f));
                    _ranc.Add(anchor);
                    _rt.Add(b0 + g);
                }
            }
        }

        /// <summary>Four lumpy, flat-shaded stone shapes (jittered icosahedra), about 1 unit across.</summary>
        static void EnsureRocks()
        {
            if (_rockV != null) return;
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var ico = new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            int[] f = { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                        3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
            _rockV = new Vector3[4][]; _rockN = new Vector3[4][];
            var rng = new System.Random(5);
            for (int k = 0; k < 4; k++)
            {
                var p = new Vector3[ico.Length];
                for (int i = 0; i < ico.Length; i++)
                {
                    var d = ico[i].normalized;
                    // flatten the underside a little so stones sit, and knock the corners about
                    float j = 0.78f + (float)rng.NextDouble() * 0.4f;
                    if (d.y < -0.3f) j *= 0.8f;
                    p[i] = d * 0.5f * j;
                }
                var v = new Vector3[f.Length]; var n = new Vector3[f.Length];
                for (int i = 0; i < f.Length; i += 3)
                {
                    var a = p[f[i]]; var b = p[f[i + 1]]; var c = p[f[i + 2]];
                    var fn = Vector3.Cross(b - a, c - a).normalized;
                    if (Vector3.Dot(fn, a + b + c) < 0) { var tmp = b; b = c; c = tmp; fn = -fn; }
                    v[i] = a; v[i + 1] = b; v[i + 2] = c;
                    n[i] = n[i + 1] = n[i + 2] = fn;
                }
                _rockV[k] = v; _rockN[k] = n;
            }
        }

        Material RockMaterial
        {
            get
            {
                if (_rockMat) return _rockMat;
                _rockMat = new Material(Mats.Terrain) { name = "Scatter Rocks" };
                _rockMat.SetFloat("_OreFlecks", 0f);
                _rockMat.SetFloat("_NearFade", 2.2f);      // the lens never parks inside a slab: each stone shrinks away
                _rockMat.SetFloat("_NearShrink", 1f);
                return _rockMat;
            }
        }

        Material Material
        {
            get
            {
                if (_mat) return _mat;
                _mat = new Material(Mats.Terrain) { name = "Ore Crystals" };
                _mat.SetFloat("_OreFlecks", 0f);
                _mat.SetFloat("_NearFade", 2.4f);          // a cluster at the lens shrinks into the rock instead of filling the frame
                _mat.SetFloat("_NearShrink", 1f);
                _mat.SetFloat("_FarShrink", 110f);         // and folds away from orbit (flecks on the hero rock)
                _mat.SetFloat("_RockDetail", 0f);
                _mat.SetFloat("_BakedAO", 0f);
                // (the glow now sits in the tips and the rim is a thin edge, not a wash: 1.6 emission and a 0.75 rim at
                // power 1.5 lit every facet alike, "flat, blown-out shapes", eval18)
                _mat.SetFloat("_VertexEmission", 1.25f);
                _mat.SetFloat("_Bands", 3f);
                _mat.SetColor("_RimColor", new Color(1f, 1f, 1f));
                _mat.SetFloat("_RimPower", 2.6f);
                _mat.SetFloat("_RimStrength", 0.55f);
                _mat.SetFloat("_Crystal", 1f);             // hard glints off the facets (Toon)
                _mat.SetColor("_ShadowTint", new Color(0.6f, 0.55f, 0.8f));
                return _mat;
            }
        }

        /// <summary>Each ore grows its own kind of cluster, so you can tell them apart at a glance.</summary>
        static int ShapeFor(byte mat)
        {
            switch (mat)
            {
                case VoxelMaterials.Pebblite: case VoxelMaterials.Glowmoss: case VoxelMaterials.Voidberry: return 1;   // chunky nuggets
                case VoxelMaterials.Rustroot: case VoxelMaterials.Sugarglass: return 2;                                // tall spires
                default: return 0;                                                                                   // shards
            }
        }

        /// <summary>Three clusters of hexagonal gems with pointed tips, flat-shaded, about 1 unit tall.</summary>
        static void EnsureGem()
        {
            if (_gemV != null) return;
            _gemV = new Vector3[3][]; _gemN = new Vector3[3][]; _gemT = new int[3][]; _gemH = new float[3][]; _gemJ = new float[3][]; _gemE = new Vector4[3][];
            for (int shape = 0; shape < 3; shape++)
            {
                var verts = new List<Vector3>();
                var tris = new List<int>();
                var hts = new List<float>();
                var jit = new List<float>();
                var edges = new List<Vector4>();
                var rnd = new System.Random(31 + shape * 7);
                // ra/rb/rc: is the edge opposite that corner a real edge of the gem? (a quad's diagonal and the buried
                // root are not: their distance stays 1, so they never glow)
                void TriF(Vector3 a, Vector3 b, Vector3 c, float ha, float hb, float hc, bool ra = true, bool rb = true, bool rc = true)
                {
                    int i = verts.Count;
                    verts.Add(a); verts.Add(b); verts.Add(c);
                    hts.Add(ha); hts.Add(hb); hts.Add(hc);
                    float ea = ra ? 0f : 1f, eb = rb ? 0f : 1f, ec = rc ? 0f : 1f;
                    edges.Add(new Vector4(1f, eb, ec, 0f)); edges.Add(new Vector4(ea, 1f, ec, 0f)); edges.Add(new Vector4(ea, eb, 1f, 0f));
                    // each facet a shade lighter or darker, so neighbouring faces part even where the light is flat
                    float j = 0.8f + (float)rnd.NextDouble() * 0.32f;
                    jit.Add(j); jit.Add(j); jit.Add(j);
                    tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                }
                void Gem(Vector3 basePos, Vector3 axis, float r, float h, int sides = 6, float tip = 1.4f)
                {
                    axis.Normalize();
                    var rot = Quaternion.FromToRotation(Vector3.up, axis);
                    var top = basePos + axis * (h + r * tip);
                    float sh = h / (h + r * tip);                 // the shoulder, as a share of the crystal's height
                    float hs = Mathf.Lerp(0.55f, 0.75f, sh);
                    for (int i = 0; i < sides; i++)
                    {
                        float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                        var b0 = basePos + rot * new Vector3(Mathf.Cos(a0) * r, 0, Mathf.Sin(a0) * r);
                        var b1 = basePos + rot * new Vector3(Mathf.Cos(a1) * r, 0, Mathf.Sin(a1) * r);
                        var t0 = b0 + axis * h; var t1 = b1 + axis * h;
                        // (b0 t0 t1: the diagonal b0-t1 lies opposite t0; b0 t1 b1: it lies opposite b1, the root opposite t1)
                        TriF(b0, t0, t1, 0f, hs, hs, true, false, true); TriF(b0, t1, b1, 0f, hs, 0f, true, false, false);
                        TriF(t0, top, t1, hs, 1f, hs);
                    }
                }
                if (shape == 0)
                {
                    // shards: one tall crystal with three leaning companions
                    Gem(Vector3.zero, Vector3.up, 0.17f, 0.6f);
                    Gem(new Vector3(0.19f, 0, 0.06f), new Vector3(0.45f, 1, 0.1f), 0.12f, 0.36f);
                    Gem(new Vector3(-0.16f, 0, 0.12f), new Vector3(-0.4f, 1, 0.35f), 0.11f, 0.3f);
                    Gem(new Vector3(0.02f, 0, -0.19f), new Vector3(0.05f, 1, -0.5f), 0.1f, 0.24f);
                }
                else if (shape == 1)
                {
                    // nuggets: squat, wide, blunt five-sided lumps
                    Gem(Vector3.zero, new Vector3(0.1f, 1, 0), 0.26f, 0.16f, 5, 0.7f);
                    Gem(new Vector3(0.28f, 0, 0.1f), new Vector3(0.6f, 1, 0.2f), 0.18f, 0.1f, 5, 0.7f);
                    Gem(new Vector3(-0.22f, 0, -0.16f), new Vector3(-0.5f, 1, -0.3f), 0.16f, 0.08f, 5, 0.7f);
                }
                else
                {
                    // spires: a fan of tall thin needles
                    Gem(Vector3.zero, Vector3.up, 0.09f, 0.95f, 4, 2.2f);
                    Gem(new Vector3(0.14f, 0, 0.04f), new Vector3(0.3f, 1, 0.05f), 0.07f, 0.7f, 4, 2.2f);
                    Gem(new Vector3(-0.12f, 0, 0.1f), new Vector3(-0.32f, 1, 0.2f), 0.07f, 0.62f, 4, 2.2f);
                    Gem(new Vector3(0.03f, 0, -0.15f), new Vector3(0.05f, 1, -0.38f), 0.06f, 0.5f, 4, 2.2f);
                    Gem(new Vector3(0.17f, 0, -0.12f), new Vector3(0.4f, 1, -0.3f), 0.05f, 0.4f, 4, 2.2f);
                }
                var gv = verts.ToArray(); var gt = tris.ToArray(); var gn = new Vector3[gv.Length];
                for (int t = 0; t < gt.Length; t += 3)
                {
                    var a = gv[gt[t]]; var b = gv[gt[t + 1]]; var c = gv[gt[t + 2]];
                    var n = Vector3.Cross(b - a, c - a).normalized;
                    gn[gt[t]] = n; gn[gt[t + 1]] = n; gn[gt[t + 2]] = n;
                }
                _gemV[shape] = gv; _gemN[shape] = gn; _gemT[shape] = gt; _gemH[shape] = hts.ToArray(); _gemJ[shape] = jit.ToArray(); _gemE[shape] = edges.ToArray();
            }
        }
    }
}
