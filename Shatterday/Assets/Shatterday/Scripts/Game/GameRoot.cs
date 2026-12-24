using System;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.UI;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// The one scene object. Builds everything in code and runs the top-level flow:
    /// Title → Hub (the Turnip) ⇄ Shift (on the Big Grumble) → Summary → … → Ending.
    /// </summary>
    public partial class GameRoot : MonoBehaviour
    {
        public enum Mode { Boot, Title, Hub, Shift, Summary, Ending }

        public static GameRoot I { get; private set; }
        public GameSession Session { get; private set; }
        public VoxelWorld World { get; private set; }
        public Camera Cam { get; private set; }
        public ShiftController Shift { get; private set; }
        public HubCamera HubCam { get; private set; }
        public Transform Turnip { get; private set; }
        public HubDiorama Diorama { get; private set; }
        public GrumbleFace Face { get; private set; }
        public GrumbleCracks Cracks { get; private set; }
        public GrumbleBites Bites { get; private set; }
        public TurnipDeck Deck { get; private set; }
        public Mode Current { get; private set; } = Mode.Boot;
        public bool Paused { get; private set; }
        public int Slot = 0;

        public event Action<Mode> ModeChanged;

        // screens
        public TitleScreen Title { get; private set; }
        public HubScreen Hub { get; private set; }
        public Hud HudScreen { get; private set; }
        public SummaryScreen Summary { get; private set; }
        public PauseMenu Pause { get; private set; }
        public EndingScreen Ending { get; private set; }
        public TouchControls Touch { get; private set; }

        /// <summary>Set by tests/bots before Start to skip the title and auto-start a game.</summary>
        public static string AutoStartDifficulty;
        public static int AutoStartSeed;

        void Awake()
        {
            I = this;
            Core.Web.Boot();
            Core.GcPolicy.Init();
            // (a browser paces the frames itself, on phones too)
            bool capped = Application.isMobilePlatform && !Core.Web.On;
            Application.targetFrameRate = capped ? 60 : -1;
            QualitySettings.vSyncCount = capped ? 0 : 1;
            Core.GraphicsTier.Apply();
            Core.Settings.Changed += Core.GraphicsTier.Apply;
            Physics.simulationMode = SimulationMode.FixedUpdate;
            Time.fixedDeltaTime = 1f / 60f;

            var sys = new GameObject("Systems").transform;
            sys.SetParent(transform, false);
            sys.gameObject.AddComponent<InputReader>();
            sys.gameObject.AddComponent<AudioManager>();
            var ui = new GameObject("UI");
            ui.transform.SetParent(transform, false);
            ui.AddComponent<UIRoot>();

            Cam = SceneDressing.MakeCamera(transform);
            SceneDressing.MakeLights(transform);
            SceneDressing.MakePost(transform);
            SceneDressing.MakeHeatPost(transform);
            SceneDressing.MakePlanet(transform);
            SunBillboard.Make(transform);
            HubCam = Cam.gameObject.AddComponent<HubCamera>();

            Session = new GameSession(GameData.Instance);
            World = WorldBuilder.CreateWorld(transform);
            Turnip = SceneDressing.MakeTurnip(transform, World.Center);
            HubCam.target = World.transform;
            Diorama = HubDiorama.Create(transform, World.Center, Session);
            Face = GrumbleFace.Create(transform, World, Session);
            Cracks = GrumbleCracks.Create(transform, World);
            Bites = GrumbleBites.Create(transform, World);
            Deck = TurnipDeck.Create(Turnip, Session, World.Center);

            var shiftGo = new GameObject("ShiftController");
            shiftGo.transform.SetParent(transform, false);
            Shift = shiftGo.AddComponent<ShiftController>();
            Shift.session = Session; Shift.world = World; Shift.cam = Cam; Shift.turnip = Turnip; Shift.deck = Deck;
            Face.lookTarget = () => Current == Mode.Shift && Shift.Pip ? Shift.Pip.transform.position + Shift.Pip.Up * 0.8f : (Vector3?)null;
            Shift.Finished += OnShiftFinished;
            FX.Blasted += (pos, radius) => { if (Current == Mode.Shift) Face.Flinch(pos, radius); };

            var root = UIRoot.Instance.Root;
            Title = new TitleScreen(this, root);
            Hub = new HubScreen(this, root);
            HudScreen = new Hud(this, root);
            Summary = new SummaryScreen(this, root);
            Ending = new EndingScreen(this, root);
            Touch = new TouchControls(this, root);
            Pause = new PauseMenu(this, root);
            Toasts.Init(this, root);
        }

        void Start()
        {
            if (Core.Web.On) { WebStart(); return; }
            // compile every shader variant up front (OpenGL compiles them lazily on first draw, which used to
            // stall the first sneeze, the first bank trip, and so on)
            float w0 = Time.realtimeSinceStartup;
            Shader.WarmupAllShaders();
            Debug.Log($"[SHATTERDAY] shaders warmed in {(Time.realtimeSinceStartup - w0) * 1000f:0} ms");
            if (!string.IsNullOrEmpty(AutoStartDifficulty))
            {
                NewGame(AutoStartDifficulty, AutoStartSeed != 0 ? AutoStartSeed : 12345);
                return;
            }
            ShowTitle();
        }

        void OnDestroy()
        {
            if (Shift) Shift.Finished -= OnShiftFinished;
        }

        void SetMode(Mode m)
        {
            if (m != Mode.Ending && (_finale || _shatter || _hiddenForFinale.Count > 0)) { StopAllCoroutines(); EndFinale(); }
            if (m != Current) Toasts.DropWaiting();
            Current = m;
            Title.Show(m == Mode.Title);
            Hub.Show(m == Mode.Hub);
            HudScreen.Show(m == Mode.Shift);
            Summary.Show(m == Mode.Summary);
            Ending.Show(m == Mode.Ending);
            Touch.Show(m == Mode.Shift);
            Toasts.Dock(m == Mode.Hub ? Toasts.Anchor.HubCenter : m == Mode.Summary ? Toasts.Anchor.Report : Toasts.Anchor.TopRight);
            HubCam.enabled = m != Mode.Shift;
            bool room = m == Mode.Hub && Diorama.Built;
            HubCam.roomMode = room;
            Diorama.gameObject.SetActive(room);
            Core.GraphicsTier.Indoors(room);
            Turnip.gameObject.SetActive(!room);
            if (m != Mode.Shift) { Face.Reproject(); Deck.Sync(); }
            if (Session.S != null) { Cracks.Sync(Session.Destroyed01, m == Mode.Title); Bites.Sync(Session); }
            ModeChanged?.Invoke(m);
        }

        // ─────────────────────────── flow ───────────────────────────
        public void ShowTitle()
        {
            Shift.End(false);
            SetPaused(false);
            if (Session.S == null)
            {
                // a pretty asteroid for the title background: the saved one if there is one
                var saved = SaveSystem.Exists(Slot) ? SaveSystem.LoadState(Slot) : null;
                if (saved != null)
                {
                    Session.S = saved; Session.EnsureArrays();
                    if (!WorldBuilder.Load(World, Session, Slot)) { Session.NewGame("classic", PreviewSeed); WorldBuilder.Generate(World, Session); }
                }
                else { Session.NewGame("classic", PreviewSeed); WorldBuilder.Generate(World, Session); }
                _titlePreviewOnly = saved == null;
            }
            HubCam.SetTitleOrbit();
            SetMode(Mode.Title);
            Sfx.Music("title_theme");
        }
        bool _titlePreviewOnly;
        /// <summary>The title's asteroid when there is no save. In a browser it is a new one each visit, and New Game keeps
        /// it: shaping another takes seconds there.</summary>
        static int PreviewSeed => Core.Web.On ? UnityEngine.Random.Range(1, int.MaxValue) : 777;

        public bool HasSave => SaveSystem.Exists(Slot);

        public void NewGame(string difficulty, int seed = 0)
        {
            if (Core.Web.On && seed == 0 && _titlePreviewOnly && World.IsReady)
            {
                var title = Session.S;
                Shift.End(false);
                Session.NewGame(difficulty, title.seed);
                WorldBuilder.Adopt(Session.S, title);
                _titlePreviewOnly = false;
                SaveNow();
                GoHub(true);
                return;
            }
            if (seed == 0) seed = UnityEngine.Random.Range(1, int.MaxValue);
            Shift.End(false);
            Session.NewGame(difficulty, seed);
            WorldBuilder.Generate(World, Session);
            _titlePreviewOnly = false;
            SaveNow();
            GoHub(true);
        }

        public void NewGamePlus()
        {
            int seed = UnityEngine.Random.Range(1, int.MaxValue);
            Shift.End(false);
            Session.NewGamePlus(seed);
            WorldBuilder.Generate(World, Session);
            _titlePreviewOnly = false;
            SaveNow();
            GoHub(true);
            Debug.Log($"[SHATTERDAY] new game+: round {Session.S.ngPlus}, {Session.S.finds.Count} curios kept, {Session.S.achievements.Count} achievements kept");
        }

        public bool ContinueGame()
        {
            if (!_titlePreviewOnly && Session.S != null && World.IsReady && SaveSystem.Exists(Slot))
            {
                GoHub(false);
                return true;
            }
            var s = SaveSystem.LoadState(Slot);
            if (s == null) return false;
            Session.S = s;
            Session.EnsureArrays();
            if (!WorldBuilder.Load(World, Session, Slot)) return false;
            _titlePreviewOnly = false;
            GoHub(false);
            return true;
        }

        public void GoHub(bool firstDay)
        {
            SetPaused(false);
            // the rest of the boot's sound and portrait warm-up, now, while the hub loads (pass 103)
            Shatterday.Audio.AudioManager.Instance?.FinishWarm();
            if (Session.S.won || Session.S.lost) { ShowEnding(); return; }
            HubCam.SetHubOrbit();
            SetMode(Mode.Hub);
            Diorama.ResetDay();
            FocusStation(null, true);
            Hub.Refresh();
            Sfx.Music("turnip_morning");
            Hub.Greet(firstDay);
            // a new crack in the Grumble's face: progress you can see out of the window
            int cracks = GrumbleCracks.StageFor(Session.Destroyed01);
            if (cracks > Session.S.cracksSeen)
            {
                int was = Session.S.cracksSeen;
                Session.S.cracksSeen = cracks;
                // (one story for cracks and chunks: every crack knocks a chunk off the rim, pass 96)
                int len = GrumbleCracks.Thresholds.Length;
                Session.Notify("NEW CRACK!", cracks - was > 1 ? $"Cracks {was + 1}-{cracks} of {len}: {cracks - was} chunks broke off!"
                                                              : $"Crack {cracks} of {len}: a chunk broke off!");
                StartCoroutine(CrackBeat(was));
            }
        }

        /// <summary>The morning a new crack shows: the view lifts to the face through the roof, the fissure tears open
        /// with a rumble and knocks its chunks loose, then the room comes back. (A crack that was simply there when the
        /// hub opened read as nothing happening: "the face looks the same in d1_hub and d5_hub", eval10.)</summary>
        System.Collections.IEnumerator CrackBeat(int from)
        {
            yield return new WaitForSecondsRealtime(0.5f);
            if (Current != Mode.Hub || !Diorama.Built || !Face) { Debug.Log($"[SHATTERDAY] crack beat skipped: mode {Current}, room {Diorama.Built}"); yield break; }
            Diorama.View(null, out var p, out _, out _);
            // (pass 96) up a little and zoomed in on the face hanging in the dome, so the chunk that breaks off the
            // outline fills a good part of the frame
            if (_hubFov <= 0f) _hubFov = Cam.fieldOfView;
            p += Vector3.up * 1.2f;
            var look = World.SurfacePoint(GrumbleSculpt.Dir(0f, 6f));
            HubCam.SetRoomGoal(p, Vector3.Lerp(p, look, 0.08f), Vector3.zero, false);
            Hub.Cinematic(true);
            StartCoroutine(BeatZoom(_hubFov * 0.58f));
            yield return new WaitForSecondsRealtime(0.7f);
            if (Current != Mode.Hub) { Hub.Cinematic(false); yield break; }
            Cracks.Reveal(from);
            // the Grumble winces as the crack tears, then glares at the Turnip over the hole
            Face.Beat(GrumbleFace.Mood.Ouch, 1.7f);
            Sfx.Play("grumble_rumble", 0.9f, 1.1f);
            // ...and the crack takes a bite out of the rim, the boulder left hanging beside the notch
            if (Bites.Carve(Session, GrumbleCracks.StageFor(Session.Destroyed01)) > 0) Sfx.Play("rock_crumble", 1f, 0.55f);
            Sfx.Play("rock_crumble", 0.8f, 0.8f);
            yield return new WaitForSecondsRealtime(GrumbleCracks.RevealSeconds * 0.4f);
            Sfx.Play("rock_crumble", 0.7f, 0.65f);
            yield return new WaitForSecondsRealtime(GrumbleCracks.RevealSeconds * 0.6f);
            Face.Beat(GrumbleFace.Mood.Glare, 3.5f);
            yield return new WaitForSecondsRealtime(0.5f);
            _beatZoom = false;
            yield return new WaitForSecondsRealtime(0.6f);
            Hub.Cinematic(false);
            if (Current == Mode.Hub && Diorama.Built && !Diorama.Focused) FocusStation(null);
        }

        float _hubFov;
        bool _beatZoom;

        /// <summary>The crack beat's zoom: eases the hub lens in to <paramref name="to"/>° and holds it until the beat
        /// clears <see cref="_beatZoom"/>, then eases back out. Leaving the hub, or anything else taking the camera
        /// (the hub camera switched off), puts the lens straight back.</summary>
        System.Collections.IEnumerator BeatZoom(float to)
        {
            _beatZoom = true;
            float from = Cam.fieldOfView;
            bool Lost() => Current != Mode.Hub || !HubCam.enabled;
            for (float t = 0f; _beatZoom; t += Time.unscaledDeltaTime)
            {
                if (Lost()) { _beatZoom = false; Cam.fieldOfView = _hubFov; yield break; }
                Cam.fieldOfView = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / 0.9f));
                yield return null;
            }
            from = Cam.fieldOfView;
            for (float t = 0f; t < 0.6f && !Lost(); t += Time.unscaledDeltaTime)
            {
                Cam.fieldOfView = Mathf.Lerp(from, _hubFov, Mathf.SmoothStep(0f, 1f, t / 0.6f));
                yield return null;
            }
            Cam.fieldOfView = _hubFov;
        }

        /// <summary>Point the hub camera at a station prop (null = whole room) and send Pip over.</summary>
        public void FocusStation(string station, bool snap = false)
        {
            if (!Diorama.Built) return;
            Diorama.Focus(station);
            Diorama.View(station, out var p, out var l, out var o);
            HubCam.SetRoomGoal(p, l, o, snap);
        }

        public void Launch(int site)
        {
            SaveNow();
            SetMode(Mode.Shift);
            Face.Reproject();
            Shift.Begin(site);
            HudScreen.BeginShift();
            WebShift(true);
        }

        void OnShiftFinished(GameSession.ShiftSummary summary)
        {
            WebShift(false);
            SaveNow();
            Core.GcPolicy.SafePoint();
            SetMode(Mode.Summary);
            Summary.Present(summary);
            Sfx.Music(summary.blackout ? "menu_ambient_space" : "turnip_morning");
        }

        public void AfterSummary()
        {
            if (Session.S.won || Session.S.lost) ShowEnding();
            else GoHub(false);
        }

        public void KeepDigging()
        {
            Session.ContinueWithoutDeadline();
            SaveNow();
            GoHub(false);
        }

        public void ShowEnding()
        {
            SetMode(Mode.Ending);
            if (Session.S.won) StartCoroutine(ShatterFinale());
            else Ending.Present(false);
        }

        // ─────────── the win, staged before the card ───────────
        Finale _finale;
        Shatter _shatter;
        static readonly int CullId = Shader.PropertyToID("_Cull"), CapGlowId = Shader.PropertyToID("_CapGlow");
        readonly System.Collections.Generic.List<Renderer> _hiddenForFinale = new System.Collections.Generic.List<Renderer>();
        public bool FinalePlaying { get; private set; }

        System.Collections.IEnumerator ShatterFinale()
        {
            FinalePlaying = true;
            Ending.Show(false);
            HubCam.SetFinaleOrbit();
            var c = World.Center;
            const float R = 56f;
            // 1) the last of the Grumble shudders: every crack left tears open and flares white-hot, the light inside
            // pouring out of them, and the Grumble panics
            Sfx.Play("grumble_rumble", 1f, 0.8f);
            Face.Beat(GrumbleFace.Mood.Panic, 3f);
            Cracks.TearAll();
            for (int i = 0; i < 12; i++)
            {
                Cracks.Flare((i + 1) / 12f);
                var d = UnityEngine.Random.onUnitSphere;
                FX.Flash(c + d * R * UnityEngine.Random.Range(0.25f, 0.8f), new Color(1f, 0.82f, 0.5f, 1f), UnityEngine.Random.Range(9f, 18f), 0.4f);
                if (i % 4 == 0) Sfx.Play("rock_crumble", 0.6f, UnityEngine.Random.Range(0.7f, 0.9f));
                yield return new WaitForSecondsRealtime(0.08f);
            }
            // ...and it's free: the face grins as its boulder flies off
            Face.Beat(GrumbleFace.Mood.Happy, 600f);
            // 2) SHATTER: a white flash, shock rings, and it's gone
            FX.Flash(c, new Color(1f, 0.96f, 0.86f, 1f), 260f, 0.7f);
            for (int k = 0; k < 3; k++) FX.Ring(c, UnityEngine.Random.onUnitSphere, 60f + k * 30f, new Color(1f, 0.9f, 0.75f, 0.7f), 56);
            Sfx.Play("cannon_mortar_boom", 1f, 0.6f);
            Sfx.Play("collection_complete", 0.9f);
            // (under the white flash) the Grumble splits along wandering fracture lines into a dozen solid shards,
            // each a closed piece of rock whose broken faces glow like a hot core, and they fly apart in a wave from
            // its face. (Chunk-closed pieces read as "a Rubik's cube"; open shells with lit backs as "paper-thin".)
            // The face sits on one big boulder of its own and rides it (pass 79): it used to fly off as a loose group and
            // an eyeball hung alone in space.
            var seeds = Shatter.Seeds(c, R, GrumbleFace.FaceDir);
            var shards = World.BuildShards(seeds);
            _shatter = Shatter.Begin(shards, seeds, World, Face, c, GrumbleFace.FaceDir);
            Cracks.gameObject.SetActive(false);
            FX.Flash(c, new Color(1f, 0.9f, 0.7f, 1f), 150f, 2.8f);   // (pass 96: whiter, the light through the gaps)
            FX.Flash(c, new Color(1f, 0.95f, 0.8f, 1f), 70f, 3.6f);
            _finale = Finale.Burst(transform, c, R);
            Sfx.Music("victory_festival");
            // 3) fireworks over the confetti
            for (int i = 0; i < 6; i++)
            {
                yield return new WaitForSecondsRealtime(0.45f);
                var p = c + UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(25f, 60f);
                Color[] fw = { new Color(1f, 0.6f, 0.75f, 0.8f), new Color(0.55f, 0.95f, 0.85f, 0.8f), new Color(1f, 0.88f, 0.5f, 0.8f) };
                FX.Ring(p, (p - HubCam.transform.position).normalized, UnityEngine.Random.Range(14f, 24f), fw[i % fw.Length], 36);
                FX.Flash(p, fw[i % fw.Length], 16f, 0.3f);
                Sfx.Play("toast_pop", 0.7f, UnityEngine.Random.Range(0.8f, 1.2f));
            }
            // drift in on the little pebble that's left
            HubCam.distance = 62f; HubCam.height = 4f;
            yield return new WaitForSecondsRealtime(1.6f);
            FinalePlaying = false;
            if (Current != Mode.Ending) yield break;
            Ending.Show(true);
            Ending.Present(true);
        }

        void EndFinale()
        {
            foreach (var r in _hiddenForFinale) if (r) r.enabled = true;
            _hiddenForFinale.Clear();
            if (_shatter) _shatter.Restore();
            _shatter = null;
            if (World) World.ClearShards();
            Mats.Terrain.SetFloat(CullId, 2f);
            Shader.SetGlobalColor(CapGlowId, Color.clear);
            if (World) World.RebuildSurface();
            if (Cracks) { Cracks.Flare(0f); Cracks.gameObject.SetActive(true); }
            if (Face) Face.Beat(GrumbleFace.Mood.None, 0f);
            if (_finale) Destroy(_finale.gameObject);
            _finale = null;
            FinalePlaying = false;
        }

        public void SaveNow()
        {
            if (Session.S == null || _titlePreviewOnly) return;
            Session.S.remainingVolume = World.RemainingVolume;
            SaveSystem.Save(Session.S, World, Slot);
        }

        public void QuitToTitle()
        {
            // a shift in progress is abandoned: the day restarts from the last save
            bool midShift = Current == Mode.Shift;
            WebShift(false);
            Shift.End(false);
            if (midShift)
            {
                var s = SaveSystem.LoadState(Slot);
                if (s != null) { Session.S = s; Session.EnsureArrays(); WorldBuilder.Load(World, Session, Slot); }
            }
            else SaveNow();
            ShowTitle();
        }

        public void QuitApp()
        {
            if (Current != Mode.Shift) SaveNow();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ─────────────────────────── pause ───────────────────────────
        public void SetPaused(bool p)
        {
            Paused = p;
            Time.timeScale = p ? 0f : 1f;
            AudioListener.pause = false;
            if (Pause != null) Pause.Show(p);
            if (Current == Mode.Shift && (Shift.State == ShiftController.Phase.Playing || Core.Web.On && Shift.State == ShiftController.Phase.Landing))
                InputReader.Instance.SetCursorLocked(!p);
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("GameRoot.Update");
            Core.GcPolicy.Tick();
            if (Core.Web.On) WebTick();
            var inp = InputReader.Instance ? InputReader.Instance.State : null;
            if (inp != null && inp.pausePressed && Time.unscaledTime > _webEscUntil)
            {
                if (Current == Mode.Shift) SetPaused(!Paused);
                else if (Current == Mode.Hub) Hub.Back();
            }
            if (Current == Mode.Shift && !Paused) HudScreen.Tick();
            if (Current == Mode.Hub) Hub.Tick();
            Toasts.Tick();
        }

        void OnApplicationPause(bool pause)
        {
            if (pause && Current == Mode.Hub) SaveNow();
            if (pause && Current == Mode.Shift && !Paused) SetPaused(true);
        }
    }

    /// <summary>Slow cinematic orbit around the asteroid for the title and the hub.</summary>
    public class HubCamera : MonoBehaviour
    {
        public Transform target;
        public float distance = 150f;
        public float height = 28f;
        public float speed = 3f;
        public Vector3 screenOffset = Vector3.zero;
        float _angle;

        /// <summary>Hub: a framed view of the Turnip room diorama instead of an orbit.</summary>
        public bool roomMode;
        Vector3 _sOff; float _sDist, _sHeight; bool _orbitInit;
        Vector3 _rPos, _rLook, _rOff, _gPos, _gLook, _gOff;

        public void SetRoomGoal(Vector3 pos, Vector3 look, Vector3 offset, bool snap = false)
        {
            _gPos = pos; _gLook = look; _gOff = offset;
            if (snap) { _rPos = pos; _rLook = look; _rOff = offset; }
        }

        public void SetTitleOrbit() { distance = 162f; height = 18f; speed = 4f; screenOffset = new Vector3(-54f, 6f, 0); }   // clear of the logo on the left
        public void SetHubOrbit() { distance = 158f; height = 34f; speed = 2.5f; screenOffset = new Vector3(28f, -4f, 0); }
        public void SetFinaleOrbit() { distance = 175f; height = 8f; speed = 3f; screenOffset = Vector3.zero; }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("GameRoot.LateUpdate");
            if (roomMode)
            {
                float k = 1f - Mathf.Exp(-4.5f * Time.unscaledDeltaTime);
                _rPos = Vector3.Lerp(_rPos, _gPos, k);
                _rLook = Vector3.Lerp(_rLook, _gLook, k);
                _rOff = Vector3.Lerp(_rOff, _gOff, k);
                float tt = Time.unscaledTime;
                var sway = new Vector3(Mathf.Sin(tt * 0.21f) * 0.25f, Mathf.Sin(tt * 0.17f + 1f) * 0.12f, 0);
                var rr = Quaternion.LookRotation(_rLook - _rPos, Vector3.up);
                transform.SetPositionAndRotation(_rPos + rr * (_rOff + sway), rr);
                return;
            }
            if (!target) return;
            // menus: sway in front of the Grumble's face (it faces +Z) instead of circling to its back
            _angle = 180f + Mathf.Sin(Time.unscaledTime * speed * 0.03f) * 32f;
            var rot = Quaternion.Euler(10f, _angle, 0);
            // framing changes (title → hub → finale card) glide instead of cutting
            float ke = _orbitInit ? 1f - Mathf.Exp(-2.2f * Time.unscaledDeltaTime) : 1f;
            _orbitInit = true;
            _sOff = Vector3.Lerp(_sOff, screenOffset, ke);
            _sDist = Mathf.Lerp(_sDist, distance, ke);
            _sHeight = Mathf.Lerp(_sHeight, height, ke);
            var pos = target.position + rot * new Vector3(0, _sHeight, -_sDist);
            var look = Quaternion.LookRotation(target.position - pos, Vector3.up);
            transform.SetPositionAndRotation(pos + look * _sOff, look);
        }
    }
}
