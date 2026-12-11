using System;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// The Big Grumble's face around Nose Ridge. The rock itself is carved into brow ridges, eye sockets, cheeks and
    /// a scowling mouth groove (<see cref="GrumbleSculpt"/>); two huge eyes sit in the sockets and follow Pip (or the
    /// camera) under glowering lids, and the brows and the mouth are ink strokes laid into the carved rock that morph
    /// from a grumpy scowl to worried to panic as the cracks pile up. Everything is re-seated on the surface each
    /// morning, so craters slowly pull the face apart.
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

        Piece _eyeL, _eyeR;
        Piece[] _all = new Piece[0];
        /// <summary>The ink strokes laid into the carved rock: [0] the mouth (with its teeth), [1] and [2] the brows.</summary>
        Stroke[] _strokes = new Stroke[0];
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
        Renderer[] _lidR = new Renderer[4];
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
            // the eyes sit in the carved sockets (sink is set per rock in Reproject: a stuck-on face on older saves)
            _eyeL = MakePiece("GrumbleEye", -GrumbleSculpt.EyeX, GrumbleSculpt.EyeY, 1.5f, 10f);
            _eyeR = MakePiece("GrumbleEye", GrumbleSculpt.EyeX, GrumbleSculpt.EyeY, 1.5f, 10f);
            var all = new System.Collections.Generic.List<Piece> { _eyeL, _eyeR };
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
                _lidR[e * 2] = _lidUp[e] ? _lidUp[e].GetComponent<Renderer>() : null;
                _lidR[e * 2 + 1] = _lidLo[e] ? _lidLo[e].GetComponent<Renderer>() : null;
            }
            // the brows and the mouth: ink laid into the carved ridges and groove. The models were "flat extruded
            // brow and mouth slabs", and the mouth "two disconnected strokes that don't read as grumpy" (eval18)
            var ink = new Material(Mats.Toon(new Color(0.2f, 0.1f, 0.15f))) { name = "Face Ink" };
            ink.SetFloat("_OutlineWidth", 0f);
            ink.SetFloat("_Bands", 1f);
            ink.SetFloat("_ViewBias", 1.4f);
            var tooth = new Material(Mats.Toon(new Color(0.97f, 0.92f, 0.8f))) { name = "Face Teeth" };
            tooth.SetFloat("_OutlineWidth", 0f);
            tooth.SetFloat("_ViewBias", 1.8f);
            _strokes = new[]
            {
                new Stroke(transform, "MouthStroke", new[] { ink, tooth }, 0f, GrumbleSculpt.MouthY + 2f),
                new Stroke(transform, "BrowStroke_L", new[] { ink }, -14f, 26f),
                new Stroke(transform, "BrowStroke_R", new[] { ink }, 14f, 26f),
            };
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
            // a new scene opens on the glare, eyes open: with the heavy squint a blink caught in the hub's first
            // seconds read as the Grumble asleep (bot d5_hub)
            _blinkT = -1f;
            _blinkAt = Mathf.Max(_blinkAt, Time.time + 3f);
            if (world == null || !world.IsReady) return;
            var basis = Quaternion.LookRotation(FaceDir, Vector3.up);
            // in a carved socket the ray finds the bowl's floor, about 6 m under the old surface: lift the eyeball so
            // its middle sits a little under the old surface and the brow, the cheek and the socket's rim frame it
            bool carved = session?.S != null && session.S.faceSculpted;
            float eyeSink = carved ? -(GrumbleSculpt.SocketR - GrumbleSculpt.SocketOut - 2.6f) : 1.5f;
            if (_eyeL != null) _eyeL.sink = eyeSink;
            if (_eyeR != null) _eyeR.sink = eyeSink;
            // the lids in the rock's own colour, a shade darker, so a closed eye reads as rock and not as a slab
            {
                byte m = world.MaterialAt(world.SurfacePoint(GrumbleSculpt.Dir(0f, 12f)) - GrumbleSculpt.Dir(0f, 12f) * 1.5f);
                if (!VoxelMaterials.IsRock(m)) m = VoxelMaterials.Grumblestone;
                // (the material's own colour is a cool mauve the terrain shader warms from orbit: lids in it read as
                // lilac goggles round the eyes, so they take the warm tone the hub sees)
                var lid = Mats.Toon(Color.Lerp(VoxelMaterials.DisplayColor(m), new Color(0.86f, 0.68f, 0.6f), 0.65f) * 0.9f);
                foreach (var r in _lidR) if (r) r.sharedMaterial = lid;
            }
            foreach (var st in _strokes) st?.Seat(world);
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

        // ── expression ──
        // Keyframes over worry (0 grumpy, 0.33 annoyed, 0.62 worried, 1 panic):
        // mouth bend (+ = frown), open, wobble, fangs; brow inner and outer height (degrees above the face's middle), arch;
        // upper-lid squint (degrees shut), lower-lid lift, lid tilt (+ = inner corners low: a glower).
        static readonly float[] KeyW = { 0f, 0.33f, 0.62f, 1f };
        static readonly float[,] Keys =
        {
            //  bend  open  wob  fang  bIn   bOut  arch  squint lower tilt
            {  3.4f, 0f,   0f,  1f,   22.4f, 29.6f, 1.3f, 42f,  -15f, 17f },
            {  4.4f, 0.16f, 0f, 0.6f, 21.6f, 30.4f, 1.1f, 36f,  -16f, 22f },
            {  0.9f, 0.42f, 1f, 0f,   30.5f, 26.2f, -0.4f, 6f,   0f,  -12f },
            { -0.6f, 1f,  0.45f, 0f,  32.5f, 28.5f, 0.6f, -6f,   4f,   0f },
        };
        readonly float[] _ex = new float[10];

        void Expression(float w, float fl)
        {
            int k = 0;
            while (k < KeyW.Length - 2 && w > KeyW[k + 1]) k++;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(KeyW[k], KeyW[k + 1], w));
            for (int i = 0; i < _ex.Length; i++) _ex[i] = Mathf.Lerp(Keys[k, i], Keys[k + 1, i], t);
            // a flinch: a gasp, brows thrown up, eyes scrunched
            _ex[1] = Mathf.Max(_ex[1], fl * 0.75f);
            _ex[3] *= 1f - fl;
            _ex[4] += fl * 4f; _ex[5] += fl * 2.5f;
            _ex[9] = Mathf.Lerp(_ex[9], -8f, fl);
        }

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
            Expression(w, fl);
            // trembling near the end
            float tremble = w > 0.75f ? Mathf.Sin(Time.time * 23f) * 0.5f * (w - 0.75f) * 4f : 0f;

            // shy: features retreat into the rock while Pip is right next to them
            Vector3? lt = lookTarget?.Invoke();

            // the ink strokes: rebuilt only when the expression (or the hiding) moves
            if (!Shattering && world != null && world.IsReady && _strokes.Length == 3)
            {
                for (int i = 0; i < _strokes.Length; i++)
                {
                    var st = _strokes[i];
                    float want = lt.HasValue && (lt.Value - st.Centre).sqrMagnitude < Sq(30f) ? 1f : 0f;
                    st.hide = Mathf.MoveTowards(st.hide, want, Time.deltaTime * 1.5f);
                }
                _strokes[0].Mouth(world, _ex[0], _ex[1], _ex[2], _ex[3]);
                for (int s = 0; s < 2; s++)
                    _strokes[1 + s].Brow(world, s == 0 ? -1f : 1f, _ex[4] + tremble, _ex[5] + tremble * 0.5f, _ex[6]);
            }

            // lids: the glower early (heavy upper lids tilted down to the nose), wide-eyed later, plus blinks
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
                var eye = e == 0 ? _eyeL : _eyeR;
                // shy eyes shut before they sink: a closed lid in the socket reads as rock from the surface, where the
                // open eye was "a teal disc on the horizon" (eval18 08_look_back)
                float shut = Mathf.Max(blink, eye != null ? Mathf.Clamp01(eye.hide * 3f) : 0f);
                // (eye 0 sits at -X, the picture's right from the hub, so its inner corner is toward +X)
                float tilt = _ex[9] * (e == 0 ? -1f : 1f);
                if (_lidUp[e]) _lidUp[e].localRotation = Quaternion.Euler(0, 0, tilt) * Quaternion.Euler(Mathf.Lerp(_ex[7], 58f, shut), 0, 0);
                if (_lidLo[e]) _lidLo[e].localRotation = Quaternion.Euler(0, 0, tilt * 0.4f) * Quaternion.Euler(Mathf.Lerp(_ex[8], -62f, shut), 0, 0);
            }

            foreach (var p in _all)
            {
                if (p?.t == null || !p.placed || Shattering) continue;
                // (eyes go shy from further: they sit 23 m from the Nose Ridge pad and showed over every rise)
                float shy = p.radial ? ShyDistance : ShyDistance + 8f;
                float want = lt.HasValue && (lt.Value - p.basePos).sqrMagnitude < Sq(p.size * 0.5f + shy) ? 1f : 0f;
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

        /// <summary>
        /// One ink stroke (the mouth and its teeth, or a brow) laid onto the carved rock: every vertex sits on the
        /// surface under it, a little proud, so the stroke follows the groove and the ridge and never stands up as a
        /// slab. The holder sits at the stroke's middle so the ending's <see cref="Shatter"/> can carry it on a shard.
        /// </summary>
        sealed class Stroke
        {
            readonly Transform _holder;
            readonly Mesh _mesh;
            readonly MeshRenderer _mr;
            readonly int _subs;
            readonly float _ax, _ay;
            Vector3 _out = Vector3.forward;   // out of the rock at the stroke's middle (the holder isn't rotated)
            readonly System.Collections.Generic.List<Vector3> _v = new System.Collections.Generic.List<Vector3>(256);
            readonly System.Collections.Generic.List<int> _ink = new System.Collections.Generic.List<int>(512), _teeth = new System.Collections.Generic.List<int>(256);
            readonly float[] _last = { float.NaN, 0, 0, 0, 0 };
            bool _dirty = true;
            public float hide;
            public Vector3 Centre => _holder.position;

            public Stroke(Transform parent, string name, Material[] mats, float ax, float ay)
            {
                _holder = new GameObject(name).transform;
                _holder.SetParent(parent, false);
                _ax = ax; _ay = ay;
                _mesh = new Mesh { name = name };
                _mesh.MarkDynamic();
                _holder.gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
                _mr = _holder.gameObject.AddComponent<MeshRenderer>();
                _mr.sharedMaterials = mats;
                _subs = mats.Length;
                _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            public void Seat(VoxelWorld w)
            {
                _out = GrumbleSculpt.Dir(_ax, _ay);
                _holder.SetPositionAndRotation(w.SurfacePoint(_out), Quaternion.identity);
                _holder.gameObject.SetActive(true);
                _dirty = true;
            }

            bool Changed(float a, float b, float c, float d)
            {
                float h = Mathf.Round(hide * 40f) / 40f;
                if (!_dirty && Mathf.Abs(_last[0] - a) < 0.02f && Mathf.Abs(_last[1] - b) < 0.006f && Mathf.Abs(_last[2] - c) < 0.02f
                    && Mathf.Abs(_last[3] - d) < 0.02f && Mathf.Abs(_last[4] - h) < 0.001f) return false;
                _last[0] = a; _last[1] = b; _last[2] = c; _last[3] = d; _last[4] = h;
                _dirty = false;
                return true;
            }

            Vector3 P(VoxelWorld w, float ax, float ay, float lift)
            {
                var d = GrumbleSculpt.Dir(ax, ay);
                return _holder.InverseTransformPoint(w.SurfacePoint(d) + d * lift);
            }

            /// <summary>Adds triangle a-b-c to <paramref name="t"/> wound to face out of the rock. (Angle space flips
            /// handedness across the face, so a mirrored brow came out back-facing and was culled; a tooth wound both
            /// ways on the same corners had its normals cancel and drew black.)</summary>
            void Face(int a, int b, int c, System.Collections.Generic.List<int> t)
            {
                var n = Vector3.Cross(_v[b] - _v[a], _v[c] - _v[a]);
                if (Vector3.Dot(n, _out) >= 0f) { t.Add(a); t.Add(b); t.Add(c); }
                else { t.Add(a); t.Add(c); t.Add(b); }
            }

            void Quad(int a, int b, int c, int d, System.Collections.Generic.List<int> t) { Face(a, c, b, t); Face(a, d, c, t); }

            void Tri(VoxelWorld w, Vector2 a, Vector2 b, Vector2 c, float lift)
            {
                int k = _v.Count;
                _v.Add(P(w, a.x, a.y, lift)); _v.Add(P(w, b.x, b.y, lift)); _v.Add(P(w, c.x, c.y, lift));
                Face(k, k + 1, k + 2, _teeth);
            }

            void Upload()
            {
                _mesh.Clear();
                _mesh.SetVertices(_v);
                _mesh.subMeshCount = _subs;
                _mesh.SetTriangles(_ink, 0);
                if (_mesh.subMeshCount > 1) _mesh.SetTriangles(_teeth, 1);
                _mesh.RecalculateNormals();
                _mesh.RecalculateBounds();
                _mr.enabled = hide < 0.99f && _v.Count > 0;
            }

            /// <summary>The mouth: a band between an upper and a lower lip line across the carved groove. Closed it is a
            /// thick brush stroke with two snaggle fangs jutting up from the lower lip; opened, an oval of dark with
            /// jagged teeth top and bottom.</summary>
            public void Mouth(VoxelWorld w, float bend, float open, float wobble, float fangs)
            {
                if (!Changed(bend, open, wobble, fangs)) return;
                _v.Clear(); _ink.Clear(); _teeth.Clear();
                float vis = 1f - Mathf.SmoothStep(0f, 1f, hide);
                if (vis > 0.01f)
                {
                    const int N = 24;
                    float half = GrumbleSculpt.MouthHalf * (1f - open * 0.22f);
                    float Mid(float x) => GrumbleSculpt.MouthY + bend * (1f - x * x) + GrumbleSculpt.MouthSneer * x
                                          + wobble * 0.9f * Mathf.Sin(x * Mathf.PI * 3f) * Mathf.Sqrt(Mathf.Max(0f, 1f - x * x));
                    float T(float x) => Mathf.Pow(Mathf.Max(0f, 1f - x * x), 0.42f);
                    // (0.95° each side read as a thin pencil line from the hub and on the portrait; the band also runs
                    // up the lips' inner slopes, so from three-quarter on (the title) a lip doesn't hide half of it)
                    float Up(float x) => Mid(x) + (1.8f + open * 2.0f) * T(x) * vis;
                    float Lo(float x) => Mid(x) - (1.8f + open * 2.8f) * T(x) * vis;
                    for (int j = 0; j < N; j++)
                    {
                        float x = -1f + 2f * j / (N - 1);
                        _v.Add(P(w, x * half, Up(x), 0.5f));
                        _v.Add(P(w, x * half, Lo(x), 0.5f));
                        if (j > 0) Quad(2 * j - 2, 2 * j, 2 * j + 1, 2 * j - 1, _ink);
                    }
                    // two fangs over the upper lip: a grumpy underbite
                    if (fangs > 0.02f)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            float x = s * 0.4f, hw = 0.09f;
                            float b0 = Lo(x - hw) + 0.25f, b1 = Lo(x + hw) + 0.25f;
                            float tip = Mathf.Lerp(Lo(x), Up(x) + 2.2f, fangs * vis);
                            Tri(w, new Vector2((x - hw) * half, b0), new Vector2((x + hw) * half, b1), new Vector2((x + s * 0.02f) * half, tip), 0.65f);
                        }
                    // open: a row of jagged teeth hanging from the upper lip and a shorter one rising from the lower
                    float tk = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.45f, open)) * vis;
                    if (tk > 0.02f)
                    {
                        for (int i = 0; i < 7; i++)
                        {
                            float x = -0.72f + 1.44f * i / 6f, hw = 0.085f;
                            float len = (0.6f + open * 1.6f) * tk * (i % 2 == 0 ? 1f : 0.75f);
                            Tri(w, new Vector2((x - hw) * half, Up(x - hw) - 0.2f), new Vector2((x + hw) * half, Up(x + hw) - 0.2f), new Vector2(x * half, Up(x) - 0.2f - len), 0.65f);
                        }
                        for (int i = 0; i < 6; i++)
                        {
                            float x = -0.62f + 1.24f * i / 5f, hw = 0.08f;
                            float len = (0.5f + open * 1.3f) * tk * (i % 2 == 1 ? 1f : 0.7f);
                            Tri(w, new Vector2((x - hw) * half, Lo(x - hw) + 0.2f), new Vector2((x + hw) * half, Lo(x + hw) + 0.2f), new Vector2(x * half, Lo(x) + 0.2f + len), 0.65f);
                        }
                    }
                }
                Upload();
            }

            /// <summary>A brow: a brush stroke along the carved ridge, blunt and thick at the inner end, tapering out to
            /// the temple. <paramref name="side"/> -1 or +1 across the face.</summary>
            public void Brow(VoxelWorld w, float side, float inner, float outer, float arch)
            {
                if (!Changed(inner, outer, arch, side)) return;
                _v.Clear(); _ink.Clear(); _teeth.Clear();
                float vis = 1f - Mathf.SmoothStep(0f, 1f, hide);
                if (vis > 0.01f)
                {
                    const int N = 12;
                    for (int j = 0; j < N; j++)
                    {
                        float u = j / (float)(N - 1);
                        float ax = side * Mathf.Lerp(4.6f, 26.5f, u);
                        float ay = Mathf.Lerp(inner, outer, u) + arch * Mathf.Sin(u * Mathf.PI);
                        // blunt at the nose end, a point at the temple
                        float h = Mathf.Lerp(2.1f, 0.2f, Mathf.Pow(u, 1.25f)) * Mathf.Lerp(0.75f, 1f, Mathf.Clamp01(u * 5f)) * vis;
                        _v.Add(P(w, ax, ay + h, 0.45f));
                        _v.Add(P(w, ax, ay - h, 0.45f));
                        if (j > 0) Quad(2 * j - 2, 2 * j, 2 * j + 1, 2 * j - 1, _ink);
                    }
                }
                Upload();
            }
        }
    }
}
