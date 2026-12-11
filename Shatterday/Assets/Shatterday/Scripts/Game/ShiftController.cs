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
        /// <summary>Bonked-out ore on the ground and the sun's visible burn (pass 104).</summary>
        public TroubleCosts Costs { get; private set; }
        public Transform Teacup { get; private set; }
        public Vector3 PadPos { get; private set; }
        public Vector3 PadUp { get; private set; }
        public int Site { get; private set; }
        public float PhaseTime { get; private set; }

        // HUD-facing state
        public float BungeeHold { get; private set; }     // 0..1 while holding the bungee key
        public bool NearTeacup { get; private set; }
        public float Depth { get; private set; }
        /// <summary>Seconds of air a bungee home costs from here (GameSession.BungeeAirCost: slower and thirstier from
        /// deep down, pass 94). The HUD's "HOME 21 m · 9s by bungee", the go-home prompts and the bank-trip advice all
        /// read it.</summary>
        public float BungeeEta => Pip ? session.BungeeAirCost(Vector3.Distance(Pip.transform.position, BoardPoint), Depth) : 0f;
        float _reelDepth;   // how deep the current reel started (its speed and air cost hold for the whole reel)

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

        const float BungeeHoldSeconds = GameSession.BungeeHoldSeconds;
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
            Costs = _shiftRoot.AddComponent<TroubleCosts>();
            Costs.session = session; Costs.world = world; Costs.shift = this;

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
            Events = null; Finds = null; Costs = null;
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
            // the lantern, the deep's darker shade, the way-out light, the sun sneeze's flood and the ore lights are all
            // drawn by the toon shader (pass 90, DeepLight); the URP light itself stays off (its inverse-square falloff
            // left the rock 3 m away a tenth as bright, and one less per-pixel light is cheaper too)
            _lamp.enabled = false;
            DeepLight.Tick(world, cam, Pip.transform, up, enclosed, Depth, session.HeadlampLevel, Events, dt);
        }

        static void LampOff() => DeepLight.Off();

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
            // day 1 (pass 104; eval20: "seed soft, high-value ore within 3-4 m of the pad on day 1", where the pouch sat
            // at 11/120 for 70 s): Rustroot, twice Pebblite's price and as soft, in a fatter seam with Frostcandy
            // round it, so the first minute fills the pouch
            bool firstDay = session.S.day <= 1;
            if (firstDay && ore == VoxelMaterials.Pebblite) ore = VoxelMaterials.Rustroot;
            int n = world.PaintSphere(surf - dir * 0.6f, firstDay ? 2.4f : 2.1f, ore);
            n += world.PaintSphere(surf - dir * 1.8f + fwd * 1.4f, 1.5f, ore, 0.8f);
            if (firstDay)
            {
                var side = Vector3.Cross(dir, fwd).normalized;
                n += world.PaintSphere(surf - dir * 1.0f + side * 2.2f, 1.6f, VoxelMaterials.Frostcandy, 0.85f);
                n += world.PaintSphere(surf - dir * 1.0f - side * 2.2f, 1.4f, VoxelMaterials.Frostcandy, 0.85f);
            }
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
            float reelDrain = Pip.Bungeeing ? session.BungeeDrainAt(_reelDepth) : 0f;   // hauled up through the rock
            if (!session.TickAir(dt, (Events ? Events.AirDrain : 0f) + reelDrain)) { StartBlackout(); return; }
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
                Pip.TickBungee(session.BungeeSpeedAt(_reelDepth), dt);
                BungeeHold = 1f;
            }
            else if (inp.bungee)
            {
                BungeeHold += dt / BungeeHoldSeconds;
                if (BungeeHold >= 1f)
                {
                    Sfx.Play("bungee_zip");
                    if ((Pip.transform.position - BoardPoint).magnitude >= 50f) session.Unlock("bungee");
                    _reelDepth = Depth;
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

        /// <summary>Longest hit-stop (s): long enough to feel, short enough never to read as a stall.</summary>
        public const float MaxHitStop = 0.06f;

        /// <summary>Slow the world to a crawl for a few frames so a big hit lands (timeScale, real-time clock: frames keep
        /// coming, so it can't stick or count as a hitch).</summary>
        void HitStop(float seconds)
        {
            if (GameRoot.I != null && GameRoot.I.Paused) return;
            if (Time.unscaledTime - _lastHitStop < 0.35f) return;
            _lastHitStop = Time.unscaledTime;
            _hitStopUntil = Time.unscaledTime + Mathf.Min(seconds, MaxHitStop);
            Time.timeScale = 0.06f;
            Shatterday.Core.Telemetry.Count("hitStop");
        }

        /// <summary>A blast close to Pip lands with a beat of hitstop: the nearer, the longer.</summary>
        void OnBlast(Vector3 pos, float radius)
        {
            if (!Pip || State == Phase.Idle) return;
            float reach = radius * 4f + 4f;
            float d = Vector3.Distance(Pip.transform.position, pos);
            if (d > reach) return;
            _lastHitStop = -10f;
            HitStop(Mathf.Lerp(MaxHitStop, 0.03f, d / reach));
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
            byte rockMat = 0; float rockAmt = 0;
            float oreUnits = 0f; byte richOre = 0; float richAmt = 0f;
            // a full pouch (pass 104): what this hit swapped out, and what bounced off (GameSession.CollectOre)
            var shp = session.Shift;
            int lostOre = shp.fxLostOre, tossOre = shp.fxTossOre;
            float lostUnits = shp.fxLostUnits, tossUnits = shp.fxTossUnits;
            shp.fxLostOre = shp.fxTossOre = -1; shp.fxLostUnits = shp.fxTossUnits = 0f;
            for (byte m = 1; m < VoxelMaterials.MaxMaterials; m++)
            {
                float v = r.removedByMaterial[m];
                if (v <= 0) continue;
                if (VoxelMaterials.IsOre(m))
                {
                    var oc = VoxelMaterials.Get(m).color;
                    float dug = v * session.Data.unitsPerM3 * session.Shift.groove * session.DeepMul;
                    float keep = session.OreIndexOf(m) == lostOre ? Mathf.Clamp01(1f - lostUnits / Mathf.Max(0.01f, dug)) : 1f;
                    if (keep < 0.05f)
                    {
                        // nothing went in: the gems bounce off the full pouch and drop in the dirt
                        FX.Debris(point + n * 0.2f, n, oc, Mathf.Clamp((int)(v * 5) + 2, 2, 7), 2.6f, 0.13f);
                        _dryFor = 0f;
                        continue;
                    }
                    FX.OreSparks(point, toPip, oc, Mathf.Clamp((int)(v * 3), 1, 4));
                    FX.Gems(point + n * 0.2f, toPip, Pip.Up, oc, Mathf.Clamp((int)(v * 4 * keep) + 1, 1, 6));
                    oreUnits += v * session.Data.unitsPerM3;
                    if (v > richAmt) { richAmt = v; richOre = m; }
                    _dryFor = 0f;
                    _popupAccum[m] += dug * keep;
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
            if (crit) Popup?.Invoke(point, "CRIT!", new Color(1f, 0.8f, 0.25f));
            PouchFullFx(point, n, lostOre, lostUnits, tossOre, tossUnits);
            // chips, dust, the fresh mark and each tool's own look and sound (pass 83)
            long fx0 = System.Diagnostics.Stopwatch.GetTimestamp();
            HitFx.Play(world, CamRig, session, point, n, Tool.TargetNormal, Tool.MuzzlePosition, crit, rockMat, rockAmt, r.totalRemoved, richOre, oreUnits);
            FX.Cost.Add(ref FX.HitCost, fx0);
            // a beat of hit-stop when a vein breaks open (not on every ore hit of a long vein) and on a crit
            if (crit) HitStop(0.05f);
            else if (oreUnits >= 1f && Time.time - _lastOreStop > 1.2f) { _lastOreStop = Time.time; HitStop(oreUnits >= 2.5f ? 0.055f : 0.04f); }

            // jackpot geodes: crack one open, or hear one through the rock
            int gi = Geodes.TryCrack(session, point, r, out float cache);
            if (gi >= 0) GeodeJackpot(session.S.geodes[gi], cache, toPip, point);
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

        float _fullFxAt = -10f, _swapFxAt = -10f, _fullLost, _swapTossed;
        int _swapOre = -1;

        /// <summary>
        /// A full pouch you can see (pass 104; eval20: "the 'Pouch full!' banner stays up ... while digging goes on for
        /// nothing"). Better ore swapping in: the cheap ore it pushes out tumbles from Pip's pouch, "SWAP! −6 Pebblite".
        /// Ore that isn't better: a red flash on the rock and "POUCH FULL −4 Rustroot" (summed, at most one a second).
        /// </summary>
        void PouchFullFx(Vector3 point, Vector3 n, int lostOre, float lostUnits, int tossOre, float tossUnits)
        {
            var pc = Pip.transform.position + Pip.Up * 0.9f;
            if (tossOre >= 0 && tossUnits > 0.01f)
            {
                Color tc = VoxelMaterials.DisplayColor(session.MaterialOfOre(tossOre));
                _swapTossed += tossUnits; _swapOre = tossOre;
                FX.Debris(pc, Pip.Up, (Color32)tc, Mathf.Clamp(Mathf.RoundToInt(tossUnits * 2f), 2, 8), 3.2f, 0.15f);
                if (Time.time - _swapFxAt > 1.1f && _swapTossed >= 0.5f)
                {
                    _swapFxAt = Time.time;
                    Popup?.Invoke(pc + Pip.Up * 0.9f, $"SWAP! −{Mathf.Max(1, Mathf.RoundToInt(_swapTossed))} {session.Data.ores[_swapOre].name}", tc);
                    _swapTossed = 0f;
                    Sfx.Play("ore_pickup", 0.4f, 0.8f, 0.1f);
                    Shatterday.Core.Telemetry.Count("tradeUpFx");
                }
            }
            if (lostOre >= 0 && lostUnits > 0.01f)
            {
                _fullLost += lostUnits;
                FX.Flash(point + n * 0.3f, new Color(1f, 0.25f, 0.3f, 0.8f), 1.1f, 0.12f);
                if (Time.time - _fullFxAt > 1.0f && _fullLost >= 0.5f)
                {
                    _fullFxAt = Time.time;
                    Popup?.Invoke(point + n * 0.6f, $"POUCH FULL · −{Mathf.Max(1, Mathf.RoundToInt(_fullLost))} {session.Data.ores[lostOre].name}", new Color(1f, 0.36f, 0.4f));
                    _fullLost = 0f;
                    Sfx.Play("cant_afford", 0.3f, 1.2f, 0.2f);
                    Shatterday.Core.Telemetry.Count("pouchFullFx");
                }
            }
        }

        int _hollowHinted = -1;
        float _lastOreStop = -10f;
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

        void GeodeJackpot(GeodeState g, float cache, Vector3 toPip, Vector3 crack)
        {
            var lining = (Color)VoxelMaterials.Get(g.material).color;
            Color32 gold = VoxelMaterials.Get(g.cache).color;
            var up = (g.pos - world.Center).normalized;
            // the burst comes out of the hole Pip just broke, toward the lens: from the geode's centre, behind its own
            // shell, most of it was hidden and the film showed the callout and no burst (eval18 d1_s024)
            var outDir = (toPip - crack).normalized;
            var mouth = crack + outDir * 0.35f;
            FX.Gems(mouth, toPip, Pip.Up, gold, 18);
            FX.Gems(mouth, toPip, Pip.Up, lining, 8);
            FX.Shards(mouth, outDir, gold, 16, 5.5f, 0.2f, 1.1f);
            FX.Shards(mouth, outDir, (Color32)lining, 10, 4.5f, 0.17f, 1.2f);
            FX.Flash(mouth, new Color(1f, 0.97f, 0.88f, 1f), 1.6f, 0.12f);
            FX.Flash(mouth, new Color(1f, 0.85f, 0.45f, 1f), g.radius * 2.6f, 0.35f);
            FX.ShockRing(mouth, outDir, 0.3f, 3.6f, new Color(1f, 0.88f, 0.5f, 1f), 0.55f);
            FX.ShockRing(mouth, outDir, 0.2f, 2.2f, new Color(1f, 0.6f, 0.9f, 0.9f), 0.8f);
            FX.Ring(g.pos + up * 0.4f, up, g.radius + 2f, new Color(1f, 0.8f, 0.4f, 0.6f), 36);
            FX.Puff(mouth, new Color(1f, 0.9f, 0.7f, 0.8f), 10, 0.5f, 2.6f, 0.7f, 0.5f);
            // a column of gold light stands over the find for a few seconds, so the moment still shows a beat later
            // (additive: a 1.5 m column of pale gold over-exposed to lime and washed Pip out in the r2 bot film, so it is
            // slimmer, fainter and leans orange; it still clips to gold where it crosses the flash)
            FX.Pillar(g.pos, g.pos + up * 14f, new Color(1f, 0.72f, 0.42f, 0.5f), 0.9f, 4.5f);
            FX.Pillar(g.pos, g.pos + up * 9f, new Color(1f, 0.95f, 0.85f, 0.6f), 0.3f, 4f);
            _lastHitStop = -10f;
            HitStop(MaxHitStop);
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
            StartCoroutine(GeodeFountain(mouth, outDir, toPip, gold));
        }

        /// <summary>The jackpot keeps going for a couple of seconds: gems and gold sparks fountain out of the open
        /// geode in pulses, so the moment still reads a beat later (eval15: "the geode jackpot has no fanfare").</summary>
        System.Collections.IEnumerator GeodeFountain(Vector3 pos, Vector3 up, Vector3 toPip, Color32 gold)
        {
            var wait = new WaitForSeconds(0.3f);
            for (int i = 0; i < 13; i++)
            {
                yield return wait;
                if (State != Phase.Playing || !Pip) yield break;
                FX.Gems(pos + up * 0.2f, toPip, Pip.Up, gold, 5);
                FX.Shards(pos + up * 0.1f, up, gold, 4, 4f, 0.16f, 0.7f);
                FX.HotStreaks(pos + up * 0.2f, up, 6, 9f, 0.09f);
                FX.Flash(pos + up * 0.4f, new Color(1f, 0.85f, 0.45f, 0.8f), 2.6f + (i % 2) * 1.2f, 0.3f);
                if (i % 3 == 0) Sfx.Play("ore_pickup_rare", 0.5f, 1.1f + i * 0.04f);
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
            if (mat == VoxelMaterials.Padstone) LastBlockedText = "That's the landing pad — it doesn't budge!";
            else LastBlockedText = MiningTool.TooHardLine(session, mat);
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
