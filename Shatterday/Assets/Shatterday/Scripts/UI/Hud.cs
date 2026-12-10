using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Game;
using Shatterday.Player;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.UIElements;
using static Shatterday.UI.UIKit;

namespace Shatterday.UI
{
    /// <summary>In-shift HUD: odometer, air, jetpack, pouch, radar, aim info, prompts, subtitles, popups.</summary>
    public class Hud : UIScreen
    {
        Label _odometer, _day, _airText, _cargoText, _target, _groove, _alert, _prompt, _homeLabel, _gadget, _hints, _requestText, _depth;
        VisualElement _airFill, _jetFill, _cargoFill, _requestCard, _requestFill, _radar, _radarHome, _subtitle, _blackout, _lowAir, _homeMarker, _crosshair, _bungeeFill, _bungeeBar;
        Label _subtitleText; Image _subtitlePortrait;
        VisualElement _cargoList;
        readonly List<Label> _popups = new List<Label>();
        readonly List<(Label el, Vector3 world, float born)> _livePopups = new List<(Label, Vector3, float)>();
        readonly List<VisualElement> _radarDots = new List<VisualElement>();
        readonly List<Label> _blipLabels = new List<Label>();
        float _subtitleUntil;
        float _odoShown;
        readonly HashSet<byte> _labelled = new HashSet<byte>();
        VisualElement[] _crackPips, _crackFill;
        int _kStage = -1;
        // events + curios
        VisualElement _eventBanner, _flare, _eventMarker, _coach, _stack, _callouts;
        readonly List<(Label el, float born)> _liveCallouts = new List<(Label, float)>();
        Label _coachText;
        Label _eventTitle, _eventSub, _shelterChip, _eventMarkerText;
        VisualElement _eventRail; Label _railTitle, _railSub, _railChip;
        string _lastEvTitle; float _evTitleAt; bool _evTitleBeat;
        readonly List<(Vector3 w, float alpha, bool geode, float d)> _pingTmp = new List<(Vector3, float, bool, float)>();
        readonly List<VisualElement> _curioDots = new List<VisualElement>();
        VisualElement _radarBox, _cargoBox, _bottomCenter;
        // last shown values: text is only rebuilt when what it says changes (the HUD runs every frame)
        long _kOdo = long.MinValue, _kDay = long.MinValue, _kAir = long.MinValue, _kCargo = long.MinValue, _kDepth = long.MinValue,
             _kTarget = long.MinValue, _kGroove = long.MinValue, _kHome = long.MinValue, _kHomeMk = long.MinValue, _kGadget = long.MinValue,
             _kEventMk = long.MinValue, _kCargoList = long.MinValue;
        object _kRequest; bool _kRequestDone; string _kGadgetSel;
        Label _homeDist, _msName;
        VisualElement _msFill;
        int _kMs = int.MinValue;
        float _lastUsed, _pulseAt = -1f, _pouchPulse;
        readonly List<long> _curioKeys = new List<long>();
        static void SetText(TextElement l, string t) { if (!string.Equals(l.text, t)) l.text = t; }
        readonly List<Rect> _panelRects = new List<Rect>();
        VisualElement _pill;
        readonly List<Label> _curioLabels = new List<Label>();

        public Hud(GameRoot g, VisualElement parent) : base(g, parent, "hud")
        {
            Build();
            AudioManager.Subtitle += OnSubtitle;
            g.Shift.Popup += OnPopup;
            g.Shift.Haul += OnHaul;
            g.Shift.Callout += OnCallout;
            g.Session.MilestoneReached += OnMilestone;
        }

        void Build()
        {
            // low-air vignette + blackout live at the back
            _lowAir = El("fill", root);
            _lowAir.pickingMode = PickingMode.Ignore;
            // a soft red closing-in from the edges (a hard 46 px border read as a pink picture frame)
            _lowAir.style.backgroundImage = VignetteTexture();
            _lowAir.style.unityBackgroundImageTintColor = new Color(0.92f, 0.12f, 0.26f, 0.6f);
            _lowAir.style.backgroundSize = new BackgroundSize(new Length(100, LengthUnit.Percent), new Length(100, LengthUnit.Percent));
            _lowAir.style.opacity = 0;

            // sun-sneeze flare: a warm white wash over the whole view
            // sun glare: a warm radial bloom centred on wherever the sun is (on screen or just off it), not a white-out
            _flare = new VisualElement();
            root.Add(_flare);
            _flare.pickingMode = PickingMode.Ignore;
            _flare.style.position = Position.Absolute;
            _flare.style.backgroundImage = GlareTexture();
            _flare.style.unityBackgroundImageTintColor = new Color(1f, 0.7f, 0.42f);
            _flare.style.opacity = 0;

            // top centre: odometer
            var top = El("hud-top-center col", root);
            var pill = _pill = El("hud-pill col", top);
            // the goal: the Grumble's 14 cracks, the next one filling as you dig (same meter as the hub)
            _odometer = Text("", "odometer", pill, true);
            var pips = El("crack-pips hud-pips", pill);
            _crackPips = new VisualElement[Shatterday.Visual.GrumbleCracks.Thresholds.Length];
            _crackFill = new VisualElement[_crackPips.Length];
            for (int i = 0; i < _crackPips.Length; i++)
            {
                _crackPips[i] = El("crack-pip", pips);
                _crackFill[i] = El("crack-pip-fill", _crackPips[i]);
            }
            _day = Text("", "hud-day", pill, true);
            // the next crack, counted down in m³ (the hub uses the same number)
            var ms = El("milestone row", pill);
            _msName = Text("", "milestone-name", ms, true);
            var (msb, msf) = Bar("milestone-bar", "gold", ms);
            _msFill = msf;

            // request (top-left)
            _requestCard = El("hud-request panel col", root);
            _requestCard.style.paddingTop = 10; _requestCard.style.paddingBottom = 10;
            Text("CLOVER'S REQUEST", "tiny", _requestCard, true);
            _requestText = Text("", "small", _requestCard);
            _requestText.style.whiteSpace = WhiteSpace.Normal; _requestText.style.color = new Color(0.96f, 0.94f, 0.89f);
            var (rb, rf) = Bar("", "green", _requestCard);
            rb.style.height = 10; rb.style.marginTop = 6;
            _requestFill = rf;

            // aim
            _crosshair = El("crosshair", root);
            _crosshair.style.borderLeftWidth = _crosshair.style.borderRightWidth = _crosshair.style.borderTopWidth = _crosshair.style.borderBottomWidth = 2;
            _crosshair.style.borderLeftColor = _crosshair.style.borderRightColor = _crosshair.style.borderTopColor = _crosshair.style.borderBottomColor = new Color(1, 1, 1, 0.85f);
            _crosshair.style.borderTopLeftRadius = _crosshair.style.borderTopRightRadius = _crosshair.style.borderBottomLeftRadius = _crosshair.style.borderBottomRightRadius = 11;
            var dot = El(null, _crosshair);
            dot.style.position = Position.Absolute; dot.style.left = 8; dot.style.top = 8; dot.style.width = 2; dot.style.height = 2; dot.style.backgroundColor = Color.white;
            _target = Text("", "target-label", root, true);
            _groove = Text("", "groove", root, true);

            // bottom centre: air + jetpack + bungee
            var bc = El("hud-bottom-center col", root);
            _bottomCenter = bc;
            _airText = Text("60", "air-text", bc, true);
            var (ab, af) = Bar("air-bar", null, bc); _airFill = af;
            var (jb, jf) = Bar("jet-bar", "orange", bc); _jetFill = jf;
            var (bb, bf) = Bar("jet-bar", "green", bc); _bungeeBar = bb; _bungeeFill = bf;
            UIKit.Show(_bungeeBar, false);

            // bottom right: pouch
            var cargo = El("hud-cargo panel col", root);
            _cargoBox = cargo;
            cargo.style.paddingTop = 10; cargo.style.paddingBottom = 10;
            var crow = El("row", cargo);
            Text("POUCH", "small grow", crow, true);
            _cargoText = Text("0 / 40", "small", crow, true);
            var (cb, cf) = Bar("", null, cargo); _cargoFill = cf;
            _cargoList = El("col", cargo);
            _depth = Text("", "tiny", cargo);
            _depth.enableRichText = true;
            // the haul: a running "+12 Rustroot · $72" just above the pouch while the ore keeps coming
            _haul = Text("", "haul", root, true);
            _haul.pickingMode = PickingMode.Ignore;
            UIKit.Show(_haul, false);

            // bottom left: radar
            var rc = El("hud-radar col", root);
            _radarBox = rc;
            _radar = El("radar", rc);
            var me = El(null, _radar);
            me.style.position = Position.Absolute; me.style.width = 12; me.style.height = 12; me.style.left = 99; me.style.top = 99;
            me.style.backgroundColor = new Color(0.96f, 0.94f, 0.89f);
            me.style.borderTopLeftRadius = me.style.borderTopRightRadius = me.style.borderBottomLeftRadius = me.style.borderBottomRightRadius = 3;
            _radarHome = RadarDot(new Color(1f, 0.48f, 0.18f), 16);
            _homeLabel = Text("", "hud-label", rc);
            _gadget = Text("", "hud-label", rc);
            _homeLabel.style.alignSelf = Align.Stretch; _gadget.style.alignSelf = Align.Stretch;   // fixed width: no reflow as numbers tick

            // home marker in the world
            _homeMarker = El("col", root);
            _homeMarker.style.position = Position.Absolute;
            _homeMarker.style.alignItems = Align.Center;
            var homeIcon = Text("▼", "h3 orange", _homeMarker, true);
            homeIcon.style.fontSize = 22;
            var hl = Text("HOME", "tiny", _homeMarker, true);
            hl.name = "home-dist";
            _homeDist = hl;

            _prompt = Text("", "prompt", root, true);
            UIKit.Show(_prompt, false);

            _subtitle = El("subtitle row", root);
            _subtitlePortrait = new Image { scaleMode = ScaleMode.ScaleToFit };
            _subtitlePortrait.style.width = 56; _subtitlePortrait.style.height = 56; _subtitlePortrait.style.marginRight = 10;
            _subtitlePortrait.style.flexShrink = 0;   // a long line squeezed Clover's face down to a dot
            _subtitle.Add(_subtitlePortrait);
            _subtitleText = Text("", "h3 grow", _subtitle);
            _subtitleText.style.whiteSpace = WhiteSpace.Normal;
            // wrapping is measured at the 1600x900 reference size, but at 1920x1080 the scaled glyphs come out a
            // few percent wider, so the longest line ran ~30 px past the box: leave that much slack on the right
            _subtitleText.style.marginRight = 28;
            _subtitleText.style.flexShrink = 1;
            _subtitleText.style.minWidth = 0;
            _subtitleText.style.unityTextAlign = TextAnchor.MiddleLeft;
            UIKit.Show(_subtitle, false);

            _hints = Text("", "small", root);
            // the controls card sits above the radar: the top-left belongs to the request card and Clover's lines
            _hints.style.position = Position.Absolute; _hints.style.left = 14; _hints.style.bottom = 290;
            _hints.style.whiteSpace = WhiteSpace.Normal; _hints.style.width = 300;
            _hints.style.backgroundColor = new Color(0.14f, 0.11f, 0.23f, 0.75f);
            _hints.style.paddingLeft = _hints.style.paddingRight = 12; _hints.style.paddingTop = _hints.style.paddingBottom = 8;
            _hints.style.borderTopLeftRadius = _hints.style.borderTopRightRadius = _hints.style.borderBottomLeftRadius = _hints.style.borderBottomRightRadius = 12;

            // top-centre stack under the odometer: alert → event banner → callouts → coach tip.
            // One flex column, so these never draw over each other however many are up.
            _stack = El("hud-stack col", top);   // flows under the odometer pill, however tall it grows
            _stack.pickingMode = PickingMode.Ignore;
            _alert = Text("", "alert", _stack, true);
            UIKit.Show(_alert, false);

            // event banner (Pebble Shower / Sun Sneeze / Satellite)
            _eventBanner = El("event-banner col", _stack);
            _eventBanner.pickingMode = PickingMode.Ignore;
            _eventTitle = Text("", "event-title", _eventBanner, true);
            _eventSub = Text("", "event-sub", _eventBanner);
            _shelterChip = Text("", "shelter-chip", _eventBanner, true);
            UIKit.Show(_eventBanner, false);

            // once an event has been announced, its countdown moves to a compact card on the right edge,
            // so the centre of the screen goes back to the dig
            _eventRail = El("event-rail col", root);
            _eventRail.pickingMode = PickingMode.Ignore;
            _railTitle = Text("", "event-rail-title", _eventRail, true);
            _railSub = Text("", "event-rail-sub", _eventRail);
            _railChip = Text("", "shelter-chip", _eventRail, true);
            UIKit.Show(_eventRail, false);

            // short messages ("A curio is nearby!", "POUCH FULL!") that used to float in the world
            _callouts = El("col", _stack);
            _callouts.style.alignItems = Align.Center;
            _callouts.pickingMode = PickingMode.Ignore;

            // first-timer coaching card (events win)
            _coach = El("coach-card row", _stack);
            _coach.pickingMode = PickingMode.Ignore;
            Text("TIP", "coach-chip", _coach, true);
            _coachText = Text("", "coach-text", _coach);
            UIKit.Show(_coach, false);

            // world marker for event finds (the fallen satellite)
            _eventMarker = El("col", root);
            _eventMarker.style.position = Position.Absolute;
            _eventMarker.style.alignItems = Align.Center;
            _eventMarker.pickingMode = PickingMode.Ignore;
            var em = Text("▼", "h3", _eventMarker, true);
            em.style.fontSize = 22; em.style.color = new Color(1f, 0.85f, 0.4f);
            _eventMarkerText = Text("", "tiny", _eventMarker, true);
            _eventMarkerText.style.color = new Color(1f, 0.85f, 0.4f);
            UIKit.Show(_eventMarker, false);

            _blackout = El("fill", root);
            _blackout.pickingMode = PickingMode.Ignore;
            _blackout.style.backgroundColor = new Color(0.04f, 0.02f, 0.08f);
            _blackout.style.opacity = 0;
        }

        VisualElement RadarDot(Color c, float size)
        {
            var d = El(null, _radar);
            d.style.position = Position.Absolute;
            d.style.width = size; d.style.height = size;
            d.style.backgroundColor = c;
            d.style.borderTopLeftRadius = d.style.borderTopRightRadius = d.style.borderBottomLeftRadius = d.style.borderBottomRightRadius = size * 0.5f;
            d.pickingMode = PickingMode.Ignore;
            return d;
        }

        public void BeginShift()
        {
            _odoShown = S.Destroyed01;
            foreach (var p in _livePopups) p.el.RemoveFromHierarchy();
            _livePopups.Clear();
            _haulLast = -10f; if (_haul != null) UIKit.Show(_haul, false);
            foreach (var c in _liveCallouts) c.el.RemoveFromHierarchy();
            _liveCallouts.Clear();
            _pendingCallouts.Clear();
            _grooveAt = -10f;
            _blackout.style.opacity = 0;
            _kOdo = _kDay = _kAir = _kCargo = _kDepth = _kTarget = _kGroove = _kHome = _kHomeMk = _kGadget = _kEventMk = _kCargoList = long.MinValue;
            _kStage = -1;
            _kRequest = null; _kGadgetSel = null; _kMs = int.MinValue;
            for (int i = 0; i < _curioKeys.Count; i++) _curioKeys[i] = long.MinValue;
            bool early = S.S.day <= 1;
            _hints.text = early
                ? (InputReader.Instance.UsingTouch ? "" : "<b>WASD</b> move\n<b>Space</b> jump · hold for jetpack\n<b>Left mouse</b> mine\n<b>Hold R</b> bungee home\n<b>E</b> board the Teacup\n<b>C</b> scan for ore · <b>G</b> popper")
                : "";
            _hints.enableRichText = true;
            _hints.style.opacity = 1f;
            _hintsGoneAt = -1f;
            _flare.style.opacity = 0;
            Coach.BeginShift();
            UIKit.Show(_coach, false);
            UIKit.Show(_eventBanner, false);
            UIKit.Show(_eventRail, false);
            _lastEvTitle = null;
            UIKit.Show(_eventMarker, false);
            UIKit.Show(_hints, early && !InputReader.Instance.UsingTouch);
        }

        public void Tick()
        {
            var sc = game.Shift;
            if (sc.State == ShiftController.Phase.Idle || S.Shift == null) return;
            var sh = S.Shift;

            // odometer rolls smoothly
            _odoShown = Mathf.Lerp(_odoShown, S.Destroyed01, 1f - Mathf.Exp(-6f * Time.deltaTime));
            var th = Shatterday.Visual.GrumbleCracks.Thresholds;
            int stage = Shatterday.Visual.GrumbleCracks.StageFor(_odoShown);
            if (stage != _kStage)
            {
                _kStage = stage;
                _odometer.text = stage >= th.Length ? "ALL 14 CRACKS!" : $"{stage} OF {th.Length} CRACKS";
                for (int i = 0; i < _crackPips.Length; i++) { _crackPips[i].EnableInClassList("on", i < stage); if (i != stage) SetFill(_crackFill[i], 0f); }
            }
            if (stage < th.Length)
            {
                float lo = stage == 0 ? 0f : th[stage - 1];
                SetFill(_crackFill[stage], (_odoShown - lo) / Mathf.Max(1e-7f, th[stage] - lo));
            }
            // today's dig in cubic metres beside the day: a number that climbs while you watch (a percentage of
            // the whole Grumble read "0.094%", which only said how little you'd done)
            var shs = S.Shift;
            long ko = shs != null ? (long)(shs.dugByHand + shs.dugByAuto) : 0;
            bool deadline = S.Diff.deadline;
            long kd = S.S.day * 100000L + Mathf.Max(0, S.DaysLeft) + (deadline ? 1L << 40 : 0);
            if (kd != _kDay || ko != _kOdo)
            {
                _kDay = kd; _kOdo = ko;
                string today = $"{ko:N0} m³ TODAY";
                _day.text = deadline ? $"{today} · DAY {S.S.day} · {Mathf.Max(0, S.DaysLeft)} DAYS LEFT" : $"{today} · DAY {S.S.day}";
            }

            // the next crack, counted down in the hub's own words ("next crack in 44 m³"); the old milestone
            // ladder here ("NEXT First Dent 60 m³") counted a different total, so the two screens disagreed.
            // Milestones still pay out with their toast; this bar only tracks the goal the pips show.
            int toGo = stage < th.Length ? Mathf.Max(1, Mathf.CeilToInt((float)((th[stage] - S.Destroyed01) * S.S.initialVolume))) : -1;
            if (toGo != _kMs)
            {
                _kMs = toGo;
                _msName.text = toGo < 0 ? "EVERY CRACK OPEN" : $"NEXT CRACK IN  {toGo:N0} m³";
            }
            SetFill(_msFill, stage < th.Length ? (_odoShown - (stage == 0 ? 0f : th[stage - 1])) / Mathf.Max(1e-7f, th[stage] - (stage == 0 ? 0f : th[stage - 1])) : 1f);

            // request
            var rq = S.S.activeRequest;
            UIKit.Show(_requestCard, rq != null);
            if (rq != null)
            {
                if (!ReferenceEquals(rq, _kRequest) || rq.complete != _kRequestDone)
                {
                    _kRequest = rq; _kRequestDone = rq.complete;
                    _requestText.text = rq.complete ? "✔ " + rq.text + " — done!" : rq.text;
                }
                SetFill(_requestFill, rq.amount > 0 ? rq.progress / rq.amount : 0);
            }

            // air
            float air = Mathf.Max(0, sh.air);
            long ka = air >= 10 ? Mathf.CeilToInt(air) : -1 - Mathf.RoundToInt(air * 10f);
            if (ka != _kAir) { _kAir = ka; _airText.text = "<size=55%>AIR</size> " + (air >= 10 ? Mathf.CeilToInt(air).ToString() : (Mathf.RoundToInt(air * 10f) / 10f).ToString("0.0")); }
            SetFill(_airFill, air / Mathf.Max(1f, sh.airMax));
            _airFill.EnableInClassList("red", air < 10f);
            _airFill.EnableInClassList("orange", air >= 10f && air < sh.airMax * 0.3f);
            _airText.style.color = air < 10f ? new Color(1f, 0.42f, 0.48f) : new Color(0.96f, 0.94f, 0.89f);
            var pip = sc.Pip;
            if (pip) SetFill(_jetFill, pip.Fuel / Mathf.Max(0.01f, pip.FuelMax));
            UIKit.Show(_bungeeBar, sc.BungeeHold > 0.01f);
            SetFill(_bungeeFill, sc.BungeeHold);
            bool flash = !Settings.Current.reduceFlashing;
            // out in the sneeze, the air drains three times as fast: the edges close in red so being caught out shows
            bool scorched = sc.Events != null && sc.Events.Current == ShiftEvents.Kind.SunSneeze && sc.Events.Phase == ShiftEvents.Stage.Active && !sc.Events.Sheltered;
            _lowAir.style.opacity = air < 10f && air > 0 ? (flash ? 0.7f + 0.3f * Mathf.Sin(Time.time * 6f) : 0.6f)
                : scorched ? (flash ? 0.45f + 0.2f * Mathf.Sin(Time.time * 4f) : 0.45f) : 0f;

            // pouch
            float used = S.CargoUsed(), cap = S.CargoCapacity;
            long kc = Mathf.RoundToInt(used) * 1000000L + Mathf.RoundToInt(cap);
            if (kc != _kCargo) { _kCargo = kc; _cargoText.text = $"{used:0} / {cap:0}"; }
            SetFill(_cargoFill, used / Mathf.Max(1f, cap));
            _cargoFill.EnableInClassList("red", used >= cap - 0.01f);
            // the pouch bumps when the gems from a dig land in it (they fly for about half a second)
            if (used > _lastUsed + 0.05f && _pulseAt < 0f) _pulseAt = Time.time + 0.45f;
            _lastUsed = used;
            if (_pulseAt > 0f && Time.time >= _pulseAt) { _pulseAt = -1f; _pouchPulse = 1f; }
            if (_pouchPulse > 0f)
            {
                _pouchPulse = Mathf.MoveTowards(_pouchPulse, 0f, Time.deltaTime * 5f);
                float k = 1f + 0.06f * Mathf.Sin(_pouchPulse * Mathf.PI);
                _cargoBox.style.scale = new Scale(new Vector3(k, k, 1f));
            }
            UpdateCargoList(sh);
            int bankedN = Mathf.RoundToInt(sh.banked);
            long kdp = (Mathf.RoundToInt(sc.Depth) * 10000000L + Mathf.RoundToInt(sh.distance)) * 4096L + bankedN;
            if (kdp != _kDepth)
            {
                _kDepth = kdp;
                float dm = S.DeepMul;
                string deep = dm > 1f ? $" · <color=#8CF2FF>ore ×{dm:0.##}</color>" : sc.Depth >= 2f ? $" · ×{GameSession.DeepMulAt(GameSession.DeepAt):0.##} at {GameSession.DeepAt:0} m" : "";
                _depth.text = (bankedN > 0 ? $"Depth {sc.Depth:0} m · Banked {bankedN}" : $"Depth {sc.Depth:0} m · Travelled {sh.distance:0} m") + deep;
            }

            // aim
            var tool = sc.Tool;
            if (tool && tool.HasTarget && tool.TargetMaterial != 0)
            {
                var info = VoxelMaterials.Get(tool.TargetMaterial);
                float price = info.isOre ? S.NextUnitPrice(S.OreIndexOf(tool.TargetMaterial)) : 0f;   // after what you hold, as it sells
                long kt = ((long)tool.TargetMaterial << 40) | (tool.TargetTooHard ? 1L << 39 : 0) | (uint)Mathf.RoundToInt(price);
                if (kt != _kTarget)
                {
                    _kTarget = kt;
                    _target.text = tool.TargetTooHard ? info.displayName + " — too hard!" : info.displayName + (info.isOre ? $"  ·  ${price:0}" : "");
                    _target.style.color = tool.TargetTooHard ? new Color(1f, 0.42f, 0.48f) : (Color)VoxelMaterials.DisplayColor(tool.TargetMaterial);
                }
            }
            else if (_kTarget != long.MinValue) { _kTarget = long.MinValue; _target.text = ""; }
            // during a camera beat the view looks up at the sky while the aim stays on the ground: the crosshair
            // and its tag would float over empty sky naming rock nobody can see ("Fluffstone" over the sun, eval15)
            bool beat = sc.CamRig && sc.CamRig.InBeat;
            UIKit.Show(_target, _target.text.Length > 0 && !beat);
            _crosshair.style.opacity = beat ? 0f : tool && tool.HasTarget ? 1f : 0.45f;
            PlaceReticle(sc);
            // Groove shows while it builds and for a beat once it tops out, then gets out of the way: pinned to the
            // crosshair all shift long it stopped meaning anything (eval10)
            long kg = sh.groove > 1.02f ? Mathf.RoundToInt(sh.groove * 10f) : 0;
            if (kg != _kGroove)
            {
                if (kg > _kGroove && kg > 0) _grooveAt = Time.time;
                _kGroove = kg;
                bool max = sh.groove >= S.GrooveMax - 0.01f;
                _groove.text = kg > 0 ? (max ? $"GROOVE ×{kg / 10f:0.0}  MAX!" : $"GROOVE ×{kg / 10f:0.0}") : "";
            }
            _groove.style.opacity = kg > 0 && !(sc.CamRig && sc.CamRig.InBeat) ? Mathf.Clamp01((2.2f - (Time.time - _grooveAt)) / 0.6f) : 0f;

            // alert: blocked / no gadget
            bool showAlert = Time.time - sc.LastBlockedTime < 2.2f;
            UIKit.Show(_alert, showAlert);
            if (showAlert) SetText(_alert, sc.LastBlockedText);

            // prompts
            string prompt = null;
            if (sc.State == ShiftController.Phase.Playing)
            {
                // fresh off the lander there's nothing to take home yet: don't invite you to leave
                bool worthLeaving = sc.PhaseTime > 20f || S.CargoUsed() > 0.01f || air < S.Shift.airMax * 0.5f;
                if (sc.NearTeacup && worthLeaving) prompt = InputReader.Instance.UsingGamepad ? "Ⓧ Board the Teacup (end shift)" : "E — Board the Teacup and head home";
                else if (air < sc.BungeeEta + 6f && air > 0) prompt = InputReader.Instance.UsingGamepad ? "Hold LB to bungee home!" : "Hold R to bungee home!";
                // a full pouch stays on screen until it's dealt with (the callout lasted 3 s, and the bot, like a
                // distracted player, went on digging bare Fluffstone at 39/40 for half a minute, eval14 d4_s055-58)
                // (it waits while the "POUCH FULL!" callout is up: both at once read as the same message twice, eval15)
                else if (S.CargoUsed() >= S.CargoCapacity * 0.97f && _liveCallouts.Count == 0)
                    prompt = sc.WorthBankTrip
                        ? (InputReader.Instance.UsingGamepad ? "Pouch full! Walk back to the Teacup to bank it · hold LB to bungee home"
                                                             : "Pouch full! Walk back to the Teacup to bank it · hold R to bungee home")
                        // no air for another load: don't send them on a walk that ends in an empty-pouch wander
                        : (InputReader.Instance.UsingGamepad ? "Pouch full! Hold LB to bungee home and sell it"
                                                             : "Pouch full! Hold R to bungee home and sell it");
            }
            UIKit.Show(_prompt, prompt != null);
            if (prompt != null) SetText(_prompt, prompt);

            CollectPanelRects();
            _placed.Clear();
            // the crosshair, its ore label and the Groove tag are claimed first, so the HOME marker and world
            // labels go round them (eval9: "HOME 7m" sat on "GROOVE ×1.5")
            ClaimPlaced(_crosshair); ClaimPlaced(_groove); ClaimPlaced(_target);
            UpdatePopups();
            UpdateHaul();
            UpdateRadar(sc);
            UpdateHomeMarker(sc);
            UpdateBlips(sc);
            UpdateEvents(sc);
            UpdateCurioPings(sc);
            var tip = Coach.ShiftTip(S, sc, Time.deltaTime);
            // one voice at a time: a tip waits while an event, an alert or a callout has the floor
            bool eventOn = sc.Events != null && (sc.Events.Phase == ShiftEvents.Stage.Warning || sc.Events.Phase == ShiftEvents.Stage.Active);
            // (and while someone is talking: day 1 opened with Clover's greeting, a tip, the controls card and a
            // toast all at once, eval13 d1_s010)
            bool showTip = tip != null && !eventOn
                           && _alert.resolvedStyle.display == DisplayStyle.None && _liveCallouts.Count == 0
                           && _subtitle.resolvedStyle.display == DisplayStyle.None
                           // the controls card already says how to walk and dig: no tip repeating it beside the card
                           && !((tip.id == "move" || tip.id == "dig") && _hints.resolvedStyle.display == DisplayStyle.Flex && _hints.resolvedStyle.opacity > 0.3f);
            UIKit.Show(_coach, showTip);
            if (showTip) SetText(_coachText, tip.text);
            UpdateCallouts();

            // gadget line
            var sel = sc.Gadgets ? sc.Gadgets.Selected : null;
            var pdef = sel != null ? S.Data.Popper(sel) : null;
            long kgd = pdef != null ? S.PopperCount(sel) : -1;
            if (kgd != _kGadget || !ReferenceEquals(sel, _kGadgetSel))
            {
                _kGadget = kgd; _kGadgetSel = sel;
                _gadget.text = pdef != null ? $"G: {pdef.name} ×{S.PopperCount(sel)}" : "";
            }
            UIKit.Show(_gadget, _gadget.text.Length > 0);

            if (Time.unscaledTime > _subtitleUntil) UIKit.Show(_subtitle, false);
            // the controls card has done its job once you've walked and dug (or after 20 s): fade it so the view opens up
            if (_hints.resolvedStyle.display == DisplayStyle.Flex)
            {
                bool learned = S.Shift.distance >= 8f && S.Shift.dugByHand >= 2f && sc.PhaseTime > 6f;
                if (learned && _hintsGoneAt < 0f) _hintsGoneAt = sc.PhaseTime;
                float until = _hintsGoneAt >= 0f ? _hintsGoneAt : 20f;
                _hints.style.opacity = sc.Events != null && sc.Events.Phase != ShiftEvents.Stage.Idle && sc.Events.Phase != ShiftEvents.Stage.Done
                    ? 0f : Mathf.Clamp01(1f - (sc.PhaseTime - until) / 1.2f);
            }
            _blackout.style.opacity = sc.BlackoutFade;
        }

        readonly List<(int ore, float units)> _cargoTmp = new List<(int, float)>();
        System.Comparison<(int ore, float units)> _byValue;
        float _cargoListTimer;
        void UpdateCargoList(ShiftState sh)
        {
            _cargoListTimer -= Time.deltaTime;
            if (_cargoListTimer > 0) return;
            _cargoListTimer = 0.4f;
            _cargoTmp.Clear();
            // (a row that would read "0" is hidden: fractions under half a unit stay in the pouch, unlisted)
            for (int i = 0; i < S.OreCount; i++) if (sh.cargo[i] + sh.hold[i] >= 0.5f) _cargoTmp.Add((i, sh.cargo[i] + sh.hold[i]));
            _byValue ??= (a, b) => (b.units * S.Price(b.ore)).CompareTo(a.units * S.Price(a.ore));
            _cargoTmp.Sort(_byValue);
            long key = _cargoTmp.Count;
            for (int k = 0; k < Mathf.Min(4, _cargoTmp.Count); k++) key = key * 1000003L + _cargoTmp[k].ore * 7919L + Mathf.RoundToInt(_cargoTmp[k].units);
            if (key == _kCargoList) return;
            _kCargoList = key;
            _cargoList.Clear();
            for (int k = 0; k < Mathf.Min(4, _cargoTmp.Count); k++)
            {
                var (ore, units) = _cargoTmp[k];
                var row = El("row", _cargoList);
                var sw = El(null, row);
                sw.style.width = 10; sw.style.height = 10; sw.style.marginRight = 6;
                sw.style.backgroundColor = VoxelMaterials.DisplayColor(S.MaterialOfOre(ore));
                sw.style.borderTopLeftRadius = sw.style.borderTopRightRadius = sw.style.borderBottomLeftRadius = sw.style.borderBottomRightRadius = 3;
                Text(S.Data.ores[ore].name, "tiny grow", row);
                Text($"{units:0}", "tiny", row);
            }
        }

        void UpdateRadar(ShiftController sc)
        {
            var pip = sc.Pip; var cam = game.Cam;
            if (!pip || !cam) return;
            var up = pip.Up;
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(cam.transform.up, up).normalized;
            var right = Vector3.Cross(up, fwd);
            float range = Mathf.Max(20f, S.ScannerRange);
            const float R = 99f;
            Vector2 Map(Vector3 world)
            {
                var d = world - pip.transform.position;
                var v = new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd)) / range * R;
                if (v.magnitude > R - 6) v = v.normalized * (R - 6);
                return new Vector2(105 + v.x, 105 - v.y);
            }
            var h = Map(sc.BoardPoint);
            _radarHome.style.left = h.x - 8; _radarHome.style.top = h.y - 8;
            float dist = Vector3.Distance(pip.transform.position, sc.BoardPoint);
            long kh = Mathf.RoundToInt(dist) * 100000L + Mathf.RoundToInt(sc.BungeeEta);
            if (kh != _kHome) { _kHome = kh; _homeLabel.text = $"HOME {dist:0} m · {sc.BungeeEta:0}s by bungee"; }

            // blips + flags
            int n = 0;
            if (sc.BlipAge < 10f)
                foreach (var b in sc.Blips)
                {
                    if (n >= 40) break;
                    var dot = n < _radarDots.Count ? _radarDots[n] : AddRadarDot();
                    var p = Map(b.pos);
                    dot.style.left = p.x - 4; dot.style.top = p.y - 4;
                    dot.style.backgroundColor = VoxelMaterials.DisplayColor(b.material);
                    dot.style.opacity = Mathf.Clamp01((10f - sc.BlipAge) / 2f);
                    UIKit.Show(dot, true);
                    n++;
                }
            foreach (var f in S.S.flags3d)
            {
                if (n >= 48) break;
                var dot = n < _radarDots.Count ? _radarDots[n] : AddRadarDot();
                var p = Map(f);
                dot.style.left = p.x - 4; dot.style.top = p.y - 4;
                dot.style.backgroundColor = Color.white; dot.style.opacity = 1;
                UIKit.Show(dot, true);
                n++;
            }
            for (int i = n; i < _radarDots.Count; i++) UIKit.Show(_radarDots[i], false);
        }

        VisualElement AddRadarDot()
        {
            var d = RadarDot(Color.white, 8);
            _radarDots.Add(d);
            return d;
        }

        static Texture2D _glare;
        static Texture2D _vignette;
        /// <summary>Clear in the middle, rising smoothly to opaque in the corners (stretched over the screen).</summary>
        static Texture2D VignetteTexture()
        {
            if (_vignette) return _vignette;
            const int n = 128;
            _vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Vignette" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(u * u * 0.9f + v * v * 1.1f);
                    // clear across the middle two thirds: only the edges and corners close in (eval9: "floods the
                    // whole screen hot pink")
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 1.38f, r));
                    px[y * n + x] = new Color(1f, 1f, 1f, a * a * (3f - 2f * a));
                }
            _vignette.SetPixels32(px); _vignette.Apply(false, true);
            return _vignette;
        }

        static Texture2D GlareTexture()
        {
            if (_glare) return _glare;
            const int n = 128;
            _glare = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Glare" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01(Mathf.Exp(-r * 3.2f) * 1.1f - 0.04f) * (1f - Mathf.SmoothStep(0.85f, 1f, r));
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            _glare.SetPixels32(px); _glare.Apply(false, true);
            return _glare;
        }

        Vector2 _reticle; bool _reticleInit;
        float _hintsGoneAt = -1f;

        /// <summary>
        /// The crosshair (with its target label and Groove tag) sits where the dig will land: dead centre for level
        /// aims, sliding down the screen as you aim at your feet while the view keeps the horizon.
        /// </summary>
        void PlaceReticle(ShiftController sc)
        {
            var rig = sc.CamRig;
            if (rig == null || root.panel == null) return;
            var size = root.layout.size;
            if (float.IsNaN(size.x) || size.x < 10f) return;
            // the aim dips below the view by (Pitch - ViewPitch): put the crosshair that far down the screen
            var cam = game.Cam;
            float halfFov = (cam ? cam.fieldOfView : 64f) * 0.5f * Mathf.Deg2Rad;
            // (negative when the boom has swung up over a hill: the aim is then above the screen centre)
            float delta = Mathf.Clamp(rig.Pitch - rig.ViewPitch, -60f, 60f) * Mathf.Deg2Rad;
            float down = Mathf.Tan(delta) / Mathf.Tan(halfFov);
            // aimed up, the crosshair rides up the screen, but never into the top-centre stack: an event card or a
            // callout keeps its space and the crosshair waits just under it
            float stackBottom = StackBottom();
            float ceiling = Mathf.Min(size.y * 0.6f, Mathf.Max(size.y * 0.3f, stackBottom > 0f ? stackBottom + 40f : 0f));
            var want = new Vector2(size.x * 0.5f, Mathf.Clamp(size.y * 0.5f * (1f + down), ceiling, size.y * 0.72f));
            _reticle = _reticleInit ? Vector2.Lerp(_reticle, want, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime)) : want;
            _reticleInit = true;
            _crosshair.style.left = _reticle.x; _crosshair.style.top = _reticle.y;
            _target.style.left = _reticle.x; _target.style.top = _reticle.y;
            _groove.style.left = _reticle.x; _groove.style.top = _reticle.y;

            // while the crosshair eases down under a new card, its tags step aside rather than overlap it
            HideIfUnder(_target, new Vector2(-0.5f, 0f), new Vector2(0f, 26f), stackBottom);
            HideIfUnder(_groove, Vector2.zero, new Vector2(26f, -30f), stackBottom);
        }

        /// <summary>Lowest edge (root space) of anything showing in the top-centre stack, -1 if it's empty.
        /// A callout born this frame has no layout yet, so it reserves its line in advance.</summary>
        float StackBottom()
        {
            float bottom = -1f;
            var rp = root.worldBound;
            bool pending = false;
            for (int i = 0; i < _stack.childCount; i++)
            {
                var e = _stack[i];
                if (e.resolvedStyle.display == DisplayStyle.None) continue;
                if (e == _callouts)
                {
                    for (int k = 0; k < _callouts.childCount; k++)
                    {
                        var c = _callouts[k];
                        if (float.IsNaN(c.layout.height) || c.layout.height < 1f) pending = true;
                        else bottom = Mathf.Max(bottom, c.worldBound.yMax - rp.y);
                    }
                    continue;
                }
                var r = e.layout;
                if (float.IsNaN(r.height) || r.height < 1f) continue;
                bottom = Mathf.Max(bottom, e.worldBound.yMax - rp.y);
            }
            if (pending) bottom = Mathf.Max(bottom, _callouts.worldBound.yMin - rp.y) + 48f;
            return bottom;
        }

        /// <summary>Hides a reticle tag (positioned at the reticle, then shifted by a fraction of its own size and a
        /// pixel offset, as its USS translate does) while its box would cross into the stack.</summary>
        void HideIfUnder(Label l, Vector2 frac, Vector2 px, float stackBottom)
        {
            var sz = l.layout.size;
            bool clash = false;
            if (stackBottom > 0f && !float.IsNaN(sz.x) && l.text.Length > 0)
            {
                float top = _reticle.y + px.y + sz.y * frac.y;
                clash = top < stackBottom + 6f;
            }
            l.style.visibility = clash ? Visibility.Hidden : Visibility.Visible;
        }

        bool ToPanel(Vector3 world, out Vector2 panelPos, out bool behind)
        {
            var cam = game.Cam;
            var sp = cam.WorldToScreenPoint(world);
            behind = sp.z < 0;
            if (behind) { sp.x = Screen.width - sp.x; sp.y = Screen.height - sp.y; }
            panelPos = root.panel != null ? RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y)) : Vector2.zero;
            return root.panel != null;
        }

        void UpdateHomeMarker(ShiftController sc)
        {
            if (!sc.Pip || !ToPanel(sc.BoardPoint + sc.PadUp * 4.5f, out var p, out bool behind)) return;
            var size = root.layout.size;
            if (float.IsNaN(size.x) || size.x < 10) return;
            float dist = Vector3.Distance(sc.Pip.transform.position, sc.BoardPoint);
            bool near = dist < 6f;
            UIKit.Show(_homeMarker, !near);
            // keep clear of the odometer / request card up top and the air bars at the bottom
            const float mx = 40f, mt = 118f, mb = 140f;
            bool off = behind || p.x < mx || p.x > size.x - mx || p.y < mt || p.y > size.y - mb;
            if (off)
            {
                var c = size * 0.5f;
                var d = (p - c);
                if (behind) d = -d;
                if (d.sqrMagnitude < 1) d = Vector2.down;
                float kx = Mathf.Abs(d.x) < 0.01f ? float.MaxValue : (d.x > 0 ? size.x - mx - c.x : c.x - mx) / Mathf.Abs(d.x);
                float ky = Mathf.Abs(d.y) < 0.01f ? float.MaxValue : (d.y > 0 ? size.y - mb - c.y : c.y - mt) / Mathf.Abs(d.y);
                p = c + d * Mathf.Min(kx, ky);
            }
            var tl = Unblock(new Vector2(p.x - 50, p.y - 20), new Vector2(100, 50), size.x);
            if (!near) Place(ref tl, new Vector2(100, 50));   // keeps its spot even if crowded: home matters most
            _homeMarker.style.left = tl.x; _homeMarker.style.top = tl.y;
            _homeMarker.style.width = 100;
            var lbl = _homeDist;
            long khm = Mathf.RoundToInt(dist);
            if (lbl != null && khm != _kHomeMk) { _kHomeMk = khm; lbl.text = $"HOME {khm}m"; }
        }

        // ─────────── world labels stay off the HUD panels ───────────
        void CollectPanelRects()
        {
            _panelRects.Clear();
            AddRect(_requestCard); AddRect(_radarBox); AddRect(_cargoBox); AddRect(_pill);
            AddRect(_subtitle); AddRect(_prompt); AddRect(_haul);
            // full-width rows: use their (centred) children, not the whole strip
            for (int i = 0; i < _bottomCenter.childCount; i++) AddRect(_bottomCenter[i]);
            AddRect(_alert); AddRect(_eventBanner); AddRect(_eventRail); AddRect(_coach);
            for (int i = 0; i < _callouts.childCount; i++) AddRect(_callouts[i]);
            if (_hints.resolvedStyle.opacity > 0.05f) AddRect(_hints);
            AddRect(_target); AddRect(_crosshair);
        }

        void ClaimPlaced(VisualElement e)
        {
            if (e == null || e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden
                || e.resolvedStyle.opacity < 0.05f || e.panel == null) return;
            if (e is Label l && string.IsNullOrEmpty(l.text)) return;
            var r = e.layout;
            if (float.IsNaN(r.width) || r.width < 1 || r.height < 1) return;
            var wb = e.worldBound;
            var rp = root.worldBound;
            _placed.Add(new Rect(wb.x - rp.x - 4, wb.y - rp.y - 4, wb.width + 8, wb.height + 8));
        }

        void AddRect(VisualElement e)
        {
            if (e == null || e.resolvedStyle.display == DisplayStyle.None || e.panel == null) return;
            var r = e.layout;
            if (float.IsNaN(r.width) || r.width < 1 || r.height < 1) return;
            var wb = e.worldBound;
            var rp = root.worldBound;
            _panelRects.Add(new Rect(wb.x - rp.x - 6, wb.y - rp.y - 6, wb.width + 12, wb.height + 12));
        }

        bool OverPanel(Rect r)
        {
            foreach (var p in _panelRects) if (p.Overlaps(r)) return true;
            return false;
        }

        // world labels placed so far this frame (popups first, then HOME, events, curios, ore names)
        readonly List<Rect> _placed = new List<Rect>();
        bool Overlapping(Rect r)
        {
            foreach (var p in _placed) if (p.Overlaps(r)) return true;
            return false;
        }

        bool Blocked(Rect r)
        {
            if (OverPanel(r)) return true;
            foreach (var p in _placed) if (p.Overlaps(r)) return true;
            return false;
        }

        bool Place(ref Vector2 topLeft, Vector2 size, Vector2 centre)
        {
            topLeft = centre - new Vector2(size.x * 0.5f, size.y * 0.5f);
            return Place(ref topLeft, size);
        }

        /// <summary>Claim screen space for a world label: as is, or nudged up/down a few lines. False = hide it.</summary>
        bool Place(ref Vector2 topLeft, Vector2 size)
        {
            // whole on screen or not at all: labels used to hang half off the edge ("URIO 7m", "DE 4m down",
            // "ollite"). One whose anchor is off screen is left to the radar; one near the edge slides inside.
            var scr = root.layout.size;
            if (!float.IsNaN(scr.x) && scr.x > 10f)
            {
                const float m = 14f;
                var c = topLeft + size * 0.5f;
                if (c.x < 0f || c.x > scr.x || c.y < 0f || c.y > scr.y) return false;
                topLeft.x = Mathf.Clamp(topLeft.x, m, Mathf.Max(m, scr.x - m - size.x));
                topLeft.y = Mathf.Clamp(topLeft.y, m, Mathf.Max(m, scr.y - m - size.y));
            }
            var r = new Rect(topLeft, size);
            if (!Blocked(r)) { _placed.Add(r); return true; }
            for (int i = 1; i <= 4; i++)
            {
                var a = new Rect(topLeft + new Vector2(0, -size.y * i), size);
                if (!Blocked(a)) { _placed.Add(a); topLeft = a.position; return true; }
                var b = new Rect(topLeft + new Vector2(0, size.y * i), size);
                if (!Blocked(b)) { _placed.Add(b); topLeft = b.position; return true; }
            }
            return false;
        }

        /// <summary>Slide a marker rect sideways toward the screen centre until it clears the panels.</summary>
        Vector2 Unblock(Vector2 topLeft, Vector2 size, float screenW)
        {
            var r = new Rect(topLeft, size);
            if (!OverPanel(r)) return topLeft;
            float dir = topLeft.x + size.x * 0.5f < screenW * 0.5f ? 1f : -1f;
            for (int i = 1; i <= 12; i++)
            {
                // try sideways toward the middle, then straight down (under a top-centre card), then away
                var a = new Rect(topLeft + new Vector2(dir * 40f * i, 0), size);
                if (!OverPanel(a)) return a.position;
                var b = new Rect(topLeft + new Vector2(0, 24f * i), size);
                if (!OverPanel(b)) return b.position;
                var c = new Rect(topLeft + new Vector2(-dir * 40f * i, 0), size);
                if (!OverPanel(c) && c.xMin > 0 && c.xMax < screenW) return c.position;
            }
            return topLeft;
        }

        /// <summary>True when rock stands well in front of a buried vein (a hill between it and the lens): its
        /// name would hang in the sky over the ridge. Veins just under the surface in view still get one.</summary>
        bool HiddenByHill(Vector3 pos)
        {
            var cam = game.Cam;
            if (!cam) return false;
            var from = cam.transform.position;
            var d = pos - from;
            float dist = d.magnitude;
            if (dist < 4f) return false;
            if (!Physics.Raycast(from, d / dist, out var hit, dist, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (hit.collider.GetComponentInParent<Shatterday.Voxel.VoxelWorld>() == null) return false;
            return dist - hit.distance > 4f;
        }

        void UpdateBlips(ShiftController sc)
        {
            int n = 0;
            if (sc.BlipAge < 8f && S.ScannerLabels)
            {
                // names, not a cloud of text: the nearest vein of each ore, three at most (blips come sorted
                // near → far), each pinned to its vein by a dot and a stem so it never floats loose
                _labelled.Clear();
                foreach (var b in sc.Blips)
                {
                    if (n >= 2) break;
                    if (_labelled.Contains(b.material)) continue;
                    float bd = sc.Pip ? Vector3.Distance(sc.Pip.transform.position, b.pos) : 0f;
                    if (bd > 32f) continue;   // far veins keep their radar dot; a name over the horizon points at nothing
                    if (!ToPanel(b.pos, out var p, out bool behind) || behind) continue;
                    if (HiddenByHill(b.pos)) continue;
                    _labelled.Add(b.material);
                    var l = n < _blipLabels.Count ? _blipLabels[n] : NewBlipLabel();
                    var info = VoxelMaterials.Get(b.material);
                    SetText(l, info.displayName);
                    var want = new Vector2(p.x - 60, p.y - 40);
                    var btl = want;
                    if (!Place(ref btl, new Vector2(120, 24))) continue;
                    if (Mathf.Abs(btl.y - want.y) > 26f) { _placed.RemoveAt(_placed.Count - 1); continue; }   // pushed off its vein: skip it
                    l.style.left = btl.x; l.style.top = btl.y;
                    var col = (Color)VoxelMaterials.DisplayColor(b.material);
                    l.style.color = col;
                    float fade = Mathf.Clamp01((8f - sc.BlipAge) / 1.5f) * Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(12f, 32f, bd));
                    l.style.opacity = fade;
                    UIKit.Show(l, true);
                    var pin = Pin(n);
                    pin.style.left = p.x - 1; pin.style.top = btl.y + 24;
                    pin.style.height = Mathf.Max(2f, p.y - (btl.y + 24));
                    pin.style.backgroundColor = new Color(col.r, col.g, col.b, 0.85f);
                    pin[0].style.backgroundColor = col;
                    pin.style.opacity = fade;
                    UIKit.Show(pin, true);
                    n++;
                }
            }
            for (int i = n; i < _blipLabels.Count; i++) UIKit.Show(_blipLabels[i], false);
            for (int i = n; i < _blipPins.Count; i++) UIKit.Show(_blipPins[i], false);
        }

        readonly List<VisualElement> _blipPins = new List<VisualElement>();
        /// <summary>A thin stem from a scan label down to a dot on its vein.</summary>
        VisualElement Pin(int i)
        {
            while (_blipPins.Count <= i)
            {
                var e = new VisualElement { pickingMode = PickingMode.Ignore };
                e.AddToClassList("blip-pin");
                e.style.position = Position.Absolute;
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("blip-dot");
                e.Add(dot);
                root.Add(e);
                _blipPins.Add(e);
            }
            return _blipPins[i];
        }

        void UpdateEvents(ShiftController sc)
        {
            var ev = sc.Events;
            bool show = ev != null && !string.IsNullOrEmpty(ev.Title) && (ev.Phase == ShiftEvents.Stage.Warning || ev.Phase == ShiftEvents.Stage.Active);
            if (!show) _lastEvTitle = null;
            else if (!string.Equals(ev.Title, _lastEvTitle)) { _lastEvTitle = ev.Title; _evTitleAt = Time.time; _evTitleBeat = false; }
            // a new headline gets the centre for 3 s, then it moves to the side rail. While the camera swings up to
            // the sky for it, the headline goes straight to the rail (lit up): the centre banner sat on the very sky
            // it told you to watch (eval14 d3_s043)
            if (show && sc.CamRig && sc.CamRig.InBeat) _evTitleBeat = true;
            bool fresh = show && Time.time - _evTitleAt < 3.2f;
            bool big = fresh && !_evTitleBeat;
            UIKit.Show(_eventBanner, big);
            UIKit.Show(_eventRail, show && !big);
            _eventRail.EnableInClassList("fresh", show && !big && fresh);
            if (show)
            {
                var title = big ? _eventTitle : _railTitle;
                var sub = big ? _eventSub : _railSub;
                var chip = big ? _shelterChip : _railChip;
                SetText(title, ev.Title);
                SetText(sub, ev.Sub);
                UIKit.Show(chip, ev.ShowShelter);
                if (ev.ShowShelter)
                {
                    SetText(chip, ev.Sheltered ? "SHELTERED" : "EXPOSED");
                    chip.EnableInClassList("safe", ev.Sheltered);
                    chip.EnableInClassList("exposed", !ev.Sheltered);
                }
                (big ? _eventBanner : _eventRail).EnableInClassList("hot", ev.Phase == ShiftEvents.Stage.Active);
            }
            float flare = ev != null ? ev.Flare : 0f;
            if (Settings.Current.reduceFlashing) flare *= 0.4f;
            _flare.style.opacity = Mathf.Clamp01(flare * 4.5f);
            if (flare > 0.001f)
            {
                var size = root.layout.size;
                if (!float.IsNaN(size.x) && size.x > 10 && ToPanel(game.Cam.transform.position - Shatterday.Visual.SceneDressing.SunDir * 1000f, out var sp, out bool sb))
                {
                    if (sb) sp = new Vector2(size.x * 0.5f, -size.y * 0.3f);   // behind you: glare spills down from above
                    sp.x = Mathf.Clamp(sp.x, -size.x * 0.25f, size.x * 1.25f);
                    sp.y = Mathf.Clamp(sp.y, -size.y * 0.35f, size.y * 1.1f);
                    float g = size.y * 2.1f;
                    _flare.style.width = g; _flare.style.height = g;
                    _flare.style.left = sp.x - g * 0.5f; _flare.style.top = sp.y - g * 0.5f;
                }
            }

            // marker for an event find (fallen satellite)
            Vector2 p = default; bool behind = true;
            var etl = Vector2.zero;
            bool mark = ev != null && ev.Marker.HasValue && sc.Pip && ToPanel(ev.Marker.Value + sc.Pip.Up * 1.6f, out p, out behind) && !behind
                        && Place(ref etl, new Vector2(140, 62), p + new Vector2(0, -1));   // the arrow and the label stand ~60 px tall: 46 let it hang off the bottom edge (eval13)
            UIKit.Show(_eventMarker, mark);
            if (mark)
            {
                _eventMarker.style.left = etl.x; _eventMarker.style.top = etl.y; _eventMarker.style.width = 140;
                long ke = Mathf.RoundToInt(Vector3.Distance(sc.Pip.transform.position, ev.Marker.Value));
                if (ke != _kEventMk) { _kEventMk = ke; _eventMarkerText.text = $"SPROUT-1 {ke}m"; }
            }
        }

        void UpdateCurioPings(ShiftController sc)
        {
            var f = sc.Finds;
            int n = 0, m = 0;
            if (sc.Pip)
            {
                _pingTmp.Clear();
                var pp = sc.Pip.transform.position;
                if (f != null && f.PingAge < 12f)
                    foreach (var w in f.Pings) _pingTmp.Add((w, Mathf.Clamp01((12f - f.PingAge) / 2f), false, (w - pp).sqrMagnitude));
                if (sc.BlipAge < 12f)
                    foreach (var w in sc.GeodePings) _pingTmp.Add((w, Mathf.Clamp01((12f - sc.BlipAge) / 2f), true, (w - pp).sqrMagnitude));
                // every find gets a radar dot, but only the nearest one (within 45 m) gets a label in the world, and
                // none on top of an event find's own marker (SPROUT-1 and CURIO overlapped in eval10)
                if (_pingTmp.Count > 1) _pingTmp.Sort((a, b) => a.d.CompareTo(b.d));
                var evm = sc.Events != null ? sc.Events.Marker : null;
                int labelled = 0;
                for (int i = 0; i < _pingTmp.Count; i++)
                {
                    var w = _pingTmp[i].w;
                    bool nearEvent = evm.HasValue && (evm.Value - w).sqrMagnitude < 36f;
                    bool label = labelled < 1 && _pingTmp[i].d < 45f * 45f && !nearEvent;
                    int before = m;
                    PingMarker(sc, w, _pingTmp[i].alpha, _pingTmp[i].geode, ref n, ref m, label);
                    if (m > before) labelled++;
                }
            }
            for (int i = n; i < _curioDots.Count; i++) UIKit.Show(_curioDots[i], false);
            for (int i = m; i < _curioLabels.Count; i++) UIKit.Show(_curioLabels[i], false);
        }

        static readonly Color GeodeInk = new Color(1f, 0.62f, 0.86f), CurioInk = new Color(1f, 0.85f, 0.4f);

        /// <summary>A scanner ping: a dot on the radar plus a "CURIO 12m" / "GEODE 4m down" label in the world.</summary>
        void PingMarker(ShiftController sc, Vector3 w, float alpha, bool geode, ref int n, ref int m, bool label = true)
        {
            var pip = sc.Pip; var cam = game.Cam;
            var up = pip.Up;
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, up).normalized;
            var right = Vector3.Cross(up, fwd);
            float range = Mathf.Max(20f, S.ScannerRange);
            var d = w - pip.transform.position;
            var v = new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd)) / range * 99f;
            if (v.magnitude > 93f) v = v.normalized * 93f;
            var dot = n < _curioDots.Count ? _curioDots[n] : AddCurioDot();
            dot.style.left = 105 + v.x - 7; dot.style.top = 105 - v.y - 7;
            dot.style.opacity = alpha;
            dot.style.backgroundColor = geode ? GeodeInk : CurioInk;
            UIKit.Show(dot, true);
            n++;
            // buried ones say how deep to dig
            var ctl = Vector2.zero;
            if (label && ToPanel(w, out var p, out bool behind) && !behind && Place(ref ctl, new Vector2(140, 26), p))
            {
                var l = m < _curioLabels.Count ? _curioLabels[m] : NewCurioLabel();
                float depth = Vector3.Dot(pip.transform.position - w, up);
                while (_curioKeys.Count <= m) _curioKeys.Add(long.MinValue);
                long kcu = (depth > 1.5f ? -1 - Mathf.RoundToInt(depth) : Mathf.RoundToInt(d.magnitude)) * 2 + (geode ? 1 : 0);
                string what = geode ? "GEODE" : "CURIO";
                if (kcu != _curioKeys[m]) { _curioKeys[m] = kcu; l.text = depth > 1.5f ? $"{what}  {depth:0}m down" : $"{what}  {d.magnitude:0}m"; }
                l.style.color = geode ? GeodeInk : CurioInk;
                l.style.left = ctl.x; l.style.top = ctl.y;
                l.style.opacity = alpha;
                UIKit.Show(l, true);
                m++;
            }
        }

        VisualElement AddCurioDot()
        {
            var d = RadarDot(new Color(1f, 0.85f, 0.4f), 14);
            d.style.borderTopWidth = d.style.borderBottomWidth = d.style.borderLeftWidth = d.style.borderRightWidth = 2;
            d.style.borderTopColor = d.style.borderBottomColor = d.style.borderLeftColor = d.style.borderRightColor = new Color(1f, 1f, 1f, 0.9f);
            _curioDots.Add(d);
            return d;
        }

        Label NewCurioLabel()
        {
            var l = Text("", "curio-label", root, true);
            l.pickingMode = PickingMode.Ignore;
            _curioLabels.Add(l);
            return l;
        }

        Label NewBlipLabel()
        {
            // a chip, not bare text: over a hill bare names read as words floating in the sky
            var l = Text("", "blip-label", root, true);
            l.style.position = Position.Absolute; l.style.width = 120; l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.pickingMode = PickingMode.Ignore;
            _blipLabels.Add(l);
            return l;
        }

        void OnPopup(Vector3 world, string text, Color c)
        {
            var l = Text(text, "h3 popup", root, true);
            // wide enough for a long curio name ("Sprout-1 Satellite!  +$250" ran past a fixed 280 px box)
            l.style.position = Position.Absolute; l.style.width = Mathf.Max(280f, text.Length * 15f + 24f); l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.color = c;
            l.pickingMode = PickingMode.Ignore;
            _livePopups.Add((l, world, Time.time));
            if (_livePopups.Count > 6) { _livePopups[0].el.RemoveFromHierarchy(); _livePopups.RemoveAt(0); }
        }

        // ─────────── the haul counter ───────────
        Label _haul;
        float _haulUnits, _haulValue, _haulLast = -10f, _haulPulse;
        int _haulOre = -1; bool _haulMixed;

        void OnHaul(int ore, float units)
        {
            if (!Visible || ore < 0 || units <= 0f) return;
            if (Time.time - _haulLast > 2.5f) { _haulUnits = 0f; _haulValue = 0f; _haulOre = ore; _haulMixed = false; }
            if (ore != _haulOre) _haulMixed = true;
            _haulUnits += units;
            _haulValue += S.MarginalValue(ore, units);
            _haulLast = Time.time;
            _haulPulse = 1f;
            int n = Mathf.Max(1, Mathf.RoundToInt(_haulUnits));
            _haul.text = _haulMixed ? $"+{n} ore  ·  ${_haulValue:N0}" : $"+{n} {S.Data.ores[ore].name}  ·  ${_haulValue:N0}";
            _haul.style.color = _haulMixed ? new Color(1f, 0.84f, 0.36f) : (Color)VoxelMaterials.DisplayColor((byte)(VoxelMaterials.FirstOre + ore));
            UIKit.Show(_haul, true);
        }

        void UpdateHaul()
        {
            if (_haul == null || _haul.resolvedStyle.display == DisplayStyle.None) return;
            float idle = Time.time - _haulLast;
            if (idle > 2.9f) { UIKit.Show(_haul, false); return; }
            _haul.style.opacity = Mathf.Clamp01((2.9f - idle) / 0.4f);
            float ph = _cargoBox.layout.height;
            if (!float.IsNaN(ph)) _haul.style.bottom = 14f + ph + 6f;
            _haulPulse = Mathf.MoveTowards(_haulPulse, 0f, Time.deltaTime * 6f);
            _haul.style.scale = new Scale(Vector3.one * (1f + 0.16f * _haulPulse));
        }

        void UpdatePopups()
        {
            // newest at the anchor, older ones pushed up a line each, so a burst reads as a stack, never a pile
            int slot = 0;
            for (int i = _livePopups.Count - 1; i >= 0; i--)
            {
                var (el, w, born) = _livePopups[i];
                float age = Time.time - born;
                if (age > 1.3f) { el.RemoveFromHierarchy(); _livePopups.RemoveAt(i); continue; }
                if (!ToPanel(w, out var p, out bool behind) || behind) { UIKit.Show(el, false); continue; }
                UIKit.Show(el, true);
                var size = root.layout.size;
                float half = el.style.width.value.value * 0.5f;
                if (!float.IsNaN(size.x) && size.x > 400)
                {
                    // stay right where the rock broke; only keep clear of the screen edges and the HUD panels
                    float mx = Mathf.Max(Mathf.Clamp(size.x * 0.1f, 140f, 220f), half + 8f);
                    p.x = Mathf.Clamp(p.x, mx, size.x - mx);
                    p.y = Mathf.Clamp(p.y, 120f, size.y - 160f);
                }
                float tw = Mathf.Min(half * 2f, el.text.Length * 13f + 16f);
                var rr = new Rect(p.x - tw * 0.5f, p.y - 30 - age * 36f - slot * 34f, tw, 34f);
                for (int k = 0; k < 10 && (OverPanel(rr) || Overlapping(rr)); k++) rr.y += 36f;
                el.style.left = p.x - half; el.style.top = rr.y;
                slot++;
                _placed.Add(rr);
                el.style.opacity = Mathf.Clamp01((1.3f - age) / 0.4f);
                el.style.scale = new Scale(Vector3.one * (age < 0.12f ? Mathf.Lerp(0.6f, 1.15f, age / 0.12f) : 1f));
            }
        }

        void OnMilestone(int index)
        {
            if (!Visible) return;
            var m = GameSession.Milestones[index];
            OnCallout($"★ {m.name.ToUpperInvariant()} ★", new Color(1f, 0.83f, 0.3f));
            Sfx.Play("achievement_fanfare", 0.7f);
            game.Shift.CamRig?.Shake(0.15f);
        }

        // ─────────── centre messages: one at a time, queued behind an event headline ───────────
        float _grooveAt = -10f;
        readonly List<(string text, Color c, float at)> _pendingCallouts = new List<(string, Color, float)>();

        void OnCallout(string text, Color c)
        {
            for (int i = 0; i < _liveCallouts.Count; i++)
                if (_liveCallouts[i].el.text == text) { _liveCallouts[i] = (_liveCallouts[i].el, Time.time); return; }
            // an event headline has the centre, or a fresh line is still being read: wait your turn (eval10 had
            // chatter, an event card, a banner and three tags up at once)
            bool busy = _eventBanner.resolvedStyle.display == DisplayStyle.Flex
                        || (_liveCallouts.Count > 0 && Time.time - _liveCallouts[_liveCallouts.Count - 1].born < 1.4f);
            if (busy)
            {
                for (int i = 0; i < _pendingCallouts.Count; i++) if (_pendingCallouts[i].text == text) return;
                _pendingCallouts.Add((text, c, Time.time));
                if (_pendingCallouts.Count > 3) _pendingCallouts.RemoveAt(0);
                return;
            }
            ShowCallout(text, c);
        }

        void ShowCallout(string text, Color c)
        {
            var l = Text(text, "callout", _callouts, true);
            l.style.color = c;
            l.pickingMode = PickingMode.Ignore;
            _liveCallouts.Add((l, Time.time));
            // one line at a time, newest wins: the centre of the screen never becomes a wall
            while (_liveCallouts.Count > 1) { _liveCallouts[0].el.RemoveFromHierarchy(); _liveCallouts.RemoveAt(0); }
        }

        void UpdateCallouts()
        {
            // the next queued line takes the floor once the headline has moved to the rail and the last line has
            // been up long enough to read (stale ones are dropped: "POUCH FULL!" 8 s late is noise)
            for (int i = _pendingCallouts.Count - 1; i >= 0; i--) if (Time.time - _pendingCallouts[i].at > 8f) _pendingCallouts.RemoveAt(i);
            // a pouch-full line is only true while the pouch is full: banking empties it, and "POUCH FULL!" beside a
            // 0/40 pouch read as the HUD contradicting itself (eval16 d1_s020, d2_s030)
            if (S.Shift != null && S.CargoUsed() < S.CargoCapacity * 0.9f)
            {
                for (int i = _pendingCallouts.Count - 1; i >= 0; i--)
                    if (_pendingCallouts[i].text.StartsWith("POUCH FULL")) _pendingCallouts.RemoveAt(i);
                for (int i = _liveCallouts.Count - 1; i >= 0; i--)
                    if (_liveCallouts[i].el.text.StartsWith("POUCH FULL")) { _liveCallouts[i].el.RemoveFromHierarchy(); _liveCallouts.RemoveAt(i); }
            }
            if (_pendingCallouts.Count > 0 && _eventBanner.resolvedStyle.display != DisplayStyle.Flex
                && (_liveCallouts.Count == 0 || Time.time - _liveCallouts[_liveCallouts.Count - 1].born > 1.4f))
            {
                var (t, c, _) = _pendingCallouts[0];
                _pendingCallouts.RemoveAt(0);
                ShowCallout(t, c);
            }
            for (int i = _liveCallouts.Count - 1; i >= 0; i--)
            {
                var (el, born) = _liveCallouts[i];
                float age = Time.time - born;
                if (age > 3f) { el.RemoveFromHierarchy(); _liveCallouts.RemoveAt(i); continue; }
                el.style.opacity = Mathf.Clamp01((3f - age) / 0.5f);
                el.style.scale = new Scale(Vector3.one * (age < 0.12f ? Mathf.Lerp(0.7f, 1.08f, age / 0.12f) : Mathf.Lerp(1.08f, 1f, Mathf.Clamp01((age - 0.12f) / 0.15f))));
            }
        }

        void OnSubtitle(string speaker, string text)
        {
            if (!Visible && game.Current != GameRoot.Mode.Hub) return;
            if (!Visible) return; // the hub shows its own speech bubble
            _subtitlePortrait.image = Resources.Load<Texture2D>("UI/portrait_" + speaker);
            _subtitleText.text = text;
            UIKit.Show(_subtitle, true);
            _subtitleUntil = Time.unscaledTime + Mathf.Clamp(text.Length * 0.065f, 2.5f, 9f);
        }
    }
}
