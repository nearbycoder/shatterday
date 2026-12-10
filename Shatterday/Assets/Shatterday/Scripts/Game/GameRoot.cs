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
    public class GameRoot : MonoBehaviour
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
            Application.targetFrameRate = Application.isMobilePlatform ? 60 : -1;
            QualitySettings.vSyncCount = Application.isMobilePlatform ? 0 : 1;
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
            SceneDressing.MakePlanet(transform);
            HubCam = Cam.gameObject.AddComponent<HubCamera>();

            Session = new GameSession(GameData.Instance);
            World = WorldBuilder.CreateWorld(transform);
            Turnip = SceneDressing.MakeTurnip(transform, World.Center);
            HubCam.target = World.transform;
            Diorama = HubDiorama.Create(transform, World.Center, Session);
            Face = GrumbleFace.Create(transform, World, Session);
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
            Current = m;
            Title.Show(m == Mode.Title);
            Hub.Show(m == Mode.Hub);
            HudScreen.Show(m == Mode.Shift);
            Summary.Show(m == Mode.Summary);
            Ending.Show(m == Mode.Ending);
            Touch.Show(m == Mode.Shift);
            Toasts.Dock(m == Mode.Hub ? Toasts.Anchor.HubCenter : Toasts.Anchor.TopRight);
            HubCam.enabled = m != Mode.Shift;
            bool room = m == Mode.Hub && Diorama.Built;
            HubCam.roomMode = room;
            Diorama.gameObject.SetActive(room);
            Turnip.gameObject.SetActive(!room);
            if (m != Mode.Shift) { Face.Reproject(); Deck.Sync(); }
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
                    if (!WorldBuilder.Load(World, Session, Slot)) { Session.NewGame("classic", 777); WorldBuilder.Generate(World, Session); }
                }
                else { Session.NewGame("classic", 777); WorldBuilder.Generate(World, Session); }
                _titlePreviewOnly = saved == null;
            }
            HubCam.SetTitleOrbit();
            SetMode(Mode.Title);
            Sfx.Music("title_theme");
        }
        bool _titlePreviewOnly;

        public bool HasSave => SaveSystem.Exists(Slot);

        public void NewGame(string difficulty, int seed = 0)
        {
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
            if (Session.S.won || Session.S.lost) { ShowEnding(); return; }
            HubCam.SetHubOrbit();
            SetMode(Mode.Hub);
            Diorama.ResetDay();
            FocusStation(null, true);
            Hub.Refresh();
            Sfx.Music("turnip_morning");
            Hub.Greet(firstDay);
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
        }

        void OnShiftFinished(GameSession.ShiftSummary summary)
        {
            SaveNow();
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
            Ending.Present(Session.S.won);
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
            if (Current == Mode.Shift && Shift.State == ShiftController.Phase.Playing)
                InputReader.Instance.SetCursorLocked(!p);
        }

        void Update()
        {
            var inp = InputReader.Instance ? InputReader.Instance.State : null;
            if (inp != null && inp.pausePressed)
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
        Vector3 _rPos, _rLook, _rOff, _gPos, _gLook, _gOff;

        public void SetRoomGoal(Vector3 pos, Vector3 look, Vector3 offset, bool snap = false)
        {
            _gPos = pos; _gLook = look; _gOff = offset;
            if (snap) { _rPos = pos; _rLook = look; _rOff = offset; }
        }

        public void SetTitleOrbit() { distance = 150f; height = 18f; speed = 4f; screenOffset = new Vector3(-44f, 6f, 0); }
        public void SetHubOrbit() { distance = 158f; height = 34f; speed = 2.5f; screenOffset = new Vector3(28f, -4f, 0); }

        void LateUpdate()
        {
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
            var pos = target.position + rot * new Vector3(0, height, -distance);
            var look = Quaternion.LookRotation(target.position - pos, Vector3.up);
            transform.SetPositionAndRotation(pos + look * screenOffset, look);
        }
    }
}
