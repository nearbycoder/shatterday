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
        const float Scale = 3.4f;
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
            public bool placed;
            public Vector3 basePos, dir;
            public float hide;
        }

        Piece _eyeL, _eyeR, _browL, _browR, _mouth;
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
            _browL = MakePiece("GrumbleBrow", -16f, 29f, -0.7f, 14f);
            _browR = MakePiece("GrumbleBrow", 16f, 29f, -0.7f, 14f);
            _mouth = MakePiece("GrumbleMouth", 0f, -19f, 0.3f, 12f);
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

        /// <summary>Re-seat every piece on the current surface. Call after generation/load and each morning.</summary>
        public void Reproject()
        {
            if (world == null || !world.IsReady) return;
            var basis = Quaternion.LookRotation(FaceDir, Vector3.up);
            foreach (var p in new[] { _eyeL, _eyeR, _browL, _browR, _mouth })
            {
                if (p?.t == null) continue;
                var dir = basis * (Quaternion.Euler(-p.ay, p.ax, 0) * Vector3.forward);
                var hit = world.SurfacePoint(dir);
                var holder = p.t.parent;
                p.placed = (hit - world.Center).sqrMagnitude > 4f;
                holder.gameObject.SetActive(p.placed);
                if (!p.placed) continue;
                // blend the piece's facing between the face direction and its own radial so it reads as one face
                var fwd = Vector3.Slerp(FaceDir, dir, 0.5f).normalized;
                p.basePos = hit - dir * p.sink;
                p.dir = dir;
                holder.SetPositionAndRotation(p.basePos - dir * (p.hide * p.size * 1.1f), Quaternion.LookRotation(fwd, basis * Vector3.up));
            }
            _mood = -1;
        }

        static float Sq(float x) => x * x;

        void LateUpdate()
        {
            if (session?.S == null) return;
            float target = Mathf.Clamp01(session.Destroyed01 / GameSession.WinFraction);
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
            float ang = Mathf.Lerp(-14f, 20f, w) + tremble + fl * 22f;
            if (_browL?.t) _browL.t.localRotation = Quaternion.Euler(0, 0, ang);
            if (_browR?.t) _browR.t.localRotation = Quaternion.Euler(0, 0, -ang);
            float lift = Mathf.Lerp(-0.4f, 1.4f, w) + fl * 1.2f;
            if (_browL?.t) _browL.t.localPosition = new Vector3(0, lift, 0);
            if (_browR?.t) _browR.t.localPosition = new Vector3(0, lift, 0);

            // lids: lazy smug squint early, wide-eyed later, plus blinks
            float squint = Mathf.Lerp(26f, 0f, Mathf.Clamp01(w * 1.6f));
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
            foreach (var p in new[] { _eyeL, _eyeR, _browL, _browR, _mouth })
            {
                if (p?.t == null || !p.placed) continue;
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
