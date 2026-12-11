using System.Collections.Generic;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The Big Grumble's face as a sculpted mask laid over the carved rock (pass 102): "The face surface is smeary mud
    /// with voxel stair-steps, the eyelids are blocky brown boxes, and the mouth is a flat purple hole ... Fix: a
    /// hand-sculpted face mask blended into the voxel shell, smoothing or remeshing of the outer surface, painted
    /// gradients instead of noise blotches" (eval20).
    /// <list type="bullet">
    /// <item>The mask is a smooth skin over the face, brow to chin and temple to temple, measured from the rock each
    /// morning (so the carved brows, sockets and cheeks and any digging on the face show in it), closed over the voxel
    /// steps and blurred. It is painted, not textured: warm skin lighter on the brow, a blush on the cheeks, dark
    /// sockets, a lit crest along each brow, and the hollows shaded by their own depth. At its rim it sinks into the rock
    /// and fades to the rock's tone.</item>
    /// <item>The mouth is sculpted into a patch of the same skin, rebuilt as the expression moves: a thin upper lip and a
    /// pouting lower one standing out of the face, and between them a real hollow, dark under the upper lip, with the
    /// molten core glowing in its floor, and rounded stone fangs and teeth.</item>
    /// </list>
    /// Shown everywhere but on a shift (Pip stands on the face, and the rock's own surface is what Pip digs). In the
    /// ending it rides the face's boulder, trimmed to it.
    /// </summary>
    public sealed class GrumbleMask : MonoBehaviour
    {
        // ── the mask's extent, in face-local degrees (GrumbleSculpt.Dir): an ellipse ──
        public const float HalfW = 37f, YLo = -46f, YHi = 44f;
        const float Cy = (YLo + YHi) * 0.5f, Hy = (YHi - YLo) * 0.5f;
        const float Step = 1f;
        /// <summary>How far the skin stands off the rock (closed over the voxel steps).</summary>
        const float Lift = 0.3f;
        // ── the mouth's patch: the skin there is the mouth patch's, rebuilt with the expression ──
        public const float MouthX = 21f, MouthY0 = -36f, MouthY1 = -8f;
        const float MStep = 0.5f;

        public static GrumbleMask Active { get; private set; }

        /// <summary>0 at the mask's middle, 1 on its rim.</summary>
        public static float Ellipse(float ax, float ay) => Mathf.Sqrt(Sq(ax / HalfW) + Sq((ay - Cy) / Hy));

        /// <summary>Is face-local (<paramref name="ax"/>, <paramref name="ay"/>) inside the mask, grown by
        /// <paramref name="margin"/> degrees?</summary>
        public static bool Inside(float ax, float ay, float margin) =>
            Sq(ax / (HalfW + margin)) + Sq((ay - Cy) / (Hy + margin)) < 1f;

        /// <summary>The inverse of <see cref="GrumbleSculpt.Dir"/>: face-local degrees of a direction from the centre.</summary>
        public static void FaceLocal(Vector3 dir, out float ax, out float ay)
        {
            var l = Quaternion.Inverse(Quaternion.LookRotation(GrumbleFace.FaceDir, Vector3.up)) * dir.normalized;
            ay = Mathf.Asin(Mathf.Clamp(l.y, -1f, 1f)) * Mathf.Rad2Deg;
            ax = Mathf.Atan2(l.x, l.z) * Mathf.Rad2Deg;
        }

        static float Sq(float x) => x * x;
        static float Smooth(float e0, float e1, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e0, e1, x));

        VoxelWorld _world;
        Material _mat, _teethMat;
        Mesh _mesh, _mouthMesh, _teethMesh;
        MeshRenderer _mr, _mouthMr, _teethMr;
        Transform _body;
        int _nx, _ny;
        float[] _raw, _h, _tmp, _cav;
        Color[] _col;
        bool[] _ok;
        readonly List<Vector3> _v = new List<Vector3>(8192);
        readonly List<Color> _c = new List<Color>(8192);
        readonly List<int> _t = new List<int>(16384);
        Vector3 _seat;
        bool _show = true;
        public bool Built { get; private set; }
        double _builtVolume = -1.0;
        bool _stale;
        /// <summary>The face shows its mask (off a shift): the laid shading and the mouth sit on the skin.</summary>
        public bool InUse { get; set; }

        public static GrumbleMask Create(Transform parent, VoxelWorld world)
        {
            var go = new GameObject("FaceMask");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<GrumbleMask>();
            m._world = world;
            // the skin: vertex-painted toon, no ink (an outline drew the mask's rim as a line round the face)
            m._mat = Mats.VertexToon();
            m._mat.name = "Grumble Face Mask";
            m._mat.SetFloat("_OutlineWidth", 0f);
            m._mat.SetFloat("_RimStrength", 0.2f);
            m._mat.SetFloat("_ViewBias", 0.6f);
            GrumbleFace.Fogged(m._mat);
            m._teethMat = Mats.VertexToon();
            m._teethMat.name = "Grumble Teeth";
            m._teethMat.SetFloat("_OutlineWidth", 0f);
            m._teethMat.SetFloat("_ViewBias", 0.9f);
            GrumbleFace.Fogged(m._teethMat);
            m._body = new GameObject("Skin").transform;
            m._body.SetParent(go.transform, false);
            m._mesh = new Mesh { name = "FaceMask" };
            m._mr = Part(m._body, "Mask", m._mesh, m._mat);
            m._mouthMesh = new Mesh { name = "FaceMouth" };
            m._mouthMesh.MarkDynamic();
            m._mouthMr = Part(m._body, "Mouth", m._mouthMesh, m._mat);
            m._teethMesh = new Mesh { name = "FaceTeeth" };
            m._teethMesh.MarkDynamic();
            m._teethMr = Part(m._body, "Teeth", m._teethMesh, m._teethMat);
            Active = m;
            return m;
        }

        static MeshRenderer Part(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            return r;
        }

        void OnDestroy() { if (Active == this) Active = null; }

        public void Show(bool on)
        {
            _show = on;
            bool en = on && Built;
            if (_mr.enabled != en) { _mr.enabled = en; _mouthMr.enabled = en; _teethMr.enabled = en; }
        }

        // ───────────────────────── the skin ─────────────────────────

        /// <summary>The rock's radius along <paramref name="d"/>, from the trilinear density (so it agrees with the
        /// meshed surface), walking in from <paramref name="start"/>. -1 where there is no rock.</summary>
        float Radius(Vector3 d, float start)
        {
            var C = _world.Center;
            float r = Mathf.Min(start, 76f);
            if (_world.SampleDensity(C + d * r) >= VoxelWorld.Iso) r = 76f;   // started inside: from the top instead
            float prev = r;
            while (r > 12f)
            {
                prev = r;
                r -= 0.6f;
                if (_world.SampleDensity(C + d * r) >= VoxelWorld.Iso) break;
            }
            if (r <= 12f) return -1f;
            float lo = r, hi = prev;
            for (int k = 0; k < 6; k++)
            {
                float m = (lo + hi) * 0.5f;
                if (_world.SampleDensity(C + d * m) >= VoxelWorld.Iso) lo = m; else hi = m;
            }
            return (lo + hi) * 0.5f;
        }

        int Idx(int i, int j) => j * _nx + i;
        float Ax(int i) => -HalfW + i * Step;
        float Ay(int j) => YLo + j * Step;

        /// <summary>Measure the face and lay the skin over it. About 6,000 short density walks: a few ms.</summary>
        public void Build()
        {
            if (_world == null || !_world.IsReady) return;
            // (every change of mode re-seats the face: measure again only when the rock has changed since, 8-18 ms)
            if (Built && !_stale && _world.RemainingVolume == _builtVolume) return;
            _stale = false;
            _builtVolume = _world.RemainingVolume;
            float t0 = Time.realtimeSinceStartup;
            _nx = Mathf.RoundToInt(2f * HalfW / Step) + 1;
            _ny = Mathf.RoundToInt((YHi - YLo) / Step) + 1;
            int n = _nx * _ny;
            if (_raw == null || _raw.Length != n)
            {
                _raw = new float[n]; _h = new float[n]; _tmp = new float[n]; _cav = new float[n];
                _ok = new bool[n]; _col = new Color[n];
            }
            var C = _world.Center;
            _seat = _world.SurfacePoint(GrumbleSculpt.Dir(0f, 0f));
            transform.SetPositionAndRotation(_seat, Quaternion.identity);
            for (int j = 0; j < _ny; j++)
                for (int i = 0; i < _nx; i++)
                {
                    int k = Idx(i, j);
                    _ok[k] = Ellipse(Ax(i), Ay(j)) <= 1.02f;
                    if (!_ok[k]) { _raw[k] = 0f; continue; }
                    float start = 76f;
                    if (i > 0 && _ok[k - 1] && _raw[k - 1] > 0f) start = _raw[k - 1] + 7f;
                    if (j > 0 && _ok[k - _nx] && _raw[k - _nx] > 0f) start = Mathf.Max(start == 76f ? 0f : start, _raw[k - _nx] + 7f);
                    float r = Radius(GrumbleSculpt.Dir(Ax(i), Ay(j)), start);
                    _raw[k] = r;
                    if (r < 0f) _ok[k] = false;
                }
            // fill holes from the neighbours so the blur has something to work with
            for (int k = 0; k < n; k++) if (!_ok[k]) _raw[k] = 0f;
            // close over the voxel steps: the highest point within a degree, then a soft blur (σ ≈ 1.2°). The carved
            // brows, sockets and lips are metres across and keep their shape; the metre-high steps and the speckle of
            // little dig marks go.
            for (int j = 0; j < _ny; j++)
                for (int i = 0; i < _nx; i++)
                {
                    int k = Idx(i, j);
                    if (!_ok[k]) { _tmp[k] = 0f; continue; }
                    float m = _raw[k];
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int ii = i + di, jj = j + dj;
                            if (ii < 0 || jj < 0 || ii >= _nx || jj >= _ny) continue;
                            int q = Idx(ii, jj);
                            if (_ok[q]) m = Mathf.Max(m, _raw[q]);
                        }
                    _tmp[k] = m;
                }
            Blur(_tmp, _h, 1.25f);
            // the hollows paint themselves darker and the crowns lighter: the skin against its own wide blur
            Blur(_h, _cav, 3.5f);
            for (int k = 0; k < n; k++) _cav[k] = _ok[k] ? _cav[k] - _h[k] : 0f;

            _v.Clear(); _c.Clear(); _t.Clear();
            var map = new int[n];
            for (int j = 0; j < _ny; j++)
                for (int i = 0; i < _nx; i++)
                {
                    int k = Idx(i, j);
                    map[k] = -1;
                    if (!_ok[k]) continue;
                    float ax = Ax(i), ay = Ay(j), e = Ellipse(ax, ay);
                    // at the rim the skin sinks into the rock, so it ends where the rock rises over it, not in a lip
                    float lift = LiftAt(e);
                    var d = GrumbleSculpt.Dir(ax, ay);
                    map[k] = _v.Count;
                    _v.Add(C + d * (_h[k] + lift) - _seat);
                    var col = Paint(ax, ay, _cav[k], e);
                    _col[k] = col;
                    _c.Add(col);
                }
            for (int j = 0; j < _ny - 1; j++)
                for (int i = 0; i < _nx - 1; i++)
                {
                    int a = map[Idx(i, j)], b = map[Idx(i + 1, j)], c = map[Idx(i, j + 1)], d = map[Idx(i + 1, j + 1)];
                    if (a < 0 || b < 0 || c < 0 || d < 0) continue;
                    // the mouth's own patch takes this cell
                    if (InMouth(Ax(i), Ay(j)) && InMouth(Ax(i + 1), Ay(j + 1))) continue;
                    Quad(a, b, c, d);
                }
            _mesh.Clear();
            _mesh.indexFormat = IndexFormat.UInt32;
            _mesh.SetVertices(_v);
            _mesh.SetColors(_c);
            _mesh.SetTriangles(_t, 0);
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
            Built = true;
            _mouthKey = float.NaN;
            Show(_show);
            Debug.Log($"[SHATTERDAY] face mask: {_v.Count} verts in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
        }

        // (inclusive: the mouth patch's border vertices lie on the mask's, so the two meet without overlapping)
        static bool InMouth(float ax, float ay) => Mathf.Abs(ax) <= MouthX + 0.01f && ay >= MouthY0 - 0.01f && ay <= MouthY1 + 0.01f;

        /// <summary>How far the skin stands off the closed rock: <see cref="Lift"/> inside, sinking 3 m under it at the rim.</summary>
        static float LiftAt(float e) => Mathf.Lerp(Lift, -3.2f, Smooth(0.8f, 1.0f, e));

        /// <summary>A grid cell as two triangles, wound to face out of the rock (checked on the first, the same for all:
        /// the face's angle grid doesn't flip).</summary>
        void Quad(int a, int b, int c, int d)
        {
            if (_flip == 0)
            {
                var n = Vector3.Cross(_v[b] - _v[a], _v[c] - _v[a]);
                var radial = (_v[a] + _seat - _world.Center).normalized;
                _flip = Vector3.Dot(n, radial) >= 0f ? 1 : -1;
            }
            if (_flip > 0) { _t.Add(a); _t.Add(b); _t.Add(c); _t.Add(b); _t.Add(d); _t.Add(c); }
            else { _t.Add(a); _t.Add(c); _t.Add(b); _t.Add(b); _t.Add(c); _t.Add(d); }
        }
        int _flip;

        /// <summary>Separable gaussian blur over the valid cells (renormalised at holes and edges).</summary>
        void Blur(float[] src, float[] dst, float sigma)
        {
            int rad = Mathf.CeilToInt(sigma * 2.5f);
            var w = new float[rad * 2 + 1];
            for (int k = -rad; k <= rad; k++) w[k + rad] = Mathf.Exp(-0.5f * k * k / (sigma * sigma));
            var mid = new float[src.Length];
            for (int j = 0; j < _ny; j++)
                for (int i = 0; i < _nx; i++)
                {
                    float s = 0f, ws = 0f;
                    for (int k = -rad; k <= rad; k++)
                    {
                        int ii = i + k;
                        if (ii < 0 || ii >= _nx) continue;
                        int q = Idx(ii, j);
                        if (!_ok[q]) continue;
                        s += src[q] * w[k + rad]; ws += w[k + rad];
                    }
                    mid[Idx(i, j)] = ws > 0f ? s / ws : src[Idx(i, j)];
                }
            for (int j = 0; j < _ny; j++)
                for (int i = 0; i < _nx; i++)
                {
                    float s = 0f, ws = 0f;
                    for (int k = -rad; k <= rad; k++)
                    {
                        int jj = j + k;
                        if (jj < 0 || jj >= _ny) continue;
                        int q = Idx(i, jj);
                        if (!_ok[q]) continue;
                        s += mid[q] * w[k + rad]; ws += w[k + rad];
                    }
                    dst[Idx(i, j)] = ws > 0f ? s / ws : mid[Idx(i, j)];
                }
        }

        /// <summary>The skin's height (from the centre) at face-local degrees, bilinear; false off the mask.</summary>
        public bool Height(float ax, float ay, out float h)
        {
            h = 0f;
            if (!Built) return false;
            float fx = (ax + HalfW) / Step, fy = (ay - YLo) / Step;
            int i = Mathf.FloorToInt(fx), j = Mathf.FloorToInt(fy);
            if (i < 0 || j < 0 || i >= _nx - 1 || j >= _ny - 1) return false;
            int a = Idx(i, j), b = Idx(i + 1, j), c = Idx(i, j + 1), d = Idx(i + 1, j + 1);
            if (!_ok[a] || !_ok[b] || !_ok[c] || !_ok[d]) return false;
            float tx = fx - i, ty = fy - j;
            h = Mathf.Lerp(Mathf.Lerp(_h[a], _h[b], tx), Mathf.Lerp(_h[c], _h[d], tx), ty) + LiftAt(Ellipse(ax, ay));
            return true;
        }

        Color ColourAt(float ax, float ay)
        {
            float fx = (ax + HalfW) / Step, fy = (ay - YLo) / Step;
            int i = Mathf.Clamp(Mathf.FloorToInt(fx), 0, _nx - 2), j = Mathf.Clamp(Mathf.FloorToInt(fy), 0, _ny - 2);
            float tx = Mathf.Clamp01(fx - i), ty = Mathf.Clamp01(fy - j);
            return Color.Lerp(Color.Lerp(_col[Idx(i, j)], _col[Idx(i + 1, j)], tx), Color.Lerp(_col[Idx(i, j + 1)], _col[Idx(i + 1, j + 1)], tx), ty);
        }

        /// <summary>A point on the skin, <paramref name="lift"/> metres off it, in world space (the face's laid shading
        /// sits on the skin rather than on the rock under it).</summary>
        public bool TryPoint(float ax, float ay, float lift, out Vector3 p)
        {
            p = default;
            if (!Built || !Height(ax, ay, out float h)) return false;
            p = _world.Center + GrumbleSculpt.Dir(ax, ay) * (h + lift);
            return true;
        }

        // ── the paint ──
        // vertex colours are sRGB albedo (the toon shader lights them like the rock)
        // (matched to the rock round it in the hub and the close-up: the first skin, (0.92, 0.80, 0.70) on the brow,
        // came out a pale yellow mask on a rose-mauve rock, builds/gs_t1/g05_close.png)
        static readonly Color SkinLow = new Color(0.80f, 0.60f, 0.64f), SkinHigh = new Color(0.92f, 0.74f, 0.75f);
        static readonly Color Blush = new Color(0.96f, 0.58f, 0.64f), Socket = new Color(0.40f, 0.25f, 0.38f);
        static readonly Color Crest = new Color(0.98f, 0.84f, 0.80f), BrowShade = new Color(0.55f, 0.37f, 0.50f);
        /// <summary>Where the skin meets the rock it takes the rock's own tone from the hub (as the loose chunks do).</summary>
        static Color RockTone => GrumbleBites.CrustTone;

        static float Blob(float dx, float dy, float r) { float q = Mathf.Clamp01(1f - (dx * dx + dy * dy) / (r * r)); return q * q; }

        static Color Paint(float ax, float ay, float cav, float e)
        {
            var c = Color.Lerp(SkinLow, SkinHigh, Smooth(-30f, 34f, ay));
            for (int s = -1; s <= 1; s += 2)
            {
                // a blush on each cheek, under and outside the eye
                c = Color.Lerp(c, Blush, 0.38f * Blob(ax - s * 19f, ay - 3f, 9f));
                // the socket: a dark bowl round the eye, darkest up under the brow
                float d = Mathf.Sqrt(Sq(ax - s * GrumbleSculpt.EyeX) + Sq(ay - GrumbleSculpt.EyeY));
                float ring = 1f - Smooth(7.8f, 10.6f, d);
                float top = Mathf.Clamp01((ay - GrumbleSculpt.EyeY) / 8f + 0.45f);
                c = Color.Lerp(c, Socket, ring * Mathf.Lerp(0.35f, 0.85f, top));
                // the brow ridge: a lit crest along its top, a shadowed face below it toward the eye
                float best = 99f, bu = 0f, by = 0f;
                for (int k = 0; k <= 12; k++)
                {
                    float u = k / 12f;
                    float rx = s * Mathf.Lerp(4.5f, 26f, u), ry = Mathf.Lerp(23.2f, 28.8f, u) + Mathf.Sin(u * Mathf.PI) * 1.4f;
                    float dd = Sq(ax - rx) + Sq(ay - ry);
                    if (dd < best) { best = dd; bu = u; by = ry; }
                }
                float dist = Mathf.Sqrt(best), rad = Mathf.Lerp(4.4f, 2.8f, bu);
                float taper = Mathf.Clamp01(bu * 5f + 0.3f) * Mathf.Clamp01((1f - bu) * 4f + 0.2f);
                float above = ay - by;
                c = Color.Lerp(c, Crest, 0.55f * taper * (1f - Smooth(rad * 0.25f, rad * 0.8f, dist)) * Smooth(-rad * 0.3f, rad * 0.2f, above));
                c = Color.Lerp(c, BrowShade, 0.5f * taper * Smooth(-rad * 0.2f, -rad * 0.7f, above) * (1f - Smooth(rad * 0.9f, rad * 1.6f, dist)));
            }
            // a darker skin round the mouth, so the lips stand out of it
            c = Color.Lerp(c, BrowShade, 0.18f * Blob(ax / 1.6f, ay - GrumbleSculpt.MouthY, 11f));
            // the hollows by their own depth: violet in the creases, lifted on the crowns
            float k2 = Mathf.Clamp(cav * 0.22f, -0.1f, 0.32f);
            c = new Color(c.r * (1f - k2), c.g * (1f - k2 * 1.08f), c.b * (1f - k2 * 0.7f));
            // fade to the rock at the rim
            c = Color.Lerp(c, RockTone, Smooth(0.62f, 0.97f, e));
            c.a = 0f;
            return c;
        }

        // ───────────────────────── the mouth ─────────────────────────
        float _mouthKey = float.NaN;
        float _kb, _ko, _kw, _kf, _kh;
        readonly List<Vector3> _mv = new List<Vector3>(4096), _tv = new List<Vector3>(1024);
        readonly List<Color> _mc = new List<Color>(4096), _tc = new List<Color>(1024);
        readonly List<int> _mt = new List<int>(8192), _tt = new List<int>(2048);
        float[] _mh;
        int[] _mmap;

        static readonly Color Lip = new Color(0.76f, 0.46f, 0.54f), LipLit = new Color(0.95f, 0.70f, 0.72f);
        static readonly Color Throat = new Color(0.10f, 0.035f, 0.07f), Gum = new Color(0.36f, 0.11f, 0.17f);
        static readonly Color Ember = new Color(1f, 0.50f, 0.18f);
        static readonly Color Tooth = new Color(0.98f, 0.94f, 0.84f), ToothRoot = new Color(0.78f, 0.68f, 0.6f);

        /// <summary>
        /// Sculpts the mouth for this expression (only when it changes): <paramref name="bend"/> (+ frown), how far it
        /// is <paramref name="open"/>, a <paramref name="wobble"/>, the two <paramref name="fangs"/>, and
        /// <paramref name="hide"/> (0 shown .. 1 shut away). Same lines as the carved groove (GrumbleSculpt.MouthLine).
        /// </summary>
        public void Mouth(float bend, float open, float wobble, float fangs, float hide)
        {
            if (!Built) return;
            if (!float.IsNaN(_mouthKey) && Mathf.Abs(_kb - bend) < 0.02f && Mathf.Abs(_ko - open) < 0.006f && Mathf.Abs(_kw - wobble) < 0.02f
                && Mathf.Abs(_kf - fangs) < 0.02f && Mathf.Abs(_kh - hide) < 0.02f) return;
            _mouthKey = 0f; _kb = bend; _ko = open; _kw = wobble; _kf = fangs; _kh = hide;
            float vis = 1f - Mathf.SmoothStep(0f, 1f, hide);
            float half = GrumbleSculpt.MouthHalf * (1f - open * 0.22f);
            float Mid(float x) => GrumbleSculpt.MouthY + bend * (1f - x * x) + GrumbleSculpt.MouthSneer * x
                                  + wobble * 0.9f * Mathf.Sin(x * Mathf.PI * 3f) * Mathf.Sqrt(Mathf.Max(0f, 1f - x * x));
            float T(float x) => Mathf.Pow(Mathf.Max(0f, 1f - x * x), 0.42f);
            float Up(float x) => Mid(x) + (0.5f + open * 3.4f) * T(x) * vis;
            float Lo(float x) => Mid(x) - (0.5f + open * 4.2f) * T(x) * vis;

            int nx = Mathf.RoundToInt(2f * MouthX / MStep) + 1, ny = Mathf.RoundToInt((MouthY1 - MouthY0) / MStep) + 1;
            int n = nx * ny;
            if (_mh == null || _mh.Length != n) { _mh = new float[n]; _mmap = new int[n]; }
            _mv.Clear(); _mc.Clear(); _mt.Clear();
            var C = _world.Center;
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i;
                    float ax = -MouthX + i * MStep, ay = MouthY0 + j * MStep;
                    _mmap[k] = -1;
                    if (!Height(ax, ay, out float h)) continue;
                    // the patch's edge is the skin's, so it joins the mask without a seam
                    float edge = Mathf.Min(Mathf.Min(ax + MouthX, MouthX - ax), Mathf.Min(ay - MouthY0, MouthY1 - ay));
                    float inner = Smooth(0.2f, 2.5f, edge);
                    float x = ax / half;
                    float ax2 = Mathf.Abs(x);
                    float tt = ax2 < 1f ? T(x) : 0f;
                    float up = Up(Mathf.Clamp(x, -1f, 1f)), lo = Lo(Mathf.Clamp(x, -1f, 1f)), mid = Mid(Mathf.Clamp(x, -1f, 1f));
                    // the corners tuck in: past the ends the lips fade into a dimple
                    float corner = 1f - Smooth(0.92f, 1.22f, ax2);
                    float lipK = Mathf.Sqrt(tt) * 0.75f + 0.25f;
                    // upper lip: a thin roll just above the opening; lower lip: a fat pout just below it
                    float uDist = ay - (up + 0.95f), lDist = ay - (lo - 1.25f);
                    float upLip = 1.05f * lipK * Bump(uDist, 1.25f) * corner;
                    float loLip = 1.65f * lipK * Bump(lDist, 1.75f) * corner;
                    // the opening: down into the groove, deepest in the middle and under the upper lip
                    float inside = ax2 < 1f && ay < up && ay > lo ? Mathf.Min(up - ay, ay - lo) : -Mathf.Min(Mathf.Abs(ay - up), Mathf.Abs(ay - lo));
                    if (ax2 >= 1f) inside = -1f;
                    float hole = Smooth(-0.15f, 0.9f, inside) * vis;
                    float depth = -(1.6f + 1.4f * open) * hole * Mathf.Lerp(0.6f, 1f, tt);
                    float hh = h + (upLip + loLip) * vis * inner + depth * inner;
                    _mh[k] = hh;
                    _mmap[k] = _mv.Count;
                    _mv.Add(C + GrumbleSculpt.Dir(ax, ay) * hh - _seat);
                    // paint: skin, lips (lit on the crown of each roll), the hollow dark up under the lip, the core
                    // glowing in its floor
                    var skin = ColourAt(ax, ay);
                    var lip = Color.Lerp(Lip, LipLit, Smooth(0.25f, 1f, Mathf.Max(Bump(uDist + 0.35f, 0.8f) * 0.7f, Bump(lDist + 0.5f, 1.1f))));
                    float lipW = Mathf.Clamp01(Mathf.Max(upLip / 0.9f, loLip / 1.3f)) * vis;
                    var col = Color.Lerp(skin, lip, Smooth(0.05f, 0.55f, lipW) * inner);
                    if (hole > 0.001f)
                    {
                        float span = Mathf.Max(0.01f, up - lo);
                        float yy = Mathf.Clamp01((ay - lo) / span);     // 0 at the lower lip, 1 under the upper
                        var inner2 = Color.Lerp(Gum, Throat, Smooth(0.1f, 0.6f, yy));
                        float glow = (1f - Smooth(0.0f, 0.45f, yy)) * Mathf.Lerp(0.35f, 1f, tt) * Mathf.Lerp(0.55f, 1f, open);
                        var ember = Color.Lerp(inner2, Ember, glow);
                        ember.a = 0.55f * glow;
                        col = Color.Lerp(col, ember, hole);
                        col.a = ember.a * hole;
                    }
                    else col.a = 0f;
                    _mc.Add(col);
                }
            for (int j = 0; j < ny - 1; j++)
                for (int i = 0; i < nx - 1; i++)
                {
                    int a = _mmap[j * nx + i], b = _mmap[j * nx + i + 1], c = _mmap[(j + 1) * nx + i], d = _mmap[(j + 1) * nx + i + 1];
                    if (a < 0 || b < 0 || c < 0 || d < 0) continue;
                    if (_flip > 0) { _mt.Add(a); _mt.Add(b); _mt.Add(c); _mt.Add(b); _mt.Add(d); _mt.Add(c); }
                    else { _mt.Add(a); _mt.Add(c); _mt.Add(b); _mt.Add(b); _mt.Add(c); _mt.Add(d); }
                }
            _mouthMesh.Clear();
            _mouthMesh.SetVertices(_mv);
            _mouthMesh.SetColors(_mc);
            _mouthMesh.SetTriangles(_mt, 0);
            _mouthMesh.RecalculateNormals();
            _mouthMesh.RecalculateBounds();

            // teeth: two stone fangs up from the lower lip (the grumpy underbite), and opened, a row hanging from the
            // upper lip and a shorter one from the lower. Rounded cones, ivory at the tip and shaded at the root.
            _tv.Clear(); _tc.Clear(); _tt.Clear();
            if (vis > 0.01f)
            {
                if (fangs > 0.02f)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float x = s * 0.42f;
                        float baseY = Lo(x) - 0.4f, tipY = Mathf.Lerp(baseY + 0.5f, Up(x) + 2.6f, fangs * vis);
                        ToothAt(x * half, baseY, x * half + s * 0.25f, tipY, 1.15f, 2.0f, 1.7f);
                    }
                float tk = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.45f, open)) * vis;
                if (tk > 0.02f)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        float x = -0.7f + 1.4f * i / 6f;
                        float len = (0.7f + open * 1.5f) * tk * (i % 2 == 0 ? 1f : 0.75f);
                        ToothAt(x * half, Up(x) + 0.3f, x * half, Up(x) + 0.3f - len - 0.3f, 0.75f, 0.9f, 0.7f);
                    }
                    for (int i = 0; i < 6; i++)
                    {
                        float x = -0.6f + 1.2f * i / 5f;
                        float len = (0.5f + open * 1.2f) * tk * (i % 2 == 1 ? 1f : 0.7f);
                        ToothAt(x * half, Lo(x) - 0.3f, x * half, Lo(x) - 0.3f + len + 0.3f, 0.7f, 1.2f, 0.8f);
                    }
                }
            }
            _teethMesh.Clear();
            _teethMesh.SetVertices(_tv);
            _teethMesh.SetColors(_tc);
            _teethMesh.SetTriangles(_tt, 0);
            _teethMesh.RecalculateNormals();
            _teethMesh.RecalculateBounds();
        }

        /// <summary>A soft roll: 1 on its crest, 0 at <paramref name="w"/> either side.</summary>
        static float Bump(float d, float w) { float u = Mathf.Clamp01(1f - Mathf.Abs(d) / w); return u * u * (3f - 2f * u); }

        /// <summary>A rounded cone from a base on the skin to a tip, leaning out of the face.</summary>
        void ToothAt(float bx, float by, float tx, float ty, float baseR, float baseLift, float tipLift)
        {
            var C = _world.Center;
            float hb = Height(bx, by, out float h0) ? h0 : 0f;
            float ht = Height(tx, ty, out float h1) ? h1 : hb;
            if (hb <= 0f) return;
            var B = C + GrumbleSculpt.Dir(bx, by) * (hb + baseLift) - _seat;
            var T = C + GrumbleSculpt.Dir(tx, ty) * (ht + tipLift) - _seat;
            var axis = T - B;
            float len = axis.magnitude;
            if (len < 0.05f) return;
            axis /= len;
            var outDir = (B + _seat - C).normalized;
            var a = Vector3.Cross(axis, outDir);
            if (a.sqrMagnitude < 1e-4f) a = Vector3.Cross(axis, Vector3.up);
            a.Normalize();
            var b = Vector3.Cross(axis, a);
            const int Seg = 10, Rings = 5;
            int start = _tv.Count;
            for (int r = 0; r <= Rings; r++)
            {
                float u = r / (float)Rings;
                // a fat base easing to a blunt point
                float rad = baseR * Mathf.Pow(1f - u, 0.8f) * (r == Rings ? 0f : 1f);
                var ctr = B + axis * (len * u) - axis * (r == 0 ? baseR * 0.6f : 0f);
                for (int s = 0; s < Seg; s++)
                {
                    float ang = s * Mathf.PI * 2f / Seg;
                    _tv.Add(ctr + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * rad);
                    var tc = Color.Lerp(ToothRoot, Tooth, Smooth(0f, 0.55f, u));
                    tc.a = 0.05f;
                    _tc.Add(tc);
                }
            }
            for (int r = 0; r < Rings; r++)
                for (int s = 0; s < Seg; s++)
                {
                    int i0 = start + r * Seg + s, i1 = start + r * Seg + (s + 1) % Seg, j0 = i0 + Seg, j1 = i1 + Seg;
                    // facing out of the cone
                    var n = Vector3.Cross(_tv[i1] - _tv[i0], _tv[j0] - _tv[i0]);
                    var outw = (_tv[i0] + _tv[i1] + _tv[j0]) / 3f - (B + axis * (len * (r + 0.5f) / Rings));
                    if (Vector3.Dot(n, outw) >= 0f) { _tt.Add(i0); _tt.Add(i1); _tt.Add(j0); _tt.Add(i1); _tt.Add(j1); _tt.Add(j0); }
                    else { _tt.Add(i0); _tt.Add(j0); _tt.Add(i1); _tt.Add(i1); _tt.Add(j0); _tt.Add(j1); }
                }
        }

        // ───────────────────────── the ending ─────────────────────────

        /// <summary>The ending: keep only the skin over the rock that <paramref name="keep"/> says rides the face's
        /// boulder, so none of it hangs over the gaps as the shards part.</summary>
        public void Trim(System.Func<Vector3, bool> keep)
        {
            if (!Built) return;
            TrimMesh(_mesh, keep);
            TrimMesh(_mouthMesh, keep);
            _stale = true;
        }

        void TrimMesh(Mesh m, System.Func<Vector3, bool> keep)
        {
            var vs = new List<Vector3>(); m.GetVertices(vs);
            var ts = new List<int>(); m.GetTriangles(ts, 0);
            var on = new bool[vs.Count];
            var C = _world.Center;
            for (int i = 0; i < vs.Count; i++)
            {
                var p = vs[i] + _seat;
                on[i] = keep(p - (p - C).normalized * 2.5f);
            }
            var kept = new List<int>(ts.Count);
            for (int i = 0; i < ts.Count; i += 3)
                if (on[ts[i]] && on[ts[i + 1]] && on[ts[i + 2]]) { kept.Add(ts[i]); kept.Add(ts[i + 1]); kept.Add(ts[i + 2]); }
            m.SetTriangles(kept, 0);
        }
    }

    /// <summary>
    /// The Grumble's eyes made smooth and painted (pass 102): the glb's eyeball, iris and pupil were 16-sided spheres and
    /// its lids 12-sided shells with a hard rim, "blocky brown boxes" (eval20). Each part keeps its node (the gaze and
    /// the lids still turn them), with its mesh swapped for a smooth one of the same size and pose:
    /// <list type="bullet">
    /// <item>the white: shaded a little cooler round the back, so it reads as a ball;</item>
    /// <item>the iris: a dark ring at its edge, bright glowing teal, a paler ring round the pupil;</item>
    /// <item>the pupil, with its glint;</item>
    /// <item>the lids: soft skin shells in the face's own tones, darker toward a dark lash line along the rounded rim.</item>
    /// </list>
    /// </summary>
    static class SmoothEyes
    {
        static Mesh _sclera, _iris, _pupil, _lidUp, _lidLo;
        static Material _mat;

        public static void Apply(Transform eye)
        {
            if (_mat == null)
            {
                _mat = Mats.VertexToon();
                _mat.name = "Grumble Eye (painted)";
                _mat.SetFloat("_OutlineWidth", 0f);
                _mat.SetFloat("_RimStrength", 0.15f);
                GrumbleFace.Fogged(_mat);
            }
            // (the iris first: its pole is the eye's look, which the white and the pupil share)
            Swap(eye, "Iris", ref _iris, Iris);
            Swap(eye, "Pupil", ref _pupil, Pupil);
            Swap(eye, "Sclera", ref _sclera, Sclera);
            Swap(eye, "Lid_Upper", ref _lidUp, pole => Lid(pole, true));
            Swap(eye, "Lid_Lower", ref _lidLo, pole => Lid(pole, false));
        }

        /// <summary>Swap a part's mesh for the smooth one, built once from the first eye's part (its pole: the mean of
        /// its vertices, so the import's axes and the lids' open pose carry over).</summary>
        static void Swap(Transform eye, string part, ref Mesh cache, System.Func<Vector3, Mesh> make)
        {
            var t = PipVisual.FindDeep(eye, part);
            if (!t || !t.TryGetComponent<MeshFilter>(out var mf) || !mf.sharedMesh) return;
            if (cache == null)
            {
                var vs = new List<Vector3>();
                mf.sharedMesh.GetVertices(vs);
                var sum = Vector3.zero;
                foreach (var v in vs) sum += v;
                var pole = sum.sqrMagnitude > 1e-8f ? sum.normalized : Vector3.forward;
                cache = make(pole);
            }
            mf.sharedMesh = cache;
            // (one slot: the glb's pupil had a second for its glint, which drew the whole new pupil over again in white)
            if (t.TryGetComponent<MeshRenderer>(out var mr)) mr.sharedMaterials = new[] { _mat };
        }

        static void Frame(Vector3 pole, out Vector3 a, out Vector3 b)
        {
            a = Vector3.Cross(pole, Mathf.Abs(pole.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            b = Vector3.Cross(pole, a);
        }

        /// <summary>A surface of revolution round <paramref name="pole"/> through the profile points (radius from the
        /// axis, height along it), with their normals in the same plane and colours.</summary>
        static Mesh Revolve(string name, Vector3 pole, List<Vector2> prof, List<Vector2> nrm, List<Color> col, int seg = 56)
        {
            Frame(pole, out var a, out var b);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            for (int s = 0; s <= seg; s++)
            {
                float ang = s * Mathf.PI * 2f / seg;
                var rad = a * Mathf.Cos(ang) + b * Mathf.Sin(ang);
                for (int k = 0; k < prof.Count; k++)
                {
                    v.Add(rad * prof[k].x + pole * prof[k].y);
                    n.Add((rad * nrm[k].x + pole * nrm[k].y).normalized);
                    c.Add(col[k]);
                }
            }
            int P = prof.Count;
            for (int s = 0; s < seg; s++)
                for (int k = 0; k < P - 1; k++)
                {
                    int i0 = s * P + k, i1 = i0 + 1, j0 = i0 + P, j1 = j0 + 1;
                    // face along the profile's normal
                    var fn = Vector3.Cross(v[j0] - v[i0], v[i1] - v[i0]);
                    if (Vector3.Dot(fn, n[i0] + n[i1]) >= 0f) { t.Add(i0); t.Add(j0); t.Add(i1); t.Add(i1); t.Add(j0); t.Add(j1); }
                    else { t.Add(i0); t.Add(i1); t.Add(j0); t.Add(i1); t.Add(j1); t.Add(j0); }
                }
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        static Color A(Color c, float a) { c.a = a; return c; }

        static Mesh Sclera(Vector3 pole)
        {
            // (its pole is the eye's "forward": the white is a full ball, so take the iris's look instead)
            var fwd = IrisPole ?? pole;
            var prof = new List<Vector2>(); var nrm = new List<Vector2>(); var col = new List<Color>();
            const int R = 28;
            for (int k = 0; k <= R; k++)
            {
                float th = k * Mathf.PI / R;
                var d = new Vector2(Mathf.Sin(th), Mathf.Cos(th));
                prof.Add(d * 1.5f); nrm.Add(d);
                float back = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 1.6f, th));
                col.Add(A(Color.Lerp(new Color(0.99f, 0.97f, 0.93f), new Color(0.78f, 0.77f, 0.86f), back), Mathf.Lerp(0.08f, 0f, back)));
            }
            return Revolve("GrumbleSclera", fwd, prof, nrm, col);
        }

        static Vector3? IrisPole;

        static Mesh Iris(Vector3 pole)
        {
            IrisPole = pole;
            var prof = new List<Vector2>(); var nrm = new List<Vector2>(); var col = new List<Color>();
            float max = Mathf.Asin(0.78f / 1.535f);
            const int R = 14;
            for (int k = 0; k <= R; k++)
            {
                float u = k / (float)R, th = u * max;
                var d = new Vector2(Mathf.Sin(th), Mathf.Cos(th));
                prof.Add(d * 1.538f); nrm.Add(d);
                // a pale ring round the pupil, the bright glowing teal, then a dark ring at the edge
                Color c; float g;
                // (the first, at 0.65 glow, washed out to white: builds/gs_t1/g05_close.png)
                if (u < 0.45f) { c = new Color(0.42f, 0.95f, 0.9f); g = 0.3f; }
                else if (u < 0.75f) { float q = Mathf.InverseLerp(0.45f, 0.75f, u); c = Color.Lerp(new Color(0.42f, 0.95f, 0.9f), new Color(0.05f, 0.72f, 0.82f), q); g = Mathf.Lerp(0.3f, 0.22f, q); }
                else { float q = Mathf.InverseLerp(0.75f, 1f, u); c = Color.Lerp(new Color(0.05f, 0.72f, 0.82f), new Color(0.02f, 0.22f, 0.32f), q); g = Mathf.Lerp(0.22f, 0.04f, q); }
                col.Add(A(c, g));
            }
            return Revolve("GrumbleIris", pole, prof, nrm, col);
        }

        static Mesh Pupil(Vector3 pole)
        {
            pole = IrisPole ?? pole;
            var prof = new List<Vector2>(); var nrm = new List<Vector2>(); var col = new List<Color>();
            float max = Mathf.Asin(0.36f / 1.56f);
            const int R = 6;
            for (int k = 0; k <= R; k++)
            {
                float th = k / (float)R * max;
                var d = new Vector2(Mathf.Sin(th), Mathf.Cos(th));
                prof.Add(d * 1.546f); nrm.Add(d);
                col.Add(A(new Color(0.05f, 0.04f, 0.09f), 0f));
            }
            var m = Revolve("GrumblePupil", pole, prof, nrm, col, 40);
            // the glint: a small white cap up and to one side of the pupil, glowing
            Frame(pole, out var a, out var b);
            var up = Vector3.ProjectOnPlane(Vector3.up, pole);
            if (up.sqrMagnitude < 1e-4f) up = a;
            var gdir = (pole + up.normalized * 0.16f + Vector3.Cross(pole, up).normalized * 0.12f).normalized;
            var gp = new List<Vector2>(); var gn = new List<Vector2>(); var gc = new List<Color>();
            for (int k = 0; k <= 3; k++)
            {
                float th = k / 3f * 0.075f;
                var d = new Vector2(Mathf.Sin(th), Mathf.Cos(th));
                gp.Add(d * 1.552f); gn.Add(d);
                gc.Add(A(Color.white, 1f));
            }
            var g = Revolve("Glint", gdir, gp, gn, gc, 16);
            var combine = new[] { new CombineInstance { mesh = m, transform = Matrix4x4.identity }, new CombineInstance { mesh = g, transform = Matrix4x4.identity } };
            var all = new Mesh { name = "GrumblePupil" };
            all.CombineMeshes(combine, true, false);
            all.RecalculateBounds();
            return all;
        }

        /// <summary>A lid: a smooth shell over half the eye (outer 1.72, inner 1.57) with a rounded rim; painted in the
        /// face's skin, darker toward the rim, with a dark lash line along it.</summary>
        static Mesh Lid(Vector3 pole, bool upper)
        {
            var prof = new List<Vector2>(); var nrm = new List<Vector2>(); var col = new List<Color>();
            // (darker at the back, in the socket; the lid's front, what shows, in the face's skin: the first lids were
            // dark down to the rim and read as heavy eye shadow, builds/gs_t1/g05_close.png)
            var top = upper ? new Color(0.62f, 0.44f, 0.52f) : new Color(0.70f, 0.52f, 0.58f);
            var low = upper ? new Color(0.90f, 0.72f, 0.74f) : new Color(0.92f, 0.76f, 0.76f);
            var lash = upper ? new Color(0.22f, 0.1f, 0.18f) : new Color(0.5f, 0.3f, 0.36f);
            const int R = 18;
            for (int k = 0; k <= R; k++)
            {
                float u = k / (float)R, th = u * Mathf.PI * 0.5f;
                var d = new Vector2(Mathf.Sin(th), Mathf.Cos(th));
                prof.Add(d * 1.72f); nrm.Add(d);
                var c = Color.Lerp(top, low, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.7f, u)));
                col.Add(A(Color.Lerp(c, lash, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.93f, 1f, u)) * 0.5f), 0f));
            }
            // the rim: a rounded lip from the outer shell round to the inner, a touch proud, dark (the lash line)
            const int L = 8;
            for (int k = 1; k <= L; k++)
            {
                float a = -k * Mathf.PI / L;
                var o = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                prof.Add(new Vector2(1.645f, 0f) + o * 0.09f); nrm.Add(o);
                col.Add(A(lash, 0f));
            }
            for (int k = R; k >= 0; k--)
            {
                float th = k / (float)R * Mathf.PI * 0.5f;
                var d = new Vector2(Mathf.Sin(th), Mathf.Cos(th));
                prof.Add(d * 1.57f); nrm.Add(-d);
                col.Add(A(lash, 0f));
            }
            return Revolve(upper ? "GrumbleLidUpper" : "GrumbleLidLower", pole, prof, nrm, col);
        }
    }
}
