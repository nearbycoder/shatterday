using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// A tall pulsing light column with a smoke plume at its foot: marks something worth walking to (the fallen
    /// satellite) so it can be found from anywhere on the near side of the asteroid, not just by a HUD arrow.
    /// </summary>
    public class Beacon : MonoBehaviour
    {
        static readonly int TintId = Shader.PropertyToID("_Tint");
        static Mesh _beam;
        Material _mat;
        Color _color;
        Vector3 _up;
        float _puff, _t, _height;

        public static Beacon Make(Vector3 pos, Vector3 up, Color color, float height = 30f)
        {
            var go = new GameObject("Beacon");
            go.transform.SetPositionAndRotation(pos, Quaternion.FromToRotation(Vector3.up, up));
            var b = go.AddComponent<Beacon>();
            b._up = up; b._color = color; b._height = height;
            b._mat = SunBillboard.Additive(null);
            b._mat.renderQueue = 3010;
            for (int i = 0; i < 3; i++)
            {
                var q = new GameObject("Beam" + i);
                q.transform.SetParent(go.transform, false);
                q.transform.localPosition = Vector3.up * height * 0.5f;
                q.transform.localRotation = Quaternion.Euler(0f, i * 60f, 0f);
                q.transform.localScale = new Vector3(3.2f, height, 1f);
                q.AddComponent<MeshFilter>().sharedMesh = BeamMesh();
                var r = q.AddComponent<MeshRenderer>();
                r.sharedMaterial = b._mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            Debug.Log($"[SHATTERDAY] beacon at {pos} shader={b._mat.shader.name}");
            return b;
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Beacon.Update");
            float dt = Time.deltaTime;
            _t += dt;
            // grows out of the crater over half a second, then breathes
            float grow = Mathf.SmoothStep(0f, 1f, _t / 0.6f);
            float pulse = 0.75f + 0.25f * Mathf.Sin(_t * 3.2f);
            _mat.SetColor(TintId, _color * (pulse * grow * 1.4f));
            transform.localScale = new Vector3(1f, grow, 1f);
            // a lazy column of smoke at the foot
            _puff -= dt;
            if (_puff <= 0f)
            {
                _puff = 0.16f;
                var p = transform.position + _up * Random.Range(0.4f, 5f) + Random.insideUnitSphere * 0.6f;
                FX.Puff(p, new Color(0.62f, 0.58f, 0.62f, 0.55f), 1, 0.2f, 0.35f, Random.Range(1.2f, 2.2f), 1.8f);
            }
        }

        void OnDestroy() { if (_mat) Destroy(_mat); }

        /// <summary>A unit strip (x and y in -0.5..0.5) whose vertex alpha is a soft glow with a hot core, fading upward.</summary>
        static Mesh BeamMesh()
        {
            if (_beam) return _beam;
            var us = new[] { -1f, -0.6f, -0.32f, -0.14f, 0f, 0.14f, 0.32f, 0.6f, 1f };
            const int rows = 14;
            var verts = new System.Collections.Generic.List<Vector3>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            for (int y = 0; y <= rows; y++)
            {
                float v = y / (float)rows;
                v = v * v;   // more rows near the foot, where it is brightest
                foreach (var u in us)
                {
                    float across = Mathf.Exp(-u * u * 9f) * 0.7f + Mathf.Exp(-u * u * 60f) * 0.6f;   // soft glow + hot core
                    float along = Mathf.Pow(1f - v, 1.6f) * Mathf.SmoothStep(0f, 0.05f, v);           // fades upward
                    if (Mathf.Abs(u) >= 1f) across = 0f;
                    float k = Mathf.Clamp01(across * along);
                    verts.Add(new Vector3(u * 0.5f, v - 0.5f, 0f));
                    cols.Add(new Color(1f, 1f, 1f, Mathf.Pow(k, 2.2f)));
                }
            }
            int w = us.Length;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < w - 1; x++)
                {
                    int a = y * w + x, b2 = a + 1, c = a + w, d = c + 1;
                    tris.Add(a); tris.Add(c); tris.Add(d);
                    tris.Add(a); tris.Add(d); tris.Add(b2);
                }
            _beam = new Mesh { name = "Beam" };
            _beam.SetVertices(verts); _beam.SetColors(cols); _beam.SetTriangles(tris, 0);
            _beam.SetUVs(0, new Vector2[verts.Count]);
            _beam.RecalculateBounds();
            return _beam;
        }
    }
}
