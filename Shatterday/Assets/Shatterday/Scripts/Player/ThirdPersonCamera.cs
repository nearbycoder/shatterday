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
        // (1.6 left the lens 1.3 m behind Pip in front of the Teacup, with dug rock filling the frame, eval20 d3_s053:
        // a prop that would pull the boom nearer than the close floor is passed through, and the fader takes it away)
        static float PropPullMin => Legacy ? 1.6f : CloseMin;
        /// <summary>A/B switch (pass 99): <c>-cam99-off</c> on the command line runs the camera as it was before this pass
        /// (the counters still count), like pass 90's <c>-deeplight-off</c>.</summary>
        public static readonly bool Legacy = System.Environment.CommandLine.Contains("-cam99-off");
        // ── a clear view (pass 99) ──
        // Eval20: "the in-shift camera clips into terrain or sits behind huge foreground occluders that eat a third to two
        // thirds of the frame" (d3_s053 a slot of dug rock 1.3 m behind Pip, d5_s077 the pad's hazard plinth beside the
        // lens, 05_mining and d1_s019 a slope or wall along one side), and "the camera crowds Pip until Pip fills about 40%
        // of the frame and hides the dig face". A boom spot that is clear of rock can still have rock a metre or two from
        // the lens across a third of the frame: each try is now scored by how much of the frame that rock would fill
        // (NearCover), and the boom keeps a floor of CloseMin out in the open before it lets the pull-in have it.
        /// <summary>Out in the open, the boom is not pulled nearer Pip than this while a crane or a wall window can keep it
        /// back (at 1.3 m Pip filled 60% of the frame height, eval20 d3_s053; at 2.2 m about 38%).</summary>
        const float CloseMin = 2.2f;
        /// <summary>A boom try whose frame has rock within reach of the lens on more than this share of its sample rays is
        /// crowded: the search goes on to the other sides and lifts and takes the least crowded. The held try gets
        /// CrowdHold off, so two near-equal tries don't swap every frame.</summary>
        const float CrowdOk = 0.2f, CrowdHold = 0.1f;
        /// <summary>Telemetry: a frame counts as having a near occluder when this share of its rays meet rock in reach.</summary>
        const float CrowdNear = 0.27f;
        /// <summary>Sample rays through the frame (viewport fractions), the floor row left out: the ground before Pip's feet
        /// is the floor, not something between the lens and the scene.</summary>
        static readonly Vector2[] NearRays =
        {
            new Vector2(0.06f, 0.3f), new Vector2(0.28f, 0.3f), new Vector2(0.5f, 0.3f), new Vector2(0.72f, 0.3f), new Vector2(0.94f, 0.3f),
            new Vector2(0.06f, 0.55f), new Vector2(0.28f, 0.55f), new Vector2(0.5f, 0.55f), new Vector2(0.72f, 0.55f), new Vector2(0.94f, 0.55f),
            new Vector2(0.06f, 0.8f), new Vector2(0.28f, 0.8f), new Vector2(0.5f, 0.8f), new Vector2(0.72f, 0.8f), new Vector2(0.94f, 0.8f),
        };
        /// <summary>How far from the lens rock counts as near: half the boom, 0.9 to 2.2 m.</summary>
        static float NearReach(float boom) => Mathf.Clamp(0.5f * boom, 0.9f, 2.2f);
        /// <summary>The view's tilt over the boom's own pitch last frame (skyline, safe zone), so a boom try is scored with
        /// about the view it would really get.</summary>
        float _tiltPrev;
        // ── digging down ──
        // Eval19/20: "pull the camera back slightly so the hole shape reads", and the hole at Pip's feet sat under the air
        // bar while the skyline tilt held the horizon at 76%. While Pip digs down (the trigger held, the aim 28° or more
        // down) the boom stays long instead of tucking in, the view follows the aim further down, and the skyline only
        // has to show near the top of the frame.
        float _digDown;
        MiningTool _tool;
        bool _toolLooked;
        /// <summary>For the play bot (pass 99): gameplay frames with a near occluder, the cover summed, frames with the boom
        /// nearer than CloseMin, Pip's body taller than 40% of the frame, the crosshair inside Pip's body, digging down.</summary>
        public int NearFrames, CloseFrames, PipBigFrames, FaceHidFrames, DigDownFrames;
        public double NearCoverSum;
        /// <summary>Beat frames with the target in the frame under the top panels, and with a clear line to it too; sky
        /// beats and ground beats counted apart; look-at calls (Focus) and those whose point was seen.</summary>
        public int SkyBeatFrames, SkyBeatIn, GroundBeatFrames, GroundBeatIn, GroundBeatSeen, FocusCalls, FocusSeen, BeatsPending, BeatsResumed, BeatsBlind;
        float _lastCover;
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
        // (1.7 m filled the frame with Pip, eval20 d5_s088; under CloseMin a short boom only goes to 2.1 before the cut)
        static readonly float[] TunnelShortLens = Legacy ? new[] { 2.5f, 2.05f, 1.7f } : new[] { 2.5f, 2.1f };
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
        // (the middle was 0.3: Pip stood over the crosshair and hid the dig face, eval20 d2_s031, d5_s082)
        static readonly float[] SideTry = { 1f, Legacy ? 0.3f : 0.5f, -0.85f };
        /// <summary>The lens never sits nearer the line through Pip than this (metres): Pip's half-width and a little, so
        /// Pip's body stays clear of the crosshair at the frame's centre.</summary>
        static readonly float MinShoulderM = Legacy ? 0f : 0.55f;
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
        // (1.0 left the lens 1.0-1.5 m behind Pip with Pip filling the frame: pass 99 keeps it back from 1.5 m)
        static readonly float WallWindowBelow = Legacy ? 1.0f : 1.5f;
        const float WallWindowDist = 2.4f;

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
            _digDown = 0f; _tiltPrev = 0f;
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
        /// <summary>A beat target this high over Pip's horizon (degrees) is a sky threat: the boom stays low and passes
        /// through the Teacup. (30 until pass 99.)</summary>
        static readonly float SkyBeatElev = Legacy ? 30f : 12f;
        float _beatDist = -1f, _beatSideK = 1f;
        /// <summary>Digging down: the view follows the aim this much past viewMaxDown (0.3 otherwise), the boom is this
        /// long against its usual length (0.86 when aiming down otherwise), and the skyline need only be this high.</summary>
        const float DigViewSoft = 0.48f, DigBoomK = 1.08f, DigSkyY = 0.88f;

        /// <summary>Swing the follow camera toward <paramref name="target"/> (re-read every frame) for
        /// <paramref name="seconds"/>, as a two-shot: Pip in the lower third, the target up in the frame, looking
        /// up at most <paramref name="maxUp"/> degrees.</summary>
        public void Beat(System.Func<Vector3> target, float seconds, float maxUp = 48f)
        {
            // (under rock there's no sky to show: a beat there framed the tunnel roof. Pass 99: it waits instead, and starts
            // if Pip comes out into the open before it would have ended: eval20's satellite fell while the bot was in a
            // tunnel, and neither the fall nor the wreck was framed)
            if (Covered && _beatTarget == null && Legacy) return;
            if (Covered && _beatTarget == null)
            {
                _pendTarget = target; _pendEnd = Time.time + seconds; _pendMaxUp = maxUp; BeatsPending++;
                return;
            }
            _pendTarget = null;
            if (_beatTarget == null) { _beatPitch = Pitch; _beatThetaSet = false; _beatElev = 0f; _beatPlanAt = 0f; _beatSide = 1f; _beatLogged2 = false; }
            _beatTarget = target; _beatStart = Time.time; _beatEnd = Time.time + seconds; _beatMaxUp = maxUp;
        }

        // ── the event camera's simple API (pass 99) ──
        /// <summary>A two-shot of Pip and a fixed point (a crash site, a landing spot) for <paramref name="seconds"/>.</summary>
        public void FrameAt(Vector3 point, float seconds, float maxUp = 55f) => Beat(() => point, seconds, maxUp);

        /// <summary>A two-shot of Pip and the sky in direction <paramref name="dir"/> (from Pip, e.g. toward the sun) for
        /// <paramref name="seconds"/>: Pip low and left, the sky high in the frame, under the top panels.</summary>
        public void FrameSky(Vector3 dir, float seconds)
        {
            var d = dir.normalized;
            Beat(() => target ? target.transform.position + d * 400f : d * 400f, seconds, 72f);
        }

        /// <summary>Whether a sky direction is low enough over Pip's horizon to share the frame with Pip (the beat lens is
        /// 84° tall and Pip's whole body stays in the safe zone: past about 50° the sky goes up behind the top panels),
        /// and Pip is out in the open. For events choosing their moment and their spot in the sky.</summary>
        public bool CanFrameSky(Vector3 dir)
        {
            if (!target || Covered) return false;
            float el = Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir.normalized, target.Up), -1f, 1f)) * Mathf.Rad2Deg;
            return el > -5f && el <= SkyFitDeg;
        }
        /// <summary>The highest sky elevation (degrees over Pip's horizon) that the sky beat's low lens fits under the top
        /// panels on open ground.</summary>
        public const float SkyFitDeg = 50f;

        /// <summary>A short look-at nudge (not a two-shot): for <paramref name="seconds"/> the view turns and tilts toward
        /// <paramref name="point"/> as far as Pip's safe zone allows, so a moment beside Pip (a geode cracking open) is in
        /// the frame. Works under rock too; the mouse only nudges the view meanwhile.</summary>
        public void Focus(Vector3 point, float seconds)
        {
            if (Legacy) { FocusCalls++; return; }
            _focusPoint = point; _focusStart = Time.time; _focusEnd = Time.time + Mathf.Max(0.3f, seconds); _focusChecked = false;
            FocusCalls++;
        }
        Vector3 _focusPoint;
        float _focusStart, _focusEnd = -1f;
        bool _focusChecked;
        float FocusWeight()
        {
            if (Time.time >= _focusEnd) return 0f;
            return Mathf.Clamp01((Time.time - _focusStart) / 0.3f) * Mathf.Clamp01((_focusEnd - Time.time) / 0.5f);
        }
        // a beat asked for under rock, started if Pip comes out in time
        System.Func<Vector3> _pendTarget;
        float _pendEnd, _pendMaxUp;
        // the beat's boom as planned (PlanBeatBoom): pitch, length, side (+1 right shoulder, -1 left), and when to plan again
        float _beatGoalPitch, _beatGoalDist = -1f, _beatSide = 1f, _beatPlanAt;
        bool _beatBlind;
        bool _beatFits, _beatSeesIt, _beatLogged2;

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

            // a beat asked for while Pip was under rock starts once Pip is out, if there's still a second of it left
            if (_pendTarget != null && _beatTarget == null)
            {
                if (Time.time > _pendEnd - 1f) _pendTarget = null;
                else if (!Covered) { BeatsResumed++; Beat(_pendTarget, _pendEnd - Time.time, _pendMaxUp); }
            }
            float beat = BeatWeight();
            float focus = beat > 0f ? 0f : FocusWeight();
            // a beat at a threat up in the sky (the sun, the pebbles, the satellite's sky): the boom stays low and may
            // be short, and passes through the Teacup (which the fader takes away) instead of lifting over it
            // (above 30° only, until pass 99: the satellite coming in at 25° got the ground beat's boom, lifted 16° over
            // the pad's slope, and Pip's feet held the view down with the wreck behind the crack panel, eval20 15c)
            bool skyBeat = beat > 0.5f && _beatElev > SkyBeatElev;
            if (controlsEnabled && input != null)
            {
                float hold = Mathf.Max(beat, focus);
                float lk = 1f - hold * 0.8f;
                float yaw = input.look.x * lk;
                // (in a beat or a look-at the mouse only nudges the turn, up to 25°/s: a fifth of a steady sweep against the
                // beat's own turn held the target 25-30° off to the side, the bot's aim at 12° a frame, bot_t3_4d)
                if (hold > 0f && !Legacy) { float cap = Mathf.Lerp(720f, 25f, hold) * dt; yaw = Mathf.Clamp(yaw, -cap, cap); }
                _forward = Quaternion.AngleAxis(yaw, up) * _forward;
                Pitch = Mathf.Clamp(Pitch - input.look.y * lk, minPitch, maxPitch);
            }
            // digging down: the trigger held with the aim well down (eased in quickly, out slowly)
            if (!_toolLooked) { _tool = target.GetComponent<MiningTool>(); _toolLooked = true; }
            {
                float dd = _tool && _tool.Firing && controlsEnabled && !Legacy ? Mathf.InverseLerp(26f, 40f, Pitch) : 0f;
                _digDown = Mathf.Lerp(_digDown, dd, 1f - Mathf.Exp((dd > _digDown ? -5f : -1.5f) * dt));
            }
            // a look-at nudge: the view turns toward the point (from where the lens is), so it comes into the frame
            if (focus > 0f)
            {
                var flat = Vector3.ProjectOnPlane(_focusPoint - transform.position, up);
                if (flat.sqrMagnitude > 0.25f)
                    _forward = Vector3.ProjectOnPlane(Vector3.Slerp(_forward, flat.normalized, (1f - Mathf.Exp(-6f * dt)) * focus), up).normalized;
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
                // (pass 99: the boom is planned from where it can really see the target, four times a second)
                if (Time.time >= _beatPlanAt) { PlanBeatBoom(up, _beatTarget(), elev); _beatPlanAt = Time.time + 0.25f; }
                // No lens round Pip can see the sky target (Pip down a pit or a hole, the sky ray into the far wall from
                // every try): the beat lets go, and the play camera frames Pip on its own. Held, it craned out of the
                // pit and parked the lens on the pad's plinth (this pass's second tour, 12b_pebble_shower). A pit is
                // cover, the way a beat waits while Pip is under rock.
                if (_beatBlind && !Legacy)
                {
                    _beatBlind = false;
                    // (eases out from where it is; counted once, not again while it eases out)
                    float end = Time.time + 0.7f * Mathf.Clamp01((Time.time - _beatStart) / 0.45f);
                    if (end < _beatEnd - 0.01f)
                    {
                        _beatEnd = end; _beatLogged2 = true; BeatsBlind++;
                        if (Application.isBatchMode) Debug.Log($"[SHATTERDAY] cam: beat sky elev {elev:0} let go, no lens sees it");
                    }
                }
                _beatPitch = Mathf.Lerp(_beatPitch, _beatGoalDist > 0f ? _beatGoalPitch : BeatBoomPitch(elev), 1f - Mathf.Exp(-4f * dt));
                _beatDist = _beatDist < 0f ? BeatBoomDist(elev) : Mathf.Lerp(_beatDist, _beatGoalDist > 0f ? _beatGoalDist : BeatBoomDist(elev), 1f - Mathf.Exp(-4f * dt));
                _beatSideK = Mathf.MoveTowards(_beatSideK, _beatSide, dt * 2.5f);
                _beatElev = elev;
            }
            else { _beatDist = -1f; _beatSideK = 1f; }
            // the beat's boom pitch is laid over the player's, never written into it: when the beat ends the view
            // settles back where the player had it (it used to stay pointing at the sky)
            float basePitch = beat > 0f ? Mathf.Lerp(Pitch, _beatPitch, beat) : Pitch;

            var right = Vector3.Cross(up, _forward);
            // (digging down, the view follows the aim further: the boom rises and the hole in front of Pip's feet shows)
            float vp = basePitch > viewMaxDown ? viewMaxDown + (basePitch - viewMaxDown) * Mathf.Lerp(viewSoft, DigViewSoft, _digDown) : basePitch;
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
            // (digging down the boom no longer tucks in: it stays long, a touch longer, so the hole's rim reads round Pip)
            float wantDist = distance * Mathf.Lerp(Mathf.Lerp(1f, 0.86f, down * down), DigBoomK, _digDown) * Mathf.Lerp(1f, 1.12f, upLook);
            if (beat > 0f) wantDist = Mathf.Lerp(wantDist, _beatDist > 0f ? _beatDist : BeatBoomDist(_beatElev), beat);
            // (in a beat Pip steps further left of centre: the threat takes the middle, the air bar the bottom)
            float shBase = shoulder * Mathf.Lerp(1f, 1.25f, down);
            // (a shorter boom takes a shorter shoulder: a full 1.15 m to the side of a 2 m boom put Pip at the frame's
            // edge, over the minimap)
            float ShoulderFor(float len) => Mathf.Clamp(len / Mathf.Max(wantDist, 1f), 0.45f, 1f);
            // (but never so near the line through Pip that Pip covers the crosshair: continuous through s = 0, so a lens
            // easing from one shoulder to the other doesn't jump)
            Vector3 SideOffsetAt(float s, float len) => right * Mathf.Lerp(s * Mathf.Max(shBase * ShoulderFor(len), MinShoulderM / Mathf.Max(Mathf.Abs(s), 0.5f)), BeatShoulderM * _beatSideK, beat);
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
                // pass 99: the least crowded of the clear tries, for when every clear one has rock right at the lens
                float crowdBest = float.PositiveInfinity, crowdLift = 0f, crowdSide = firstSide;
                Vector3 crowdV = default;
                float fovEst = _cam ? _cam.fieldOfView : 68f;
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
                            // Clear, but is the frame from there full of rock a metre or two from the lens (a slope or
                            // the pad's plinth along one side, a slot of dug rock)? Then try the other sides and lifts,
                            // and take the least crowded. (Not in a beat: it plans its own boom.)
                            if (beat < 0.5f && !Legacy)
                            {
                                float cvp = Mathf.Min(vp + lift, Mathf.Max(vp, ViewCap));
                                var cf = Quaternion.AngleAxis(cvp - _tiltPrev, right) * _forward;
                                float cover = NearCover(pivot + v, cf, up, fovEst, NearReach(vl), Vector3.zero, 0f);
                                if (Mathf.Approximately(lift, _openLift) && Mathf.Approximately(s, _sideGoal)) cover -= CrowdHold;
                                if (cover > CrowdOk)
                                {
                                    if (cover < crowdBest) { crowdBest = cover; crowdLift = lift; crowdSide = s; crowdV = v; }
                                    continue;
                                }
                            }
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
                // every clear try was crowded: the least crowded of them
                if (!clear && crowdBest < float.PositiveInfinity)
                {
                    clear = true; wantLift = crowdLift; pickSide = crowdSide; v = crowdV;
                }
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
                // (Pass 99: it cranes before the boom would come nearer than CloseMin, not 1.6 m, and tries a boom of
                // 2.8 m as well as the full one: eval20 d3_s053 had the lens 1.3 m behind Pip with Pip filling 60% of
                // the frame. A beat keeps the old floor and its own boom length.)
                if (!clear)
                {
                    var vd = v / Mathf.Max(v.magnitude, 1e-4f);
                    float floor = beat < 0.5f && !Legacy ? CloseMin : MinFollow;
                    bool roomy = !TerrainHit(pivot, vd, floor, out _, out _, false) && VoxelClear(pivot, pivot + vd * floor);
                    for (int li = 0; li < (beat < 0.5f && !Legacy ? 2 : 1) && !roomy; li++)
                    {
                        float bl = li == 0 ? wantDist : Mathf.Max(CloseMin + 0.6f, 0.62f * wantDist);
                        if (li > 0 && bl >= wantDist - 0.3f) break;
                        for (float lift = MaxBoomLift + 12f; lift <= RescueLift + 0.1f; lift += 12f)
                        {
                            var tryLook = Quaternion.AngleAxis(Mathf.Min(vp + lift, Mathf.Max(vp, RescueCap)), right) * _forward;
                            var w = SideOffsetAt(_sideGoal, bl) - tryLook * bl;
                            if (!TerrainHit(pivot, w / Mathf.Max(w.magnitude, 1e-4f), w.magnitude, out _, out _, false) && VoxelClear(pivot, pivot + w))
                            { wantLift = lift; boomLen = bl; roomy = true; break; }
                        }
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
            // Pass 99: pulled in nearer than CloseMin out in the open, the boom cranes up first (to the normal 38° cap),
            // keeping CloseMin: Pip stays under 40% of the frame and clear of the dig face (eval20 d3_s053, 1.3 m).
            if (!Legacy && !covered && beat < 0.5f && _currentDist < CloseMin - 0.25f && want > CloseMin && _cineWeight < 0.5f
                && Crane(pivot, shoulderOffset, right, CloseMin, ref vp, ref pos, ref look, ViewCap)) { _currentDist = CloseMin; ViewPitch = vp; }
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
            // (a beat keeps the old 1.0 m: at 1.5 a beat's boom in the pad's crater cut a window, and the section through
            // the pad read as a broken yellow slab, this pass's first tour, 14_sneeze_active)
            float wwb = beat > 0.5f && !Legacy ? 1.0f : WallWindowBelow;
            float wallBelow = _walled ? wwb + 0.5f : wwb;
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
                    // (digging down, the skyline need only show near the top: the hole at Pip's feet takes the frame)
                    float wantT = AtY(skyEl, Mathf.Lerp(SkyY, DigSkyY, _digDown), T);
                    if (wantT > theta0)
                    {
                        // (and never so far that Pip's feet drop under the bottom prompts)
                        float hiT = Mathf.Min(AtY(Elev(target.transform.position + up * BeatPipPoint - pos, up), PipFloorY, T),
                            AtY(Elev(target.transform.position - pos, up), SafeZone.yMin + SafeEdge, T));
                        adj = Mathf.Clamp(Mathf.Min(wantT, hiT) - theta0, 0f, MaxSkyLift) * (1f - focus);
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
                // a look-at nudge: the point toward the middle of the frame, as far as Pip's bounds below allow
                if (focus > 0f) wish = Mathf.Lerp(wish, Mathf.Clamp(Elev(_focusPoint - pos, up), -MaxDown, 30f), focus);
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
            // (how far the view tilted over the boom's own pitch this frame: next frame's boom tries are scored with it)
            if (beat < 0.5f && _cineWeight < 0.5f) _tiltPrev = Mathf.Clamp(Elev(look, up) + vp, -12f, 30f);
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
                // pass 99: rock a metre or two from the lens over a share of the frame (past the section when cut), the
                // boom nearer than CloseMin, Pip taller than 40% of the frame, the dig point behind Pip's body
                {
                    float sec = 0f; var ax = Vector3.zero;
                    float open = _cutBlend * (1f - _cineWeight);
                    if (open > 0.05f) sec = SectionAt(gpPos, pivot, up, out ax) * Mathf.Clamp01(open * 1.25f);
                    _lastCover = NearCover(gpPos, gpRot * Vector3.forward, up, fovNow, NearReach(_currentDist), ax, sec);
                    NearCoverSum += _lastCover;
                    if (_lastCover >= CrowdNear) NearFrames++;
                    if (_currentDist < CloseMin - 0.15f) CloseFrames++;
                    if (body.height > 0.4f) PipBigFrames++;
                    if (HasAimPoint && body.width > 0f)
                    {
                        var la = Quaternion.Inverse(gpRot) * (AimPoint - gpPos);
                        float ty = Mathf.Tan(halfFov * Mathf.Deg2Rad), tx = ty * (_cam ? _cam.aspect : 16f / 9f);
                        if (la.z > 0.2f)
                        {
                            float ax2 = 0.5f + 0.5f * la.x / (la.z * tx), ay2 = 0.5f + 0.5f * la.y / (la.z * ty);
                            if (body.Contains(new Vector2(ax2, ay2))) FaceHidFrames++;
                        }
                    }
                    if (_digDown > 0.5f) DigDownFrames++;
                }
                if (beat > 0.5f) CountBeatTarget(gpPos, gpRot, up, halfFov);
                if (focus > 0f && !_focusChecked && Time.time > _focusStart + 0.6f * (_focusEnd - _focusStart)) CheckFocus(gpPos, gpRot, halfFov, body, pivot, up);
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

        // ─────────────── a clear view (pass 99) ───────────────

        /// <summary>The share of <see cref="NearRays"/> through a frame from <paramref name="lens"/> looking along
        /// <paramref name="fwd"/> that meet rock within <paramref name="reach"/> of the lens: how much of the picture is
        /// rock right at the lens. Rock on the lens's side of a section cut (<paramref name="cutAx"/>,
        /// <paramref name="cutAt"/> metres along it) is cut away and doesn't count. ~100 voxel samples at most.</summary>
        float NearCover(Vector3 lens, Vector3 fwd, Vector3 up, float fov, float reach, Vector3 cutAx, float cutAt)
        {
            if (world == null || !world.IsReady || fwd.sqrMagnitude < 1e-6f) return 0f;
            var rot = Quaternion.LookRotation(fwd, up);
            float ty = Mathf.Tan(0.5f * fov * Mathf.Deg2Rad), tx = ty * (_cam ? _cam.aspect : 16f / 9f);
            int n = 0;
            for (int i = 0; i < NearRays.Length; i++)
            {
                var d = (rot * new Vector3((2f * NearRays[i].x - 1f) * tx, (2f * NearRays[i].y - 1f) * ty, 1f)).normalized;
                for (float k = 0.2f; k <= reach; k += 0.3f)
                {
                    var p = lens + d * k;
                    if (cutAt > 0f && Vector3.Dot(p - lens, cutAx) < cutAt) continue;
                    if (world.SampleDensity(p) > Shatterday.Voxel.VoxelWorld.Iso) { n++; break; }
                }
            }
            return n / (float)NearRays.Length;
        }

        /// <summary>Open air at <paramref name="p"/>, with room under it (a lens low over the ground).</summary>
        bool OpenAir(Vector3 p, Vector3 up)
            => world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso - 4 && world.SampleDensity(p - up * 0.3f) <= Shatterday.Voxel.VoxelWorld.Iso;

        /// <summary>No rock for 25 m along <paramref name="d"/> from <paramref name="from"/> (the sky is in sight).</summary>
        bool SkyRayClear(Vector3 from, Vector3 d)
        {
            for (float k = 0.6f; k < 25f; k += 1f)
                if (world.SampleDensity(from + d * k) > Shatterday.Voxel.VoxelWorld.Iso) return false;
            return true;
        }

        /// <summary>The Teacup's body stands on the line from <paramref name="a"/> to <paramref name="b"/>.</summary>
        static bool CupBetween(Vector3 a, Vector3 b)
        {
            foreach (var c in Blockers)
            {
                if (!(c is BoxCollider bc) || !bc || !bc.enabled || !bc.gameObject.activeInHierarchy) continue;
                var t = bc.transform;
                var la = t.InverseTransformPoint(a) - bc.center; var lb = t.InverseTransformPoint(b) - bc.center;
                var bounds = new Bounds(Vector3.zero, bc.size + Vector3.one * 0.6f);
                var d = lb - la; float len = d.magnitude;
                if (len < 1e-3f) continue;
                if (bounds.Contains(la) || (bounds.IntersectRay(new Ray(la, d / len), out float hd) && hd < len)) return true;
            }
            return false;
        }

        /// <summary>Plans a beat's boom (pitch, length, side) so Pip and the target really share the frame.
        /// A target in the sky (the sun, the satellite coming in): the lens goes lower and further back until the target
        /// fits under the top panels with Pip's feet still in the safe zone, and it can see that patch of sky. (The fixed
        /// boom looked down from over Pip's head: a sun at 52° sat behind the crack panel, eval20 13 and 14.) A target on
        /// the ground (the wreck): the lens rises and tries either shoulder until it has a clear line to the target and the
        /// Teacup isn't in the way (eval20 16: the wreck behind the pad's mound, only its marker in the frame).</summary>
        void PlanBeatBoom(Vector3 up, Vector3 tgt, float elev)
        {
            float p0 = BeatBoomPitch(elev), d0 = BeatBoomDist(elev);
            // (the side it holds is tried first, so a ground beat doesn't swap shoulders between plans)
            float prevSide = _beatSide < 0f ? -1f : 1f;
            _beatGoalPitch = p0; _beatGoalDist = d0; _beatSide = 1f; _beatFits = false; _beatSeesIt = false; _beatBlind = false;
            if (world == null || !world.IsReady || !target || Legacy) return;
            var feet = target.transform.position;
            var pivot = feet + up * pivotHeight;
            var chest = feet + up * BeatPipPoint;
            var flat = Vector3.ProjectOnPlane(tgt - pivot, up);
            var fwd = flat.sqrMagnitude > 0.04f ? flat.normalized : _forward;
            var right = Vector3.Cross(up, fwd);
            float T = Mathf.Tan(0.5f * (_baseFov > 0f ? _baseFov + BeatFovAdd + BeatFovMore : 84f) * Mathf.Deg2Rad);
            float Phi(Vector3 d) => Mathf.Atan2(Vector3.Dot(d, up), Vector3.Dot(d, fwd)) * Mathf.Rad2Deg;
            bool Seen(Vector3 lens) => VoxelClear(pivot, lens) && VoxelClear(chest, lens) && VoxelClear(feet + up * 0.3f, lens);
            if (elev > SkyBeatElev)
            {
                // The lowest lens at each length (shortest first) from which the sky target fits over Pip, with the sky
                // in sight and no rock crowding the lens. A target too high to fit at all (a sun over ~52°, Pip wins):
                // the cleanest frame instead, on either shoulder and higher too, where the target gets lowest. (The fixed
                // boom lifted over a crater wall and filled 13_sneeze_warning with the slope: this pass's first tour.)
                float bestScore = float.PositiveInfinity;
                bool anySky = false;
                var ears = feet + up * PipTop;
                for (int li = 0; li < 4; li++)
                {
                    // (li 3: the fallback's extra tries, higher than the usual and on the other shoulder)
                    float bl = d0 + (li == 1 ? 1.2f : li == 2 ? 2.2f : 0f);
                    float bpTop = li == 3 ? p0 + 16f : p0, bpLow = li == 3 ? p0 - 0.1f : -26.1f;
                    for (float bp = bpTop; bp >= bpLow; bp -= li == 3 ? 8f : 5f)
                    for (int si = 0; si < (li == 3 ? 2 : 1); si++)
                    {
                        float side = si == 0 ? 1f : -1f;
                        var look = Quaternion.AngleAxis(bp, right) * fwd;
                        var lens = pivot + right * (BeatShoulderM * side) - look * bl;
                        if (!OpenAir(lens, up) || !Seen(lens)) continue;
                        bool skyOk = SkyRayClear(lens, (tgt - lens).normalized);
                        anySky |= skyOk;
                        // the steepest the view may look up with Pip's feet on the zone's floor, the lowest with the ears
                        // under its top, and the target's height at the steepest
                        float thHi = AtY(Phi(feet - lens), SafeZone.yMin + SafeEdge, T), thLo = AtY(Phi(ears - lens), SafeZone.yMax - SafeEdge, T);
                        float pX = Phi(tgt - lens);
                        float y = 0.5f + 0.5f * Mathf.Tan(Mathf.Clamp(pX - thHi, -80f, 80f) * Mathf.Deg2Rad) / T;
                        bool fits = skyOk && y <= BeatThreatYMax;
                        float rest = (skyOk ? 0f : 0.3f) + Mathf.Max(0f, Mathf.Min(y, 2f) - BeatThreatYMax) * 0.25f + li * 0.04f + (side < 0f ? 0.05f : 0f);
                        if (!(li < 3 && fits) && rest >= bestScore) continue;   // (can't win: the rock check is the costly part)
                        // what the lens will show: the two-shot's tilt, roughly, and the rock at the lens in it
                        float th = thLo <= thHi ? Mathf.Clamp(AtY(pX, BeatThreatY, T), thLo, thHi) : thHi;
                        float cover = NearCover(lens, Quaternion.AngleAxis(-th, right) * fwd, up, 84f, NearReach(bl), Vector3.zero, 0f);
                        if (li < 3 && fits && cover <= CrowdOk)
                        {
                            _beatGoalPitch = bp; _beatGoalDist = bl; _beatSide = side; _beatSeesIt = true; _beatFits = true;
                            return;
                        }
                        float score = cover + rest;
                        if (score < bestScore)
                        {
                            bestScore = score; _beatGoalPitch = bp; _beatGoalDist = bl; _beatSide = side; _beatSeesIt = skyOk; _beatFits = fits;
                        }
                    }
                }
                // (only for a threat high overhead, the pebbles or the sun, where a pit is cover: a satellite coming in at
                // 16° behind a hill 20 m off was let go, and its fall and its wreck went unframed, bot_t3_4d)
                _beatBlind = !anySky && elev > 30f;
                return;
            }
            // on the ground: up and to either side until the target (and the ground under it) is in sight
            var tUp = (tgt - world.Center).normalized;
            for (int i = 0; i < GroundTries.Length; i++)
            {
                var g = GroundTries[i];
                float bp = Mathf.Min(p0 + g.x, 40f), bl = d0 + g.y, side = g.z * prevSide;
                var look = Quaternion.AngleAxis(bp, right) * fwd;
                var lens = pivot + right * (BeatShoulderM * side) - look * bl;
                if (!OpenAir(lens, up) || !Seen(lens)) continue;
                if (!VoxelClear(tgt, lens) || !VoxelClear(tgt - tUp * 1.3f, lens) || CupBetween(lens, tgt - tUp * 0.8f)) continue;
                _beatGoalPitch = bp; _beatGoalDist = bl; _beatSide = side; _beatSeesIt = true; _beatFits = true;
                return;
            }
        }
        /// <summary>A ground beat's boom tries: degrees of pitch over the usual, metres of length over it, and the side.</summary>
        static readonly Vector3[] GroundTries =
        {
            new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, -1f), new Vector3(10f, 0f, 1f), new Vector3(10f, 0f, -1f),
            new Vector3(18f, 0.8f, 1f), new Vector3(18f, 0.8f, -1f), new Vector3(10f, -1.2f, 1f), new Vector3(10f, -1.2f, -1f),
        };

        /// <summary>Counts a beat frame: the target in the frame under the top panels, and (on the ground) in sight.</summary>
        void CountBeatTarget(Vector3 lens, Quaternion rot, Vector3 up, float halfFov)
        {
            var tgt = _beatTarget();
            var l = Quaternion.Inverse(rot) * (tgt - lens);
            float ty = Mathf.Tan(halfFov * Mathf.Deg2Rad), tx = ty * (_cam ? _cam.aspect : 16f / 9f);
            bool inFrame = false; float x = -1f, y = -1f;
            if (l.z > 0.1f)
            {
                x = 0.5f + 0.5f * l.x / (l.z * tx); y = 0.5f + 0.5f * l.y / (l.z * ty);
                inFrame = x > 0.03f && x < 0.97f && y > 0.03f && y < 0.83f;
            }
            bool sky = _beatElev > SkyBeatElev;
            bool seen = inFrame && (sky || VoxelClear(tgt, lens));
            if (sky) { SkyBeatFrames++; if (inFrame) SkyBeatIn++; }
            else { GroundBeatFrames++; if (inFrame) GroundBeatIn++; if (seen) GroundBeatSeen++; }
            // one line a beat, half way through, for the tour and the bot (where the target sat, and the boom planned)
            if (!_beatLogged2 && Application.isBatchMode && Time.time > 0.5f * (_beatStart + _beatEnd))
            {
                _beatLogged2 = true;
                Debug.Log($"[SHATTERDAY] cam: beat {(sky ? "sky" : "ground")} elev {_beatElev:0} target at ({x:0.00}, {y:0.00}) {(inFrame ? "in frame" : "out of frame")}{(sky ? "" : seen ? ", in sight" : ", behind rock")}; boom {_beatGoalPitch:0}°/{_beatGoalDist:0.0} m side {_beatSide:0} fits {_beatFits} sees {_beatSeesIt}, lens {LensPitch:0}° fov {(_cam ? _cam.fieldOfView : 0f):0}");
            }
        }

        /// <summary>Was a look-at point seen: in the frame, not behind Pip's body, and no rock in between (past the section
        /// when one is cut)?</summary>
        void CheckFocus(Vector3 lens, Quaternion rot, float halfFov, Rect body, Vector3 pivot, Vector3 up)
        {
            _focusChecked = true;
            var l = Quaternion.Inverse(rot) * (_focusPoint - lens);
            float ty = Mathf.Tan(halfFov * Mathf.Deg2Rad), tx = ty * (_cam ? _cam.aspect : 16f / 9f);
            bool ok = false; float x = -1f, y = -1f;
            if (l.z > 0.2f)
            {
                x = 0.5f + 0.5f * l.x / (l.z * tx); y = 0.5f + 0.5f * l.y / (l.z * ty);
                ok = x > 0.05f && x < 0.95f && y > 0.12f && y < 0.85f && !body.Contains(new Vector2(x, y));
                if (ok && world != null && world.IsReady)
                {
                    var d = _focusPoint - lens; float dl = d.magnitude; d /= Mathf.Max(dl, 1e-4f);
                    float sec = 0f; var ax = Vector3.zero;
                    float open = _cutBlend * (1f - _cineWeight);
                    if (open > 0.05f) sec = SectionAt(lens, pivot, up, out ax) * Mathf.Clamp01(open * 1.25f);
                    for (float k = 0.3f; k < dl - 0.5f && ok; k += 0.3f)
                    {
                        var p = lens + d * k;
                        if (sec > 0f && Vector3.Dot(p - lens, ax) < sec) continue;
                        if (world.SampleDensity(p) > Shatterday.Voxel.VoxelWorld.Iso) ok = false;
                    }
                }
            }
            if (ok) FocusSeen++;
            if (Application.isBatchMode) Debug.Log($"[SHATTERDAY] cam: focus at ({x:0.00}, {y:0.00}) {(ok ? "seen" : "not seen")} " + Describe());
        }

        /// <summary>The bot's clear-view counts (pass 99) as one JSON object: near occluders (share of frames, mean cover),
        /// the boom nearer than CloseMin, Pip taller than 40% of the frame, the dig point behind Pip, digging down, beat
        /// targets in frame (sky, ground, ground in sight), beats that waited for Pip to leave cover, look-at nudges.</summary>
        public string ClearJson()
        {
            float vf = Mathf.Max(1, ViewFrames);
            string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            string P(int a, int b) => F(100.0 * a / Mathf.Max(1, b));
            return $"{{\"frames\": {ViewFrames}, \"nearPct\": {F(100.0 * NearFrames / vf)}, \"nearAvg\": {F(100.0 * NearCoverSum / vf)}, \"closePct\": {F(100.0 * CloseFrames / vf)}, \"pipBigPct\": {F(100.0 * PipBigFrames / vf)}, \"faceHidPct\": {F(100.0 * FaceHidFrames / vf)}, \"digDownPct\": {F(100.0 * DigDownFrames / vf)}, \"skyBeatFrames\": {SkyBeatFrames}, \"skyBeatInPct\": {P(SkyBeatIn, SkyBeatFrames)}, \"groundBeatFrames\": {GroundBeatFrames}, \"groundBeatInPct\": {P(GroundBeatIn, GroundBeatFrames)}, \"groundBeatSeenPct\": {P(GroundBeatSeen, GroundBeatFrames)}, \"beatsPending\": {BeatsPending}, \"beatsResumed\": {BeatsResumed}, \"beatsBlind\": {BeatsBlind}, \"focus\": {FocusCalls}, \"focusSeen\": {FocusSeen}}}";
        }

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
        bool Crane(Vector3 pivot, Vector3 shoulderOffset, Vector3 right, float dist, ref float vp, ref Vector3 pos, ref Vector3 look, float capDeg = RescueCap)
        {
            if (world == null || !world.IsReady || !target) return false;
            var chest = target.transform.position + target.Up * 0.75f;
            for (float lift = 8f; lift <= RescueLift + 0.1f; lift += 8f)
            {
                float lp = Mathf.Min(vp + lift, Mathf.Max(vp, capDeg));
                var lk = Quaternion.AngleAxis(lp, right) * _forward;
                var p = pivot + shoulderOffset - lk * dist;
                if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso - 4 && VoxelClear(pivot, p) && VoxelClear(chest, p))
                {
                    _boomLift = Mathf.Min(RescueLift, _boomLift + (lp - vp));
                    pos = p; look = lk; vp = lp;
                    return true;
                }
                if (lp >= capDeg) break;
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
            _pendTarget = null; _beatTarget = null; _focusEnd = -1f; _toolLooked = false; _tool = null;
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
            return $"pip ({v.x:0.00}, {v.y:0.00}{(v.z > 0 ? "" : " behind")}) {bs}dist {_currentDist:0.0} hidden {TooClose} sightline {(seen ? "clear" : "rock")} cut {_cutBlend:0.0} lift {_boomLift:0} covered {Covered} beat {(InBeat ? $"{_beatElev:0}/{_beatTheta:0}" : "False")} cine {_cineWeight:0.0} fov {_cam.fieldOfView:0} pitch {LensPitch:0} sky {SkyInFrame} side {_shoulderK:0.0} sky+ {_skyAdj:0} cov {_covWhy:0.0} rig {(VoxelClear(chest, _rigPos) ? "clear" : "rock")} wall {_walled} why {_closeWhy} len {_boomLen:0.0} near {_lastCover:0.00} dig {_digDown:0.0}{(_cutBlend > 0.05f ? $" cutRock {CutLeavesRock(transform.position, _pivot, up, _cutBlend * (1f - _cineWeight))}" : "")}";
        }
    }
}
