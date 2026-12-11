using Shatterday.Visual;
using Shatterday.Voxel;
using Shatterday.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Game
{
    /// <summary>
    /// A glowing streak across the sky behind something moving fast (pass 105): the falling satellite's trail of fire,
    /// the comet's tail. One LineRenderer for the hot core and one wider for its glow, through the head's last positions
    /// (sampled every <c>every</c> seconds), bright at the head and fading to nothing at the tail. Built once with the
    /// shift's other event props; nothing is allocated while it runs.
    /// </summary>
    public class SkyTrail
    {
        LineRenderer _core, _glow;
        readonly Vector3[] _pts;
        int _n;
        float _every, _at;

        public static SkyTrail Make(Transform parent, string name, int count, float every, Color core, Color glow, float coreWidth, float glowWidth)
        {
            var t = new SkyTrail(count, every);
            t._core = Line(parent, name + "Core", core, coreWidth, count);
            t._glow = Line(parent, name + "Glow", glow, glowWidth, count);
            return t;
        }

        SkyTrail(int count, float every) { _pts = new Vector3[count]; _every = every; }

        static LineRenderer Line(Transform parent, string name, Color c, float width, int count)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 0;
            lr.sharedMaterial = Mats.FxLine;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.numCapVertices = 3;
            lr.alignment = LineAlignment.View;
            // (LineRenderers hand the FX shader colours it decodes from sRGB again: pre-encode them, as FX.Dust does)
            var g = c.gamma;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(g, 0f), new GradientColorKey(g, 1f) },
                new[] { new GradientAlphaKey(c.a, 0f), new GradientAlphaKey(c.a * 0.55f, 0.35f), new GradientAlphaKey(0f, 1f) });
            lr.colorGradient = grad;
            lr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.25f, 0.7f), new Keyframe(1f, 0.12f));
            lr.widthMultiplier = width;
            lr.enabled = false;
            return lr;
        }

        public void Reset() { _n = 0; _at = 0f; if (_core) { _core.enabled = false; _glow.enabled = false; } }

        public void SetWidth(float core, float glow) { if (_core) { _core.widthMultiplier = core; _glow.widthMultiplier = glow; } }

        /// <summary>The head is here now (call every frame while it flies).</summary>
        public void Push(Vector3 head)
        {
            if (!_core) return;
            if (_n == 0) { _pts[0] = head; _pts[1] = head; _n = 2; _at = Time.time + _every; }
            else if (Time.time >= _at)
            {
                _at = Time.time + _every;
                for (int i = Mathf.Min(_n, _pts.Length - 1); i > 0; i--) _pts[i] = _pts[i - 1];
                _n = Mathf.Min(_n + 1, _pts.Length);
            }
            _pts[0] = head;
            _core.positionCount = _n; _glow.positionCount = _n;
            _core.SetPositions(_pts); _glow.SetPositions(_pts);
            _core.enabled = true; _glow.enabled = true;
        }

        /// <summary>The head has stopped (landed, gone): the tail runs on into it and the streak shrinks away.</summary>
        public void Drain(Vector3 at)
        {
            if (!_core || _n == 0) return;
            if (Time.time >= _at)
            {
                _at = Time.time + _every * 0.5f;
                for (int i = Mathf.Min(_n, _pts.Length) - 1; i > 0; i--) _pts[i] = _pts[i - 1];
                _n--;
                if (_n < 2) { Reset(); return; }
            }
            _pts[0] = at;
            _core.positionCount = _n; _glow.positionCount = _n;
            _core.SetPositions(_pts); _glow.SetPositions(_pts);
        }

        public bool Showing => _core && _core.enabled;
        public void Hide() => Reset();
    }

    public partial class ShiftEvents
    {
        // ─────────────────────────── the satellite's streak and camera cue (pass 105) ───────────────────────────
        SkyTrail _satStreak;
        float _satTrailAt;
        bool _satFallChecked;

        /// <summary>The wreck's trail of fire across the sky, from far out to the crater (eval20: "frame the satellite's
        /// fall with … a streak across the sky").</summary>
        void SatTrail(float width)
        {
            if (_satStreak == null)
                _satStreak = SkyTrail.Make(transform, "SatStreak", 40, 0.06f, new Color(1f, 0.7f, 0.38f, 0.95f), new Color(1f, 0.42f, 0.18f, 0.4f), 1.2f, 3.6f);
            if (_satTrailAt <= 0f) { _satStreak.Reset(); _satTrailAt = Time.time; }
            _satStreak.SetWidth(1.2f * width, 3.6f * width);
            _satStreak.Push(_satNow);
        }

        // the cue: a scripted lens over Pip's shoulder, raised to see over the rims, that holds the fall and the crash
        bool _cueOn, _cueTried;
        float _cueStart, _cueUntil = -1f;
        Vector3 _cueLens, _cueLook, _cueUp;
        /// <summary>How long the cue holds the crash after the impact (the wreck lands, its parts fly, the smoke stands).</summary>
        const float CueAfterCrash = 1.8f;
        static readonly float[] CueYaw = { 0f, 35f, -35f, 70f, -70f, 110f, -110f, 180f };
        static readonly Vector2[] CueSpot = { new Vector2(5f, 4.5f), new Vector2(7f, 6.5f), new Vector2(4f, 8.5f), new Vector2(9f, 10f), new Vector2(12f, 13f),
            // (high crane spots, last resort: by Frown Crater's rim no low lens saw both the sky and the crash, bot_t2)
            new Vector2(6f, 17f), new Vector2(2f, 21f) };

        void StartCue()
        {
            _cueTried = true;
            var cam = shift.CamRig; var pip = shift.Pip;
            if (!cam || !pip) return;
            if (!FindCueLens(pip, out _cueLens, out _cueLook))
            {
                Debug.Log("[SHATTERDAY] events: satellite cue: no clear lens, the follow camera keeps the beat");
                return;
            }
            _cueUp = (pip.transform.position - world.Center).normalized;
            _cueOn = true; _cueStart = Time.time; _cueUntil = Time.time + 12f;   // (the crash sets the real end)
            cam.SetCinematic(_cueLens, _cueLook, _cueUp);
            Debug.Log($"[SHATTERDAY] events: satellite cue from {Vector3.Distance(_cueLens, pip.transform.position):0} m off Pip, {Vector3.Distance(_cueLens, _satTarget):0} m from the crash site");
        }

        void TickCue()
        {
            if (!_cueOn) return;
            var cam = shift.CamRig;
            if (!cam || shift.State != ShiftController.Phase.Playing || Time.time >= _cueUntil) { EndCue(); return; }
            // a slow push in toward the crash site while it holds
            float k = Mathf.Clamp01((Time.time - _cueStart) / 6f);
            cam.SetCinematic(Vector3.Lerp(_cueLens, _cueLook, k * 0.06f), _cueLook, _cueUp);
        }

        void EndCue()
        {
            if (!_cueOn) return;
            _cueOn = false;
            if (shift && shift.CamRig) shift.CamRig.ReleaseCinematic(0.9f);
        }

        /// <summary>
        /// A lens near Pip, raised over the rims, in open air above the first surface, that sees the crash site and the
        /// sky the wreck dives out of, both inside one frame, and not through the Teacup. Prefers one that sees Pip too.
        /// </summary>
        bool FindCueLens(PipController pip, out Vector3 lens, out Vector3 look)
        {
            lens = look = Vector3.zero;
            var c = world.Center;
            var pipPos = pip.transform.position;
            var up = (pipPos - c).normalized;
            var tn = (_satTarget - c).normalized;
            var tgt = _satTarget + tn * 1.4f;
            var sky = _satSky;
            var mid = Vector3.Lerp(sky, tgt, 0.35f);
            var away = Vector3.ProjectOnPlane(pipPos - _satTarget, up);
            away = away.sqrMagnitude > 0.5f ? away.normalized : -_satT;
            var chest = pipPos + up * 1f;
            var cup = shift.PadPos + (shift.PadPos - c).normalized * 1.6f;
            float best = float.MaxValue;
            foreach (float yaw in CueYaw)
            {
                var d = Quaternion.AngleAxis(yaw, up) * away;
                foreach (var spot in CueSpot)
                {
                    var L = pipPos + d * spot.x + up * spot.y;
                    if (!OpenAir(L) || Blocked(L, tgt) || Blocked(L, mid)) continue;
                    var dT = (tgt - L).normalized; var dS = (sky - L).normalized;
                    float sep = Vector3.Angle(dT, dS);
                    if (sep > 56f) continue;
                    var seg = tgt - L; float sl = seg.magnitude;
                    float along = Mathf.Clamp(Vector3.Dot(cup - L, seg / sl), 0f, sl);
                    if (Vector3.Distance(L + seg / sl * along, cup) < 3.6f) continue;
                    float score = Mathf.Abs(yaw) * 0.02f + spot.y * 0.05f + sep * 0.02f + Mathf.Abs(sl - 20f) * 0.05f
                                  + (Blocked(L, chest) ? 3f : 0f);
                    if (score < best) { best = score; lens = L; look = L + Vector3.Slerp(dT, dS, 0.42f) * 20f; }
                }
            }
            return best < float.MaxValue;
        }

        bool OpenAir(Vector3 p)
        {
            const float solid = VoxelWorld.Iso - 20;
            if (world.SampleDensity(p) > solid) return false;
            if (world.SampleDensity(p + Vector3.up * 1.2f) > solid || world.SampleDensity(p - Vector3.up * 1.2f) > solid) return false;
            if (world.SampleDensity(p + Vector3.right * 1.2f) > solid || world.SampleDensity(p - Vector3.right * 1.2f) > solid) return false;
            if (world.SampleDensity(p + Vector3.forward * 1.2f) > solid || world.SampleDensity(p - Vector3.forward * 1.2f) > solid) return false;
            // (above the first surface along its own radial: an air pocket in a cave is "open air" too, but all rock round)
            var c = world.Center;
            var sp = world.SurfacePoint((p - c).normalized);
            return (p - c).magnitude > (sp - c).magnitude + 1.5f;
        }

        bool Blocked(Vector3 a, Vector3 b)
        {
            var d = b - a; float l = d.magnitude;
            return l > 1.3f && world.RaycastVoxels(a, d / l, l - 1.2f, out _, out _);
        }
    }
}
