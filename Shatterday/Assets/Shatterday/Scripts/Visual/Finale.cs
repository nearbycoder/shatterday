using System.Collections.Generic;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Visual
{
    /// <summary>
    /// The win, staged: what's left of the Big Grumble bursts into tumbling chunks and festival confetti, and one
    /// tiny, happy pebble with a face floats where it used to be. Pure set dressing: spawned once, animates itself.
    /// </summary>
    public class Finale : MonoBehaviour
    {
        class Bit { public Transform t; public Vector3 v, spin; public float life, born, size; public bool confetti; }
        readonly List<Bit> _bits = new List<Bit>();
        Transform _pebble;
        Vector3 _centre;
        float _t0;

        public static Finale Burst(Transform parent, Vector3 centre, float radius)
        {
            var go = new GameObject("Finale");
            go.transform.SetParent(parent, false);
            var f = go.AddComponent<Finale>();
            f._centre = centre;
            f._t0 = Time.unscaledTime;
            f.Build(radius);
            return f;
        }

        void Build(float radius)
        {
            var rng = new System.Random(90);
            float R() => (float)rng.NextDouble();
            Vector3 Sphere() { var d = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1); return d.sqrMagnitude < 1e-4f ? Vector3.up : d.normalized; }

            // chunks of the Grumble in its rock and ore colours
            var colours = new List<Color>();
            for (byte m = VoxelMaterials.FirstRock; m <= VoxelMaterials.LastRock; m++) colours.Add(VoxelMaterials.DisplayColor(m));
            for (byte m = VoxelMaterials.FirstOre; m <= VoxelMaterials.Voidberry; m++) colours.Add(VoxelMaterials.DisplayColor(m));
            var chunkMats = new Material[colours.Count];
            for (int i = 0; i < colours.Count; i++)
                chunkMats[i] = Mats.Toon(colours[i], i >= 5 ? colours[i] * 0.45f : (Color?)null);
            var mesh = ChunkMesh();
            for (int i = 0; i < 80; i++)
            {
                var d = Sphere();
                var go = new GameObject("Chunk");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = chunkMats[i % chunkMats.Length];
                mr.shadowCastingMode = ShadowCastingMode.Off;
                float size = Mathf.Lerp(2.5f, 8f, R() * R());
                go.transform.position = _centre + d * radius * Mathf.Lerp(0.1f, 0.45f, R());
                go.transform.rotation = Random.rotationUniform;
                go.transform.localScale = Vector3.one * size;
                _bits.Add(new Bit { t = go.transform, v = d * Mathf.Lerp(18f, 55f, R()), spin = Sphere() * Mathf.Lerp(40f, 220f, R()), life = Mathf.Lerp(5f, 8f, R()), born = 0f, size = size });
            }

            // festival confetti: pastel paper flecks, a beat after the burst
            Color[] pastel = { new Color(1f, 0.6f, 0.72f), new Color(1f, 0.86f, 0.45f), new Color(0.5f, 0.92f, 0.82f), new Color(0.72f, 0.62f, 1f), new Color(0.6f, 0.9f, 0.5f), new Color(1f, 0.7f, 0.45f) };
            var paperMats = new Material[pastel.Length];
            for (int i = 0; i < pastel.Length; i++) { paperMats[i] = Mats.Toon(pastel[i], pastel[i] * 0.7f); paperMats[i].SetFloat("_Cull", 0f); }
            var quad = PaperMesh();
            for (int i = 0; i < 260; i++)
            {
                var d = Sphere();
                var go = new GameObject("Confetti");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = quad;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = paperMats[i % paperMats.Length];
                mr.shadowCastingMode = ShadowCastingMode.Off;
                float size = Mathf.Lerp(1.2f, 2.6f, R());
                go.transform.position = _centre + d * 4f;
                go.transform.rotation = Random.rotationUniform;
                go.transform.localScale = Vector3.zero;
                _bits.Add(new Bit { t = go.transform, v = d * Mathf.Lerp(14f, 46f, R()), spin = Sphere() * Mathf.Lerp(120f, 420f, R()), life = Mathf.Lerp(6f, 9f, R()), born = 0.35f + R() * 0.5f, size = size, confetti = true });
            }

            _pebble = HappyPebble(transform);
            _pebble.position = _centre;
            _pebble.localScale = Vector3.zero;
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Finale.Update");
            float t = Time.unscaledTime - _t0;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            foreach (var b in _bits)
            {
                if (!b.t) continue;
                float age = t - b.born;
                if (age < 0f) continue;
                if (age > b.life) { if (b.t.gameObject.activeSelf) b.t.gameObject.SetActive(false); continue; }
                float drag = b.confetti ? 1.6f : 0.35f;
                b.v *= Mathf.Exp(-drag * dt);
                if (b.confetti) b.v += new Vector3(Mathf.Sin(t * 3f + b.size * 7f), -0.6f, Mathf.Cos(t * 2.3f + b.size * 5f)) * 2.2f * dt;   // flutter
                b.t.position += b.v * dt;
                b.t.Rotate(b.spin * dt, Space.Self);
                float grow = b.confetti ? Mathf.Clamp01(age / 0.2f) : 1f;
                float fade = Mathf.Clamp01((b.life - age) / 1.2f);
                b.t.localScale = Vector3.one * b.size * grow * Mathf.Lerp(0.2f, 1f, fade);
            }
            // the little pebble pops in once the dust settles, and bobs
            if (_pebble)
            {
                float k = Mathf.Clamp01((t - 2.2f) / 0.5f);
                float pop = k < 1f ? Mathf.Sin(k * Mathf.PI * 0.5f) * (1f + 0.25f * Mathf.Sin(k * Mathf.PI)) : 1f;
                _pebble.localScale = Vector3.one * 10f * pop;
                _pebble.position = _centre + Vector3.up * Mathf.Sin(t * 1.6f) * 1.2f;
                _pebble.rotation = Quaternion.Euler(Mathf.Sin(t * 1.1f) * 8f, 180f + Mathf.Sin(t * 0.7f) * 18f, Mathf.Sin(t * 1.3f) * 6f);
            }
        }

        /// <summary>A small rounded rock with two shiny eyes and a smile, facing +Z (toward the menu camera).</summary>
        static Transform HappyPebble(Transform parent)
        {
            var root = new GameObject("HappyPebble").transform;
            root.SetParent(parent, false);
            var body = Placeholders.Prim(PrimitiveType.Sphere, root, Vector3.zero, new Vector3(1f, 0.82f, 0.9f), Mats.Toon(new Color(0.78f, 0.62f, 0.66f)));
            body.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var white = Mats.Toon(Color.white, new Color(0.3f, 0.3f, 0.3f));
            var ink = Mats.Toon(new Color(0.08f, 0.06f, 0.1f));
            var blush = Mats.Toon(new Color(1f, 0.55f, 0.65f), new Color(0.4f, 0.15f, 0.2f));
            foreach (float s in new[] { -1f, 1f })
            {
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.2f * s, 0.1f, -0.4f), new Vector3(0.2f, 0.24f, 0.1f), white);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.2f * s, 0.08f, -0.45f), new Vector3(0.11f, 0.14f, 0.06f), ink);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.17f * s, 0.12f, -0.48f), new Vector3(0.04f, 0.04f, 0.02f), white);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(0.32f * s, -0.08f, -0.36f), new Vector3(0.12f, 0.06f, 0.04f), blush);
            }
            // smile: a few beads on an arc
            for (int i = 0; i < 7; i++)
            {
                float a = Mathf.Lerp(-0.9f, 0.9f, i / 6f);
                Placeholders.Prim(PrimitiveType.Sphere, root, new Vector3(Mathf.Sin(a) * 0.12f, -0.1f - Mathf.Cos(a) * 0.06f + 0.06f, -0.43f), Vector3.one * 0.045f, ink);
            }
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
            // it faces the camera side of the old Grumble face
            return root;
        }

        static Mesh _chunk, _paper;
        static Mesh ChunkMesh()
        {
            if (_chunk) return _chunk;
            // a chunky flat-shaded shard: a squashed, jittered octahedron
            Vector3[] p = { new Vector3(0, 0.6f, 0), new Vector3(0, -0.45f, 0.05f), new Vector3(-0.5f, 0.05f, 0.1f), new Vector3(0.55f, -0.05f, 0), new Vector3(0.05f, 0, 0.45f), new Vector3(-0.1f, 0.1f, -0.5f) };
            int[] f = { 0, 4, 3, 0, 3, 5, 0, 5, 2, 0, 2, 4, 1, 3, 4, 1, 5, 3, 1, 2, 5, 1, 4, 2 };
            var v = new Vector3[f.Length]; var t = new int[f.Length];
            for (int i = 0; i < f.Length; i++) { v[i] = p[f[i]]; t[i] = i; }
            _chunk = new Mesh { name = "FinaleChunk", vertices = v, triangles = t };
            _chunk.RecalculateNormals(); _chunk.RecalculateBounds();
            return _chunk;
        }

        static Mesh PaperMesh()
        {
            if (_paper) return _paper;
            _paper = new Mesh { name = "Confetti" };
            _paper.vertices = new[] { new Vector3(-0.5f, -0.3f, 0), new Vector3(0.5f, -0.3f, 0), new Vector3(0.5f, 0.3f, 0), new Vector3(-0.5f, 0.3f, 0) };
            _paper.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            _paper.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            _paper.RecalculateBounds();
            return _paper;
        }
    }
}
