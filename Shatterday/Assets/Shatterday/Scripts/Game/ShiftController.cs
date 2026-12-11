using System;
using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// One day's mining shift on the Big Grumble: Teacup landing → dig until the air runs out
    /// (or board/bungee home) → summary. Owns Pip, the Teacup, automation and gadgets.
    /// </summary>
    public class ShiftController : MonoBehaviour
    {
        public enum Phase { Idle, Landing, Playing, Leaving, Blackout }

        public GameSession session;
        public VoxelWorld world;
        public Camera cam;
        public Transform turnip;
        float _embeddedTime;
        public Shatterday.Visual.TurnipDeck deck;

        public Phase State { get; private set; } = Phase.Idle;
        public PipController Pip { get; private set; }
        public MiningTool Tool { get; private set; }
        public PipVisual Visual { get; private set; }
        public ThirdPersonCamera CamRig { get; private set; }
        public Automation Auto { get; private set; }
        public Poppers Gadgets { get; private set; }
        public ShiftEvents Events { get; private set; }
        public CurioField Finds { get; private set; }
        public Transform Teacup { get; private set; }
        public Vector3 PadPos { get; private set; }
        public Vector3 PadUp { get; private set; }
        public int Site { get; private set; }
        public float PhaseTime { get; private set; }

        // HUD-facing state
        public float BungeeHold { get; private set; }     // 0..1 while holding the bungee key
        public bool NearTeacup { get; private set; }
        public float Depth { get; private set; }
        public float BungeeEta => Pip ? Vector3.Distance(Pip.transform.position, BoardPoint) / Mathf.Max(1f, session.BungeeSpeed) : 0f;

        // ── is another load worth it? ──
        // A bank trip used to be advised whenever there was air to walk back, so the end of a shift was half a
        // minute of an empty pouch and draining air with nothing to dig into (eval15: a 45.7 s reward gap, d2_s034-38).
        // A trip now has to leave time for half a load at the pace this shift has filled the pouch.
        float _loadStart, _lastLoad = 60f;
        /// <summary>Seconds this load has taken so far (pouch last empty → now), 20-120.</summary>
        public float LoadSeconds => Mathf.Clamp(PhaseTime - _loadStart, 20f, 120f);
        /// <summary>A full pouch: walk it to the Teacup and go out again, or call it a day?</summary>
        public bool WorthBankTrip => session.Shift != null && session.Shift.air > BungeeEta * 2.2f + 20f + 0.5f * LoadSeconds;
        /// <summary>Just banked: is there air for half another load?</summary>
        public bool WorthGoingOut => session.Shift != null && session.Shift.air > BungeeEta + 10f + 0.5f * Mathf.Clamp(_lastLoad, 20f, 120f);
        public Vector3 BoardPoint => PadPos + PadUp * 1.0f;
        public readonly List<Scanner.Blip> Blips = new List<Scanner.Blip>();
        public float BlipAge { get; private set; } = 99f;
        public float BlackoutFade { get; private set; }
        public string LastBlockedText { get; private set; }
        public float LastBlockedTime { get; private set; } = -10f;

        public event Action<GameSession.ShiftSummary> Finished;
        public event Action<Vector3, string, Color> Popup;   // world pos, text, colour
        public event Action<int, float> Haul;                  // ore index, units just picked up (about twice a second)
        public event Action<string, Color> Callout;          // screen message under the odometer

        PlayerInput _input;
        Light _lamp;
        Animation _teacupAnim;
        float _padRadiusFromCenter;
        bool _airLowSaid, _airCritSaid, _cargoFullSaid, _headHomeSaid;
        float _digTalkTimer;
        float _scanCooldown;
        float _loopToolTimer;
        readonly List<GameObject> _flagObjects = new List<GameObject>();
        GameObject _shiftRoot;
        readonly float[] _popupAccum = new float[VoxelMaterials.MaxMaterials];
        float _popupTimer;
        Vector3 _popupPos;

        const float BungeeHoldSeconds = 0.6f;
        const float BoardRadius = 3.6f;

        // ─────────────────────────── lifecycle ───────────────────────────
        public void Begin(int site)
        {
            End(false);
            Site = Mathf.Clamp(site, 0, session.Data.sites.Length - 1);
            session.S.site = Site;
            session.BeginShift();
            _input = InputReader.Instance.State;
            _shiftRoot = new GameObject("Shift");

            PadPos = WorldBuilder.PadPosition(session, Site);
            PadUp = WorldBuilder.PadUp(session, Site);
            _padRadiusFromCenter = (PadPos - world.Center).magnitude;

            BuildTeacup();
            BuildPip();
            BuildCamera();

            FX.SetGravity(world.Center, 5f);
            FX.ClearScars();
            FX.Blasted -= OnBlast;
            FX.Blasted += OnBlast;

            Auto = _shiftRoot.AddComponent<Automation>();
            Auto.session = session; Auto.world = world; Auto.pip = Pip; Auto.tool = Tool;
            Auto.padPos = PadPos;
            Auto.turnipPos = turnip ? turnip.position : world.Center + PadUp * 150f;
            if (deck) { deck.Sync(); Auto.muzzleFor = deck.FireFrom; }

            Gadgets = _shiftRoot.AddComponent<Poppers>();
            Gadgets.session = session; Gadgets.world = world; Gadgets.pip = Pip; Gadgets.tool = Tool; Gadgets.cam = cam.transform;
            Gadgets.Begin();
            foreach (var f in session.S.flags3d) _flagObjects.Add(Gadgets.SpawnFlag(f));
            foreach (var f in _flagObjects) if (f) CamRig.fader.Register(f.transform);
            // the lander, its pad ring and the beacon fade one by one: only what actually blocks the shot ghosts
            // (the whole set used to go at once, so a body in the way turned the pad into a yellow grid and the
            // beacon into a glass pole)
            for (int k = 0; k < Teacup.childCount; k++) CamRig.fader.Register(Teacup.GetChild(k));
            PickLandingShot();

            Finds = _shiftRoot.AddComponent<CurioField>();
            Finds.session = session; Finds.world = world; Finds.shift = this;
            Finds.Begin(Site, PadUp, _padRadiusFromCenter);
            Events = _shiftRoot.AddComponent<ShiftEvents>();
            Events.session = session; Events.world = world; Events.shift = this; Events.curios = Finds;
            Events.Begin();

            _airLowSaid = _airCritSaid = _cargoFullSaid = _headHomeSaid = false;
            _digTalkTimer = 20f;
            Blips.Clear(); BlipAge = 99f; _dryFor = 0f; _drySaid = false; _curiosSaid = 0; _geodesSaid = 0; _deepSaid = 1f;
            BlackoutFade = 0;
            session.Toast += OnToast;
            State = Phase.Landing;
            PhaseTime = 0;
            world.SetFocus(Pip.transform);
            Sfx.Play("teacup_land");
            float musicPick = session.Destroyed01;
            Sfx.Music(musicPick < 0.35f ? "dig_calm" : "dig_mid");
        }

        void OnToast(string title, string body)
        {
            if (title == "NEW ORE!") { Sfx.Play("ore_pickup_rare"); Visual?.Celebrate(); }
        }

        /// <summary>Tears down the shift objects. finish=false means abandon silently (quit to title).</summary>
        public void End(bool finish)
        {
            if (_hitStopUntil > 0f) { _hitStopUntil = 0f; if (GameRoot.I == null || !GameRoot.I.Paused) Time.timeScale = 1f; }
            FX.Blasted -= OnBlast;
            if (Auto) Auto.End();
            if (Gadgets) Gadgets.ClearAll();
            if (Events) Events.End();
            Events = null; Finds = null;
            _flagObjects.Clear();
            if (State != Phase.Idle) session.Toast -= OnToast;
            if (AudioManager.Instance) AudioManager.Instance.StopAllLoops();
            if (_shiftRoot) Destroy(_shiftRoot);
            if (Pip) Destroy(Pip.gameObject);
            if (Teacup) Destroy(Teacup.gameObject);
            if (CamRig) { CamRig.fader.Clear(); CamRig.fadeKeep = null; CamRig.enabled = false; }
            LampOff();
            Pip = null; Tool = null; Visual = null; Teacup = null;
            State = Phase.Idle;
            InputReader.Instance?.SetCursorLocked(false);
        }

        // ─────────────────────────── construction ───────────────────────────
        void BuildTeacup()
        {
            var root = new GameObject("Teacup").transform;
            root.SetParent(_shiftRoot.transform, false);
            var fwd = Vector3.ProjectOnPlane(Vector3.forward, PadUp);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(Vector3.right, PadUp);
            root.rotation = Quaternion.LookRotation(fwd.normalized, PadUp);
            root.position = PadPos;
            var model = Mats.Spawn("Teacup", root);
            if (model != null)
            {
                PipVisual.FitHeight(model.transform, 3.2f);
                _teacupAnim = model.GetComponentInChildren<Animation>();
            }
            else Placeholders.Teacup(root);
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
            // straight-sided body collider so bumping the lander pushes Pip sideways, never down into the ground
            var col = new GameObject("Body").AddComponent<BoxCollider>();
            col.transform.SetParent(root, false);
            col.size = new Vector3(2.5f, 4.4f, 2.5f); col.center = new Vector3(0, 1.0f, 0);
            ThirdPersonCamera.Blockers.Clear();
            ThirdPersonCamera.Blockers.Add(col);   // the lens pushes in front of the lander instead of clipping into it
            // pad ring + beacon so you can always find home
            var ring = Mats.Spawn("PadRing", root);
            if (ring) { PipVisual.FitLongest(ring.transform, PadRadiusVisual * 2f); ring.transform.localPosition = Vector3.up * 0.02f; }
            var beacon = Mats.Spawn("LandingBeacon", root);
            if (beacon) { PipVisual.FitHeight(beacon.transform, 6.5f); beacon.transform.localPosition += new Vector3(-2.6f, 0, -1.2f); }
            else { var b = Placeholders.Beacon(root); b.transform.localPosition = new Vector3(-2.6f, 0, -1.2f); }
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) if (c != col) Destroy(c);
            Teacup = root;
            if (_teacupAnim != null) { var st = _teacupAnim["Deploy"]; if (st != null) { st.wrapMode = WrapMode.ClampForever; st.speed = 0; _teacupAnim.Play("Deploy"); st.time = 0; } }
            Teacup.position = PadPos + PadUp * 26f;
        }

        const float PadRadiusVisual = WorldBuilder.PadRadius;

        void BuildPip()
        {
            var go = new GameObject("Pip");
            go.layer = Layers.Player;
            go.transform.SetParent(_shiftRoot.transform, false);
            go.AddComponent<Rigidbody>();
            go.AddComponent<CapsuleCollider>();
            Pip = go.AddComponent<PipController>();
            Pip.world = world;
            Pip.input = InputReader.Instance.State;
            Pip.cameraTransform = cam.transform;
            Pip.groundMask = ~(1 << Layers.Player);
            Pip.MoveMul = session.MoveMul;
            Pip.FuelMax = session.JetFuel;
            Pip.Fuel = Pip.FuelMax;
            Pip.controlsEnabled = false;

            Tool = go.AddComponent<MiningTool>();
            Tool.pip = Pip; Tool.world = world; Tool.session = session; Tool.input = Pip.input;
            Tool.terrainMask = ~(1 << Layers.Player);
            Tool.controlsEnabled = false;
            Tool.Hit += OnHit;
            Tool.BlockedByHardness += OnBlocked;
            Tool.MoonmilkPopped += OnMoonmilk;

            var visRoot = new GameObject("Visual");
            visRoot.transform.SetParent(go.transform, false);
            Visual = visRoot.AddComponent<PipVisual>();
            Visual.pip = Pip; Visual.tool = Tool;
            Visual.Build();
            Visual.SetTool(session.S.currentTool);
            Visual.SetHidden(true);

            // helmet lamp: off on the sunny surface, warms up as Pip goes underground (Headlamp upgrade = reach)
            var lampGo = new GameObject("Headlamp");
            lampGo.transform.SetParent(go.transform, false);
            lampGo.transform.localPosition = new Vector3(0f, 1.35f, 0.45f);
            _lamp = lampGo.AddComponent<Light>();
            _lamp.type = LightType.Point;
            _lamp.color = new Color(1f, 0.86f, 0.64f);
            _lamp.range = 7.5f + 2.5f * session.HeadlampLevel;
            _lamp.intensity = 0f;
            _lamp.shadows = LightShadows.None;
            _lamp.renderMode = LightRenderMode.ForcePixel;

            var door = DoorPoint();
            Pip.Teleport(door, PadUp);
            go.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(door - PadPos, PadUp).normalized, PadUp);
            Pip.Teleport(door, PadUp);
        }

        static readonly Vector3[] LampProbe = { new Vector3(0, 1, 0), new Vector3(0.7f, 0.7f, 0), new Vector3(-0.7f, 0.7f, 0), new Vector3(0, 0.7f, 0.7f), new Vector3(0, 0.7f, -0.7f), new Vector3(1, 0.15f, 0), new Vector3(-1, 0.15f, 0), new Vector3(0, 0.15f, 1), new Vector3(0, 0.15f, -1) };

        /// <summary>The lamp follows how enclosed Pip is (rock overhead and around), not just depth.</summary>
        void UpdateLamp(Vector3 pipPos, float dt)
        {
            if (!_lamp) return;
            var up = Pip.Up;
            var rot = Quaternion.FromToRotation(Vector3.up, up);
            var head = pipPos + up * 1.2f;
            int solid = 0;
            for (int i = 0; i < LampProbe.Length; i++)
                if (world.SampleDensity(head + rot * LampProbe[i] * 3f) > VoxelWorld.Iso) solid++;
            float enclosed = solid / (float)LampProbe.Length;
            float dark = Mathf.Clamp01(Mathf.Max(enclosed * 1.4f - 0.15f, (Depth - 2f) / 5f));
            float want = dark * (1.5f + 0.4f * session.HeadlampLevel);
            _lamp.intensity = Mathf.MoveTowards(_lamp.intensity, want, dt * 2.5f);
            // drawn by the toon shader as a lantern (the URP light itself stays off: its inverse-square falloff
            // left the rock 3 m away a tenth as bright, and one less per-pixel light is cheaper too)
            _lamp.enabled = false;
            // the lamp shines from just behind Pip toward the view (a lantern held up by the lens), so the faces you
            // look at are the lit ones; from Pip's head it lit the walls round Pip evenly and the tunnel read flat
            var lampAt = head;
            if (cam)
            {
                var toCam = cam.transform.position - head;
                float tc = toCam.magnitude;
                if (tc > 0.1f) lampAt = head + toCam / tc * Mathf.Min(1.4f, tc * 0.6f);
            }
            Shader.SetGlobalVector(PipLampId, new Vector4(lampAt.x, lampAt.y, lampAt.z, _lamp.range));
            Shader.SetGlobalColor(PipLampColId, new Color(_lamp.color.r * _lamp.intensity * 0.8f, _lamp.color.g * _lamp.intensity * 0.8f, _lamp.color.b * _lamp.intensity * 0.8f, _lamp.intensity));
        }

        static readonly int PipLampId = Shader.PropertyToID("_PipLamp"), PipLampColId = Shader.PropertyToID("_PipLampCol");
        static void LampOff() => Shader.SetGlobalColor(PipLampColId, Color.clear);

        /// <summary>
        /// A fresh seam waits a few steps past the door every landing, so the first swing finds ore within
        /// seconds. If Clover asked for an ore the current tool can cut, the seam is that ore.
        /// </summary>
        void PaintStarterSeam()
        {
            var fwd = Teacup ? Vector3.ProjectOnPlane(Teacup.forward, PadUp).normalized : Vector3.zero;
            if (fwd.sqrMagnitude < 0.5f) fwd = Vector3.ProjectOnPlane(Vector3.forward, PadUp).normalized;
            var dir = (PadPos + fwd * 6.4f - world.Center).normalized;
            var surf = world.SurfacePoint(dir);
            byte ore = VoxelMaterials.Pebblite;
            var req = session.S.activeRequest;
            if (req != null && req.kind == "ore" && !req.complete)
            {
                byte want = VoxelMaterials.FromKey(req.target);
                if (VoxelMaterials.IsOre(want) && VoxelMaterials.Get(want).hardness <= session.ToolTier) ore = want;
            }
            int n = world.PaintSphere(surf - dir * 0.6f, 2.1f, ore);
            n += world.PaintSphere(surf - dir * 1.8f + fwd * 1.4f, 1.5f, ore, 0.8f);
            Debug.Log($"[SHATTERDAY] starter seam: {n} voxels of {VoxelMaterials.Get(ore).displayName}");
        }

        Vector3 DoorPoint()
        {
            var fwd = Teacup ? Teacup.forward : Vector3.ProjectOnPlane(Vector3.forward, PadUp).normalized;
            return PadPos + fwd * 4.4f + PadUp * 0.6f;
        }

        void BuildCamera()
        {
            CamRig = cam.GetComponent<ThirdPersonCamera>();
            if (!CamRig) CamRig = cam.gameObject.AddComponent<ThirdPersonCamera>();
            CamRig.target = Pip;
            CamRig.world = world;
            CamRig.input = Pip.input;
            CamRig.collisionMask = ~(1 << Layers.Player);
            CamRig.controlsEnabled = false;
            CamRig.enabled = true;
            Tool.cam = CamRig;
            CamRig.SnapBehind();
        }

        // ─────────────────────────── per frame ───────────────────────────
        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("ShiftController.Update");
            if (State == Phase.Idle || session.Shift == null) return;
            float dt = Time.deltaTime;
            PhaseTime += dt;
            switch (State)
            {
                case Phase.Landing: UpdateLanding(dt); break;
                case Phase.Playing: UpdatePlaying(dt); break;
                case Phase.Leaving: UpdateLeaving(dt); break;
                case Phase.Blackout: UpdateBlackout(dt); break;
            }
            UpdateHitStop();
            BlipAge += dt;
            if (State == Phase.Playing) UpdateDrySpell(dt);
            if (_popupTimer > 0) { _popupTimer -= dt; if (_popupTimer <= 0) FlushPopups(); }
        }

        // ─────────────────────────── landing shot ───────────────────────────
        // A wide shot of the Teacup dropping onto the pad, from whichever side has a clear line of sight,
        // then a glide down behind Pip as the door opens.
        Vector3 _landCamDir;
        /// <summary>(distance out, height) of the landing and leaving shots' lens, start and end.</summary>
        static readonly Vector2[] LandShotSpots = { new Vector2(15.5f, 4.2f), new Vector2(12.5f, 6f), new Vector2(13f, 3.6f), new Vector2(15f, 2.6f) };

        void PickLandingShot()
        {
            var fwd = Vector3.ProjectOnPlane(Teacup ? Teacup.forward : Vector3.forward, PadUp).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(Vector3.right, PadUp).normalized;
            float best = float.MaxValue;
            _landCamDir = -fwd;
            var aim = PadPos + PadUp * 2f;
            for (int i = 0; i < 12; i++)
            {
                var d = Quaternion.AngleAxis(i * 30f, PadUp) * fwd;
                var c = PadPos + PadUp * 6f + d * 14f;
                int solid = 0;
                for (int s = 0; s <= 12; s++)
                    if (world.SampleDensity(Vector3.Lerp(c, aim, s / 12f)) > VoxelWorld.Iso - 16) solid++;
                if (world.SampleDensity(c) > VoxelWorld.Iso - 40) solid += 20;
                // (and the lower spots the shot really flies through: the landing starts 15.5 m out and 4.2 m up, the
                // leaving shot drops to 2.6 m up; parked in a hill there, the lens guard had to drag it out every
                // frame, 974 frames in one two-day bot run)
                foreach (var e in LandShotSpots)
                    if (world.SampleDensity(PadPos + PadUp * e.y + d * e.x) > VoxelWorld.Iso - 16) solid += 20;
                // prefer a three-quarter view from behind the cup: the hand-off to the follow camera is then short
                float score = solid * 10f + Vector3.Angle(d, Quaternion.AngleAxis(35f, PadUp) * -fwd) / 90f;
                if (score < best) { best = score; _landCamDir = d; }
            }
            CamRig.fadeKeep = Teacup;
            UpdateLandingCamera(0f);
        }

        void UpdateLandingCamera(float k)
        {
            float dolly = Mathf.Lerp(15.5f, 12.5f, k);
            var pos = PadPos + PadUp * Mathf.Lerp(4.2f, 6f, k) + _landCamDir * dolly;
            var look = Vector3.Lerp(Teacup.position + PadUp * 1.6f, PadPos + PadUp * 1.2f, 0.35f);
            CamRig.SetCinematic(pos, look, PadUp);
        }

        void UpdateLanding(float dt)
        {
            const float dur = 2.2f;
            float k = Mathf.Clamp01(PhaseTime / dur);
            float e = 1f - Mathf.Pow(1f - k, 3f);
            Teacup.position = PadPos + PadUp * Mathf.Lerp(26f, 0f, e);
            Teacup.rotation = Quaternion.AngleAxis((1f - e) * 140f, PadUp) * Quaternion.LookRotation(Vector3.ProjectOnPlane(Teacup.forward, PadUp).normalized, PadUp);
            if (_teacupAnim != null) { var st = _teacupAnim["Deploy"]; if (st != null) st.time = Mathf.Clamp01((k - 0.6f) / 0.4f) * st.length; }
            if (k > 0.8f && Teacup.GetComponentInChildren<ParticleSystem>() == null && PhaseTime - dt < dur * 0.8f + 0.0001f)
                FX.Puff(PadPos, new Color(0.95f, 0.9f, 0.85f, 0.7f), 14, 3f, 3f, 1.2f, 1.1f);
            if (k < 1f) UpdateLandingCamera(k);
            if (k >= 1f)
            {
                State = Phase.Playing;
                PhaseTime = 0;
                _loadStart = 0f; _lastLoad = 60f;
                // probes: one landing frame took 203 ms in eval12 and the frame named no culprit below this method
                using (Shatterday.Core.Telemetry.Watch("Land.Show")) Visual.SetHidden(false);
                Visual.Greet();   // pass 79: Pip turns round and waves hello, so the face shows once a shift
                using (Shatterday.Core.Telemetry.Watch("Land.Teleport")) Pip.Teleport(DoorPoint(), PadUp);
                // Step out facing away from the landing camera, so the follow camera starts on its side of the cup.
                // Facing any old way, the glide from the landing shot to the follow camera could pass through the
                // lander, which then ghosted over Pip (eval17 04_on_pad). (The cup spins as it lands, so its door
                // can end up anywhere; only with the landing camera dead behind the cup would the boom cross it.)
                var awayFromShot = Vector3.ProjectOnPlane(-_landCamDir, PadUp);
                if (awayFromShot.sqrMagnitude > 0.01f && Vector3.Dot(_landCamDir, Vector3.ProjectOnPlane(Teacup.forward, PadUp).normalized) > -0.85f)
                    Pip.transform.rotation = Quaternion.LookRotation(awayFromShot.normalized, PadUp);
                using (Shatterday.Core.Telemetry.Watch("Land.Seam")) PaintStarterSeam();
                Pip.controlsEnabled = true;
                Tool.controlsEnabled = true;
                CamRig.controlsEnabled = true;
                using (Shatterday.Core.Telemetry.Watch("Land.Snap")) CamRig.SnapBehind();
                CamRig.ReleaseCinematic(0.7f);
                CamRig.fadeKeep = null;
                CamRig.Shake(0.35f);
                InputReader.Instance.SetCursorLocked(true);
                using (Shatterday.Core.Telemetry.Watch("Land.Audio"))
                {
                    Sfx.Play("door_hiss");
                    // day 1: Clover's hello waits for the first ore (the HUD says it, pass 86: one thing at a time)
                    if (session.S.day > 1 && UnityEngine.Random.value < 0.45f) Sfx.Say("grumble.land");
                }
            }
        }

        void UpdatePlaying(float dt)
        {
            var sh = session.Shift;
            var inp = _input;
            var pipPos = Pip.transform.position;

            // depth below the landing pad surface
            Depth = Mathf.Max(0f, _padRadiusFromCenter - (pipPos - world.Center).magnitude);
            sh.maxDepth = Mathf.Max(sh.maxDepth, Depth);
            session.PipDepth = Depth;
            if (session.DeepMul > _deepSaid)
            {
                _deepSaid = session.DeepMul;
                Callout?.Invoke(_deepSaid >= 1.5f ? "DEEPER VEINS! Ore here counts ×1.5" : "DEEP VEINS! Ore down here counts ×1.25", new Color(0.55f, 0.95f, 1f));
                Sfx.Play("ore_pickup_rare", 0.8f, 0.7f, 0f);
            }
            sh.distance = Pip.DistanceTravelled;
            UpdateLamp(pipPos, dt);
            session.UpdateRequestProgress();

            // air
            if (!session.TickAir(dt, Events ? Events.AirDrain : 0f)) { StartBlackout(); return; }
            AirCallouts(sh);

            // safety net: if physics ever shoves Pip into solid rock (through the surface mesh), pop them back out
            if (!Pip.Bungeeing)
            {
                var up = Pip.Up;
                bool embedded = world.IsSolidAt(pipPos + up * 0.3f) && world.IsSolidAt(pipPos + up * 0.7f) && world.IsSolidAt(pipPos + up * 1.1f);
                _embeddedTime = embedded ? _embeddedTime + dt : 0f;
                if (_embeddedTime > 0.3f)
                {
                    _embeddedTime = 0f;
                    var dir = (pipPos - world.Center).normalized;
                    var surf = world.SurfacePoint(dir);
                    Pip.Teleport(surf + dir * 0.8f, dir);
                    Debug.Log("[SHATTERDAY] Pip was stuck inside rock; popped back to the surface");
                }
            }

            // board the Teacup
            NearTeacup = (pipPos - BoardPoint).magnitude < BoardRadius;
            AudioManager.SetMuffle(Mathf.InverseLerp(2.5f, 14f, Depth));
            if (NearTeacup && inp.interactPressed) { StartLeaving(); return; }
            // walk a pouchful back to the Teacup to bank it, then head out again
            if (NearTeacup && !Pip.Bungeeing && Time.time > _bankReadyAt && session.CargoUsed() > 0.5f) BankAtTeacup(pipPos);

            // bungee home
            if (Pip.Bungeeing)
            {
                Pip.TickBungee(session.BungeeSpeed, dt);
                BungeeHold = 1f;
            }
            else if (inp.bungee)
            {
                BungeeHold += dt / BungeeHoldSeconds;
                if (BungeeHold >= 1f)
                {
                    Sfx.Play("bungee_zip");
                    if ((Pip.transform.position - BoardPoint).magnitude >= 50f) session.Unlock("bungee");
                    Pip.StartBungee(BoardPoint, () => StartLeaving());
                }
            }
            else BungeeHold = Mathf.Max(0, BungeeHold - dt * 3f);

            // gadgets
            if (inp.cyclePopperPressed) { Gadgets.CycleSelection(); Sfx.Play("ui_click"); }
            if (inp.popperPressed && !Pip.Bungeeing)
            {
                if (!Gadgets.Use()) { Sfx.Play("cant_afford", 0.6f); LastBlockedText = "No poppers — buy some at the Workbench"; LastBlockedTime = Time.time; }
            }
            if (inp.scanPressed && _scanCooldown <= 0) Scan();
            _scanCooldown -= dt;

            // tool loop sounds
            UpdateToolLoops(dt);

            // camera: hide Pip when the camera is squeezed in a tunnel
            Visual.SetHidden(CamRig.TooClose);

            // the Big Grumble chats while you dig its face
            if (Tool.Firing) _digTalkTimer -= dt;
            if (_digTalkTimer <= 0)
            {
                _digTalkTimer = UnityEngine.Random.Range(40f, 75f);
                if (UnityEngine.Random.value < 0.5f) Sfx.Say("grumble.dig_face");
            }
            if (Pip.AirborneTime > 15f) session.Unlock("airborne");
        }

        void AirCallouts(ShiftState sh)
        {
            float frac = sh.air / Mathf.Max(1f, sh.airMax);
            float eta = BungeeEta;
            if (!_headHomeSaid && sh.air < eta + 8f && sh.air > 10f && (Pip.transform.position - BoardPoint).magnitude > 15f)
            {
                _headHomeSaid = true;
                Sfx.Say("clover.air_low");
            }
            else if (!_airLowSaid && frac < 0.3f && sh.air > 12f)
            {
                _airLowSaid = true;
                Sfx.Play("air_alert_beep");
                if (!_headHomeSaid) Sfx.Say("clover.air_low");
            }
            if (!_airCritSaid && sh.air < 10f)
            {
                _airCritSaid = true;
                Sfx.Say("clover.air_critical", true);
            }
            Sfx.Loop("air_critical_alarm", sh.air < 10f && sh.air > 0f, 0.5f);
            if (!_cargoFullSaid && session.CargoUsed() >= session.CargoCapacity * 0.97f)   // 39/40 counts: a last unit rarely fits a whole bite
            {
                _cargoFullSaid = true;
                bool time = WorthBankTrip;
                // Clover's line says "go sell": only true when there's no time left for a trip to the Teacup
                if (!time) Sfx.Say("clover.cargo_full");
                // "full" only once the counter reads full: at 39/40 it said FULL beside a pouch that wasn't (eval16)
                string what = session.CargoUsed() >= session.CargoCapacity - 0.5f ? "POUCH FULL!" : "POUCH NEARLY FULL!";
                Callout?.Invoke(time ? what + " Walk it back to the Teacup to bank it" : what + " Time to head home", new Color(1f, 0.42f, 0.48f));
            }
        }

        void UpdateToolLoops(float dt)
        {
            var kind = session.CurrentTool.id;
            bool firing = Tool.Firing && Tool.HasTarget && !Tool.TargetTooHard;
            // the Buzzy Saw shares the drill's motor loop, pitched up into a buzz
            Sfx.Loop("drill_loop", firing && (kind == "twirly_drill" || kind == "buzzy_saw"), 0.6f, (kind == "buzzy_saw" ? 1.3f : 0.9f) + session.ToolRate * 0.05f);
            Sfx.Loop("laser_loop", firing && kind == "sunbeam_laser", 0.55f);
            Sfx.Loop("plasma_loop", firing && kind == "plasma_whisk", 0.55f);
            Sfx.Loop("jetpack_loop", Pip.Jetting, 0.45f);
        }

        void Scan()
        {
            _scanCooldown = 2.5f;
            Sfx.Play("scanner_ping");
            FX.Ring(Pip.transform.position + Pip.Up * 0.2f, Pip.Up, Mathf.Min(session.ScannerRange, 30f), new Color(0.3f, 0.95f, 0.85f, 0.45f), 30);
            // the sweep you can see: a cyan band racing out over the ground to the scanner's range
            FX.Wave(Pip.transform.position, Pip.Up, session.ScannerRange, new Color(0.35f, 1f, 0.9f, 0.45f), 1.5f, 1.8f);
            FX.ScanPulse(Pip.transform.position, session.ScannerRange, new Color(0.3f, 1f, 0.88f), 1.6f);
            Scanner.Scan(world, Pip.transform.position, session.ScannerRange, 2, Blips);
            var here = Pip.transform.position;
            Scanner.SortByDistance(Blips, here);
            BlipAge = 0;
            Geodes.InRange(session, Pip.transform.position, session.ScannerRange, GeodePings);
            // the curio line once per new curio in range, not on every scan (it was up in a large share of frames)
            int curios = Finds ? Finds.Ping(Pip.transform.position, session.ScannerRange) : 0;
            if (curios > _curiosSaid)
            {
                _curiosSaid = curios;
                Callout?.Invoke("A curio is nearby! Look for the sparkle", new Color(1f, 0.85f, 0.4f));
            }
            else if (curios < _curiosSaid) _curiosSaid = curios;          // picked up or out of range
            else if (GeodePings.Count > _geodesSaid)
            {
                _geodesSaid = GeodePings.Count;
                Callout?.Invoke("A hollow geode is nearby! Dig into it", new Color(1f, 0.62f, 0.86f));
            }
            if (GeodePings.Count < _geodesSaid) _geodesSaid = GeodePings.Count;
        }

        // ─────────────────────────── dry spells ───────────────────────────
        // Too long with nothing in the pouch: Pip's nose twitches and the nearest diggable ore lights up,
        // so a lost first-timer is never more than ~18 s from a lead.
        float _dryFor;
        bool _drySaid;
        int _curiosSaid, _geodesSaid;
        float _deepSaid;   // the richest deep-vein tier already announced this shift (1 = none)
        float _lastOreAt = -10f; int _oreStreak;
        const float DrySpell = 18f;

        void UpdateDrySpell(float dt)
        {
            if (session.CargoUsed() >= 0.5f || BlipAge < 10f || !Pip) { _dryFor = 0f; return; }
            _dryFor += dt;
            if (_dryFor < DrySpell) return;
            _dryFor = 0f;
            Scanner.Scan(world, Pip.transform.position, session.ScannerRange, 2, Blips, session.ToolTier);
            if (Blips.Count == 0) return;
            var here = Pip.transform.position;
            Scanner.SortByDistance(Blips, here);
            if (Blips.Count > 3) Blips.RemoveRange(3, Blips.Count - 3);
            BlipAge = 0;
            Sfx.Play("scanner_ping", 0.4f, 1.25f);
            if (!_drySaid) { _drySaid = true; Callout?.Invoke("Psst! Pip sniffed out some ore nearby", new Color(0.45f, 1f, 0.9f)); }
        }

        // ─────────────────────────── digging feedback ───────────────────────────
        // ─────────────────────────── hit feel ───────────────────────────
        float _hitStopUntil, _lastHitStop = -10f;

        /// <summary>Freeze the world for a few frames so a big hit lands (real time, so it can't stick).</summary>
        void HitStop(float seconds)
        {
            if (GameRoot.I != null && GameRoot.I.Paused) return;
            if (Time.unscaledTime - _lastHitStop < 0.35f) return;
            _lastHitStop = Time.unscaledTime;
            _hitStopUntil = Time.unscaledTime + seconds;
            Time.timeScale = 0.06f;
        }

        /// <summary>A blast close to Pip lands with a beat of hitstop: the nearer, the longer.</summary>
        void OnBlast(Vector3 pos, float radius)
        {
            if (!Pip || State == Phase.Idle) return;
            float reach = radius * 4f + 4f;
            float d = Vector3.Distance(Pip.transform.position, pos);
            if (d > reach) return;
            _lastHitStop = -10f;
            HitStop(Mathf.Lerp(0.09f, 0.035f, d / reach));
        }

        void UpdateHitStop()
        {
            if (_hitStopUntil <= 0f || Time.unscaledTime < _hitStopUntil) return;
            _hitStopUntil = 0f;
            if (GameRoot.I == null || !GameRoot.I.Paused) Time.timeScale = 1f;
        }

        void OnHit(Vector3 point, DigResult r, bool crit)
        {
            var toPip = Pip.transform.position + Pip.Up * 0.7f;
            var n = (Tool.MuzzlePosition - point).normalized;
            var kind = session.CurrentTool.kind;
            var toolId = session.CurrentTool.id;
            bool heavy = toolId == "thumper_hammer";
            byte rockMat = 0; float rockAmt = 0;
            float oreUnits = 0f; byte richOre = 0; float richAmt = 0f;
            for (byte m = 1; m < VoxelMaterials.MaxMaterials; m++)
            {
                float v = r.removedByMaterial[m];
                if (v <= 0) continue;
                if (VoxelMaterials.IsOre(m))
                {
                    var oc = VoxelMaterials.Get(m).color;
                    FX.OreSparks(point, toPip, oc, Mathf.Clamp((int)(v * 3), 1, 4));
                    FX.Gems(point + n * 0.2f, toPip, Pip.Up, oc, Mathf.Clamp((int)(v * 4) + 1, 1, 6));
                    oreUnits += v * session.Data.unitsPerM3;
                    if (v > richAmt) { richAmt = v; richOre = m; }
                    _dryFor = 0f;
                    _popupAccum[m] += v * session.Data.unitsPerM3 * session.Shift.groove * session.DeepMul;
                    _popupPos = point;
                    if (_popupTimer <= 0) _popupTimer = 0.45f;
                    int ore = session.OreIndexOf(m);
                    // the pickup climbs in pitch through an unbroken streak, like coins in a row
                    if (Time.time - _lastOreAt > 2.5f) _oreStreak = 0;
                    _lastOreAt = Time.time; _oreStreak++;
                    Sfx.Play(ore >= 4 ? "ore_pickup_rare" : "ore_pickup", 0.6f, 1f + Mathf.Min(_oreStreak, 12) * 0.025f, 0.03f);
                }
                else if (v > rockAmt) { rockAmt = v; rockMat = m; }
            }
            if (rockMat != 0)
            {
                Color32 rc = VoxelMaterials.Get(rockMat).color;
                float chip = heavy ? 0.27f : kind == "beam" ? 0.11f : 0.2f;
                FX.Debris(point + n * 0.2f, n, rc, Mathf.Clamp((int)(r.totalRemoved * 6) + (heavy ? 6 : 4), 4, 16), heavy ? 3.6f : 2.9f, chip);
                // ...and a couple of real stones knocked out of the face that tumble, bounce and settle (chips alone
                // read as "a few specks" in eval10)
                FX.Chunks(point + n * 0.15f, n, rc, heavy ? 3 : kind == "beam" ? 1 : 2, heavy ? 0.42f : 0.3f);
                // a puff of rock dust in the rock's own colour (lifted toward white so it reads as dust)
                // (thin: thick pale dust drifting over Pip turned the hero into a ghost in stills)
                var dust = Color.Lerp((Color)rc, new Color(0.95f, 0.9f, 0.88f), 0.3f); dust.a = 0.36f;
                if (kind != "beam" || UnityEngine.Random.value < 0.35f)
                    FX.Puff(point + n * 0.35f, dust, heavy ? 4 : 2, 0.25f, heavy ? 1.3f : 0.8f, heavy ? 0.75f : 0.5f, 0.7f);
            }
            // the bite leaves a fresh, paler scar ringed with cracks that lasts half a minute
            FX.DigScar(point, session.ToolRadius);
            // the rock glows warm round the bite for a moment, so the contact point always reads
            FX.DigGlow(point, kind == "beam" ? new Color(1f, 0.75f, 0.35f) : new Color(1f, 0.6f, 0.3f), heavy ? 0.9f : kind == "beam" ? 0.5f : 0.65f);
            // contact flash at the bite
            if (kind != "beam" && kind != "swarm")
            {
                FX.Flash(point + n * 0.15f, new Color(1f, 0.9f, 0.7f, 0.55f), heavy ? 1.1f : 0.7f, 0.07f);
                // metal on stone: a spray of white-hot shards off the strike
                FX.HotStreaks(point + n * 0.1f, n, heavy ? 8 : 5, heavy ? 11f : 8.5f, heavy ? 0.09f : 0.07f);
            }
            // each tool bites differently, so an upgrade shows on screen and not only in the numbers:
            // the hammer slams a dust ring across the face, the drill grinds a spiral of hot sparks,
            // the beams scorch and spit embers
            if (heavy)
            {
                var ringCol = Color.Lerp(rockMat != 0 ? (Color)VoxelMaterials.Get(rockMat).color : new Color(0.8f, 0.75f, 0.8f), new Color(0.97f, 0.93f, 0.88f), 0.45f);
                ringCol.a = 0.5f;
                FX.Ring(point + n * 0.05f, n, 1.5f, ringCol, 10);
            }
            else if (kind == "drill")
                FX.Swirl(point + n * 0.12f, n, new Color32(255, 196, 92, 255), 5, 3.2f, 5.5f);
            else if (kind == "beam")
            {
                FX.Swirl(point + n * 0.08f, n, toolId == "plasma_whisk" ? new Color32(214, 150, 255, 255) : new Color32(255, 150, 70, 255), 3, 2.4f, 1.2f);
                FX.Flash(point + n * 0.1f, toolId == "plasma_whisk" ? new Color(0.8f, 0.55f, 1f, 0.6f) : new Color(1f, 0.72f, 0.35f, 0.6f), 0.9f, 0.06f);
            }
            // a vein breaking open: a flash in the ore's own colour, so a rich hit reads at a glance
            if (oreUnits >= 1.5f && richOre != 0)
            {
                var oc = (Color)VoxelMaterials.DisplayColor(richOre); oc.a = 0.7f;
                FX.Flash(point + n * 0.25f, oc, Mathf.Lerp(1.1f, 2f, Mathf.InverseLerp(1.5f, 6f, oreUnits)), 0.12f);
                CamRig.Kick(-n, 0.05f);
            }
            if (crit)
            {
                Popup?.Invoke(point, "CRIT!", new Color(1f, 0.8f, 0.25f));
                FX.Puff(point, new Color(1f, 0.85f, 0.4f, 0.9f), 5, 0.3f, 2f, 0.4f, 0.3f);
                FX.Flash(point + n * 0.2f, new Color(1f, 0.8f, 0.35f, 1f), 1.8f, 0.12f);
                HitStop(0.05f);
                CamRig.Kick(-n, 0.08f);
            }
            else if (oreUnits >= 2.5f) HitStop(0.03f);
            float pitch = UnityEngine.Random.Range(0.94f, 1.07f);
            switch (toolId)
            {
                case "pebble_pick": Sfx.Play("pick_tap", 0.8f, pitch); CamRig.Kick(-n, 0.035f); CamRig.Shake(0.03f); break;
                case "thumper_hammer": Sfx.Play("hammer_thump", 0.85f, pitch); CamRig.Kick(-n, 0.08f); CamRig.Shake(0.1f); break;
                case "bumblebee_swarm": Sfx.Play("swarm_launch", 0.5f, pitch); Sfx.Play("swarm_impact", 0.6f, pitch); break;
                default: if (kind == "drill") CamRig.Kick(-n, 0.015f); break;
            }
            if (kind == "beam" || kind == "swarm")
            {
                FX.Shot(Tool.MuzzlePosition, point, session.CurrentTool.id == "plasma_whisk" ? new Color(0.8f, 0.5f, 1f) : new Color(1f, 0.92f, 0.45f), 0.06f, 0.12f, null);
            }
            if (r.totalRemoved > 1.2f) Sfx.Play("rock_crumble", 0.5f, 1f, 0.15f);

            // jackpot geodes: crack one open, or hear one through the rock
            int gi = Geodes.TryCrack(session, point, r, out float cache);
            if (gi >= 0) GeodeJackpot(session.S.geodes[gi], cache, toPip);
            else
            {
                int hollow = Geodes.Hollow(session, point);
                if (hollow >= 0 && hollow != _hollowHinted)
                {
                    _hollowHinted = hollow;
                    Callout?.Invoke("That sounds hollow… keep digging!", new Color(1f, 0.62f, 0.86f));
                    Sfx.Play("hammer_thump", 0.35f, 0.62f, 0.3f);
                }
            }
        }

        int _hollowHinted = -1;
        float _bankReadyAt;

        Vector3 cup0() => Teacup ? Teacup.position + PadUp * 2.4f : BoardPoint;

        void BankAtTeacup(Vector3 pipPos)
        {
            _bankReadyAt = Time.time + 1.5f;
            // the richest ore in the pouch colours the gems that hop into the cup
            var sh = session.Shift;
            int best = -1; float bestV = 0;
            for (int i = 0; i < session.OreCount; i++) { float v = sh.cargo[i] * session.Price(i); if (v > bestV) { bestV = v; best = i; } }
            bool close = session.CloseCallNow;
            float n = session.BankCargo();
            if (n < 0.5f) return;
            if (close)
            {
                Popup?.Invoke(cup0(), $"CLOSE CALL! +{GameSession.CloseCallBonus * 100f:0}% ore", new Color(1f, 0.62f, 0.3f));
                Sfx.Play("achievement_fanfare", 0.45f, 1.15f);
                Shatterday.Core.Telemetry.Count("closeCall");
            }
            Color gc = best >= 0 ? VoxelMaterials.DisplayColor((byte)(VoxelMaterials.FirstOre + best)) : new Color(1f, 0.82f, 0.35f);
            var cup = Teacup ? Teacup.position + PadUp * 1.4f : BoardPoint;
            FX.Gems(pipPos + Pip.Up * 0.9f, cup, PadUp, gc, Mathf.Clamp(Mathf.RoundToInt(n / 4f), 4, 16));
            FX.Ring(PadPos + PadUp * 0.2f, PadUp, 3.2f, new Color(0.35f, 0.95f, 0.85f, 0.55f), 28);
            Sfx.Play("sell_coins_cascade", 0.55f);
            Sfx.Play("upgrade_buy", 0.5f);
            Popup?.Invoke(cup, $"+{Mathf.RoundToInt(n)} banked", new Color(0.45f, 1f, 0.9f));
            _cargoFullSaid = false;
            _lastLoad = PhaseTime - _loadStart; _loadStart = PhaseTime;
            bool more = WorthGoingOut;
            Callout?.Invoke(more ? "BANKED! Back to digging" : "BANKED! That's a full day: hop in (E) and head home", new Color(0.45f, 1f, 0.9f));
            if (sh.bankTrips == 1) session.Unlock("first_bank");
        }
        public readonly List<Vector3> GeodePings = new List<Vector3>();

        void GeodeJackpot(GeodeState g, float cache, Vector3 toPip)
        {
            var lining = (Color)VoxelMaterials.Get(g.material).color;
            Color32 gold = VoxelMaterials.Get(g.cache).color;
            var up = (g.pos - world.Center).normalized;
            FX.Gems(g.pos, toPip, Pip.Up, gold, 18);
            FX.Gems(g.pos, toPip, Pip.Up, lining, 8);
            FX.Flash(g.pos, new Color(1f, 0.85f, 0.45f, 1f), g.radius * 2.6f, 0.35f);
            FX.Ring(g.pos + up * 0.4f, up, g.radius + 2f, new Color(1f, 0.8f, 0.4f, 0.6f), 36);
            FX.Puff(g.pos, new Color(1f, 0.9f, 0.7f, 0.8f), 10, 0.5f, 2.6f, 0.7f, 0.5f);
            _lastHitStop = -10f;
            HitStop(0.11f);
            CamRig.Shake(0.35f);
            Sfx.Play("collection_complete");
            Sfx.Play("ore_pickup_rare", 1f, 0.85f, 0f);
            int ore = session.OreIndexOf(g.cache);
            string name = ore >= 0 ? session.Data.ores[ore].name : "ore";
            // the opened geode drops off the scan: its "GEODE 2m down" tag lingered for the rest of the ping (eval16)
            for (int i = GeodePings.Count - 1; i >= 0; i--) if ((GeodePings[i] - g.pos).sqrMagnitude < 4f) GeodePings.RemoveAt(i);
            Callout?.Invoke("★ GEODE JACKPOT! ★", new Color(1f, 0.82f, 0.3f));
            if (cache >= 0.5f) Popup?.Invoke(g.pos, $"+{Mathf.RoundToInt(cache)} {name}", (Color)gold);
            session.Notify("JACKPOT!", cache >= 0.5f ? $"A geode full of {name}" : "Pouch full - the cache spilled!");
            if (session.S.geodesCracked == 1) Sfx.Say("clover.geode", true);
            StartCoroutine(GeodeFountain(g.pos, up, toPip, gold));
        }

        /// <summary>The jackpot keeps going for a couple of seconds: gems and gold sparks fountain out of the open
        /// geode in pulses, so the moment still reads a beat later (eval15: "the geode jackpot has no fanfare").</summary>
        System.Collections.IEnumerator GeodeFountain(Vector3 pos, Vector3 up, Vector3 toPip, Color32 gold)
        {
            for (int i = 0; i < 8; i++)
            {
                yield return new WaitForSeconds(0.3f);
                if (State != Phase.Playing || !Pip) yield break;
                FX.Gems(pos + up * 0.4f, toPip, Pip.Up, gold, 5);
                FX.HotStreaks(pos + up * 0.3f, up, 6, 9f, 0.09f);
                FX.Flash(pos + up * 0.6f, new Color(1f, 0.85f, 0.45f, 0.8f), 3.2f + (i % 2) * 1.2f, 0.25f);
                if (i % 3 == 0) Sfx.Play("ore_pickup_rare", 0.5f, 1.1f + i * 0.05f);
            }
        }

        void FlushPopups()
        {
            for (byte m = VoxelMaterials.FirstOre; m <= VoxelMaterials.LastOre; m++)
            {
                if (_popupAccum[m] < 0.5f) continue;
                int ore = session.OreIndexOf(m);
                // the haul counter on the pouch shows it (a world label drifted to the screen edge as the camera turned)
                Haul?.Invoke(ore, _popupAccum[m]);
                _popupAccum[m] = 0;
            }
        }

        void OnBlocked(byte mat)
        {
            var info = VoxelMaterials.Get(mat);
            if (mat == VoxelMaterials.Padstone) LastBlockedText = "That's the landing pad — it doesn't budge!";
            else
            {
                string need = "a stronger tool";
                foreach (var t in session.Data.tools) if (t.tier >= info.hardness) { need = "the " + t.name; break; }
                LastBlockedText = $"{info.displayName} is too hard! You need {need}.";
            }
            LastBlockedTime = Time.time;
            Sfx.Play("cant_afford", 0.5f);
        }

        void OnMoonmilk(Vector3 p)
        {
            FX.Blast(p, (p - world.Center).normalized, 3.2f, VoxelMaterials.Get(VoxelMaterials.Moonmilk).color);
            Sfx.Play("moonmilk_pop");
            CamRig.Shake(0.6f);
            Popup?.Invoke(p, "POP!", new Color(0.85f, 0.95f, 1f));
        }

        // ─────────────────────────── ending the shift ───────────────────────────
        void StartLeaving()
        {
            if (State != Phase.Playing) return;
            if (session.Shift.air < 3f) session.Unlock("close_call");
            State = Phase.Leaving;
            PhaseTime = 0;
            if (Pip.Bungeeing) Pip.StopBungee();
            Pip.controlsEnabled = false; Tool.controlsEnabled = false;
            Visual.SetHidden(true);
            Sfx.Play("door_hiss");
            if (AudioManager.Instance) AudioManager.Instance.StopAllLoops();
            InputReader.Instance.SetCursorLocked(false);
            PickLandingShot();   // cut to the wide shot and watch the cup go
        }

        void UpdateLeaving(float dt)
        {
            if (PhaseTime > 0.5f && PhaseTime - dt <= 0.5f) Sfx.Play("teacup_launch");
            float k = Mathf.Clamp01((PhaseTime - 0.5f) / 1.8f);
            Teacup.position = PadPos + PadUp * (k * k * 40f);
            var camPos = PadPos + PadUp * Mathf.Lerp(3.6f, 2.6f, k) + _landCamDir * Mathf.Lerp(13f, 15f, k);
            CamRig.SetCinematic(camPos, Teacup.position + PadUp * 1.4f, PadUp);
            if (k > 0 && UnityEngine.Random.value < 0.6f) FX.Puff(Teacup.position, new Color(1f, 0.8f, 0.5f, 0.8f), 1, 0.4f, 2f, 0.7f, 0.6f);
            if (PhaseTime >= 2.4f) Finish();
        }

        void StartBlackout()
        {
            State = Phase.Blackout;
            PhaseTime = 0;
            Pip.controlsEnabled = false; Tool.controlsEnabled = false;
            if (Pip.Bungeeing) Pip.StopBungee();
            if (AudioManager.Instance) AudioManager.Instance.StopAllLoops();
            Sfx.Play("blackout_whoosh");
            InputReader.Instance.SetCursorLocked(false);
        }

        void UpdateBlackout(float dt)
        {
            BlackoutFade = Mathf.Clamp01(PhaseTime / 1.6f);
            if (PhaseTime > 1.7f && PhaseTime - dt <= 1.7f) Sfx.Say("clover.blackout_rescue", true);
            if (PhaseTime >= 3.2f) Finish();
        }

        void Finish()
        {
            FlushPopups();
            // lumps the day's digging cut loose don't hang in the sky until the end of the game
            world.RemoveFloaters();
            session.S.remainingVolume = world.RemainingVolume;
            var summary = session.EndShift();
            End(true);
            Finished?.Invoke(summary);
        }

        /// <summary>Floating text over the world (used by curios and events).</summary>
        public void RaisePopup(Vector3 pos, string text, Color color) => Popup?.Invoke(pos, text, color);
        public void RaiseCallout(string text, Color color) => Callout?.Invoke(text, color);

        /// <summary>Debug/bot helper: end the shift right now by boarding.</summary>
        public void ForceBoard() { if (State == Phase.Playing) StartLeaving(); }
    }
}
