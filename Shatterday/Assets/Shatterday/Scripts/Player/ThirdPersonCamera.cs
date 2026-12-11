using UnityEngine;

namespace Shatterday.Player
{
    /// <summary>
    /// Over-the-shoulder orbit camera that keeps its yaw frame glued to the player's
    /// local "up" (radial gravity) and pulls in when terrain is in the way.
    /// Rock and the Teacup (<see cref="Blockers"/>) block it; smaller props (flags, satellites) dissolve via <see cref="fader"/>.
    /// Also hosts scripted shots (<see cref="SetCinematic"/>) that blend back into gameplay.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        public PipController target;
        public PlayerInput input;
        // (4.0 m and 1.0 m read as "a high, close, top-down view into rock walls ... Pip a white blob from behind",
        // eval18: the boom sits further back and a little wider, so Pip is seen more from the side)
        public float distance = 4.5f;
        public float minDistance = 0.6f;
        public float shoulder = 1.15f;
        public float pivotHeight = 1.15f;
        /// <summary>
        /// The boom stops tilting down here and follows the aim only partly beyond it, so the horizon stays in
        /// frame while you dig at your feet. The aim itself (and the crosshair) keeps going down.
        /// </summary>
        public float viewMaxDown = 20f, viewSoft = 0.3f;   // 0.5 let a dig aimed at your feet tip the view to 42° (eval12: "top of the helmet")
        public float minPitch = -60f, maxPitch = 62f;
        public float collisionRadius = 0.25f;
        public LayerMask collisionMask = ~0;
        public bool controlsEnabled = true;
        [Tooltip("In tunnels, keep the camera at least this far back and dissolve the rock in between (Toon _Cutaway).")]
        public float cutawayDistance = 2.7f;
        public bool allowCutaway = true;
        public bool CutawayActive => _cutBlend > 0.05f;
        bool _capsOn;
        static readonly int CullId = Shader.PropertyToID("_Cull");
        /// <summary>Lens-in-rock catches by cause (scripted shot, the rig's own spot, shake/kick) and how many were cleared.</summary>
        public int GuardCine, GuardLens, GuardOffset, GuardFixed;
        /// <summary>Frames that ended with the lens so close Pip is hidden, by the rule that brought it in: the boom's
        /// pull-in, the lens-in-rock slide, the Pip-behind-a-ridge slide.</summary>
        public int ClosePull, CloseRock, CloseRidge;
        /// <summary>Frames the boom rose because ore gems or stones (meshes, not voxels) covered Pip.</summary>
        public int StoneLift;
        readonly System.Collections.Generic.List<Vector4> _stones = new System.Collections.Generic.List<Vector4>();
        int _closeWhy;
        /// <summary>How far (degrees) the boom may swing up to see over a hill behind Pip.</summary>
        const float MaxBoomLift = 24f;
        /// <summary>The steepest the lens looks down, lift included. A pit wall behind Pip used to crane the boom
        /// to 62°, straight down on the helmet (eval12 d2_s027, d4_s053); past this the boom pulls in instead.</summary>
        // (48 and a rescue at 62 still gave eval19 "looks straight down on Pip's back", d5_s077 at 52°, d5_s088 at 45°:
        // a lift now stops at 38°, the rescue at 46°, and the view itself is held to MaxDown below)
        const float ViewCap = 38f;
        const float PropPullMin = 1.6f;
        /// <summary>The rescue: when no lift up to MaxBoomLift clears the boom and the pull-in would bring the lens
        /// nearer Pip than MinFollow, the boom may crane up to RescueLift, the view to RescueCap.</summary>
        const float MinFollow = 1.6f, RescueLift = 48f, RescueCap = 46f;
        /// <summary>The steepest the view looks down in play (after the skyline tilt), and in a rescue crane. Only
        /// Pip's feet leaving the safe zone may take it past this: a steep view of Pip beats no Pip.</summary>
        const float MaxDown = 40f, MaxDownRescue = 46f;
        /// <summary>The follow lens is this much wider than the base lens (64° to 68°), so the hole you dig reads
        /// round Pip (eval19's fun critic: "pull the camera back slightly so the hole shape reads").</summary>
        const float DigFovAdd = 4f;
        /// <summary>Pulled in close (a tunnel, a wall behind Pip) the lens widens by up to this much, so Pip's whole
        /// body still fits between the air bar and the top panels instead of filling the frame.</summary>
        const float CloseFovAdd = 12f, CloseFovFar = 2.8f, CloseFovNear = 1.6f;
        /// <summary>In a tunnel, boom lengths tried before a window is cut (shorter booms look along the bore at
        /// Pip's back; the shoulder shrinks with them so Pip stays near the middle).</summary>
        static readonly float[] TunnelShortLens = { 2.5f, 2.05f, 1.7f };
        /// <summary>In a tunnel, the pitch steps (degrees, + up) tried at the short lengths.</summary>
        static readonly float[] TunnelPitchTry = { 0f, -8f, 8f, -16f, 16f };
        /// <summary>Where a section cut lies: square to the lens-to-pivot line, through the floor this far behind
        /// Pip's heels (metres, from Pip's centre; the body's capsule is 0.36). Everything on the lens's side goes,
        /// a wall right at Pip's back and the roof over their ears with it; the floor Pip stands on stays.
        /// (A plane 0.85 m short of the pivot kept a wall at Pip's back whole: pass 92's bot_s2a, d2_s032.)</summary>
        const float CutBehindPip = 0.35f;
        /// <summary>The lander's top is kept under this much of the frame when it stands just above the skyline,
        /// as far as Pip's feet allow (eval19 d4_s058, d4_s062: the Teacup behind the top panels).</summary>
        const float LanderTopY = 0.8f, LanderMaxTilt = 14f, LanderReach = 40f;
        float _boomLen = -1f, _safeAdj, _closeFov;
        bool _beatLogged, _cutRockLogged;
        int _cutRockLogs;
        /// <summary>How far inside the safe zone's edges Pip's feet and ear tips are held (frame fractions).</summary>
        const float SafeEdge = 0.012f;
        float _boomLift;
        // ── sideways first ──
        // A wall or a pit side behind Pip used to swing the boom up (and then press it in onto Pip's back), which is
        // most of eval18's "top-down into rock walls". Now the lens first slides across behind Pip: toward the
        // middle, then to the other shoulder (Pip on the right third). Only when no side is clear does it lift.
        // _shoulderK is the side the lens is on (1 = right shoulder, the usual; -0.85 = left), eased.
        static readonly float[] SideTry = { 1f, 0.3f, -0.85f };
        float _shoulderK = 1f, _shoulderVel, _sideGoal = 1f, _sideHold, _openLift;
        /// <summary>How long a slid-across lens stays put before trying its own shoulder again (no ping-pong).</summary>
        const float SideHoldSeconds = 1.5f;
        // ── the skyline ──
        // After the boom is placed, the view tilts up until the skyline over what lies ahead (the rim of the pit,
        // a ridge, the asteroid's own horizon) sits SkyY up the frame, as far as Pip's chest can go down toward
        // PipFloorY: Pip in the lower third, the world above, instead of a frame of rock under the lens.
        const float SkyY = 0.76f, PipFloorY = 0.3f, MaxSkyLift = 28f;
        float _skyAdj;
        /// <summary>In a tunnel, the boom may drop this far below the player's pitch to look along it instead of
        /// pressing into the roof (and cutting a window, seen from outside in eval18 d3_s050).</summary>
        const float MaxBoomDrop = 24f;
        /// <summary>The boom's own shoulder in a beat (metres), the same as before the wider shoulder.</summary>
        // (1.7 left Pip's chest a quarter of the way across, eval19 12b, 13, 14: with the feet now held above the
        // bottom prompts, a little less keeps Pip's shoulder off the minimap side)
        const float BeatShoulderM = 1.5f;
        /// <summary>For the play bot: how the lens looked over the shift (frames, degrees down summed, frames over 30°
        /// down, frames with sky in view, a window cut, the boom dropped in a tunnel, the lens slid across).</summary>
        public int ViewFrames, SteepFrames, SkyFrames, CutFrames, DropFrames, SideFrames;
        public double ViewPitchSum;
        // ── the safe zone ──
        // Where Pip's whole body (feet to ear tips, shoulder to shoulder) may sit in the frame, as viewport fractions
        // (0,0 bottom left): above the air bar and the bottom prompts, below the top panels, clear of the minimap and
        // the pouch. It is read off the HUD as it stands (eval19: air bar to 0.12, the bottom prompt banner to 0.18,
        // the minimap and pouch to 0.14 / 0.79 across, the crack panel from 0.83 down). One place to tune it when the
        // HUD moves (pass 93 is compacting it).
        public static Rect SafeZone = Rect.MinMaxRect(0.2f, 0.19f, 0.78f, 0.8f);
        /// <summary>Pip's body in the frame this frame (viewport fractions, 0,0 bottom left), from the final lens:
        /// feet, ear tips and shoulders. Empty when Pip is behind the lens. For the HUD (world labels can keep off
        /// it) and the test logs.</summary>
        public static Rect PipScreenRect { get; private set; }
        /// <summary>For the play bot: frames Pip's body sat wholly in <see cref="SafeZone"/>, with the feet under its
        /// bottom, the ears over its top, a shoulder past its sides; frames over 40° down; Pip's chest position summed;
        /// and the same safe count for beat frames.</summary>
        public int CutHiddenFrames, SafeFrames, FeetLowFrames, TopHighFrames, SideOutFrames, Steep40Frames, BeatViewFrames, BeatSafeFrames;
        public double PipXSum, PipYSum, CamMsSum, CamMsMax;
        public int CamSlowFrames;
        /// <summary>Pip's height (ear tips) and half-width, for the body rect.</summary>
        const float PipTop = 1.15f, PipHalfW = 0.36f;
        /// <summary>The lens's tilt below Pip's horizon this frame (degrees) and whether any sky shows in it.</summary>
        public float LensPitch { get; private set; }
        public bool SkyInFrame { get; private set; }
        /// <summary>Where the aim ray meets rock (or a point far along it), and whether it met rock.</summary>
        public Vector3 AimPoint { get; private set; }
        public bool HasAimPoint { get; private set; }
        /// <summary>The voxel world, for a last-word density check: colliders can lag a fresh dig by a frame or two.</summary>
        public Shatterday.Voxel.VoxelWorld world;
        // (a 22% ghost of the Teacup over Pip still read as a giant striped wall: in play it all but goes)
        public Shatterday.Visual.OccluderFade fader = new Shatterday.Visual.OccluderFade { minFade = 0.1f, nearLens = 2.8f, thinGraze = 0.35f };
        [Tooltip("Never dissolve this one (the subject of a scripted shot).")]
        public Transform fadeKeep;
        float _cutBlend;
        static readonly int CutCamId = Shader.PropertyToID("_CutCam"), CutPipId = Shader.PropertyToID("_CutPip");

        public const float DefaultPitch = 10f;
        public float Pitch { get; private set; } = DefaultPitch;
        /// <summary>The tilt the HUD reads the crosshair from: it puts the crosshair tan(Pitch − ViewPitch) below the
        /// centre, so this is set to make that land where the aim ray meets rock on screen (with a lens-origin aim,
        /// exactly the lens's own tilt; the view and the aim now part ways for the skyline and the shoulder aim).</summary>
        public float ViewPitch { get; private set; } = DefaultPitch;
        /// <summary>Where digging aims from and toward: the lens for level aims, sliding to Pip's shoulder as you aim down.</summary>
        public Vector3 AimOrigin { get; private set; }
        public Vector3 AimDir { get; private set; } = Vector3.forward;
        Vector3 _forward = Vector3.forward;  // tangent-plane forward, parallel-transported with Up
        Vector3 _prevUp = Vector3.up;
        float _currentDist;
        Vector3 _shakeOffset;
        float _shake;
        Vector3 _pivot, _pivotVel;
        Vector3 _kick, _kickVel;
        bool _pivotInit;
        Camera _cam;
        float _baseFov = -1f, _fovKick;

        // scripted shot: weight 1 = fully cinematic; released shots ease back into the follow camera
        Vector3 _cinePos, _cineLook, _cineUp = Vector3.up;
        float _cineWeight, _cineRelease;
        bool _cineHeld;
        // for the test logs: why the rig thinks it's under rock (the up-cast's hit distance, -1 the voxel probe, 0
        // not covered), the follow lens before a scripted shot's blend, and whether the lens cut a window in a wall
        float _covWhy;
        Vector3 _rigPos;
        bool _walled;
        /// <summary>Out in the open, a boom that ends nearer Pip than this (with no side or lift clear) cuts a window
        /// through the wall at <see cref="WallWindowDist"/> instead: under 0.8 m Pip is hidden outright.</summary>
        const float WallWindowBelow = 1.0f, WallWindowDist = 2.4f;

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        public void SnapBehind()
        {
            if (!target) return;
            var up = target.Up;
            _forward = Vector3.ProjectOnPlane(target.transform.forward, up).normalized;
            if (_forward.sqrMagnitude < 0.01f) _forward = Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
            _prevUp = up;
            Pitch = DefaultPitch;
            _currentDist = distance;
            _pivotInit = false;
            _shoulderK = _sideGoal = 1f; _shoulderVel = 0f; _sideHold = 0f; _skyAdj = 0f; _safeAdj = 0f; _boomLen = -1f;
            LateUpdate();
        }

        /// <summary>Hold a scripted shot this frame (call every frame while it should own the screen).</summary>
        public void SetCinematic(Vector3 pos, Vector3 lookAt, Vector3 up)
        {
            _cinePos = pos; _cineLook = lookAt; _cineUp = up;
            _cineHeld = true;
            _cineWeight = 1f;
        }

        /// <summary>Let go of the scripted shot and glide back behind Pip over <paramref name="seconds"/>.</summary>
        public void ReleaseCinematic(float seconds)
        {
            _cineHeld = false;
            _cineRelease = Mathf.Max(0.01f, seconds);
        }

        public bool InCinematic => _cineWeight > 0.001f;

        // event beats: for a couple of seconds the view swings toward something worth seeing (the sun, a falling
        // satellite, a sky full of pebbles) with Pip still in the foreground; the mouse only nudges it meanwhile
        System.Func<Vector3> _beatTarget;
        float _beatStart, _beatEnd, _beatMaxUp, _beatPitch, _beatTheta, _beatFovExtra;
        bool _beatThetaSet;
        public bool InBeat => _beatTarget != null;
        // ── the two-shot ──
        // A beat used to tilt the view toward the threat by a share of its height (and the sun beat all the way),
        // measured from Pip's head. The lens, though, is wherever the boom ended up: lifted over a rim or the Teacup
        // it looked down on Pip, the tilt went up on top of that, and Pip fell out of the bottom of the frame or
        // under the air bar (eval16/17: 12b, 13, 14, 15c, d5_s075). Now the boom drops low for a sky threat (high
        // for one on the ground), and the view is solved from where the lens really is: Pip's chest lands at
        // BeatPipY of the frame height, the threat as near BeatThreatY as that allows. Pip wins any tie: a threat
        // too high to fit goes off the top (its glare still spills in), never Pip off the bottom.
        /// <summary>A beat widens the lens by this much (64° → 78°), and up to BeatFovMore again when the threat
        /// would not fit over Pip otherwise.</summary>
        // (BeatFovMore was 18: at 94–96° a beacon or lander at the frame's edge, 4–10 m off, was stretched into a giant
        // slab, eval18 and pass 82's integration tour 13_sneeze_warning, 14_sneeze_active. A threat too high for 84°
        // now gets the room from Pip, down to BeatPipYLow, and from a lower boom.)
        const float BeatFovAdd = 14f, BeatFovMore = 6f;
        /// <summary>How low Pip's chest may go when the threat would not fit otherwise (still over the bot's 0.12
        /// "off the bottom" line and left of the air bar).</summary>
        const float BeatPipYLow = 0.17f;
        /// <summary>However close the lens, Pip's chest needn't go higher than this to keep the feet in.</summary>
        const float BeatPipFeetCap = 0.3f;
        /// <summary>In a sky beat the low boom is taken (and pulled in) if it clears at least this far. (Close in,
        /// TwoShotTheta lifts Pip's chest so the feet stay in. At 2.4 m a slope 1.5 m behind Pip sent the boom
        /// up the rescue crane instead, and the pull-in left it at 0.6 m with Pip hidden: pass 82b's s5 tour.)</summary>
        const float SkyBeatMinBoom = 1.3f;
        /// <summary>In a beat, upright props this near the lens in the frame's outer bands fade out.</summary>
        const float BeatEdgeFadeDist = 8f;
        /// <summary>The band Pip's chest (BeatPipPoint over the feet) may sit in, as a share of the frame height from
        /// the bottom. Pip stands left of the air bar in a beat (BeatShoulder), so the feet may come down near it;
        /// 0.45 keeps Pip in the lower half.</summary>
        const float BeatPipYMin = 0.24f, BeatPipYMax = 0.45f, BeatPipPoint = 0.8f;
        /// <summary>Where the threat sits: high, but under the crack panel at the top centre (which starts at 0.83:
        /// at 0.84 the glint and the sun sat on its edge or behind it).</summary>
        const float BeatThreatY = 0.66f, BeatThreatYMax = 0.79f;
        /// <summary>The boom steps this many shoulders right in a beat: Pip stands at about a third of the width, left
        /// of the air bar, seen three-quarters from behind; the threat takes the middle.</summary>
        const float BeatShoulder = 1.7f;
        /// <summary>The beat's own boom: for a threat in the sky, close (3.2 m) and just over Pip's head; for one on
        /// the ground (the satellite's crater), further back and up, to see over the curve of the rock. (A boom
        /// down by Pip's feet looking up framed every crystal and hummock between it and Pip, and they hid Pip:
        /// this pass's first try at 12b, 13, 14. Close in, the crystals near the lens shrink away.)</summary>
        static float BeatBoomPitch(float elev) => elev < 45f ? Mathf.Lerp(22f, 4f, Mathf.InverseLerp(0f, 30f, elev))
            : Mathf.Lerp(4f, -8f, Mathf.InverseLerp(45f, 60f, elev));   // (a high sun: drop, for room over Pip; -4 at 60° needed a 96° lens)
        static float BeatBoomDist(float elev) => Mathf.Lerp(4.4f, 3.2f, Mathf.InverseLerp(0f, 30f, elev));
        float _beatElev;

        /// <summary>Swing the follow camera toward <paramref name="target"/> (re-read every frame) for
        /// <paramref name="seconds"/>, as a two-shot: Pip in the lower third, the target up in the frame, looking
        /// up at most <paramref name="maxUp"/> degrees.</summary>
        public void Beat(System.Func<Vector3> target, float seconds, float maxUp = 48f)
        {
            // (under rock there's no sky to show: a beat there framed the tunnel roof)
            if (Covered && _beatTarget == null) return;
            if (_beatTarget == null) { _beatPitch = Pitch; _beatThetaSet = false; _beatElev = 0f; }
            _beatTarget = target; _beatStart = Time.time; _beatEnd = Time.time + seconds; _beatMaxUp = maxUp;
        }

        /// <summary>The view direction that puts Pip's chest and the beat's threat where the two-shot wants them,
        /// seen from <paramref name="lens"/> with yaw <paramref name="fwd"/> and vertical field of view
        /// <paramref name="fov"/>. <paramref name="moreFov"/> says how much wider the lens would have to be for the
        /// threat to fit at all.</summary>
        float TwoShotTheta(Vector3 lens, Vector3 chest, Vector3 threat, Vector3 fwd, Vector3 up, float fov, out float moreFov, out float safeLo, out float safeHi)
        {
            // a point's height in the frame depends only on its elevation in the plane of fwd and up:
            // y_ndc = tan(phi - theta) / tan(fov / 2), whatever its sideways offset
            float Phi(Vector3 d) => Mathf.Atan2(Vector3.Dot(d, up), Vector3.Dot(d, fwd)) * Mathf.Rad2Deg;
            float AtY(float phi, float y, float t) => phi - Mathf.Atan((2f * y - 1f) * t) * Mathf.Rad2Deg;
            float pP = Phi(chest - lens), pX = Phi(threat - lens);
            float T = Mathf.Tan(0.5f * fov * Mathf.Deg2Rad);
            // Pip's whole body stays in the safe zone, whatever the threat: the feet above the air bar and the bottom
            // prompts, the ear tips under the top panels. (The chest used to be allowed down to 0.17 for a high
            // threat, with the feet worked out from it: eval19 13, 14 and d3_s046 had Pip's legs off the bottom edge
            // and the head under the "Pouch nearly full" banner.)
            var feetP = chest - up * BeatPipPoint;
            float pF = Phi(feetP - lens);
            float hardHi = AtY(pF, SafeZone.yMin + SafeEdge, T), hardLo = AtY(Phi(feetP + up * PipTop - lens), SafeZone.yMax - SafeEdge, T);
            if (hardLo > hardHi) hardLo = hardHi = 0.5f * (hardLo + hardHi);
            safeLo = hardLo; safeHi = hardHi;
            float lo = AtY(pP, BeatPipYMax, T), hi = AtY(pP, BeatPipYMin, T);
            float want = AtY(pX, BeatThreatY, T);
            // a threat too high to fit over Pip: tilt up just far enough to bring it under the crack panel, letting Pip
            // go down toward BeatPipYLow (with the lens capped at 84° this is the sun beat's usual case) but never
            // past the safe zone: past that the threat goes up behind the panel and its glare spills in
            float top = AtY(pX, BeatThreatYMax, T);
            if (top > hi) hi = Mathf.Min(top, AtY(pP, BeatPipYLow, T));
            lo = Mathf.Clamp(lo, hardLo, hardHi); hi = Mathf.Clamp(hi, hardLo, hardHi);
            // how much wider would let the threat in under the top limit with Pip at the bottom of the band
            moreFov = 0f;
            for (float extra = 0f; extra <= BeatFovMore + 0.01f; extra += 3f)
            {
                float t2 = Mathf.Tan(0.5f * (fov - _beatFovExtra + extra) * Mathf.Deg2Rad);
                moreFov = extra;
                if (AtY(pX, BeatThreatYMax, t2) <= Mathf.Min(AtY(pP, BeatPipYMin, t2), AtY(pF, SafeZone.yMin + SafeEdge, t2))) break;
            }
            return Mathf.Clamp(Mathf.Clamp(want, lo, hi), -40f, Mathf.Min(_beatMaxUp, 80f));
        }

        float BeatWeight()
        {
            if (_beatTarget == null) return 0f;
            if (Time.time >= _beatEnd) { _beatTarget = null; return 0f; }
            return Mathf.Clamp01((Time.time - _beatStart) / 0.45f) * Mathf.Clamp01((_beatEnd - Time.time) / 0.7f);
        }

        /// <summary>A directional nudge (spring) — hits push the view, they don't rattle it.</summary>
        public void Kick(Vector3 worldDir, float amount)
        {
            if (!Shatterday.Core.Settings.Current.cameraShake) return;
            _kickVel += worldDir.normalized * amount * 9f;
        }

        public void Shake(float amount)
        {
            Shatterday.Core.Telemetry.Count("shake");
            if (!Shatterday.Core.Settings.Current.cameraShake) return;
            _shake = Mathf.Max(_shake, amount);
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("ThirdPersonCamera.LateUpdate");
            long camT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!target) return;
            float dt = Time.unscaledDeltaTime;
            var up = target.Up;
            if (!_cam) _cam = GetComponent<Camera>();
            if (_cam && _baseFov < 0) _baseFov = _cam.fieldOfView;

            // parallel transport forward when up changes
            var rot = Quaternion.FromToRotation(_prevUp, up);
            _forward = Vector3.ProjectOnPlane(rot * _forward, up).normalized;
            if (_forward.sqrMagnitude < 0.01f) _forward = Vector3.ProjectOnPlane(target.transform.forward, up).normalized;
            _prevUp = up;

            float beat = BeatWeight();
            // a beat at a threat up in the sky (the sun, the pebbles, the satellite's sky): the boom stays low and may
            // be short, and passes through the Teacup (which the fader takes away) instead of lifting over it
            bool skyBeat = beat > 0.5f && _beatElev > 30f;
            if (controlsEnabled && input != null)
            {
                float lk = 1f - beat * 0.8f;
                _forward = Quaternion.AngleAxis(input.look.x * lk, up) * _forward;
                Pitch = Mathf.Clamp(Pitch - input.look.y * lk, minPitch, maxPitch);
            }
            if (beat > 0f)
            {
                var to = _beatTarget() - (target.transform.position + up * pivotHeight);
                var flat = Vector3.ProjectOnPlane(to, up);
                // from behind Pip toward the threat; the boom drops for a sky threat and rises for a ground one
                float elev = Mathf.Atan2(Vector3.Dot(to, up), Mathf.Max(flat.magnitude, 1e-3f)) * Mathf.Rad2Deg;
                if (flat.sqrMagnitude > 0.04f)
                {
                    // (straight overhead the bearing means nothing: turn less the higher it is, never spin)
                    float k = (1f - Mathf.Exp(-5f * dt)) * beat * Mathf.Clamp01((86f - elev) / 16f);
                    _forward = Vector3.ProjectOnPlane(Vector3.Slerp(_forward, flat.normalized, k), up).normalized;
                }
                _beatPitch = Mathf.Lerp(_beatPitch, BeatBoomPitch(elev), 1f - Mathf.Exp(-4f * dt));
                _beatElev = elev;
            }
            // the beat's boom pitch is laid over the player's, never written into it: when the beat ends the view
            // settles back where the player had it (it used to stay pointing at the sky)
            float basePitch = beat > 0f ? Mathf.Lerp(Pitch, _beatPitch, beat) : Pitch;

            var right = Vector3.Cross(up, _forward);
            float vp = basePitch > viewMaxDown ? viewMaxDown + (basePitch - viewMaxDown) * viewSoft : basePitch;
            ViewPitch = vp;
            var look = Quaternion.AngleAxis(vp, right) * _forward;
            var aimDir = Quaternion.AngleAxis(Pitch, right) * _forward;

            // the pivot sits over Pip's head, but in a tunnel lower than that it drops under the ceiling: from inside
            // rock every cast below starts overlapping and sees nothing, so the rig never knew it was in a tunnel
            // (eval10: 1,877 frames of the lens parked in rock, all of them in tight tunnels)
            float ph = pivotHeight;
            if (world != null && world.IsReady)
            {
                var feet = target.transform.position;
                while (ph > 0.45f && world.SampleDensity(feet + up * ph) > Shatterday.Voxel.VoxelWorld.Iso - 6) ph -= 0.15f;
            }
            // the pivot trails Pip by a few frames so hops and jetpack bursts read as motion, not a locked frame
            var pivotGoal = target.transform.position + up * ph;
            if (!_pivotInit || (pivotGoal - _pivot).sqrMagnitude > 9f) { _pivot = pivotGoal; _pivotVel = Vector3.zero; _pivotInit = true; }
            else _pivot = Vector3.SmoothDamp(_pivot, pivotGoal, ref _pivotVel, 0.055f, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
            var pivot = _pivot;

            // looking down pulls the camera in over the shoulder (the dig face stays big and the horizon stays up);
            // looking up backs it off a touch to show more sky
            float down = Mathf.InverseLerp(10f, maxPitch, basePitch);
            float upLook = Mathf.InverseLerp(0f, minPitch, basePitch);
            // (0.74 pulled the lens in over Pip's helmet as you aimed down: eval18's "high, close, top-down")
            float wantDist = distance * Mathf.Lerp(1f, 0.86f, down * down) * Mathf.Lerp(1f, 1.12f, upLook);
            if (beat > 0f) wantDist = Mathf.Lerp(wantDist, BeatBoomDist(_beatElev), beat);
            // (in a beat Pip steps further left of centre: the threat takes the middle, the air bar the bottom)
            float shBase = shoulder * Mathf.Lerp(1f, 1.25f, down);
            // (a shorter boom takes a shorter shoulder: a full 1.15 m to the side of a 2 m boom put Pip at the frame's
            // edge, over the minimap)
            float ShoulderFor(float len) => Mathf.Clamp(len / Mathf.Max(wantDist, 1f), 0.45f, 1f);
            Vector3 SideOffsetAt(float s, float len) => right * Mathf.Lerp(shBase * s * ShoulderFor(len), BeatShoulderM, beat);
            Vector3 SideOffset(float s) => SideOffsetAt(s, wantDist);
            float boomLen = wantDist;
            _sideHold -= dt;
            // the side tried first: the one the lens is on, or its own shoulder again once the hold is over
            float firstSide = _sideHold <= 0f ? 1f : _sideGoal;
            float SideCand(int j) => j == 0 ? firstSide : SideTry[j - 1];
            bool SideDup(int j) => j > 0 && Mathf.Approximately(SideTry[j - 1], firstSide);
            float pickSide = float.NaN;

            // Out in the open, a hill behind Pip swings the boom up over it (looking down a little more) instead
            // of parking the lens inside the hill: a cut-away there shows the asteroid's hollow underside. Only
            // with rock overhead (a tunnel or cave) does the camera stay back and cut a window.
            // (rock only: the Teacup's rim over Pip is not a tunnel, and can't be cut away)
            bool castCov = TerrainHit(pivotGoal, up, 14f, out float covAt, out _, false);
            bool covered = castCov || RockOverhead(pivotGoal, up);
            _covWhy = castCov ? covAt : covered ? -1f : 0f;
            Covered = covered;
            float wantLift = 0f;
            var chestS = target.transform.position + up * 0.75f;
            if (!covered)
            {
                bool clear = false, stones = false;
                Vector3 v = default;
                // the longest boom any try got before rock, for when none is clear all the way
                float bestScore = float.NegativeInfinity, bestLift = 0f, bestSide = firstSide;
                Vector3 bestV = default;
                // ore gems and loose stones are meshes, not voxels, so the rock tests see straight through them:
                // a clump of Pebblite on the crest between lens and Pip left two ear tips (this pass's 04_on_pad)
                GatherStones(chestS, wantDist + 1f);
                for (float lift = 0f; lift <= MaxBoomLift && !clear; lift += 8f)
                {
                    wantLift = lift;
                    var tryLook = Quaternion.AngleAxis(Mathf.Min(vp + lift, Mathf.Max(vp, ViewCap)), right) * _forward;
                    // at each height, slide across behind Pip before going higher (not in a beat: it frames its own)
                    for (int j = 0; j < (beat > 0.5f ? 1 : 1 + SideTry.Length) && !clear; j++)
                    {
                        if (SideDup(j)) continue;
                        float s = SideCand(j);
                        v = SideOffset(s) - tryLook * wantDist;
                        // (the voxels too: colliders bake a frame or two behind a dig, and a pit dug this second
                        // has no collider yet, so the boom stayed down and parked the lens in the pit wall)
                        // (voxels first: they're cheap, the sphere cast is not)
                        float vl = Mathf.Max(v.magnitude, 1e-4f);
                        float cl = ClearLength(pivot, v / vl, vl);
                        // (the sphere cast every time: it sees the Teacup, which the voxels don't, and it's what the
                        // pull-in below will do; scoring by the voxels alone chose a boom through the lander and the
                        // pull-in then pressed the lens onto Pip's back, this pass's second tour 13 and 14)
                        bool hitT = TerrainHit(pivot, v / vl, vl, out float hd, out _, !skyBeat);
                        // In a beat at a threat in the sky, a shorter boom beats a higher one: the lens stays low, so
                        // Pip and the threat both fit the capped lens. Lifted 16-24° over the slope or the Teacup behind
                        // Pip, it looked down on Pip and the sun went off the top, behind the crack panel (pass 82b's
                        // first two tours, 13 and 14).
                        if (skyBeat && lift < 0.1f && Mathf.Min(cl, hd) >= SkyBeatMinBoom) { cl = vl; hitT = false; }
                        if (cl >= vl && !hitT)
                        {
                            // over the stones too, as far as the normal lift goes (the top lift takes what it gets)
                            if (lift < MaxBoomLift && StonesBlock(pivot + v, chestS)) { stones = true; continue; }
                            clear = true; pickSide = s;
                        }
                        else
                        {
                            // (a little longer is worth a little lower: 8° of lift costs 0.4 m; the boom it already
                            // has gets half a metre, so two near-equal tries don't swap every frame)
                            float score = Mathf.Min(cl, hd) - lift * 0.05f;
                            if (Mathf.Approximately(lift, _openLift) && Mathf.Approximately(s, _sideGoal)) score += 0.5f;
                            if (score > bestScore) { bestScore = score; bestLift = lift; bestSide = s; bestV = v; }
                        }
                    }
                }
                if (stones && wantLift > 0f) StoneLift++;
                // Nothing clear all the way: rather than the last try (the top lift, on whatever side), take the one
                // that got furthest back before the rock, so the pull-in brings the lens in least and stays low.
                // (eval18 d1_s020, d4_s058: the boom craned to 24-38° and still pressed in to 1.4-1.6 m.)
                if (!clear && bestScore > float.NegativeInfinity)
                {
                    wantLift = bestLift; pickSide = bestSide; v = bestV;
                }
                _openLift = wantLift;
                // Still blocked at the top lift, and the pull-in would leave the lens on Pip's back: past 0.8 m Pip
                // is hidden, and short of that the frame is helmet and rock (eval16 d2_s033, a red wall and no Pip;
                // eval17 08_look_back, a wall behind Pip in a fresh pit). Crane higher first: a steep view that
                // still shows Pip beats no Pip. Only then does the pull-in get the last word.
                if (!clear)
                {
                    var vd = v / Mathf.Max(v.magnitude, 1e-4f);
                    bool roomy = !TerrainHit(pivot, vd, MinFollow, out _, out _, false) && VoxelClear(pivot, pivot + vd * MinFollow);
                    for (float lift = MaxBoomLift + 12f; !roomy && lift <= RescueLift + 0.1f; lift += 12f)
                    {
                        var tryLook = Quaternion.AngleAxis(Mathf.Min(vp + lift, Mathf.Max(vp, RescueCap)), right) * _forward;
                        var w = SideOffset(_sideGoal) - tryLook * wantDist;
                        if (!TerrainHit(pivot, w / Mathf.Max(w.magnitude, 1e-4f), w.magnitude, out _, out _, false) && VoxelClear(pivot, pivot + w)) { wantLift = lift; break; }
                    }
                }
            }
            else if (allowCutaway && beat < 0.5f && world != null && world.IsReady)
            {
                // In a tunnel: before the boom presses into the roof and a window is cut, look for it lower down,
                // looking along the tunnel at Pip's back, and to either side. A clear spot needs open air, a clear
                // boom and a clear line to Pip's chest (eval18 d3_s050: the lens sat out over the hillside above a
                // tunnel mouth and cut a hole down through the roof, all flat inside faces and far-off slope).
                bool found = false;
                float liftTop = Mathf.Max(vp, ViewCap);
                // one lens spot: open air, a clear boom, a clear line to Pip's chest
                bool TryLens(float bp, float s, float bl)
                {
                    var tl = Quaternion.AngleAxis(bp, right) * _forward;
                    var lens = pivot + SideOffsetAt(s, bl) - tl * bl;
                    if (world.SampleDensity(lens) > Shatterday.Voxel.VoxelWorld.Iso - 4) return false;
                    if (!VoxelClear(pivot, lens) || !VoxelClear(chestS, lens)) return false;
                    var vv = lens - pivot; float vl = vv.magnitude;
                    if (vl > 1e-3f && TerrainHit(pivot, vv / vl, vl, out _, out _, false)) return false;
                    wantLift = bp - vp; pickSide = s; boomLen = bl;
                    return true;
                }
                for (float drop = 0f; drop <= MaxBoomDrop + 0.1f && !found; drop += 8f)
                {
                    if (drop > 0f && vp - (drop - 8f) <= -6f) break;   // the last try was already at the floor
                    float bp = Mathf.Max(vp - drop, -6f);
                    for (int j = 0; j < 1 + SideTry.Length && !found; j++)
                    {
                        if (SideDup(j)) continue;
                        // the whole boom, or a shorter one that still clears the cut-away's distance
                        for (int di = 0; di < 2 && !found; di++)
                            found = TryLens(bp, SideCand(j), di == 0 ? wantDist : cutawayDistance + 0.4f);
                    }
                }
                // A shaft dug down at a slant rises behind Pip: the lens can follow it up the bore, to the lift cap.
                // (Only drops were tried, so a slanted shaft cut a window in 18% of eval19's frames: d5_s083's ring
                // round Pip behind a big blurred wall.)
                for (float lift = 8f; lift <= 16.1f && !found; lift += 8f)
                {
                    float bp = Mathf.Min(vp + lift, liftTop);
                    if (bp <= vp + lift - 8f) break;                      // already at the cap
                    for (int j = 0; j < 1 + SideTry.Length && !found; j++)
                    {
                        if (SideDup(j)) continue;
                        for (int di = 0; di < 2 && !found; di++)
                            found = TryLens(bp, SideCand(j), di == 0 ? wantDist : cutawayDistance + 0.4f);
                    }
                }
                // Then a shorter boom: the lens comes in along the bore behind Pip, as close as 1.7 m, before any
                // window is cut. (Close in, the lens widens and the view tips so Pip's whole body still fits.)
                for (int li = 0; li < TunnelShortLens.Length && !found; li++)
                {
                    float bl = TunnelShortLens[li];
                    if (bl >= wantDist - 0.1f) continue;
                    float last = float.NaN;
                    for (int pi = 0; pi < TunnelPitchTry.Length && !found; pi++)
                    {
                        float off = TunnelPitchTry[pi];
                        float bp = off < 0f ? Mathf.Max(vp + off, -6f) : off > 0f ? Mathf.Min(vp + off, liftTop) : vp;
                        if (pi > 0 && (Mathf.Abs(bp - vp) < 0.5f || Mathf.Approximately(bp, last))) continue;
                        last = bp;
                        for (int j = 0; j < 1 + SideTry.Length && !found; j++)
                        {
                            if (SideDup(j)) continue;
                            found = TryLens(bp, SideCand(j), bl);
                        }
                    }
                }
            }
            // the boom's length: in at once, back out gently (a tunnel opening up)
            _boomLen = _boomLen < 0f || boomLen < _boomLen ? boomLen : Mathf.Lerp(_boomLen, boomLen, 1f - Mathf.Exp(-3f * dt));
            // the side: hold a slid-across lens a moment, so it doesn't hop between shoulders frame to frame
            if (!float.IsNaN(pickSide) && !Mathf.Approximately(pickSide, _sideGoal))
            {
                if (!Mathf.Approximately(pickSide, 1f)) _sideHold = SideHoldSeconds;
                _sideGoal = pickSide;
            }
            _shoulderK = Mathf.SmoothDamp(_shoulderK, beat > 0.5f ? 1f : _sideGoal, ref _shoulderVel, 0.3f, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
            var shoulderOffset = SideOffsetAt(_shoulderK, _boomLen);
            // (a drop into a tunnel comes in quickly: the roof is in the way meanwhile)
            _boomLift = Mathf.Lerp(_boomLift, wantLift, 1f - Mathf.Exp((wantLift > _boomLift ? -10f : covered ? -8f : -2.5f) * dt));
            if (_boomLift > 0.05f)
            {
                float cap = Mathf.Lerp(ViewCap, RescueCap, Mathf.InverseLerp(MaxBoomLift, RescueLift, _boomLift));
                vp = Mathf.Min(vp + _boomLift, Mathf.Max(vp, cap));
                ViewPitch = vp;
                look = Quaternion.AngleAxis(vp, right) * _forward;
            }
            else if (_boomLift < -0.05f)
            {
                vp = Mathf.Max(vp + _boomLift, -6f);
                ViewPitch = vp;
                look = Quaternion.AngleAxis(vp, right) * _forward;
            }
            var desired = pivot + shoulderOffset - look * _boomLen;

            // collision pull-in (sphere cast from pivot toward desired camera spot) — rock only
            var castStart = pivot;
            var dir = desired - castStart;
            float want = dir.magnitude;
            float dist = want;
            bool cut = false;
            if (TerrainHit(castStart, dir / Mathf.Max(want, 1e-4f), want, out var hitDist, out bool hitProp, true)
                && !(hitProp && (hitDist < PropPullMin || skyBeat) && !TerrainHit(castStart, dir / Mathf.Max(want, 1e-4f), want, out _, out _, false)))
            {
                // (a prop that would pull the lens right onto Pip's back is passed through instead: the Teacup fades,
                // and the frame keeps Pip rather than going empty)
                dist = Mathf.Max(minDistance, hitDist - 0.05f);
                // rock in the way in a tunnel: stay back and cut a window through it instead (a prop, never: the lens
                // always comes in front of the Teacup)
                if (allowCutaway && covered && !hitProp)
                {
                    float cd = Mathf.Min(want, cutawayDistance);
                    if (cd > dist) { dist = cd; cut = true; }
                }
            }
            _currentDist = dist < _currentDist ? dist : Mathf.Lerp(_currentDist, dist, 1f - Mathf.Exp(-6f * dt));
            var pos = castStart + dir.normalized * _currentDist;
            // the pull-in itself on Pip's back out in the open (a wall right behind Pip, the boom lift still rising
            // to meet it): crane up instead, as the slides below do
            if (!covered && _currentDist < 0.8f && _cineWeight < 0.5f
                && Crane(pivot, shoulderOffset, right, MinFollow + 0.4f, ref vp, ref pos, ref look)) { _currentDist = MinFollow + 0.4f; ViewPitch = vp; }
            // The worst case: a wall right behind Pip, no side or lift clear, and the pull-in has left the lens on Pip's
            // back (0.6 m, Pip hidden: the smoke tour's 08_look_back a few metres down a pit, the bot's d1_s018).
            // Stay back and cut a window through the wall, as in a tunnel; the cut faces draw as lit rock (pass 82).
            // (Not for the Teacup: the lens always comes in front of it. Not in a scripted shot. In a beat too, since
            // pass 92: with the lift held to 38° a beat's boom in a pit pressed in onto Pip's back, and a section cut
            // leaves no hole to frame round. Pass 92's bot_s3b lost Pip in 14% of its beat frames, the pebble-shower
            // warning on a ramp down to a curio.)
            // (once cut, it holds until the boom would clear 1.5 m, so a pull-in hovering near 1 m doesn't flicker)
            float wallBelow = _walled ? WallWindowBelow + 0.5f : WallWindowBelow;
            _walled = false;
            if (!covered && allowCutaway && !hitProp && _cineWeight < 0.5f && _currentDist < wallBelow)
            {
                float wd = Mathf.Min(want, WallWindowDist);
                if (wd > _currentDist + 0.2f)
                {
                    _currentDist = wd; pos = castStart + dir.normalized * wd;
                    cut = true; _walled = true; _cutBlend = Mathf.Max(_cutBlend, 0.6f);
                }
            }
            // the aim ray: from the lens while the view follows the aim, from over Pip's shoulder once the view
            // has stopped tilting (a lens-origin ray would then land behind Pip)
            // (fixed at the old 16°-34°: the boom's lower knee is no reason for the aim to move)
            float fromShoulder = Mathf.InverseLerp(16f, 34f, Pitch);
            // last word: the lens itself must never sit in rock. Colliders bake a frame or two behind a dig and the
            // sphere cast can't see rock it starts inside, so probe the voxels. In rock: cut a window instantly if we
            // may, otherwise slide in toward Pip until clear.
            _closeWhy = 0;
            if (world != null && world.IsReady && world.SampleDensity(pos) > Shatterday.Voxel.VoxelWorld.Iso)
            {
                if (allowCutaway && (covered || _walled)) { cut = true; _cutBlend = Mathf.Max(_cutBlend, 0.5f); }
                else
                {
                    // out in the open (a pit, a hill behind Pip): swing up over the rock first, then slide in toward
                    // Pip. A cut window here fills the frame with the hill's hollow inside (eval11 d5_s059), so it is
                    // the last resort, not the second.
                    bool found = false;
                    for (float lift = 8f; lift <= MaxBoomLift + 0.1f && !found; lift += 8f)
                    {
                        float lp = Mathf.Min(vp + lift, Mathf.Max(vp, ViewCap));
                        var lk = Quaternion.AngleAxis(lp, right) * _forward;
                        var p = pivot + shoulderOffset - lk * _currentDist;
                        if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso - 4 && VoxelClear(pivot, p))
                        {
                            // keep the lift, so the next frame starts up here instead of back in the wall
                            _boomLift = Mathf.Min(MaxBoomLift, _boomLift + (lp - vp));
                            pos = p; look = lk; vp = lp; ViewPitch = vp;
                            found = true;
                        }
                    }
                    var d = dir.normalized;
                    float d0 = _currentDist;
                    for (float k = _currentDist; !found && k > MinFollow; k -= 0.25f)
                    {
                        var p = castStart + d * k;
                        if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso) { pos = p; _currentDist = k; found = true; _closeWhy = 1; }
                    }
                    // (no room short of Pip's back: crane up steeper before the slide hides Pip)
                    if (!found && Crane(pivot, shoulderOffset, right, Mathf.Max(d0, MinFollow + 0.4f), ref vp, ref pos, ref look)) { _currentDist = Mathf.Max(d0, MinFollow + 0.4f); ViewPitch = vp; found = true; }
                    // (no room short of Pip's back and no crane: a window through the wall, not the lens on Pip)
                    if (!found && allowCutaway && _cineWeight < 0.5f)
                    {
                        float wd = Mathf.Clamp(d0, MinFollow + 0.4f, WallWindowDist);
                        pos = castStart + d * wd; _currentDist = wd;
                        cut = true; _walled = true; _cutBlend = Mathf.Max(_cutBlend, 0.6f); found = true;
                    }
                    for (float k = Mathf.Min(_currentDist, MinFollow); !found && k > minDistance; k -= 0.25f)
                    {
                        var p = castStart + d * k;
                        if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso) { pos = p; _currentDist = k; found = true; _closeWhy = 1; }
                    }
                    if (!found && allowCutaway) { cut = true; _cutBlend = Mathf.Max(_cutBlend, 0.5f); }
                }
            }
            // A cut closes only once the lens sees Pip's chest without it. Closing while the lens was still easing out of
            // a tunnel brought the rock back in front of Pip for a fifth of a second (pass 92's 5-day bot: cutHiddenPct).
            if (!cut && _cutBlend > 0.01f && allowCutaway && _cineWeight < 0.5f && world != null && world.IsReady
                && !VoxelClear(target.transform.position + up * 0.75f, pos))
                cut = true;
            // Pip behind a ridge: the boom is clear from the pivot over Pip's head, yet the line from the lens down
            // to Pip's chest crosses rock (eval13 d3_s041: a hill filled the frame and Pip was nowhere). Slide in
            // until Pip is in sight. (Not while cutting a window: the cut-away clears that line itself.)
            if (!cut && world != null && world.IsReady)
            {
                var chest = target.transform.position + up * 0.75f;
                if (!VoxelClear(chest, pos))
                {
                    var bd = pos - castStart;
                    float bl = bd.magnitude;
                    if (bl > 1e-3f)
                    {
                        bd /= bl;
                        bool seen = false;
                        for (float k = bl - 0.3f; k > MinFollow; k -= 0.3f)
                        {
                            var p = castStart + bd * k;
                            if (VoxelClear(chest, p)) { pos = p; _currentDist = k; seen = true; _closeWhy = 2; break; }
                        }
                        // sliding on in would put the lens on Pip's back and hide Pip (eval16 d2_s033; d1_s023 in
                        // this pass's own bot run): crane up over the ridge first
                        if (!seen && Crane(pivot, shoulderOffset, right, bl, ref vp, ref pos, ref look)) { _currentDist = bl; ViewPitch = vp; seen = true; }
                        // (and past that a window through the ridge, rather than the lens on Pip's back)
                        if (!seen && allowCutaway && _cineWeight < 0.5f && beat < 0.5f)
                        {
                            float wd = Mathf.Clamp(bl, MinFollow + 0.4f, WallWindowDist);
                            pos = castStart + bd * wd; _currentDist = wd;
                            cut = true; _walled = true; _cutBlend = Mathf.Max(_cutBlend, 0.6f); seen = true;
                        }
                        for (float k = Mathf.Min(bl, MinFollow); !seen && k > minDistance; k -= 0.3f)
                        {
                            var p = castStart + bd * k;
                            if (VoxelClear(chest, p)) { pos = p; _currentDist = k; seen = true; _closeWhy = 2; }
                        }
                    }
                }
            }
            if (_currentDist < 0.8f && _cineWeight < 0.5f) { if (_closeWhy == 1) CloseRock++; else if (_closeWhy == 2) CloseRidge++; else ClosePull++; }
            // a window that has to open with rock already between the lens and Pip opens at once: fading it in over
            // a fifth of a second filmed a bare wall with Pip somewhere behind it (this pass's bot, d2_s033)
            if (cut && _cutBlend < 0.6f && world != null && world.IsReady && !VoxelClear(target.transform.position + up * 0.75f, pos))
                _cutBlend = 0.6f;
            _cutBlend = Mathf.MoveTowards(_cutBlend, cut ? 1f : 0f, dt * (cut ? 5f : 2.5f));
            AimOrigin = Vector3.Lerp(pos, pivot + right * shoulder * 0.35f * Mathf.Clamp(_shoulderK, -1f, 1f), fromShoulder);
            AimDir = aimDir;

            // shake
            if (_shake > 0.001f)
            {
                _shakeOffset = Random.insideUnitSphere * _shake * 0.25f;
                _shake = Mathf.MoveTowards(_shake, 0, dt * 2.5f);
            }
            else _shakeOffset = Vector3.zero;

            // kick spring (stiff, well damped)
            _kickVel += (-_kick * 260f - _kickVel * 24f) * Mathf.Min(dt, 0.05f);
            _kick += _kickVel * Mathf.Min(dt, 0.05f);
            // (pulled in close, Pip's legs dropped under the air bar, eval13 d3_s043, d4_s064: a fixed 14° tip down as
            // the boom shortened. The safe zone below now solves that exactly, from Pip's feet and ear tips.)
            // speed widens the lens a little (jetpack bursts, falls), and a beat a lot more: the event and Pip share
            // the frame (worked out here, before the two-shot, which solves against the lens it will really have).
            // Play itself is a touch wider (the hole reads round Pip), and a lens pulled in close widens more, so
            // Pip's whole body fits between the air bar and the top panels instead of filling the frame.
            float fovNow = _baseFov > 0 ? _baseFov : 64f;
            if (_cam && _baseFov > 0)
            {
                float speed = target.Velocity.magnitude;
                float kick = Mathf.Clamp01((speed - 6f) / 10f) * 7f + (target.Jetting ? 2f : 0f);
                _fovKick = Mathf.Lerp(_fovKick, kick, 1f - Mathf.Exp(-3f * dt));
                float bw = beat * beat * (3f - 2f * beat);
                float closeW = CloseFovAdd * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(CloseFovFar, CloseFovNear, _currentDist));
                _closeFov = Mathf.Lerp(_closeFov, closeW, 1f - Mathf.Exp((closeW > _closeFov ? -14f : -4f) * dt));
                fovNow = _baseFov + _fovKick + (DigFovAdd + _closeFov) * (1f - bw) + (BeatFovAdd + _beatFovExtra) * bw;
                fovNow = Mathf.Min(fovNow, _baseFov + BeatFovAdd + BeatFovMore);   // never wider than the beat lens
            }
            // the skyline: tilt the view up until the rim, ridge or horizon ahead is SkyY up the frame, as far as
            // Pip's chest may go down toward PipFloorY. (A beat solves its own view below, a scripted shot owns it.)
            float halfFov = 0.5f * fovNow;
            float skyEl = float.NaN;
            if (_cineWeight < 0.999f && world != null && world.IsReady) skyEl = Skyline(pos, _forward, up);
            {
                float adj = 0f;
                float theta0 = Elev(look, up);
                if (!float.IsNaN(skyEl) && beat < 0.999f)
                {
                    float T = Mathf.Tan(halfFov * Mathf.Deg2Rad);
                    float wantT = AtY(skyEl, SkyY, T);
                    if (wantT > theta0)
                    {
                        // (and never so far that Pip's feet drop under the bottom prompts)
                        float hiT = Mathf.Min(AtY(Elev(target.transform.position + up * BeatPipPoint - pos, up), PipFloorY, T),
                            AtY(Elev(target.transform.position - pos, up), SafeZone.yMin + SafeEdge, T));
                        adj = Mathf.Clamp(Mathf.Min(wantT, hiT) - theta0, 0f, MaxSkyLift);
                    }
                }
                _skyAdj = Mathf.Lerp(_skyAdj, adj, 1f - Mathf.Exp(-4f * dt));
                if (_skyAdj > 0.05f) look = Quaternion.AngleAxis(-_skyAdj, right) * look;
            }
            // The safe zone and the pitch clamp. Pip's whole body, feet to ear tips, stays between the air bar and
            // the bottom prompts and the top panels (eval19: Pip's head under the "Pouch nearly full" banner, d3_s046;
            // legs under the air bar, d5_s074, d5_s091), and the view looks no more than MaxDown below Pip's horizon
            // (eval19 "looks straight down on Pip's back", d5_s077 at 52°, d5_s088 at 45°). The lander standing just
            // over the skyline comes down out from behind the top panels (d4_s058, d4_s062) as far as Pip allows.
            // Pip's feet win over everything: a steep view of Pip beats no Pip. (A beat solves its own, the same way.)
            if (_cineWeight < 0.999f && beat < 0.999f)
            {
                float T = Mathf.Tan(halfFov * Mathf.Deg2Rad);
                float th = Elev(look, up);
                var feetP = target.transform.position;
                float hiF = AtY(Elev(feetP - pos, up), SafeZone.yMin + SafeEdge, T);              // tilt up past this: feet drop under it
                float loE = AtY(Elev(feetP + up * PipTop - pos, up), SafeZone.yMax - SafeEdge, T); // down past this: ears rise over it
                float wish = Mathf.Max(th, -(_boomLift > MaxBoomLift + 1f ? MaxDownRescue : MaxDown));
                float landT = LanderTheta(pos, look, up, T, th);
                if (!float.IsNaN(landT)) wish = Mathf.Max(wish, Mathf.Min(landT, th + LanderMaxTilt));
                _safeAdj = Mathf.Lerp(_safeAdj, wish - th, 1f - Mathf.Exp(-8f * dt));
                float fin = loE <= hiF ? Mathf.Clamp(th + _safeAdj, loE, hiF) : 0.5f * (loE + hiF);
                if (Mathf.Abs(fin - th) > 0.01f) look = Quaternion.AngleAxis(th - fin, right) * look;
            }
            else _safeAdj = 0f;
            // the two-shot: the beat owns the view direction outright, solved from where the lens really is (a
            // boom lifted over a pit rim, or the close-up tip, used to pitch it back down: eval15 tour)
            if (beat > 0.001f)
            {
                var chest = target.transform.position + up * BeatPipPoint;
                float theta = TwoShotTheta(pos, chest, _beatTarget(), _forward, up, fovNow, out float moreFov, out float bLo, out float bHi);
                float sk = 1f - Mathf.Exp(-8f * dt);
                _beatTheta = _beatThetaSet ? Mathf.Lerp(_beatTheta, theta, sk) : theta;
                // (the easing lags a swinging boom: Pip's bounds hold on every frame, not only once it settles)
                _beatTheta = Mathf.Clamp(_beatTheta, bLo, bHi);
                _beatThetaSet = true;
                _beatFovExtra = Mathf.MoveTowards(_beatFovExtra, moreFov, dt * 10f);
                look = Vector3.Slerp(look, Quaternion.AngleAxis(-_beatTheta, right) * _forward, beat).normalized;
            }
            else _beatFovExtra = Mathf.MoveTowards(_beatFovExtra, 0f, dt * 10f);
            var gpPos = pos + _shakeOffset + _kick;
            var gpRot = Quaternion.LookRotation(look, up);

            // blend toward a scripted shot
            if (!_cineHeld && _cineWeight > 0f) _cineWeight = Mathf.MoveTowards(_cineWeight, 0f, dt / _cineRelease);
            _rigPos = gpPos;
            if (_cineWeight > 0.001f)
            {
                float w = _cineWeight * _cineWeight * (3f - 2f * _cineWeight);
                var cRot = Quaternion.LookRotation(_cineLook - _cinePos, _cineUp);
                var bPos = Vector3.Lerp(gpPos, _cinePos + _shakeOffset, w);
                // a shot easing back into the follow camera glides along the line between the two lenses, and that
                // line can pass behind a ridge the follow lens itself sees over (the smoke tour's 04_on_pad: a rock
                // knoll and the ghosted cup, no Pip). Where the glide loses Pip and the follow lens has Pip, cut
                // straight to the follow lens.
                if (!_cineHeld && world != null && world.IsReady)
                {
                    var chestB = target.transform.position + up * BeatPipPoint;
                    if (!VoxelClear(chestB, bPos) && VoxelClear(chestB, gpPos)) { _cineWeight = 0f; w = 0f; }
                }
                if (w > 0f)
                {
                    gpPos = bPos;
                    gpRot = Quaternion.Slerp(gpRot, cRot, w);
                }
            }
            // the very last word: shake, the kick spring and a scripted shot all move the lens after the rock checks
            // above, and any of them can tip it into a wall. If the final spot is in rock with no cut-away showing,
            // slide it toward what it looks at until it's clear (and count why, for the play bot).
            if (world != null && world.IsReady && _cutBlend * (1f - _cineWeight) < 0.05f
                && world.SampleDensity(gpPos) > Shatterday.Voxel.VoxelWorld.Iso)
            {
                if (_cineWeight > 0.01f) GuardCine++;
                else if (world.SampleDensity(pos) > Shatterday.Voxel.VoxelWorld.Iso) GuardLens++;
                else GuardOffset++;
                var aim = _cineWeight > 0.5f ? _cineLook : pivot;
                var step = aim - gpPos;
                float sl = step.magnitude;
                if (sl > 1e-3f)
                {
                    step /= sl;
                    for (float k = 0.2f; k < sl - 0.3f; k += 0.2f)
                        if (world.SampleDensity(gpPos + step * k) <= Shatterday.Voxel.VoxelWorld.Iso - 4) { gpPos += step * (k + 0.1f); GuardFixed++; break; }
                }
            }
            transform.SetPositionAndRotation(gpPos, gpRot);

            // the crosshair goes where the aim ray meets rock on screen (the HUD reads it back from ViewPitch)
            {
                AimPoint = MarchAim(AimOrigin, AimDir, target.transform.position + up * 0.8f, out bool aimHit);
                HasAimPoint = aimHit;
                var lp = Quaternion.Inverse(gpRot) * (AimPoint - gpPos);
                ViewPitch = lp.z > 0.2f ? Pitch + Mathf.Atan(lp.y / lp.z) * Mathf.Rad2Deg : Pitch;
            }
            // what the lens showed, for the play bot (gameplay only, not scripted shots)
            LensPitch = -Mathf.Asin(Mathf.Clamp(Vector3.Dot(gpRot * Vector3.forward, up), -1f, 1f)) * Mathf.Rad2Deg;
            SkyInFrame = !float.IsNaN(skyEl) && skyEl < -LensPitch + halfFov - 1f;
            var body = BodyRect(gpPos, gpRot, fovNow, out var chestV);
            PipScreenRect = body;
            if (_cineWeight < 0.5f && controlsEnabled)
            {
                ViewFrames++; ViewPitchSum += LensPitch;
                if (LensPitch > 30f) SteepFrames++;
                if (LensPitch > 40f) Steep40Frames++;
                if (SkyInFrame) SkyFrames++;
                if (_cutBlend > 0.5f)
                {
                    CutFrames++;
                    if (CutLeavesRock(gpPos, pivot, up, _cutBlend * (1f - _cineWeight)))
                    {
                        CutHiddenFrames++;
                        if (!_cutRockLogged && _cutRockLogs < 30 && Application.isBatchMode)
                        {
                            _cutRockLogged = true; _cutRockLogs++;
                            Debug.Log($"[SHATTERDAY] cam: cut leaves rock in front of Pip (want {cut}, beat {beat:0.0}) " + Describe());
                        }
                    }
                }
                if (_boomLift < -1f) DropFrames++;
                if (_shoulderK < 0.6f) SideFrames++;
                bool safe = body.width > 0f && !TooClose && InSafe(body);
                if (safe) SafeFrames++;
                if (body.width > 0f)
                {
                    if (body.yMin < SafeZone.yMin) FeetLowFrames++;
                    if (body.yMax > SafeZone.yMax) TopHighFrames++;
                    if (body.xMin < SafeZone.xMin || body.xMax > SafeZone.xMax) SideOutFrames++;
                }
                PipXSum += chestV.x; PipYSum += chestV.y;
                // the camera's own cost this frame, search, clamps and counts (the bot's camMsAvg / camMsMax)
                double camMs = (System.Diagnostics.Stopwatch.GetTimestamp() - camT0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                CamMsSum += camMs;
                if (camMs > CamMsMax) CamMsMax = camMs;
                if (camMs > 1.0) CamSlowFrames++;
                if (beat > 0.5f)
                {
                    BeatViewFrames++;
                    if (safe) BeatSafeFrames++;
                    else if (!_beatLogged && Application.isBatchMode) { _beatLogged = true; Debug.Log("[SHATTERDAY] cam: beat out of the safe zone " + Describe()); }
                }
                else if (beat <= 0f) _beatLogged = false;
                if (_cutBlend < 0.05f) _cutRockLogged = false;
            }

            // in a tunnel or cutting a window, the terrain draws its inside faces as a solid rock section
            // (out in the open, culling stays on: no extra cost)
            bool caps = covered || _cutBlend > 0.01f;
            if (caps != _capsOn)
            {
                _capsOn = caps;
                Shatterday.Visual.Mats.Terrain.SetFloat(CullId, caps ? 0f : 2f);
            }

            if (_cam && _baseFov > 0) _cam.fieldOfView = fovNow;

            Shader.SetGlobalVector(CutCamId, new Vector4(transform.position.x, transform.position.y, transform.position.z, _cutBlend * (1f - _cineWeight)));
            // (.w: how far from the lens, along the line to the pivot, the section cut lies. It was the radius of a
            // cone round the sightline, which read as a porthole through a wall behind a huge blurred foreground,
            // eval19 d5_s083.)
            float section = SectionAt(transform.position, pivot, up, out _);
            Shader.SetGlobalVector(CutPipId, new Vector4(pivot.x, pivot.y, pivot.z, section));

            // in a beat the lens is wide: props in the frame's outer bands go (the beacon at the edge of 13 and 14)
            if (beat > 0.5f && _cam)
            {
                fader.edgeDist = BeatEdgeFadeDist; fader.edgeFwd = transform.forward; fader.edgeRight = transform.right;
                fader.edgeTanH = Mathf.Tan(0.5f * _cam.fieldOfView * Mathf.Deg2Rad) * _cam.aspect;
            }
            else fader.edgeDist = 0f;
            fader.Tick(transform.position, _cineWeight > 0.5f ? _cineLook : pivot, 0.2f, dt, fadeKeep);
        }

        /// <summary>Pip's body (feet and ear tips, shoulders at chest and feet) in the frame of a lens at
        /// <paramref name="lens"/> turned <paramref name="rot"/> with vertical field of view <paramref name="fov"/>, as
        /// viewport fractions; empty if any of it is behind the lens. <paramref name="chestV"/> is the chest.</summary>
        Rect BodyRect(Vector3 lens, Quaternion rot, float fov, out Vector2 chestV)
        {
            chestV = new Vector2(0.5f, -1f);
            if (!target) return Rect.zero;
            var up = target.Up;
            var feet = target.transform.position;
            var inv = Quaternion.Inverse(rot);
            float ty = Mathf.Tan(0.5f * fov * Mathf.Deg2Rad), tx = ty * (_cam ? _cam.aspect : 16f / 9f);
            var side = rot * Vector3.right * PipHalfW;
            float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
            bool behind = false;
            void Add(Vector3 w)
            {
                var l = inv * (w - lens);
                if (l.z < 0.05f) { behind = true; return; }
                float x = 0.5f + 0.5f * l.x / (l.z * tx), y = 0.5f + 0.5f * l.y / (l.z * ty);
                if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
            }
            var chest = feet + up * 0.75f;
            Add(feet + side); Add(feet - side); Add(feet + up * PipTop); Add(chest + side); Add(chest - side);
            {
                var l = inv * (chest - lens);
                if (l.z > 0.05f) chestV = new Vector2(0.5f + 0.5f * l.x / (l.z * tx), 0.5f + 0.5f * l.y / (l.z * ty));
            }
            return behind ? Rect.zero : Rect.MinMaxRect(x0, y0, x1, y1);
        }

        /// <summary>Where the section cut lies: metres from <paramref name="lens"/> along the line to
        /// <paramref name="piv"/> (<paramref name="ax"/>), through the floor <see cref="CutBehindPip"/> behind Pip's heels.</summary>
        float SectionAt(Vector3 lens, Vector3 piv, Vector3 up, out Vector3 ax)
        {
            var axv = piv - lens;
            float axL = axv.magnitude;
            ax = axL > 1e-4f ? axv / axL : _forward;
            if (axL <= 0.1f) return 0.05f;
            var flat = Vector3.ProjectOnPlane(ax, up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(_forward, up);
            var heel = target.transform.position - flat.normalized * CutBehindPip;
            // (a lens below Pip's chest looks up, and a plane through the heel point leans away from Pip: then it goes
            // through the same point at chest height, so rock at Pip's back goes there too)
            float t = Mathf.Max(Vector3.Dot(heel - lens, ax), Vector3.Dot(heel + up * 0.75f - lens, ax));
            return Mathf.Max(t, 0.05f);
        }

        /// <summary>The cut is open (<paramref name="open"/>, as the shader gets it) and rock is still left between the
        /// lens and Pip's chest, past the section: Pip behind a wall in spite of the cut (the bot's cutHiddenPct).</summary>
        bool CutLeavesRock(Vector3 lens, Vector3 piv, Vector3 up, float open)
        {
            if (world == null || !world.IsReady || !target) return false;
            float sec = SectionAt(lens, piv, up, out var ax) * Mathf.Clamp01(open * 1.25f);
            var chest = target.transform.position + up * 0.75f;
            var d = chest - lens;
            float dl = d.magnitude;
            if (dl < 0.5f) return false;
            d /= dl;
            float c = Vector3.Dot(d, ax);
            float k0 = c > 0.05f ? Mathf.Min(sec / c, dl) : 0f;
            // (stop 0.4 m short of the chest: the capsule keeps rock out of that)
            for (float k = k0 + 0.05f; k < dl - 0.4f; k += 0.25f)
                if (world.SampleDensity(lens + d * k) > Shatterday.Voxel.VoxelWorld.Iso) return true;
            return false;
        }

        static bool InSafe(Rect r) => r.xMin >= SafeZone.xMin && r.xMax <= SafeZone.xMax && r.yMin >= SafeZone.yMin && r.yMax <= SafeZone.yMax;

        /// <summary>The bot's safe-zone counts as one JSON object (the share of gameplay frames with Pip's body wholly
        /// in the safe zone, feet under it, ears over it, a shoulder past its sides, the lens over 40° down, Pip's
        /// average chest position, and the safe share in beats).</summary>
        public string SafeJson()
        {
            float vf = Mathf.Max(1, ViewFrames), bf = Mathf.Max(1, BeatViewFrames);
            string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            return $"{{\"frames\": {ViewFrames}, \"safePct\": {F(100.0 * SafeFrames / vf)}, \"feetLowPct\": {F(100.0 * FeetLowFrames / vf)}, \"topHighPct\": {F(100.0 * TopHighFrames / vf)}, \"sideOutPct\": {F(100.0 * SideOutFrames / vf)}, \"steep40Pct\": {F(100.0 * Steep40Frames / vf)}, \"pipX\": {F(PipXSum / vf)}, \"pipY\": {F(PipYSum / vf)}, \"beatFrames\": {BeatViewFrames}, \"beatSafePct\": {F(100.0 * BeatSafeFrames / bf)}, \"camMsAvg\": {F(CamMsSum / vf)}, \"camMsMax\": {F(CamMsMax)}, \"camOver1msPct\": {F(100.0 * CamSlowFrames / vf)}, \"cutFrames\": {CutFrames}, \"cutHiddenPct\": {F(100.0 * CutHiddenFrames / Mathf.Max(1, CutFrames))}, \"zone\": [{F(SafeZone.xMin)}, {F(SafeZone.yMin)}, {F(SafeZone.xMax)}, {F(SafeZone.yMax)}]}}";
        }

        /// <summary>Elevation (degrees, up positive) of <paramref name="d"/> in the plane of the boom's forward and
        /// <paramref name="up"/>: with no roll, a point's height in the frame depends on this alone.</summary>
        float Elev(Vector3 d, Vector3 up) => Mathf.Atan2(Vector3.Dot(d, up), Vector3.Dot(d, _forward)) * Mathf.Rad2Deg;

        /// <summary>The view elevation that puts a point at elevation <paramref name="phi"/> at height
        /// <paramref name="y"/> of the frame (0 bottom, 1 top), for a lens with tan(fov/2) = <paramref name="T"/>.</summary>
        static float AtY(float phi, float y, float T) => phi - Mathf.Atan((2f * y - 1f) * T) * Mathf.Rad2Deg;

        /// <summary>The view elevation that brings the lander's top down to <see cref="LanderTopY"/> of the frame, out
        /// from behind the top panels, or NaN when it needn't move: no lander, too near or too far, off to the side,
        /// already low enough, or wholly above the frame (it isn't chased).</summary>
        float LanderTheta(Vector3 lens, Vector3 look, Vector3 up, float T, float th)
        {
            if (Blockers.Count == 0) return float.NaN;
            // the lander's body box (ShiftController): its foot on the pad, its top level with the cup's
            BoxCollider box = null;
            foreach (var c in Blockers)
                if (c is BoxCollider bc && bc && bc.enabled && bc.gameObject.activeInHierarchy) { box = bc; break; }
            if (!box) return float.NaN;
            var bt = box.transform;
            Vector3 baseW = bt.position, topW = bt.TransformPoint(box.center + Vector3.up * (0.5f * box.size.y));
            var d = 0.5f * (baseW + topW) - lens;
            float dl = d.magnitude;
            if (dl < 3f || dl > LanderReach) return float.NaN;
            // in front, and across the frame (a little past its sides counts: the cup is wide)
            var rot = Quaternion.LookRotation(look, up);
            var l = Quaternion.Inverse(rot) * d;
            float aspect = _cam ? _cam.aspect : 16f / 9f;
            if (l.z < 1f || Mathf.Abs(l.x) > l.z * T * aspect * 1.15f) return float.NaN;
            float pTop = Elev(topW - lens, up), pBase = Elev(baseW - lens, up);
            float yTop = 0.5f + 0.5f * Mathf.Tan((pTop - th) * Mathf.Deg2Rad) / T;
            float yBase = 0.5f + 0.5f * Mathf.Tan((pBase - th) * Mathf.Deg2Rad) / T;
            if (yTop <= LanderTopY || yBase >= 0.97f) return float.NaN;
            return AtY(pTop, LanderTopY, T);
        }

        /// <summary>The lowest elevation (degrees, in the boom's forward/up plane) at which a ray from
        /// <paramref name="from"/> gets past the rock ahead into open sky, or NaN if none up to 40° does (a tunnel,
        /// a deep shaft). Coarse steps, then a short bisection.</summary>
        float Skyline(Vector3 from, Vector3 fwd, Vector3 up)
        {
            if (world.SampleDensity(from) > Shatterday.Voxel.VoxelWorld.Iso) return float.NaN;
            float prev = float.NaN;
            for (float e = -30f; e <= 40.1f; e += 7f)
            {
                if (RayEscapes(from, fwd, up, e))
                {
                    if (float.IsNaN(prev)) return e;
                    float a = prev, b = e;
                    for (int k = 0; k < 3; k++) { float m = 0.5f * (a + b); if (RayEscapes(from, fwd, up, m)) b = m; else a = m; }
                    return b;
                }
                prev = e;
            }
            return float.NaN;
        }

        /// <summary>A ray at <paramref name="elev"/> degrees meets no rock for 70 m (the rock is 112 m across, so it
        /// has cleared the horizon by then). 1 m steps through the voxels: ~70 samples for one that escapes.</summary>
        bool RayEscapes(Vector3 from, Vector3 fwd, Vector3 up, float elev)
        {
            float r = elev * Mathf.Deg2Rad;
            var d = fwd * Mathf.Cos(r) + up * Mathf.Sin(r);
            for (float k = 0.6f; k < 70f; k += 1f)
                if (world.SampleDensity(from + d * k) > Shatterday.Voxel.VoxelWorld.Iso) return false;
            return true;
        }

        /// <summary>Where the aim ray meets rock, marched through the voxels from level with Pip (rock behind Pip
        /// never counts, as in MiningTool), or a point 25 m along it.</summary>
        Vector3 MarchAim(Vector3 ro, Vector3 rd, Vector3 pipChest, out bool hit)
        {
            hit = false;
            if (rd.sqrMagnitude < 0.5f) return ro + transform.forward * 25f;
            float t0 = Mathf.Max(0f, Vector3.Dot(pipChest - ro, rd) - 0.5f);
            if (world != null && world.IsReady)
                for (float t = t0; t < t0 + 9f; t += 0.25f)
                    if (world.SampleDensity(ro + rd * t) > Shatterday.Voxel.VoxelWorld.Iso) { hit = true; return ro + rd * t; }
            return ro + rd * 25f;
        }

        /// <summary>Solid props the lens must push in front of rather than clip through (the Teacup).</summary>
        public static readonly System.Collections.Generic.HashSet<Collider> Blockers = new System.Collections.Generic.HashSet<Collider>();

        bool TerrainHit(Vector3 from, Vector3 dir, float len, out float hitDist) => TerrainHit(from, dir, len, out hitDist, out _, true);

        static readonly float[] OverheadProbe = { 0.35f, 1f, 2f, 3.5f, 6f };

        /// <summary>No rock along a to b by the voxels (0.4 m steps; a sits in air by construction).</summary>
        bool VoxelClear(Vector3 a, Vector3 b)
        {
            if (world == null || !world.IsReady) return true;
            var ab = b - a;
            float len = ab.magnitude;
            if (len < 1e-3f) return true;
            ab /= len;
            for (float k = 0.4f; k < len; k += 0.4f)
                if (world.SampleDensity(a + ab * k) > Shatterday.Voxel.VoxelWorld.Iso) return false;
            return world.SampleDensity(b) <= Shatterday.Voxel.VoxelWorld.Iso;
        }

        /// <summary>How far along <paramref name="dir"/> from <paramref name="a"/> the voxels stay open, up to
        /// <paramref name="len"/> (which means clear all the way, lens spot included).</summary>
        float ClearLength(Vector3 a, Vector3 dir, float len)
        {
            if (world == null || !world.IsReady) return len;
            for (float k = 0.4f; k < len; k += 0.4f)
                if (world.SampleDensity(a + dir * k) > Shatterday.Voxel.VoxelWorld.Iso) return Mathf.Max(0f, k - 0.4f);
            return world.SampleDensity(a + dir * len) <= Shatterday.Voxel.VoxelWorld.Iso ? len : Mathf.Max(0f, len - 0.4f);
        }

        /// <summary>Ore gems and loose stones within <paramref name="reach"/> of Pip's chest, as world centre + radius.</summary>
        void GatherStones(Vector3 chest, float reach)
        {
            _stones.Clear();
            if (world == null || !world.IsReady || world.Chunks == null) return;
            var chunks = world.Chunks;
            int cpa = world.chunksPerAxis, cs = Shatterday.Voxel.VoxelWorld.ChunkSize;
            var c0 = world.WorldToVoxel(chest);
            float r = (reach + 1.5f) / Mathf.Max(world.voxelSize, 1e-3f);
            int x0 = Mathf.Clamp(Mathf.FloorToInt((c0.x - r) / cs), 0, cpa - 1), x1 = Mathf.Clamp(Mathf.FloorToInt((c0.x + r) / cs), 0, cpa - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((c0.y - r) / cs), 0, cpa - 1), y1 = Mathf.Clamp(Mathf.FloorToInt((c0.y + r) / cs), 0, cpa - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((c0.z - r) / cs), 0, cpa - 1), z1 = Mathf.Clamp(Mathf.FloorToInt((c0.z + r) / cs), 0, cpa - 1);
            for (int cz = z0; cz <= z1; cz++)
            for (int cy = y0; cy <= y1; cy++)
            for (int cx = x0; cx <= x1; cx++)
            {
                int ci = (cz * cpa + cy) * cpa + cx;
                if (ci >= chunks.Count) continue;
                var c = chunks[ci];
                if (!c || !c.HasCrystals) continue;
                var tr = c.transform;
                float sc = tr.lossyScale.x;
                var cr = c.Crystals; var cn = c.CrystalNormals;
                for (int k = 0; k < cr.Length; k++)
                {
                    var a = cr[k]; var n = cn[k];
                    // a gem stands about a metre off its face; stones are pebbles, or one boulder in seven
                    // (the same hash OreCrystals.AddRocks rolls)
                    float rise = 0.35f, rad = 0.5f;
                    if (a.w < 0f && Unity.Mathematics.math.hash(new Unity.Mathematics.float3(a.x, a.y, a.z) * 7.3f + ci) % 7u == 0u) { rise = 0.5f; rad = 1.1f; }
                    else if (a.w < 0f) rise = 0.2f;
                    var p = tr.TransformPoint(new Vector3(a.x + n.x * rise, a.y + n.y * rise, a.z + n.z * rise));
                    rad *= sc;
                    if ((p - chest).sqrMagnitude > (reach + rad) * (reach + rad)) continue;
                    _stones.Add(new Vector4(p.x, p.y, p.z, rad));
                }
            }
        }

        /// <summary>A gathered stone sits on the line from the lens to Pip's chest (not within the lens's
        /// near-shrink, where gems fold away by themselves, and not at Pip's feet).</summary>
        bool StonesBlock(Vector3 lens, Vector3 chest)
        {
            if (_stones.Count == 0) return false;
            var d = chest - lens;
            float len = d.magnitude;
            if (len < 1e-3f) return false;
            d /= len;
            for (int i = 0; i < _stones.Count; i++)
            {
                var s = _stones[i];
                var p = new Vector3(s.x, s.y, s.z);
                float t = Vector3.Dot(p - lens, d);
                if (t < 1.6f || t > len - 0.9f) continue;
                if ((lens + d * t - p).sqrMagnitude < s.w * s.w) return true;
            }
            return false;
        }

        /// <summary>Swing the boom up from view pitch <paramref name="vp"/>, keeping <paramref name="dist"/>, until the
        /// lens is in open air with clear lines to the pivot and to Pip's chest; keeps the lift for the next frame.
        /// Out in the open this is the step before a slide that would bring the lens onto Pip's back.</summary>
        bool Crane(Vector3 pivot, Vector3 shoulderOffset, Vector3 right, float dist, ref float vp, ref Vector3 pos, ref Vector3 look)
        {
            if (world == null || !world.IsReady || !target) return false;
            var chest = target.transform.position + target.Up * 0.75f;
            for (float lift = 8f; lift <= RescueLift + 0.1f; lift += 8f)
            {
                float lp = Mathf.Min(vp + lift, Mathf.Max(vp, RescueCap));
                var lk = Quaternion.AngleAxis(lp, right) * _forward;
                var p = pivot + shoulderOffset - lk * dist;
                if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso - 4 && VoxelClear(pivot, p) && VoxelClear(chest, p))
                {
                    _boomLift = Mathf.Min(RescueLift, _boomLift + (lp - vp));
                    pos = p; look = lk; vp = lp;
                    return true;
                }
                if (lp >= RescueCap) break;
            }
            return false;
        }

        /// <summary>Rock straight above <paramref name="p"/> by the voxels (a sphere cast misses rock it starts in,
        /// and colliders lag a fresh dig).</summary>
        bool RockOverhead(Vector3 p, Vector3 up)
        {
            if (world == null || !world.IsReady) return false;
            foreach (var h in OverheadProbe)
                if (world.SampleDensity(p + up * h) > Shatterday.Voxel.VoxelWorld.Iso) return true;
            return false;
        }

        /// <summary>Nearest rock (and, with <paramref name="props"/>, blocker prop) along a sphere cast;
        /// <paramref name="prop"/> says whether the nearest hit was a prop.</summary>
        bool TerrainHit(Vector3 from, Vector3 dir, float len, out float hitDist, out bool prop, bool props)
        {
            hitDist = len; prop = false;
            int n = Physics.SphereCastNonAlloc(from, collisionRadius, dir, Hits, len, collisionMask, QueryTriggerInteraction.Ignore);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.distance <= 0f && h.point == Vector3.zero) continue;   // started overlapping
                if (h.distance >= hitDist) continue;
                bool isProp = Blockers.Contains(h.collider);
                if (isProp ? !props : h.collider.GetComponentInParent<Shatterday.Voxel.VoxelWorld>() == null) continue;
                hitDist = h.distance; any = true; prop = isProp;
            }
            return any;
        }

        void OnDisable()
        {
            _cutBlend = 0f;
            if (_capsOn) { _capsOn = false; Shatterday.Visual.Mats.Terrain.SetFloat(CullId, 2f); }
            Shader.SetGlobalVector(CutCamId, Vector4.zero);
            Shader.SetGlobalVector(CutPipId, Vector4.zero);
            fader.Clear();
            if (_cam && _baseFov > 0) _cam.fieldOfView = _baseFov;
        }

        /// <summary>True when the camera is so close that Pip should fade out.</summary>
        public bool TooClose => _currentDist < 0.8f && _cineWeight < 0.5f;
        // (read by the play bot and the smoke tour, to say where Pip went in a frame)
        public float BoomDistance => _currentDist;
        public float BoomLift => _boomLift;
        public float CutBlend => _cutBlend;
        public float CineWeight => _cineWeight;
        public bool Covered { get; private set; }
        /// <summary>One line on the rig's state and where Pip's chest is in the frame, for test logs.</summary>
        public string Describe()
        {
            if (!target || !_cam) return "no rig";
            var up = target.Up;
            var chest = target.transform.position + up * BeatPipPoint;
            var v = _cam.WorldToViewportPoint(chest);
            bool seen = VoxelClear(chest, transform.position);
            var b = BodyRect(transform.position, transform.rotation, _cam.fieldOfView, out _);
            string bs = b.width > 0f ? $"body {b.xMin:0.00}-{b.xMax:0.00} x {b.yMin:0.00}-{b.yMax:0.00} safe {InSafe(b) && !TooClose} " : "body behind safe False ";
            return $"pip ({v.x:0.00}, {v.y:0.00}{(v.z > 0 ? "" : " behind")}) {bs}dist {_currentDist:0.0} hidden {TooClose} sightline {(seen ? "clear" : "rock")} cut {_cutBlend:0.0} lift {_boomLift:0} covered {Covered} beat {(InBeat ? $"{_beatElev:0}/{_beatTheta:0}" : "False")} cine {_cineWeight:0.0} fov {_cam.fieldOfView:0} pitch {LensPitch:0} sky {SkyInFrame} side {_shoulderK:0.0} sky+ {_skyAdj:0} cov {_covWhy:0.0} rig {(VoxelClear(chest, _rigPos) ? "clear" : "rock")} wall {_walled} why {_closeWhy} len {_boomLen:0.0}{(_cutBlend > 0.05f ? $" cutRock {CutLeavesRock(transform.position, _pivot, up, _cutBlend * (1f - _cineWeight))}" : "")}";
        }
    }
}
