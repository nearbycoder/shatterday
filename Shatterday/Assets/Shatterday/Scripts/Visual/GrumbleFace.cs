using System;
using Shatterday.Core;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// The Big Grumble's face around Nose Ridge. The rock itself is carved into brow ridges, eye sockets, cheeks and
    /// a scowling mouth groove (<see cref="GrumbleSculpt"/>); two huge eyes sit deep in the sockets and glow, following
    /// Pip (or the camera) under glowering lids. Since pass 96 nothing is inked on: the carving is shaded like carved
    /// stone (a shadow under each brow ridge, dark socket rims, frown creases), and the mouth is a crevice with the
    /// Grumble's molten core glowing deep inside it and two stone fangs. The face morphs from a grumpy scowl to worried
    /// to panic as the cracks pile up, and story beats push it further for a moment (<see cref="Beat"/>: the wince when
    /// a crack tears, relief as it shatters). Everything is re-seated on the surface each morning.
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
        /// <summary>The mouth: a crevice in the carved groove with the core glowing inside it, and its stone teeth.</summary>
        Crevice _mouth;
        /// <summary>The carving's shading: [0] under the brows and round the sockets (fixed), [1] the frown and worry
        /// creases (they come and go with the mood).</summary>
        Shade _carving, _creases;
        /// <summary>The sculpted, painted skin over the face and its mouth (pass 102), everywhere but on a shift.</summary>
        GrumbleMask _mask;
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

        /// <summary>A story beat's look, held for a moment over the worry-driven face.</summary>
        public enum Mood { None, Ouch, Glare, Panic, Happy }
        Mood _mood;
        float _moodUntil, _moodW;

        /// <summary>
        /// Pull a face for <paramref name="seconds"/>: <see cref="Mood.Ouch"/> as a crack tears it, a hard
        /// <see cref="Mood.Glare"/> after, <see cref="Mood.Panic"/> as it starts to break up, and a relieved
        /// <see cref="Mood.Happy"/> grin as it shatters (the ending's text says the pebble is happy, and the face that
        /// flew off in eval19 was still scowling).
        /// </summary>
        public void Beat(Mood mood, float seconds)
        {
            if (_mood != mood) _moodW = Mathf.Min(_moodW, 0.35f);
            _mood = mood;
            _moodUntil = Time.unscaledTime + seconds;
        }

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

        // ── the hub's depth fog ──
        // Since pass 96 the hub sees the Grumble whole from about 260 m (HubDiorama.GrumbleRange), where the depth fog
        // was twice as thick as at the 140 m it hung before: while the hub shows, the rock and its loose chunks take
        // this much of the fog, so they look as clear as they did.
        const float HubFog = 0.4f;
        static readonly System.Collections.Generic.List<Material> _fogged = new System.Collections.Generic.List<Material>();
        static readonly int FogId = Shader.PropertyToID("_FogStrength");
        bool _hubFog;
        float _terrainFog = 1f;

        /// <summary>A material on the Grumble (its chunks, its cracks) that should clear the fog in the hub with the rock.</summary>
        public static void Fogged(Material m) { if (m && !_fogged.Contains(m)) _fogged.Add(m); }

        void SyncFog()
        {
            var g = Shatterday.Game.GameRoot.I;
            bool hub = g != null && g.Current == Shatterday.Game.GameRoot.Mode.Hub;
            if (hub == _hubFog) return;
            _hubFog = hub;
            var t = Mats.Terrain;
            if (hub) _terrainFog = t.GetFloat(FogId);
            t.SetFloat(FogId, hub ? _terrainFog * HubFog : _terrainFog);
            foreach (var m in _fogged) if (m) m.SetFloat(FogId, hub ? HubFog : 1f);
        }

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
            // the eyes glow from inside the rock (pass 96). Since pass 102 they are smooth and painted: the glb's
            // 12-16-sided eyeball and lids were "blocky brown boxes" (eval20)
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
                SmoothEyes.Apply(eye.t);
            }
            _smoothEyes = true;
            // the carving: shading laid on the rock (2× multiply, so it darkens or lifts whatever colour the rock
            // has) and the mouth's crevice. The ink brows and mouth were "flat black paper-cutout brows and mouth"
            // (eval19): the brows are now the carved ridges themselves, shaded.
            var shade = Shade.Material();
            var ember = new Material(Mats.Toon(new Color(1f, 0.5f, 0.2f), new Color(1f, 0.42f, 0.12f) * 2.6f)) { name = "Face Ember" };
            ember.SetFloat("_OutlineWidth", 0f);
            ember.SetFloat("_ViewBias", 1.4f);
            var stone = new Material(Mats.Toon(new Color(0.95f, 0.86f, 0.74f))) { name = "Face Fangs" };
            stone.SetFloat("_OutlineWidth", 0f);
            stone.SetFloat("_Bands", 2f);
            stone.SetFloat("_ViewBias", 1.6f);
            _mouth = new Crevice(transform, "MouthCrevice", shade, ember, stone, 0f, GrumbleSculpt.MouthY + 2f);
            _carving = new Shade(transform, "FaceCarving", shade, 0f, 18f);
            _creases = new Shade(transform, "FaceCreases", shade, 0f, 26f);
            _mask = GrumbleMask.Create(transform, world);
            foreach (var c in GetComponentsInChildren<Collider>(true)) Destroy(c);
            _blinkAt = Time.time + 3f;
        }

        bool _smoothEyes;
        static bool InShift() { var g = Shatterday.Game.GameRoot.I; return g != null && g.Current == Shatterday.Game.GameRoot.Mode.Shift; }

        /// <summary>The ending: trim the face's skin to the rock under it that rides the boulder (<paramref name="keep"/>).</summary>
        public void TrimMask(Func<Vector3, bool> keep) { if (_mask) _mask.Trim(keep); }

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
            // (since pass 102 the smooth lids are painted in the face's skin: SmoothEyes)
            if (!_smoothEyes)
            {
                byte m = world.MaterialAt(world.SurfacePoint(GrumbleSculpt.Dir(0f, 12f)) - GrumbleSculpt.Dir(0f, 12f) * 1.5f);
                if (!VoxelMaterials.IsRock(m)) m = VoxelMaterials.Grumblestone;
                // (the material's own colour is a cool mauve the terrain shader warms from orbit: lids in it read as
                // lilac goggles round the eyes, so they take the warm tone the hub sees)
                var tone = Color.Lerp(VoxelMaterials.DisplayColor(m), new Color(0.86f, 0.68f, 0.6f), 0.65f);
                var lid = Mats.Toon(tone * 0.9f);
                // (the upper lid sits in the brow's shadow: a shade darker, so the brow reads as overhanging it)
                var lidUp = Mats.Toon(tone * 0.58f);
                for (int i = 0; i < _lidR.Length; i++) if (_lidR[i]) _lidR[i].sharedMaterial = i % 2 == 0 ? lidUp : lid;
            }
            // the skin first: the laid shading below sits on it (not on a shift: Pip stands on the face, and the mask
            // would be measured from rock that is being dug)
            bool shiftNow = InShift();
            if (_mask && !shiftNow && !Shattering) _mask.Build();
            if (_mask) _mask.InUse = !shiftNow;
            _mouth?.Seat(world);
            _creases?.Seat(world);
            if (_carving != null) { _carving.Seat(world); _carving.Carving(world); }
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
        // mouth bend (+ = frown), open, wobble, fangs; brow inner and outer height (degrees above the face's middle:
        // since pass 96 they set the frown and worry creases), arch; upper-lid squint (degrees shut), lower-lid lift,
        // lid tilt (+ = inner corners low: a glower).
        static readonly float[] KeyW = { 0f, 0.33f, 0.62f, 1f };
        static readonly float[,] Keys =
        {
            //  bend  open  wob  fang  bIn   bOut  arch  squint lower tilt
            {  3.4f, 0f,   0f,  1f,   22.4f, 29.6f, 1.3f, 42f,  -15f, 17f },
            {  4.4f, 0.16f, 0f, 0.6f, 21.6f, 30.4f, 1.1f, 36f,  -16f, 22f },
            {  0.9f, 0.42f, 1f, 0f,   30.5f, 26.2f, -0.4f, 6f,   0f,  -12f },
            { -0.6f, 1f,  0.45f, 0f,  32.5f, 28.5f, 0.6f, -6f,   4f,   0f },
        };
        /// <summary>The story beats' faces (<see cref="Mood"/> order from Ouch), in the same columns.</summary>
        static readonly float[,] MoodKeys =
        {
            //  bend  open  wob   fang  bIn   bOut  arch  squint lower tilt
            {  1.6f, 0.9f, 0.35f, 0f,  31f,  26.5f, 0f,  52f,  -40f, -10f },   // ouch: a wince, eyes screwed shut, a gasp
            {  4.8f, 0f,   0f,   1f,   20.5f, 31.5f, 1.6f, 46f, -22f, 26f },   // glare
            { -0.6f, 1f,   0.6f, 0f,   33f,  28.5f, 0.6f, -10f,  6f,   0f },   // panic
            { -5.2f, 0.45f, 0f,  0f,   28f,  27f,  1.4f, 0f,   -44f, -12f },  // happy: a toothy grin, cheeks pushing the lower lids up
        };
        readonly float[] _ex = new float[10];

        void Expression(float w, float fl)
        {
            int k = 0;
            while (k < KeyW.Length - 2 && w > KeyW[k + 1]) k++;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(KeyW[k], KeyW[k + 1], w));
            for (int i = 0; i < _ex.Length; i++) _ex[i] = Mathf.Lerp(Keys[k, i], Keys[k + 1, i], t);
            // a story beat takes over for a moment
            float mw = Mathf.SmoothStep(0f, 1f, _moodW);
            if (_mood != Mood.None && mw > 0.001f)
            {
                int m = (int)_mood - 1;
                for (int i = 0; i < _ex.Length; i++) _ex[i] = Mathf.Lerp(_ex[i], MoodKeys[m, i], mw);
            }
            // a flinch: a gasp, brows thrown up, eyes scrunched
            _ex[1] = Mathf.Max(_ex[1], fl * 0.75f);
            _ex[3] *= 1f - fl;
            _ex[4] += fl * 4f; _ex[5] += fl * 2.5f;
            _ex[9] = Mathf.Lerp(_ex[9], -8f, fl);
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("GrumbleFace.LateUpdate");
            SyncFog();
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
            bool moodOn = _mood != Mood.None && Time.unscaledTime < _moodUntil;
            _moodW = Mathf.MoveTowards(_moodW, moodOn ? 1f : 0f, Time.unscaledDeltaTime * (moodOn ? 3.2f : 1.4f));
            if (!moodOn && _moodW <= 0f) _mood = Mood.None;
            Expression(w, fl);
            // trembling near the end
            float tremble = w > 0.75f ? Mathf.Sin(Time.time * 23f) * 0.5f * (w - 0.75f) * 4f : 0f;

            // shy: features retreat into the rock while Pip is right next to them
            Vector3? lt = lookTarget?.Invoke();

            // the carving's shading and the mouth: rebuilt only when the expression (or the hiding) moves. They go on
            // as the face rides its boulder in the ending, so the Grumble can grin as it flies apart.
            if (world != null && world.IsReady && _mouth != null)
            {
                var g = Shatterday.Game.GameRoot.I;
                // (the shading is for the views from afar: on a shift the face is around Pip's feet)
                bool shift = g != null && g.Current == Shatterday.Game.GameRoot.Mode.Shift;
                float want = shift && lt.HasValue && (lt.Value - _mouth.Centre).sqrMagnitude < Sq(30f) ? 1f : 0f;
                _mouth.hide = Mathf.MoveTowards(_mouth.hide, want, Time.deltaTime * 1.5f);
                // (pass 102) off a shift the face is the sculpted mask, its mouth sculpted into it; on a shift the old
                // crevice laid on the rock
                bool masked = !shift && _mask && _mask.Built;
                if (_mask) { _mask.InUse = !shift; _mask.Show(!shift); }
                if (masked) { _mask.Mouth(_ex[0], _ex[1], _ex[2], _ex[3], 0f); _mouth.Show(false); }
                else { _mouth.Show(true); _mouth.Build(world, _ex[0], _ex[1], _ex[2], _ex[3]); }
                _carving.Show(!shift && !masked);
                // frown creases with the brows pulled down to the nose; worry lines with them thrown up
                float anger = Mathf.Clamp01((_ex[5] - _ex[4] - 3.5f) / 5f);
                float fret = Mathf.Clamp01((_ex[4] - _ex[5] - 1f) / 4f);
                _creases.Show(!shift);
                _creases.Creases(world, anger, Mathf.Clamp01(fret));
                var lens = g != null && g.Cam ? g.Cam.transform.position : transform.position + FaceDir * 300f;
                _mouth.Bias(lens); _carving.Bias(lens); _creases.Bias(lens);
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
        /// Geometry laid onto the carved rock in face-angle space: every vertex sits on the surface under it, a little
        /// proud, so it follows the groove and the ridges. The holder sits at its middle so the ending's
        /// <see cref="Shatter"/> can carry it on a shard (the vertices are kept in the holder's space).
        /// </summary>
        abstract class Laid
        {
            protected readonly Transform _holder, _body;
            protected readonly Mesh _mesh;
            protected readonly MeshRenderer _mr;
            protected readonly float _ax, _ay;
            protected readonly System.Collections.Generic.List<Vector3> _v = new System.Collections.Generic.List<Vector3>(512);
            protected readonly System.Collections.Generic.List<Color> _c = new System.Collections.Generic.List<Color>(512);
            protected bool _dirty = true;
            bool _show = true;
            // where the holder was seated: the mesh is built relative to it, so it stays put on the face boulder when
            // the ending carries the holder off (built against the moving holder, the grin was left behind in space)
            Vector3 _seat;
            public float hide;
            public Vector3 Centre => _holder.position;

            protected Laid(Transform parent, string name, Material[] mats, float ax, float ay)
            {
                _holder = new GameObject(name).transform;
                _holder.SetParent(parent, false);
                _ax = ax; _ay = ay;
                _mesh = new Mesh { name = name };
                _mesh.MarkDynamic();
                // the mesh hangs on a child that leans toward the lens (Bias)
                _body = new GameObject("Laid").transform;
                _body.SetParent(_holder, false);
                _body.gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
                _mr = _body.gameObject.AddComponent<MeshRenderer>();
                _mr.sharedMaterials = mats;
                _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _mr.receiveShadows = false;
            }

            public void Seat(VoxelWorld w)
            {
                _seat = w.SurfacePoint(GrumbleSculpt.Dir(_ax, _ay));
                _holder.SetPositionAndRotation(_seat, Quaternion.identity);
                _holder.gameObject.SetActive(true);
                _dirty = true;
            }

            /// <summary>
            /// Leans the shading toward the lens, as the toon decals' _ViewBias does: up to 2.4 m, at most 2% of the
            /// distance. Laid 0.5 m out on the density field's surface, it was buried under the near terrain mesh,
            /// which stands proud of it on every bump, and only showed from the hub (pass 96's first builds).
            /// </summary>
            public void Bias(Vector3 cam)
            {
                var to = cam - _holder.position;
                float d = to.magnitude;
                _body.position = d > 1e-3f ? _holder.position + to * (Mathf.Min(2.4f, d * 0.02f) / d) : _holder.position;
            }

            public void Show(bool on)
            {
                _show = on;
                bool en = on && _v.Count > 0;
                if (_mr.enabled != en) _mr.enabled = en;
            }

            protected Vector3 P(VoxelWorld w, float ax, float ay, float lift)
            {
                // on the face's sculpted skin when it shows (pass 102), else on the rock
                var m = GrumbleMask.Active;
                if (m != null && m.InUse && m.TryPoint(ax, ay, lift, out var q)) return q - _seat;
                var d = GrumbleSculpt.Dir(ax, ay);
                return w.SurfacePoint(d) + d * lift - _seat;
            }

            protected void Upload(params System.Collections.Generic.List<int>[] subs)
            {
                _mesh.Clear();
                _mesh.SetVertices(_v);
                _mesh.SetColors(_c);
                _mesh.subMeshCount = subs.Length;
                for (int i = 0; i < subs.Length; i++) _mesh.SetTriangles(subs[i], i);
                _mesh.RecalculateNormals();
                _mesh.RecalculateBounds();
                _mr.enabled = _show && hide < 0.99f && _v.Count > 0;
            }

            /// <summary>
            /// A ribbon of <paramref name="n"/> columns: column i stands at <paramref name="centre"/>(i), its vertices
            /// at <paramref name="offs"/>[k] × <paramref name="across"/>(i) from it, each shaded
            /// <paramref name="mults"/>[k] (scaled toward 1 by <paramref name="strength"/>(i)).
            /// </summary>
            protected void Ribbon(VoxelWorld w, int n, Func<int, Vector2> centre, Func<int, Vector2> across, float[] offs, float[] mults,
                                  Func<int, float> strength, float lift, System.Collections.Generic.List<int> tris)
            {
                int cols = offs.Length, start = _v.Count;
                for (int i = 0; i < n; i++)
                {
                    var c = centre(i); var a = across(i); float st = strength(i);
                    for (int k = 0; k < cols; k++)
                    {
                        var q = c + a * offs[k];
                        _v.Add(P(w, q.x, q.y, lift));
                        _c.Add(Shade.Mult(1f - (1f - mults[k]) * st));
                    }
                    if (i == 0) continue;
                    for (int k = 0; k < cols - 1; k++)
                    {
                        int a0 = start + (i - 1) * cols + k, b0 = a0 + cols;
                        tris.Add(a0); tris.Add(b0); tris.Add(a0 + 1);
                        tris.Add(a0 + 1); tris.Add(b0); tris.Add(b0 + 1);
                    }
                }
            }
        }

        /// <summary>
        /// Shading laid on the carved rock, drawn as a 2× multiply over whatever colour the rock has: a vertex shade
        /// under 1 darkens it (a cool violet, like the toon shadows), over 1 lifts it. Soft-edged, so a crease reads as
        /// depth and not as ink.
        /// </summary>
        sealed class Shade : Laid
        {
            readonly System.Collections.Generic.List<int> _t = new System.Collections.Generic.List<int>(1024);
            float _a = -1f, _f = -1f;

            public Shade(Transform parent, string name, Material mat, float ax, float ay) : base(parent, name, new[] { mat }, ax, ay) { }

            public static Material Material()
            {
                var sh = Shader.Find("Shatterday/FX");
                var m = new Material(sh != null ? sh : Shader.Find("Sprites/Default")) { name = "Face Carving" };
                m.mainTexture = Texture2D.whiteTexture;
                m.SetColor("_Tint", Color.white);
                m.SetFloat("_Boost", 1f);
                // result = 2 × src × dst: 0.5 leaves the rock alone
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.DstColor);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.SrcColor);
                m.renderQueue = 2980;   // after the rock, before the glows and the glass
                return m;
            }

            /// <summary>The vertex colour that multiplies the rock by <paramref name="m"/> (sRGB, as the FX shader decodes it).
            /// Shadows go violet (blue kept up), lights go warm.</summary>
            public static Color Mult(float m)
            {
                float r, g, b;
                if (m < 1f) { float d = 1f - m; r = 1f - d; g = 1f - d * 1.06f; b = 1f - d * 0.72f; }
                else { float d = m - 1f; r = 1f + d; g = 1f + d * 0.9f; b = 1f + d * 0.65f; }
                return new Color(Mathf.LinearToGammaSpace(Mathf.Clamp(r, 0.02f, 2f) * 0.5f), Mathf.LinearToGammaSpace(Mathf.Clamp(g, 0.02f, 2f) * 0.5f),
                                 Mathf.LinearToGammaSpace(Mathf.Clamp(b, 0.02f, 2f) * 0.5f), 1f);
            }

            /// <summary>The fixed carving: each eye deep in a dark socket, the shadow pooled at the top of the bowl under
            /// the brow's overhang, and a lit crest along each brow ridge. (Shading the ridge's underside put it inside the
            /// socket, behind the eyeball, where none of it showed.)</summary>
            public void Carving(VoxelWorld w)
            {
                _v.Clear(); _c.Clear(); _t.Clear();
                const int N = 16;
                for (int s = -1; s <= 1; s += 2)
                {
                    int side = s;
                    float U(int i) => i / (float)(N - 1);
                    Vector2 Ridge(int i) { float u = U(i); return new Vector2(side * Mathf.Lerp(4.5f, 26f, u), Mathf.Lerp(23.2f, 28.8f, u) + Mathf.Sin(u * Mathf.PI) * 1.4f); }
                    float Rad(int i) => Mathf.Lerp(4.4f, 2.8f, U(i));
                    // faded in at the nose and out at the temple, so neither end is a hard edge
                    float Taper(int i) { float u = U(i); return Mathf.Clamp01(u * 5f + 0.2f) * Mathf.Clamp01((1f - u) * 4f) * Mathf.Lerp(1f, 0.8f, u); }
                    Ribbon(w, N, i => Ridge(i) + new Vector2(0f, Rad(i) * 0.25f), i => new Vector2(0f, Rad(i) * 0.6f + 0.5f),
                        new[] { -1f, -0.3f, 0.3f, 1f }, new[] { 1f, 1.4f, 1.4f, 1f }, Taper, 0.4f, _t);
                    // and the ridge's shadowed lower face, nose to temple, just above the lids: the line the eye reads
                    // as the brow, slanting down to the nose in the glower (the crease under the ridge alone sat inside
                    // the socket behind the lids, and from the title's 160 m the brows had gone, pass 96's first builds)
                    Ribbon(w, N, i => Ridge(i) - new Vector2(0f, Rad(i) * 0.62f), i => new Vector2(0f, 1.9f),
                        new[] { -1f, -0.4f, 0f, 0.45f, 1f }, new[] { 1f, 0.5f, 0.3f, 0.6f, 1f }, Taper, 0.5f, _t);
                }
                const int M = 48;
                for (int e = -1; e <= 1; e += 2)
                {
                    var eye = new Vector2(e * GrumbleSculpt.EyeX, GrumbleSculpt.EyeY);
                    Vector2 Out(int i) { float a = i * Mathf.PI * 2f / M; return new Vector2(Mathf.Cos(a), Mathf.Sin(a)); }
                    // the bowl round the eyeball and its rim, out past the lids (which fill the bowl to about 6°, so a
                    // ring inside them never showed): darkest up under the brow, softer down on the cheek, which the
                    // light finds; narrower at the top, where the brow's lit crest begins
                    float Top(int i) => Mathf.Max(0f, Out(i).y);
                    Ribbon(w, M + 1, i => eye + Out(i) * Mathf.Lerp(7.6f, 6.7f, Top(i)), i => Out(i) * Mathf.Lerp(2.6f, 2.1f, Top(i)),
                        new[] { -1f, -0.5f, 0f, 0.5f, 1f }, new[] { 0.3f, 0.3f, 0.42f, 0.72f, 1f },
                        i => Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0f, 1f, Out(i).y * 0.5f + 0.5f)), 0.5f, _t);
                }
                Upload(_t);
            }

            /// <summary>0 at both ends of a line, 1 in the middle. (Mathf.Sin(π) is a hair under zero in floats, and its
            /// power was NaN: the line's last vertices drew black, two black flecks over the brows.)</summary>
            static float Arch(float u) => Mathf.Pow(Mathf.Clamp01(Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI)), 0.6f);

            /// <summary>The mood's creases: two frown lines between the brows (<paramref name="anger"/>), and worry
            /// lines across the forehead (<paramref name="fret"/>).</summary>
            public void Creases(VoxelWorld w, float anger, float fret)
            {
                if (!_dirty && Mathf.Abs(anger - _a) < 0.03f && Mathf.Abs(fret - _f) < 0.03f) return;
                _a = anger; _f = fret; _dirty = false;
                _v.Clear(); _c.Clear(); _t.Clear();
                const int N = 8;
                if (anger > 0.02f)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        int side = s;
                        Ribbon(w, N, i => { float u = i / (N - 1f); return new Vector2(side * Mathf.Lerp(2.3f, 3.7f, u), Mathf.Lerp(15.5f, 24.5f, u)); },
                            i => new Vector2(1.25f, 0f), new[] { -1f, 0f, 1f }, new[] { 1f, 0.32f, 1f },
                            i => anger * Arch(i / (N - 1f)), 0.45f, _t);
                    }
                if (fret > 0.02f)
                    for (int l = 0; l < 2; l++)
                    {
                        float y0 = 31f + l * 3.1f;
                        Ribbon(w, N + 2, i => { float u = i / (N + 1f); return new Vector2(Mathf.Lerp(-8.5f, 8.5f, u), y0 + Mathf.Sin(u * Mathf.PI) * 1.3f); },
                            i => new Vector2(0f, 0.75f), new[] { -1f, 0f, 1f }, new[] { 1f, 0.5f, 1f },
                            i => fret * Arch(i / (N + 1f)), 0.45f, _t);
                    }
                Upload(_t);
            }
        }

        /// <summary>
        /// The mouth: a crevice along the carved groove. Shaded dark under the upper lip and lit on the pouting lower
        /// one, with the Grumble's molten core glowing deep inside (a thin seam when it scowls, a glowing maw when it
        /// gasps), and two stone fangs jutting up from the lower lip; opened, rows of stone teeth. It was a flat black
        /// band with white fangs: "flat black paper-cutout ... mouth" (eval19).
        /// </summary>
        sealed class Crevice : Laid
        {
            readonly System.Collections.Generic.List<int> _shade = new System.Collections.Generic.List<int>(1024),
                _ember = new System.Collections.Generic.List<int>(256), _teeth = new System.Collections.Generic.List<int>(256);
            readonly float[] _last = { float.NaN, 0, 0, 0, 0 };

            public Crevice(Transform parent, string name, Material shade, Material ember, Material stone, float ax, float ay)
                : base(parent, name, new[] { shade, ember, stone }, ax, ay)
            {
                // (drawn after the shading, so the multiply doesn't put out the glow or grey the fangs)
                ember.renderQueue = 2985;
                stone.renderQueue = 2985;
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

            /// <summary>A stone tooth: a three-sided spike from a base on the lip to a tip, leaning out of the rock.</summary>
            void Fang(VoxelWorld w, Vector2 b0, Vector2 b1, Vector2 tip, float baseLift, float tipLift)
            {
                var A = P(w, b0.x, b0.y, baseLift);
                var B = P(w, b1.x, b1.y, baseLift);
                var mid = (b0 + b1) * 0.5f;
                var C = P(w, mid.x, mid.y, baseLift + (tipLift - baseLift) * 1.1f);   // the base's back corner stands out of the lip
                var T = P(w, tip.x, tip.y, tipLift);
                var centroid = (A + B + C + T) * 0.25f;
                void Tri(Vector3 a, Vector3 b, Vector3 c)
                {
                    int k = _v.Count;
                    var n = Vector3.Cross(b - a, c - a);
                    if (Vector3.Dot(n, (a + b + c) / 3f - centroid) < 0f) { var x = b; b = c; c = x; }
                    _v.Add(a); _v.Add(b); _v.Add(c);
                    _c.Add(Color.white); _c.Add(Color.white); _c.Add(Color.white);
                    _teeth.Add(k); _teeth.Add(k + 1); _teeth.Add(k + 2);
                }
                Tri(A, B, T); Tri(B, C, T); Tri(C, A, T);
            }

            public void Build(VoxelWorld w, float bend, float open, float wobble, float fangs)
            {
                if (!Changed(bend, open, wobble, fangs)) return;
                _v.Clear(); _c.Clear(); _shade.Clear(); _ember.Clear(); _teeth.Clear();
                float vis = 1f - Mathf.SmoothStep(0f, 1f, hide);
                if (vis > 0.01f)
                {
                    const int N = 26;
                    float half = GrumbleSculpt.MouthHalf * (1f - open * 0.22f);
                    float X(int j) => -1f + 2f * j / (N - 1);
                    float Mid(float x) => GrumbleSculpt.MouthY + bend * (1f - x * x) + GrumbleSculpt.MouthSneer * x
                                          + wobble * 0.9f * Mathf.Sin(x * Mathf.PI * 3f) * Mathf.Sqrt(Mathf.Max(0f, 1f - x * x));
                    float T(float x) => Mathf.Pow(Mathf.Max(0f, 1f - x * x), 0.42f);
                    float Up(float x) => Mid(x) + (1.8f + open * 2.0f) * T(x) * vis;
                    float Lo(float x) => Mid(x) - (1.8f + open * 2.8f) * T(x) * vis;
                    // the crevice's shading, top to bottom: the upper lip's lip, the shadow it throws, the dark depth,
                    // the lower lip's inner slope, and its lit, pouting top
                    var ys = new float[9];
                    float[] mults = { 1f, 0.62f, 0.3f, 0.15f, 0.2f, 0.44f, 0.92f, 1.22f, 1f };
                    int start = _v.Count;
                    for (int j = 0; j < N; j++)
                    {
                        float x = X(j), up = Up(x), lo = Lo(x), mid = Mid(x);
                        float st = Mathf.Clamp01(T(x) * 2.4f) * vis;
                        ys[0] = up + 1.9f; ys[1] = up + 0.75f; ys[2] = up; ys[3] = mid + 0.35f * (up - mid); ys[4] = mid - 0.3f * (mid - lo);
                        ys[5] = lo; ys[6] = lo - 1.0f; ys[7] = lo - 2.1f; ys[8] = lo - 3.6f;
                        for (int k = 0; k < ys.Length; k++)
                        {
                            _v.Add(P(w, x * half, ys[k], 0.4f));
                            _c.Add(Shade.Mult(1f - (1f - mults[k]) * st));
                        }
                        if (j == 0) continue;
                        for (int k = 0; k < ys.Length - 1; k++)
                        {
                            int a0 = start + (j - 1) * ys.Length + k, b0 = a0 + ys.Length;
                            _shade.Add(a0); _shade.Add(b0); _shade.Add(a0 + 1);
                            _shade.Add(a0 + 1); _shade.Add(b0); _shade.Add(b0 + 1);
                        }
                    }
                    // the core, glowing deep in the crevice: a seam when shut, a glowing maw when it gasps
                    int e0 = _v.Count;
                    for (int j = 0; j < N; j++)
                    {
                        float x = X(j), mid = Mid(x), lo = Lo(x);
                        float c = mid - 0.2f * (mid - lo);
                        float he = (0.32f + open * 1.7f) * Mathf.Pow(T(x), 1.3f) * vis;
                        _v.Add(P(w, x * half, c + he, 0.6f)); _c.Add(Color.white);
                        _v.Add(P(w, x * half, c - he * 0.8f, 0.6f)); _c.Add(Color.white);
                        if (j == 0) continue;
                        int a0 = e0 + (j - 1) * 2;
                        _ember.Add(a0); _ember.Add(a0 + 2); _ember.Add(a0 + 1);
                        _ember.Add(a0 + 1); _ember.Add(a0 + 2); _ember.Add(a0 + 3);
                    }
                    // two stone fangs over the upper lip: a grumpy underbite
                    if (fangs > 0.02f)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            float x = s * 0.4f, hw = 0.1f;
                            float tip = Mathf.Lerp(Lo(x), Up(x) + 2.2f, fangs * vis);
                            Fang(w, new Vector2((x - hw) * half, Lo(x - hw) + 0.2f), new Vector2((x + hw) * half, Lo(x + hw) + 0.2f),
                                 new Vector2((x + s * 0.02f) * half, tip), 0.5f, 1.5f);
                        }
                    // open: a row of teeth hanging from the upper lip and a shorter one rising from the lower
                    float tk = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.45f, open)) * vis;
                    if (tk > 0.02f)
                    {
                        for (int i = 0; i < 7; i++)
                        {
                            float x = -0.72f + 1.44f * i / 6f, hw = 0.085f;
                            float len = (0.6f + open * 1.6f) * tk * (i % 2 == 0 ? 1f : 0.75f);
                            Fang(w, new Vector2((x - hw) * half, Up(x - hw) - 0.1f), new Vector2((x + hw) * half, Up(x + hw) - 0.1f),
                                 new Vector2(x * half, Up(x) - 0.1f - len), 0.55f, 1.1f);
                        }
                        for (int i = 0; i < 6; i++)
                        {
                            float x = -0.62f + 1.24f * i / 5f, hw = 0.08f;
                            float len = (0.5f + open * 1.3f) * tk * (i % 2 == 1 ? 1f : 0.7f);
                            Fang(w, new Vector2((x - hw) * half, Lo(x - hw) + 0.1f), new Vector2((x + hw) * half, Lo(x + hw) + 0.1f),
                                 new Vector2(x * half, Lo(x) + 0.1f + len), 0.55f, 1.1f);
                        }
                    }
                }
                Upload(_shade, _ember, _teeth);
            }
        }
    }
}
