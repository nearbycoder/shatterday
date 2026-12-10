using System;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// The Big Grumble's face, stuck onto the asteroid around Nose Ridge: two huge rock eyes that
    /// follow Pip (or the camera), brows that slide from smug to worried as the dig % climbs, and
    /// four mouths swapped by mood. Pieces are re-seated on the surface each morning, so craters
    /// slowly pull the face apart.
    /// </summary>
    public class GrumbleFace : MonoBehaviour
    {
        /// <summary>The way the face looks (from the asteroid centre). Matches the Nose Ridge landing site.</summary>
        public static readonly Vector3 FaceDir = new Vector3(0f, 0.25f, 1f).normalized;
        const float Scale = 4.4f;   // was 3.4: from the hub and the title the features were "tiny" on the blob (eval13)
        /// <summary>Pieces sink into the rock when Pip gets this close (plus their own size), so they never smother the camera.</summary>
        const float ShyDistance = 16f;

        public VoxelWorld world;
        public GameSession session;
        /// <summary>World point the eyes should look at; null = the main camera.</summary>
        public Func<Vector3?> lookTarget;

        class Piece
        {
            public Transform t;
            public float ax, ay, sink, size;
            /// <summary>Half the piece's width in metres (the mouth, the brows): it's seated on the highest rock under it.</summary>
            public float halfWidth;
            public bool placed, radial;
            public Vector3 basePos, dir;
            public float hide;
        }

        Piece _eyeL, _eyeR, _browL, _browR, _mouth;
        Piece[] _all = new Piece[0];
        /// <summary>
        /// The crystal crown from the Grumble's portrait: big glowing gems jutting out of the brow, high above the
        /// face. It doubles as a landmark you can see from the Nose Ridge pad. (model, yaw, pitch from the face
        /// centre, height in metres, lean in degrees)
        /// </summary>
        static readonly (byte ore, float ax, float ay, float h, float lean)[] Crown =
        {
            (VoxelMaterials.Sugarglass, -13f, 37f, 15f, -24f), (VoxelMaterials.Frostcandy, -3f, 41f, 20f, -8f),
            (VoxelMaterials.Starjam, 8f, 40f, 17f, 12f), (VoxelMaterials.Voidberry, 19f, 36f, 13f, 28f),
            (VoxelMaterials.Glowmoss, -23f, 34f, 10f, -36f), (VoxelMaterials.Frostcandy, 27f, 33f, 9f, 40f),
        };
        Transform[] _gaze = new Transform[4];          // iris + pupil for each eye
        Transform[] _lidUp = new Transform[2], _lidLo = new Transform[2];
        GameObject[] _mouths = new GameObject[4];
        float _worry, _blinkAt, _blinkT = -1f;
        float _flinch, _flinchCooldown;

        /// <summary>
        /// A blast landed: the Grumble scrunches its eyes, throws its brows up and gasps for a moment.
        /// Bigger and closer blasts flinch harder; near the face counts double.
        /// </summary>
        public void Flinch(Vector3 at, float radius)
        {
            if (!world) return;
            float near = 1f;
            var fromCenter = at - world.Center;
            if (fromCenter.sqrMagnitude > 1f)
                near = Mathf.Lerp(0.6f, 1.6f, Mathf.InverseLerp(-0.2f, 0.9f, Vector3.Dot(fromCenter.normalized, FaceDir)));
            float amount = Mathf.Clamp01(radius / 6f) * near;
            if (amount < 0.15f) return;
            _flinch = Mathf.Clamp01(Mathf.Max(_flinch, amount));
            // a real thump gets a grumbly rumble, but not every single cannon shot
            if (amount > 0.45f && Time.time > _flinchCooldown)
            {
                _flinchCooldown = Time.time + 6f;
                Shatterday.Audio.Sfx.Play("grumble_rumble", Mathf.Lerp(0.35f, 0.8f, amount), UnityEngine.Random.Range(0.9f, 1.1f));
            }
        }
        int _mood = -1;
        Quaternion[] _gazeRot = { Quaternion.identity, Quaternion.identity };

        public float Worry => _worry;
        /// <summary>The ending has the pieces riding the shards (<see cref="Shatter"/>): don't sink or move them here.</summary>
        public bool Shattering { get; set; }

        public static GrumbleFace Create(Transform parent, VoxelWorld world, GameSession session)
        {
            var go = new GameObject("GrumbleFace");
            go.transform.SetParent(parent, false);
            var f = go.AddComponent<GrumbleFace>();
            f.world = world; f.session = session;
            f.Build();
            return f;
        }

        void Build()
        {
            // spread wide around Nose Ridge so the landing pad has room
            _eyeL = MakePiece("GrumbleEye", -15f, 18f, 1.5f, 10f);
            _eyeR = MakePiece("GrumbleEye", 15f, 18f, 1.5f, 10f);
            // heavy brows low over the eyes: at rest the Grumble glowers instead of looking surprised
            _browL = MakePiece("GrumbleBrow", -15.5f, 26f, -0.2f, 14f);
            _browR = MakePiece("GrumbleBrow", 15.5f, 26f, -0.2f, 14f);
            if (_browL?.t) _browL.t.localScale *= 1.35f;
            if (_browR?.t) _browR.t.localScale *= 1.35f;
            // a brow is 4 model units long (pass 79: seated across its width, see Reproject)
            if (_browL != null) _browL.halfWidth = 2f * Scale * 1.35f * 0.9f;
            if (_browR != null) _browR.halfWidth = 2f * Scale * 1.35f * 0.9f;
            // the brow model shares the lids' mauve, so on a pink-and-sage face the glower got lost: ink them darker
            var browMat = Mats.Toon(new Color(0.24f, 0.13f, 0.2f));
            foreach (var b in new[] { _browL, _browR })
                if (b?.t) foreach (var r in b.t.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = browMat;
            _mouth = MakePiece("GrumbleMouth", 0f, -19f, 0.3f, 12f);
            // the mouth in the same dark ink as the brows, and bigger: a thin mauve curve on a pink face read as
            // "a faint line" (eval14). Only the lips change; the teeth and the mouth's inside keep their colours.
            if (_mouth?.t)
            {
                _mouth.t.localScale *= 1.4f;
                _mouth.halfWidth = 1.75f * Scale * 1.4f * 0.9f;   // the smug smirk spans x -1.7..1.85: ~22 m across
                foreach (var r in _mouth.t.GetComponentsInChildren<Renderer>(true))
                {
                    var ms = r.sharedMaterials;
                    // Mats.Spawn has already swapped the imported materials for unnamed toon ones, so go by slot:
                    // every mouth mesh lists the lips (Grumble_Rock) first, then the inside and the teeth.
                    if (ms.Length > 0) ms[0] = browMat;
                    r.sharedMaterials = ms;
                }
            }
            var all = new System.Collections.Generic.List<Piece> { _eyeL, _eyeR, _browL, _browR, _mouth };
            foreach (var c in Crown)
            {
                var gem = MakeGem(c.ore, c.ax, c.ay, c.h, c.lean);
                if (gem != null) all.Add(gem);
            }
            _all = all.ToArray();
            for (int e = 0; e < 2; e++)
            {
                var eye = e == 0 ? _eyeL : _eyeR;
                if (eye?.t == null) continue;
                _gaze[e * 2] = PipVisual.FindDeep(eye.t, "Iris");
                _gaze[e * 2 + 1] = PipVisual.FindDeep(eye.t, "Pupil");
                _lidUp[e] = PipVisual.FindDeep(eye.t, "Lid_Upper");
                _lidLo[e] = PipVisual.FindDeep(eye.t, "Lid_Lower");
            }
            if (_mouth?.t != null)
            {
                string[] names = { "Mouth_Smug", "Mouth_Frown", "Mouth_Worried", "Mouth_Panic" };
                for (int i = 0; i < 4; i++) _mouths[i] = PipVisual.FindDeep(_mouth.t, names[i])?.gameObject;
            }
            foreach (var c in GetComponentsInChildren<Collider>(true)) Destroy(c);
            _blinkAt = Time.time + 3f;
        }

        Piece MakePiece(string model, float ax, float ay, float sink, float size)
        {
            var go = Mats.Spawn(model, transform);
            if (go == null) return null;
            var holder = new GameObject(model + "_Holder").transform;
            holder.SetParent(transform, false);
            go.transform.SetParent(holder, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * Scale;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return new Piece { t = go.transform, ax = ax, ay = ay, sink = sink, size = size };
        }

        /// <summary>
        /// A crown gem: a tall faceted crystal (hex prism with a pointed tip) in an ore's colour, glowing softly,
        /// with two smaller shards at its foot. Planted base-first and leaning up the brow so that from the front it
        /// rises above the face like the crown in the Grumble's portrait.
        /// </summary>
        Piece MakeGem(byte ore, float ax, float ay, float h, float lean)
        {
            var holder = new GameObject("Crown_" + ore).transform;
            holder.SetParent(transform, false);
            var root = new GameObject("Gem").transform;
            root.SetParent(holder, false);
            Color c = VoxelMaterials.Get(ore).color; c.a = 1f;
            var mat = Mats.Toon(c, c * 0.55f);
            void Shard(Vector3 pos, Vector3 euler, float height)
            {
                var g = new GameObject("Shard");
                g.transform.SetParent(root, false);
                g.transform.localPosition = pos;
                g.transform.localRotation = Quaternion.Euler(euler);
                g.transform.localScale = new Vector3(height * 0.36f, height, height * 0.36f);
                g.AddComponent<MeshFilter>().sharedMesh = CrystalMesh;
                var r = g.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            Shard(Vector3.zero, Vector3.zero, h);
            Shard(new Vector3(h * 0.16f, 0f, h * 0.05f), new Vector3(8f, 30f, -26f), h * 0.5f);
            Shard(new Vector3(-h * 0.14f, 0f, -h * 0.06f), new Vector3(-6f, 75f, 30f), h * 0.38f);
            // mesh +Y → the holder's +Z (out of the rock), then lean sideways
            root.localRotation = Quaternion.Euler(90f, 0f, lean);
            return new Piece { t = root, ax = ax, ay = ay, sink = h * 0.2f, size = h, radial = true };
        }

        static Mesh _crystal;
        /// <summary>Unit crystal: hexagonal prism (radius 0.5, height 0.72) capped by a six-sided point, flat-shaded.</summary>
        internal static Mesh CrystalMesh
        {
            get
            {
                if (_crystal) return _crystal;
                var v = new System.Collections.Generic.List<Vector3>();
                var t = new System.Collections.Generic.List<int>();
                Vector3 Ring(int i, float y, float r) { float a = i * Mathf.PI / 3f; return new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r); }
                void Quad(Vector3 a, Vector3 b, Vector3 c2, Vector3 d) { int k = v.Count; v.Add(a); v.Add(b); v.Add(c2); v.Add(d); t.Add(k); t.Add(k + 2); t.Add(k + 1); t.Add(k); t.Add(k + 3); t.Add(k + 2); }
                void Tri(Vector3 a, Vector3 b, Vector3 c2) { int k = v.Count; v.Add(a); v.Add(b); v.Add(c2); t.Add(k); t.Add(k + 2); t.Add(k + 1); }
                var tip = new Vector3(0.04f, 1f, -0.03f);
                for (int i = 0; i < 6; i++)
                {
                    var b0 = Ring(i, 0f, 0.5f); var b1 = Ring(i + 1, 0f, 0.5f);
                    var m0 = Ring(i, 0.72f, 0.46f); var m1 = Ring(i + 1, 0.72f, 0.46f);
                    Quad(b0, b1, m1, m0);
                    Tri(m0, m1, tip);
                }
                var m = new Mesh { name = "CrownCrystal" };
                m.SetVertices(v); m.SetTriangles(t, 0);
                m.RecalculateNormals(); m.RecalculateBounds();
                return _crystal = m;
            }
        }

        /// <summary>Re-seat every piece on the current surface. Call after generation/load and each morning.</summary>
        public void Reproject()
        {
            if (world == null || !world.IsReady) return;
            var basis = Quaternion.LookRotation(FaceDir, Vector3.up);
            foreach (var p in _all)
            {
                if (p?.t == null) continue;
                var dir = basis * (Quaternion.Euler(-p.ay, p.ax, 0) * Vector3.forward);
                var hit = world.SurfacePoint(dir);
                var holder = p.t.parent;
                p.placed = (hit - world.Center).sqrMagnitude > 4f;
                holder.gameObject.SetActive(p.placed);
                if (!p.placed) continue;
                // blend the piece's facing between the face direction and its own radial so it reads as one face
                var fwd = p.radial ? dir : Vector3.Slerp(FaceDir, dir, 0.5f).normalized;
                p.basePos = hit + dir * (Rise(p, basis, hit, dir) - p.sink);
                p.dir = dir;
                holder.SetPositionAndRotation(p.basePos - dir * (p.hide * p.size * 1.1f), Quaternion.LookRotation(fwd, basis * Vector3.up));
            }
            _mood = -1;
        }

        /// <summary>
        /// How far a wide piece (the mouth, the brows) has to come out so no bump beside its middle swallows part of it:
        /// the surface is sampled at half and full width each side and the piece sits on the highest point (pass 79).
        /// Seated on the centre alone, a bump buried the middle of the 22 m smile, so it read as a dash and a hook on
        /// the hub view and, once the face rode its boulder in the ending, as a broken stroke.
        /// </summary>
        float Rise(Piece p, Quaternion basis, Vector3 hit, Vector3 dir)
        {
            if (p.halfWidth <= 0f) return 0f;
            float r = Mathf.Max(5f, (hit - world.Center).magnitude * Mathf.Cos(p.ay * Mathf.Deg2Rad));
            float da = p.halfWidth / r * Mathf.Rad2Deg;
            float rise = 0f;
            for (int s = -2; s <= 2; s++)
            {
                if (s == 0) continue;
                var d2 = basis * (Quaternion.Euler(-p.ay, p.ax + da * s * 0.5f, 0) * Vector3.forward);
                var h2 = world.SurfacePoint(d2);
                if ((h2 - world.Center).sqrMagnitude <= 4f) continue;
                rise = Mathf.Max(rise, Vector3.Dot(h2 - hit, dir));
            }
            // never float off the rock: past a few metres the piece would hang in front of a dip
            return Mathf.Min(rise, 4f);
        }

        static float Sq(float x) => x * x;

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("GrumbleFace.LateUpdate");
            if (session?.S == null) return;
            // every crack shows on the face: the Grumble gets a notch more worried with each one, so the first
            // days change its look. By dig % alone it barely moved for a week (0.2% gone after five days, and
            // "the Grumble in d1_hub and d5_hub looks the same", eval13).
            int cracks = GrumbleCracks.StageFor(session.Destroyed01);
            float target = Mathf.Clamp01(Mathf.Max(session.Destroyed01 / GameSession.WinFraction, cracks / (float)GrumbleCracks.Thresholds.Length * 0.92f));
            _worry = Mathf.MoveTowards(_worry, target, Time.deltaTime * 0.2f);
            float w = _worry;

            _flinch = Mathf.MoveTowards(_flinch, 0f, Time.deltaTime * 1.1f);
            float fl = Mathf.SmoothStep(0f, 1f, _flinch);

            int mood = w < 0.15f ? 0 : w < 0.4f ? 1 : w < 0.7f ? 2 : 3;
            if (fl > 0.3f) mood = Mathf.Clamp(mood + 1, 2, 3);
            if (mood != _mood)
            {
                _mood = mood;
                for (int i = 0; i < 4; i++) if (_mouths[i]) _mouths[i].SetActive(i == mood);
            }

            // brows: smug/angry (inner ends low) → worried (inner ends high), trembling near the end
            float tremble = w > 0.75f ? Mathf.Sin(Time.time * 23f) * 2.5f * (w - 0.75f) * 4f : 0f;
            float ang = Mathf.Lerp(-26f, 20f, w) + tremble + fl * 22f;
            if (_browL?.t) _browL.t.localRotation = Quaternion.Euler(0, 0, ang);
            if (_browR?.t) _browR.t.localRotation = Quaternion.Euler(0, 0, -ang);
            float lift = Mathf.Lerp(-0.9f, 1.4f, w) + fl * 1.2f;
            if (_browL?.t) _browL.t.localPosition = new Vector3(0, lift, 0);
            if (_browR?.t) _browR.t.localPosition = new Vector3(0, lift, 0);

            // lids: lazy smug squint early, wide-eyed later, plus blinks
            float squint = Mathf.Lerp(40f, 0f, Mathf.Clamp01(w * 1.6f));
            float blink = 0f;
            if (_blinkT >= 0f)
            {
                _blinkT += Time.deltaTime / 0.22f;
                blink = Mathf.Sin(Mathf.Clamp01(_blinkT) * Mathf.PI);
                if (_blinkT >= 1f) { _blinkT = -1f; _blinkAt = Time.time + UnityEngine.Random.Range(2.5f, 6f) * (w > 0.7f ? 0.5f : 1f); }
            }
            else if (Time.time > _blinkAt) _blinkT = 0f;
            blink = Mathf.Max(blink, fl * 0.9f); // scrunched shut
            for (int e = 0; e < 2; e++)
            {
                if (_lidUp[e]) _lidUp[e].localRotation = Quaternion.Euler(Mathf.Lerp(squint, 58f, blink), 0, 0);
                if (_lidLo[e]) _lidLo[e].localRotation = Quaternion.Euler(Mathf.Lerp(-squint * 0.35f, -62f, blink), 0, 0);
            }

            // shy: features retreat into the rock while Pip is right next to them
            Vector3? lt = lookTarget?.Invoke();
            foreach (var p in _all)
            {
                if (p?.t == null || !p.placed || Shattering) continue;
                float want = lt.HasValue && (lt.Value - p.basePos).sqrMagnitude < Sq(p.size * 0.5f + ShyDistance) ? 1f : 0f;
                if (Mathf.Approximately(want, p.hide)) continue;
                p.hide = Mathf.MoveTowards(p.hide, want, Time.deltaTime * 1.2f);
                p.t.parent.position = p.basePos - p.dir * (Mathf.SmoothStep(0, 1, p.hide) * p.size * 1.1f);
            }

            // gaze
            Vector3 look = lt ?? (Camera.main ? Camera.main.transform.position : transform.position + FaceDir * 100f);
            for (int e = 0; e < 2; e++)
            {
                var eye = e == 0 ? _eyeL : _eyeR;
                if (eye?.t == null || !eye.placed) continue;
                var local = eye.t.InverseTransformDirection(look - eye.t.position).normalized;
                var clamped = Vector3.RotateTowards(Vector3.forward, local, 34f * Mathf.Deg2Rad, 0f);
                var want = Quaternion.FromToRotation(Vector3.forward, clamped);
                _gazeRot[e] = Quaternion.Slerp(_gazeRot[e], want, 1f - Mathf.Exp(-5f * Time.deltaTime));
                if (_gaze[e * 2]) _gaze[e * 2].localRotation = _gazeRot[e];
                if (_gaze[e * 2 + 1]) _gaze[e * 2 + 1].localRotation = _gazeRot[e];
            }
        }
    }
}
