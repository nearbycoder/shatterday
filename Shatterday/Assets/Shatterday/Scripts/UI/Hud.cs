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
        Label _homeDist, _msName, _gone;
        long _kGone = long.MinValue;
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
            // a found curio ends every "a curio is nearby" line still up or queued (eval16: the banner lingered after pickup)
            Shatterday.Gameplay.CurioDrops.Collected += (c, set) => { DropCallouts("A curio is nearby"); DropCallouts("buried here"); };
            // one message, one place: in a shift the centre callout already announces a milestone (with its bonus)
            // and a geode jackpot, so the same news doesn't also arrive as a corner toast (eval16: "route all
            // messages through one queue"; 07_popper showed "★ FIRST DENT ★" and "MILESTONE! First Dent" at once)
            Toasts.Swallow = (title, body) => Visible && (title == "MILESTONE!" || title == "JACKPOT!");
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

            // top centre: the goal strip. One plate holds the whole goal: the Grumble's cracks with how much of it
            // is gone, the next crack, the day, and Clover's request under them. The request card (top left) and the
            // crack pill (top centre) used to be two big panels saying two halves of one thing (eval19: "merge the
            // request and crack progress into one compact strip")
            var top = El("hud-top-center col", root);
            var pill = _pill = El("hud-pill hud-strip col", top);
            pill.pickingMode = PickingMode.Ignore;
            var r1 = El("row strip-row", pill);
            // the goal: the Grumble's cracks, the next one filling as you dig (same meter as the hub)
            _odometer = Text("", "strip-cracks", r1, true);
            var pips = El("crack-pips hud-pips", r1);
            _crackPips = new VisualElement[Shatterday.Visual.GrumbleCracks.Thresholds.Length];
            _crackFill = new VisualElement[_crackPips.Length];
            for (int i = 0; i < _crackPips.Length; i++)
            {
                _crackPips[i] = El("crack-pip", pips);
                _crackFill[i] = El("crack-pip-fill", _crackPips[i]);
            }
            // how much of the whole Grumble is gone (eval19 fun critic: "a destroyed-% bar beside the cracks")
            _gone = Text("", "strip-gone", r1, true);
            // the next crack, counted down in m³ (the hub uses the same number), and the day
            var ms = El("row strip-row strip-sub", pill);
            _msName = Text("", "milestone-name", ms, true);
            var (msb, msf) = Bar("milestone-bar grow", "gold", ms);
            _msFill = msf;
            _day = Text("", "hud-day", ms, true);
            // Clover's request, the strip's last line (on day 1 it arrives with Clover's hello)
            _requestCard = El("strip-request col", pill);
            var rr = El("row strip-req-row", _requestCard);
            Text("CLOVER", "strip-tag", rr, true);
            _requestText = Text("", "strip-req-text", rr);
            // what's left, in the request's own unit ("6 m to go"): a bare bar said nothing (eval18 fun critic)
            _reqProgress = Text("", "req-progress", rr, true);
            UIKit.Show(_reqProgress, false);
            var (rb, rf) = Bar("strip-req-bar", "green", _requestCard);
            _requestFill = rf;
            UIKit.Show(_requestCard, false);

            // top-left zone: Clover's lines (only while she talks)
            var tl = El("hud-tl col", root);
            tl.pickingMode = PickingMode.Ignore;

            // aim
            _crosshair = El("crosshair", root);
            _crosshair.style.borderLeftWidth = _crosshair.style.borderRightWidth = _crosshair.style.borderTopWidth = _crosshair.style.borderBottomWidth = 2;
            _crosshair.style.borderLeftColor = _crosshair.style.borderRightColor = _crosshair.style.borderTopColor = _crosshair.style.borderBottomColor = new Color(1, 1, 1, 0.85f);
            _crosshair.style.borderTopLeftRadius = _crosshair.style.borderTopRightRadius = _crosshair.style.borderBottomLeftRadius = _crosshair.style.borderBottomRightRadius = 11;
            var dot = El(null, _crosshair);
            dot.style.position = Position.Absolute; dot.style.left = 8; dot.style.top = 8; dot.style.width = 2; dot.style.height = 2; dot.style.backgroundColor = Color.white;
            _target = Text("", "target-label", root, true);

            // bottom centre: air + jetpack + bungee
            var bc = El("hud-bottom-center col", root);
            _bottomCenter = bc;
            // the AIR number sits on its own plate: bare white text vanished over bright ground (eval16 d1_s019 "AIR 54")
            _airText = Text("60", "air-text", bc, true);
            var (ab, af) = Bar("air-bar", null, bc); _airFill = af;
            // the thinner bar under it is the jetpack: say so (eval17: "two unlabeled stacked air bars")
            var jrow = El("row jet-row", bc);
            Text("JET", "jet-tag", jrow, true);
            var (jb, jf) = Bar("jet-bar", "orange", jrow); _jetFill = jf;
            var (bb, bf) = Bar("jet-bar", "green", bc); _bungeeBar = bb; _bungeeFill = bf;
            UIKit.Show(_bungeeBar, false);

            // bottom-right zone: the pouch. What a dig adds pulses here (the bar's new stretch lights up and the header
            // says "+7 · $20") instead of a plate floating over the ground after every chunk (eval18: rewardGapMedian
            // 0.8 s of "haul" popups drowned the real highlights)
            var cargo = El("hud-cargo panel col", root);
            _cargoBox = cargo;
            cargo.style.paddingTop = 10; cargo.style.paddingBottom = 10;
            var crow = El("row", cargo);
            Text("POUCH", "small grow", crow, true);
            _pouchGain = Text("", "pouch-gain", crow, true);
            _pouchGain.style.opacity = 0;
            _cargoText = Text("0 / 40", "small", crow, true);
            var (cb, cf) = Bar("pouch-bar", null, cargo); _cargoFill = cf;
            _barGain = El("bar-gain", cb);
            _barGain.pickingMode = PickingMode.Ignore;
            _barGain.style.opacity = 0;
            _cargoList = El("col", cargo);
            // depth from the pad (what the deep veins and the depth request count), with the Groove and deep-vein
            // multipliers as chips: they multiply the ore, so they live with the ore (Groove sat by the crosshair)
            var foot = El("row pouch-foot", cargo);
            _depth = Text("", "tiny grow", foot);
            _deepChip = Text("", "pouch-chip deep", foot, true);
            _groove = Text("", "pouch-chip groove", foot, true);
            UIKit.Show(_deepChip, false); UIKit.Show(_groove, false);

            // bottom-left zone: the controls card (day 1), scanner news, then the minimap with its legend
            var bl = El("hud-bl col", root);
            bl.pickingMode = PickingMode.Ignore;
            _hints = Text("", "hud-hints small", bl);
            _radarNews = Text("", "radar-news", bl, true);
            _radarNews.pickingMode = PickingMode.Ignore;
            UIKit.Show(_radarNews, false);
            var rc = El("hud-radar col", bl);
            _radarBox = rc;
            _radar = El("radar", rc);
            var me = El(null, _radar);
            me.style.position = Position.Absolute; me.style.width = 12; me.style.height = 12; me.style.left = 99; me.style.top = 99;
            me.style.backgroundColor = new Color(0.96f, 0.94f, 0.89f);
            me.style.borderTopLeftRadius = me.style.borderTopRightRadius = me.style.borderBottomLeftRadius = me.style.borderBottomRightRadius = 3;
            _radarHome = RadarDot(HomeInk, 16);
            // the legend: what the dots on the minimap are right now (eval18: "an unlabeled cloud of coloured dots")
            _legend = El("radar-legend", rc);
            for (int i = 0; i < _legendDots.Length; i++)
            {
                var it = El("legend-item", _legend);
                _legendItems[i] = it;
                _legendDots[i] = El("legend-dot", it);
                _legendText[i] = Text("", "legend-text", it);
            }
            UIKit.Show(_legend, false);
            // HOME is the orange dot: say so beside the distance
            var homeRow = El("home-row", rc);
            var hd = El("legend-dot", homeRow);
            hd.style.backgroundColor = HomeInk;
            _homeLabel = Text("", "hud-label", homeRow);
            _gadget = Text("", "hud-label", rc);
            _gadget.style.alignSelf = Align.Stretch;   // fixed width: no reflow as numbers tick

            // home marker in the world
            _homeMarker = El("col", root);
            _homeMarker.style.position = Position.Absolute;
            _homeMarker.style.alignItems = Align.Center;
            var homeIcon = Text("▼", "h3 orange marker-arrow", _homeMarker, true);
            homeIcon.style.fontSize = 22;
            // on a dark chip: bare 13 px text was lost on bright ground (eval17 15_curio_surface "HOME 21m")
            var hl = Text("HOME", "marker-chip", _homeMarker, true);
            hl.name = "home-dist";
            _homeDist = hl;

            _prompt = Text("", "prompt", root, true);
            UIKit.Show(_prompt, false);

            _subtitle = El("subtitle row", tl);
            _subtitlePortrait = new Image { scaleMode = ScaleMode.ScaleToFit };
            _subtitlePortrait.style.width = 56; _subtitlePortrait.style.height = 56; _subtitlePortrait.style.marginRight = 10;
            _subtitlePortrait.style.flexShrink = 0;   // a long line squeezed Clover's face down to a dot
            _subtitle.Add(_subtitlePortrait);
            // (19 px, not the 24 px heading size: Clover's four-line hello was the biggest plate on screen)
            _subtitleText = Text("", "subtitle-text grow", _subtitle);
            _subtitleText.style.whiteSpace = WhiteSpace.Normal;
            // wrapping is measured at the 1600x900 reference size, but at 1920x1080 the scaled glyphs come out a
            // few percent wider, so the longest line ran ~30 px past the box: leave that much slack on the right
            _subtitleText.style.marginRight = 28;
            _subtitleText.style.flexShrink = 1;
            _subtitleText.style.minWidth = 0;
            _subtitleText.style.unityTextAlign = TextAnchor.MiddleLeft;
            UIKit.Show(_subtitle, false);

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
            _coachChip = Text("TIP", "coach-chip", _coach, true);
            _coachText = Text("", "coach-text", _coach);
            _coachText.enableRichText = true;
            UIKit.Show(_coach, false);

            // world marker for event finds (the fallen satellite)
            _eventMarker = El("col", root);
            _eventMarker.style.position = Position.Absolute;
            _eventMarker.style.alignItems = Align.Center;
            _eventMarker.pickingMode = PickingMode.Ignore;
            var em = Text("▼", "h3 marker-arrow", _eventMarker, true);
            em.style.fontSize = 22; em.style.color = new Color(1f, 0.85f, 0.4f);
            // (yellow on the satellite's yellow glow read as nothing, eval17 16_satellite_landed: dark chip)
            _eventMarkerText = Text("", "marker-chip", _eventMarker, true);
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
            _gainLastUse = -10f; _gainTextAt = -10f; _gainUnits = 0f; _gainValue = 0f; _gainOre = -1; _gainFrom = 0f;
            _pouchGain.style.opacity = 0f; _barGain.style.opacity = 0f; _kGain = long.MinValue;
            _kReqProg = long.MinValue; _kDeep = long.MinValue; _targetAt = -10f;
            _newsUntil = -1f; UIKit.Show(_radarNews, false);
            _railTop = 14f;
            // day 1 brings things in one at a time: the controls card, then the minimap, then Clover and the request
            // once the first ore is in the pouch (eval18 d1_s011 had fourteen things up in the first dig frame)
            _d1 = S.S.day <= 1; _d1Open = !_d1; _introSaid = !_d1; _learnedAt = -1f; _firstOreAt = -1f;
            foreach (var c in _liveCallouts) c.el.RemoveFromHierarchy();
            _liveCallouts.Clear();
            _pendingCallouts.Clear();
            _grooveAt = -10f;
            _intros.Clear(); _introOn = -1; _introGrooveText = null;
            _deepAt = _listAt = _legendAt = _gadgetAt = -10f; _radarShowA = 0f; _radarShown = false;
            _kCargoKinds = _kLegend = long.MinValue; _radarBlips = _radarPings = 0;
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

        /// <summary>The shift HUD's frame. In the bot it also adds up its own time (hudTickUs over hudTicks).</summary>
        public void Tick()
        {
            if (!Telemetry.On) { TickHud(); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            TickHud();
            Telemetry.Count("hudTickUs", (int)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000000L / System.Diagnostics.Stopwatch.Frequency));
            Telemetry.Count("hudTicks");
        }

        void TickHud()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Hud.Tick");
            var sc = game.Shift;
            if (sc.State == ShiftController.Phase.Idle || S.Shift == null) return;
            var sh = S.Shift;
            // the bot's self-check of last frame's labels, now that the layout has caught up with them (pass 93: run
            // right after placing, it read the labels' boxes from the frame before, against this frame's Pip)
            if (Telemetry.On && _auditFrame == Time.frameCount - 1) { CollectPanelRects(); AuditLabels(); }

            // odometer rolls smoothly
            _odoShown = Mathf.Lerp(_odoShown, S.Destroyed01, 1f - Mathf.Exp(-6f * Time.deltaTime));
            var th = Shatterday.Visual.GrumbleCracks.Thresholds;
            int stage = Shatterday.Visual.GrumbleCracks.StageFor(_odoShown);
            if (stage != _kStage)
            {
                _kStage = stage;
                _odometer.text = stage >= th.Length ? $"ALL {th.Length} CRACKS!" : $"{stage}/{th.Length} CRACKS";
                for (int i = 0; i < _crackPips.Length; i++) { _crackPips[i].EnableInClassList("on", i < stage); if (i != stage) SetFill(_crackFill[i], 0f); }
            }
            if (stage < th.Length)
            {
                float lo = stage == 0 ? 0f : th[stage - 1];
                SetFill(_crackFill[stage], (_odoShown - lo) / Mathf.Max(1e-7f, th[stage] - lo));
            }
            // the day, and how much of the whole Grumble is gone (the hub's top bar says the same)
            bool deadline = S.Diff.deadline;
            long kd = S.S.day * 100000L + Mathf.Max(0, S.DaysLeft) + (deadline ? 1L << 40 : 0);
            if (kd != _kDay)
            {
                _kDay = kd;
                _day.text = deadline ? $"DAY {S.S.day} · {Mathf.Max(0, S.DaysLeft)} LEFT" : $"DAY {S.S.day}";
            }
            float gonePct = Mathf.Clamp(S.Destroyed01 * 100f, 0f, 100f);
            long kgo = Mathf.RoundToInt(gonePct * 1000f);
            if (kgo != _kGone) { _kGone = kgo; _gone.text = GonePct(gonePct) + " GONE"; }

            // the next crack, counted down in the hub's own words ("next crack in 44 m³"); the old milestone
            // ladder here ("NEXT First Dent 60 m³") counted a different total, so the two screens disagreed.
            // Milestones still pay out with their toast; this bar only tracks the goal the pips show.
            int toGo = stage < th.Length ? Mathf.Max(1, Mathf.CeilToInt((float)((th[stage] - S.Destroyed01) * S.S.initialVolume))) : -1;
            if (toGo != _kMs)
            {
                _kMs = toGo;
                _msName.text = toGo < 0 ? "EVERY CRACK OPEN" : $"NEXT CRACK IN {toGo:N0} m³";
            }
            SetFill(_msFill, stage < th.Length ? (_odoShown - (stage == 0 ? 0f : th[stage - 1])) / Mathf.Max(1e-7f, th[stage] - (stage == 0 ? 0f : th[stage - 1])) : 1f);

            // day 1, one thing at a time
            float padDepth = PadDepth(sc);
            if (_d1) DayOneSteps(sc, sh);
            UIKit.Show(_radarBox, _d1Open);

            // request (on day 1 it arrives with Clover's hello)
            var rq = S.S.activeRequest;
            UIKit.Show(_requestCard, rq != null && _introSaid);
            if (rq != null && _introSaid)
            {
                if (!ReferenceEquals(rq, _kRequest) || rq.complete != _kRequestDone)
                {
                    _kRequest = rq; _kRequestDone = rq.complete; _kReqProg = long.MinValue;
                    _requestText.text = rq.complete ? "✔ " + rq.text + " — done!" : rq.text;
                }
                // a depth request's bar and "to go" follow where Pip is now, from the pad, as the check counts it
                bool deep = rq.kind == "depth" && !rq.complete;
                SetFill(_requestFill, rq.amount <= 0 ? 0 : deep ? Mathf.Max(0f, padDepth) / rq.amount : rq.progress / rq.amount);
                UpdateRequestProgress(rq, sh, padDepth);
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
            UpdatePouchPulse(used, cap);
            _lastUsed = used;
            if (_pulseAt > 0f && Time.time >= _pulseAt) { _pulseAt = -1f; _pouchPulse = 1f; }
            if (_pouchPulse > 0f)
            {
                _pouchPulse = Mathf.MoveTowards(_pouchPulse, 0f, Time.deltaTime * 5f);
                float k = 1f + 0.045f * Mathf.Sin(_pouchPulse * Mathf.PI);
                _cargoBox.style.scale = new Scale(new Vector3(k, k, 1f));
            }
            UpdateCargoList(sh);
            // the ore list shows when it changes (a new ore, a new leader) and when the pouch is nearly full, the
            // moment to decide what to bank; the rest of the time the pouch is its header and bar (eval19: "auto-hide
            // the pouch when nothing changes")
            UIKit.Show(_cargoList, _cargoList.childCount > 0 && (Time.time - _listAt < ListSeconds || used >= cap * 0.9f));
            // depth from the pad, signed: the deep veins and the depth request both count from the pad, so the HUD
            // does too, and says so. Clamped at 0 it read "Depth 0 m" with Pip down a tunnel in a hill above pad
            // level (eval18 d1_s016, d2_s035, d3_s045)
            int dr = ShownDepth(padDepth);
            float dm = S.DeepMul;
            long kdp = dr * 8L + (dm >= 1.5f ? 2 : dm > 1f ? 1 : 0);
            if (kdp != _kDepth)
            {
                _kDepth = kdp;
                string where = dr > 0 ? $"{dr} m below the pad" : dr < 0 ? $"{-dr} m above the pad" : "At pad level";
                // the next deep-vein tier, counted from the same pad, once it's within reach (two metres off)
                _depth.text = dm <= 1f && dr >= Mathf.RoundToInt(GameSession.DeepAt) - 2 ? $"{where} · ×{GameSession.DeepMulAt(GameSession.DeepAt):0.##} at {GameSession.DeepAt:0} m" : where;
            }
            // the multipliers show when they change, then step back: the ore they multiply still says it in the
            // pouch's "+7 · $20" (eval19: "reveal the legend and multipliers on change")
            long kdc = dm > 1f ? Mathf.RoundToInt(dm * 100f) : 0;
            if (kdc != _kDeep)
            {
                if (kdc > _kDeep && kdc > 0) _deepAt = Time.time;
                _kDeep = kdc;
                if (kdc > 0) _deepChip.text = $"DEEP ×{dm:0.##}";
            }
            UIKit.Show(_deepChip, kdc > 0 && Time.time - _deepAt < ChipSeconds);

            // aim
            // the crosshair names ore (and rock a request asks for, or rock too hard to cut) for a moment when the aim
            // lands on it, then the name fades and the centre goes quiet (eval18: "fade non-critical world labels")
            var tool = sc.Tool;
            if (tool && tool.HasTarget && tool.TargetMaterial != 0)
            {
                var info = VoxelMaterials.Get(tool.TargetMaterial);
                bool asked = rq != null && !rq.complete && rq.kind == "rock" && VoxelMaterials.FromKey(rq.target) == tool.TargetMaterial;
                bool named = info.isOre || tool.TargetTooHard || asked;
                int oreIx = info.isOre ? S.OreIndexOf(tool.TargetMaterial) : -1;
                float price = oreIx >= 0 ? S.NextUnitPrice(oreIx) : 0f;   // after what you hold, as it sells
                long kt = ((long)tool.TargetMaterial << 40) | (tool.TargetTooHard ? 1L << 39 : 0) | (named ? 1L << 38 : 0) | (uint)Mathf.RoundToInt(price * 10f);
                if (kt != _kTarget)
                {
                    // the price ticking down as you fill the pouch isn't a new target: the fade only restarts for new rock
                    if ((kt >> 38) != (_kTarget >> 38)) _targetAt = Time.time;
                    _kTarget = kt;
                    // the live price with today's arrow, as the NEW ORE! card and Mossby's board say it
                    _target.text = !named ? "" : tool.TargetTooHard ? MiningTool.TooHardTag(S, tool.TargetMaterial) : info.displayName + (oreIx >= 0 ? "  ·  " + S.PriceTag(oreIx) : "");
                    _target.style.color = tool.TargetTooHard ? new Color(1f, 0.42f, 0.48f) : (Color)VoxelMaterials.DisplayColor(tool.TargetMaterial);
                }
            }
            else if (_kTarget != long.MinValue) { _kTarget = long.MinValue; _target.text = ""; }
            // during a camera beat the view looks up at the sky while the aim stays on the ground: the crosshair
            // and its tag would float over empty sky naming rock nobody can see ("Fluffstone" over the sun, eval15)
            bool beat = sc.CamRig && sc.CamRig.InBeat;
            bool hard = tool && tool.HasTarget && tool.TargetTooHard;
            float tagA = hard ? 1f : Mathf.Clamp01((2.4f - (Time.time - _targetAt)) / 0.5f);
            _target.style.opacity = tagA;
            _crosshair.style.opacity = beat ? 0f : tool && tool.HasTarget ? 1f : 0.45f;
            // Pip's box first, this frame's: the tag was placed against the box measured a frame earlier
            MeasurePip(sc);
            PlaceReticle(sc);
            // shown only once this frame's spot is known: decided before PlaceReticle, the tag flashed on Pip for a
            // frame each time the target came back after a chunk broke (bot d2_s032)
            UIKit.Show(_target, _target.text.Length > 0 && !beat && tagA > 0.02f && !_tagOnPip);
            // Groove is a chip on the pouch now (it multiplies the ore), shown while it lasts
            long kg = sh.groove > 1.02f ? Mathf.RoundToInt(sh.groove * 10f) : 0;
            if (kg != _kGroove)
            {
                if (kg > _kGroove && kg > 0) _grooveAt = Time.time;
                _kGroove = kg;
                bool max = sh.groove >= S.GrooveMax - 0.01f;
                _groove.text = kg > 0 ? (max ? $"GROOVE ×{kg / 10f:0.0} MAX" : $"GROOVE ×{kg / 10f:0.0}") : "";
            }
            // (shown while it climbs and for a moment after, not all shift)
            UIKit.Show(_groove, kg > 0 && Time.time - _grooveAt < ChipSeconds);
            // a fresh step up pops the chip once
            float gp = Mathf.Clamp01(1f - (Time.time - _grooveAt) / 0.25f);
            _groove.style.scale = new Scale(Vector3.one * (1f + 0.2f * gp));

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
                {
                    // the counter beside it says 55 / 56: "full" only once it reads full (eval16 d4_s062-s065)
                    bool full = S.CargoUsed() >= S.CargoCapacity - 0.5f;
                    prompt = PouchPrompts[(sc.WorthBankTrip ? 0 : 4) + (InputReader.Instance.UsingGamepad ? 0 : 2) + (full ? 0 : 1)];
                }
            }
            UIKit.Show(_prompt, prompt != null);
            if (prompt != null) SetText(_prompt, prompt);

            CollectPanelRects();
            _placed.Clear();
            // the crosshair and its ore label are claimed first, so the HOME marker and world labels go round them
            ClaimPlaced(_crosshair); ClaimPlaced(_target);
            // and Pip: no world label or popup is drawn over the hero (eval16 07_popper: "GEODE 14m down" on Pip)
            if (_pipOn) _placed.Add(_pipRect);
            UpdatePopups();
            UpdateIdleFade(sc, sh, air, used, cap);
            UpdateRadar(sc);
            UpdateHomeMarker(sc, sh, air, used, cap);
            UpdateBlips(sc);
            UpdateEvents(sc);
            UpdateCurioPings(sc);
            UpdateRadarShow(sc, sh, air);
            UpdateLegend(sc);
            UpdateRadarNews();
            _auditFrame = Time.frameCount;
            // day 1 says one thing at a time: no tip beside the controls card (the first dig frame had the card, a Groove
            // tip, a toast and scanner news up together), and timed tips don't run down while they wait
            bool holdTips = _d1 && !_d1Open;
            var tip = Coach.ShiftTip(S, sc, holdTips ? 0f : Time.deltaTime);
            // one voice at a time: a tip waits while an event, an alert or a callout has the floor
            bool eventOn = sc.Events != null && (sc.Events.Phase == ShiftEvents.Stage.Warning || sc.Events.Phase == ShiftEvents.Stage.Active);
            // (and while someone is talking: day 1 opened with Clover's greeting, a tip, the controls card and a
            // toast all at once, eval13 d1_s010)
            bool floor = !eventOn && !holdTips && _alert.resolvedStyle.display == DisplayStyle.None && _liveCallouts.Count == 0;
            // a mechanic met for the first time explains itself once, before any other tip (eval19 fun critic:
            // "Groove, 'x1.25 at 6 m', 'Close call bonus' and 'Ore that didn't fit' are never introduced")
            CheckIntros(sc, sh);
            string intro = floor ? NextIntro() : null;
            bool showTip = intro == null && tip != null && floor
                           && _subtitle.resolvedStyle.display == DisplayStyle.None
                           // the controls card already says how to walk and dig: no tip repeating it beside the card
                           && !((tip.id == "move" || tip.id == "dig") && _hints.resolvedStyle.display == DisplayStyle.Flex && _hints.resolvedStyle.opacity > 0.3f);
            UIKit.Show(_coach, showTip || intro != null);
            _coach.EnableInClassList("intro", intro != null);
            if (intro != null) { SetText(_coachChip, "NEW"); SetText(_coachText, intro); }
            else if (showTip) { SetText(_coachChip, "TIP"); SetText(_coachText, tip.text); }
            UpdateCallouts();

            // gadget line
            var sel = sc.Gadgets ? sc.Gadgets.Selected : null;
            var pdef = sel != null ? S.Data.Popper(sel) : null;
            long kgd = pdef != null ? S.PopperCount(sel) : -1;
            if (kgd != _kGadget || !ReferenceEquals(sel, _kGadgetSel))
            {
                _kGadget = kgd; _kGadgetSel = sel;
                _gadget.text = pdef != null ? $"G: {pdef.name} ×{S.PopperCount(sel)}" : "";
                _gadgetAt = Time.time;
            }
            // (when it changes, and for a moment at the start of the shift)
            UIKit.Show(_gadget, _gadget.text.Length > 0 && Time.time - _gadgetAt < 5f);

            if (Time.unscaledTime > _subtitleUntil) UIKit.Show(_subtitle, false);
            // the controls card has done its job once you've walked and dug (or after 20 s): fade it so the view opens up
            if (_hints.resolvedStyle.display == DisplayStyle.Flex)
            {
                bool learned = S.Shift.distance >= 8f && S.Shift.dugByHand >= 2f && sc.PhaseTime > 6f;
                if (learned && _hintsGoneAt < 0f) _hintsGoneAt = sc.PhaseTime;
                float until = _hintsGoneAt >= 0f ? _hintsGoneAt : 20f;
                _hints.style.opacity = sc.Events != null && sc.Events.Phase != ShiftEvents.Stage.Idle && sc.Events.Phase != ShiftEvents.Stage.Done
                    ? 0f : Mathf.Clamp01(1f - (sc.PhaseTime - until) / 1.2f);
                // faded for good: out of the bottom-left column, so the minimap's news line sits right on the minimap
                if (sc.PhaseTime > until + 1.3f) UIKit.Show(_hints, false);
            }
            _blackout.style.opacity = sc.BlackoutFade;
        }

        // [time for a bank trip? 0 : 4] + [gamepad 0 : keyboard 2] + [full 0 : nearly 1]. With no air for another
        // load, don't send them on a walk that ends in an empty-pouch wander.
        static readonly string[] PouchPrompts =
        {
            "Pouch full! Walk back to the Teacup to bank it · hold LB to bungee home",
            "Pouch nearly full! Walk back to the Teacup to bank it · hold LB to bungee home",
            "Pouch full! Walk back to the Teacup to bank it · hold R to bungee home",
            "Pouch nearly full! Walk back to the Teacup to bank it · hold R to bungee home",
            "Pouch full! Hold LB to bungee home and sell it",
            "Pouch nearly full! Hold LB to bungee home and sell it",
            "Pouch full! Hold R to bungee home and sell it",
            "Pouch nearly full! Hold R to bungee home and sell it",
        };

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
            // which ores are in it, in order: a new one (or a new leader) opens the list for a few seconds
            long kinds = _cargoTmp.Count;
            for (int k = 0; k < Mathf.Min(4, _cargoTmp.Count); k++) kinds = kinds * 31L + _cargoTmp[k].ore + 1;
            if (kinds != _kCargoKinds) { if (_cargoTmp.Count > 0) _listAt = Time.time; _kCargoKinds = kinds; }
            long key = _cargoTmp.Count;
            for (int k = 0; k < Mathf.Min(4, _cargoTmp.Count); k++) key = key * 1000003L + _cargoTmp[k].ore * 7919L + Mathf.RoundToInt(_cargoTmp[k].units);
            if (key == _kCargoList) return;
            _kCargoList = key;
            _cargoList.Clear();
            _cargoRows.Clear();
            for (int k = 0; k < Mathf.Min(4, _cargoTmp.Count); k++)
            {
                var (ore, units) = _cargoTmp[k];
                var row = El("row pouch-row", _cargoList);
                _cargoRows.Add((ore, row));
                var sw = El(null, row);
                sw.style.width = 10; sw.style.height = 10; sw.style.marginRight = 6;
                sw.style.backgroundColor = VoxelMaterials.DisplayColor(S.MaterialOfOre(ore));
                sw.style.borderTopLeftRadius = sw.style.borderTopRightRadius = sw.style.borderBottomLeftRadius = sw.style.borderBottomRightRadius = 3;
                Text(S.Data.ores[ore].name, "tiny grow", row);
                Text($"{units:0}", "tiny", row);
            }
        }

        // ─────────── the corners step back when there's nothing new in them ───────────
        float _radarWoke = -99f, _pouchWoke = -99f, _radarA = 1f, _pouchA = 1f, _pouchSeen = -1f;
        const float IdleAlpha = 0.55f, IdleAfter = 5f;

        /// <summary>
        /// The minimap and the pouch dim to about half after a few quiet seconds and come straight back when they
        /// have news: a scan or ping, low air or the bungee for the radar; new ore or a nearly full pouch for the
        /// pouch (eval16: "fade the minimap and pouch when idle").
        /// </summary>
        void UpdateIdleFade(ShiftController sc, ShiftState sh, float air, float used, float cap)
        {
            float now = Time.time;
            bool radarNews = sc.BlipAge < 3f || (sc.Finds && sc.Finds.PingAge < 3f) || air < sh.airMax * 0.35f || sc.BungeeHold > 0.01f
                             || sc.State != ShiftController.Phase.Playing;
            if (radarNews) _radarWoke = now;
            if (Mathf.Abs(used - _pouchSeen) > 0.05f || used >= cap * 0.9f || sc.State != ShiftController.Phase.Playing) { _pouchSeen = used; _pouchWoke = now; }
            // wake at once, settle slowly
            float rT = now - _radarWoke > IdleAfter ? IdleAlpha : 1f, pT = now - _pouchWoke > IdleAfter ? IdleAlpha : 1f;
            // and see-through while Pip stands behind them, as the air gauge does (event beats drop Pip to the
            // bottom edge: eval16 12b_pebble_shower "Pip cropped behind the AIR bar")
            if (PipBehind(_radarBox)) rT = SeeThrough;
            if (PipBehind(_cargoBox)) pT = SeeThrough;
            _radarA = rT > _radarA ? rT : Mathf.MoveTowards(_radarA, rT, Time.deltaTime * (rT == SeeThrough ? 4f : 0.8f));
            _pouchA = pT > _pouchA ? pT : Mathf.MoveTowards(_pouchA, pT, Time.deltaTime * (pT == SeeThrough ? 4f : 0.8f));
            _radarBox.style.opacity = _radarA;
            _cargoBox.style.opacity = _pouchA;
            bool gaugeOverPip = false;
            for (int i = 0; i < _bottomCenter.childCount && !gaugeOverPip; i++) gaugeOverPip = PipBehind(_bottomCenter[i]);
            _gaugeA = Mathf.MoveTowards(_gaugeA, gaugeOverPip ? SeeThrough : 1f, Time.deltaTime * 4f);
            _bottomCenter.style.opacity = _gaugeA;
            // the bottom prompt too: "Pouch nearly full!" sat on Pip's head (eval19 d3_s046)
            _promptA = Mathf.MoveTowards(_promptA, PipBehind(_prompt) ? 0.4f : 1f, Time.deltaTime * 4f);
            _prompt.style.opacity = _promptA;
        }
        float _gaugeA = 1f, _promptA = 1f;
        const float SeeThrough = 0.3f;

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

            // blips + flags. One dot per vein: the scanner reports every 4 m cell of ore, and forty of them made "an
            // unlabeled cloud of coloured dots" (eval18). Cells of the same ore within a few pixels of a dot already
            // drawn fold into it; the nearest ten veins are shown, and the legend names their ores.
            int n = 0;
            _legendOres.Clear(); _legendFlag = false;
            if (sc.BlipAge < 10f)
                foreach (var b in sc.Blips)
                {
                    if (n >= 10) break;
                    var p = Map(b.pos);
                    bool dup = false;
                    for (int k = 0; k < n && !dup; k++) dup = _dotMat[k] == b.material && (_dotPos[k] - p).sqrMagnitude < 196f;
                    if (dup) continue;
                    var dot = n < _radarDots.Count ? _radarDots[n] : AddRadarDot();
                    dot.style.left = p.x - 5; dot.style.top = p.y - 5;
                    dot.style.backgroundColor = VoxelMaterials.DisplayColor(b.material);
                    dot.style.opacity = Mathf.Clamp01((10f - sc.BlipAge) / 2f);
                    UIKit.Show(dot, true);
                    _dotMat[n] = b.material; _dotPos[n] = p;
                    if (!_legendOres.Contains(b.material)) _legendOres.Add(b.material);
                    n++;
                }
            _radarBlips = n;
            foreach (var f in S.S.flags3d)
            {
                if (n >= 18) break;
                var dot = n < _radarDots.Count ? _radarDots[n] : AddRadarDot();
                var p = Map(f);
                dot.style.left = p.x - 5; dot.style.top = p.y - 5;
                dot.style.backgroundColor = Color.white; dot.style.opacity = 1;
                UIKit.Show(dot, true);
                _dotMat[n] = 0; _dotPos[n] = p;
                _legendFlag = true;
                n++;
            }
            for (int i = n; i < _radarDots.Count; i++) UIKit.Show(_radarDots[i], false);
        }

        VisualElement AddRadarDot()
        {
            var d = RadarDot(Color.white, 10);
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

            // the ore name sits under the crosshair, unless Pip is there: then beside it, then above it. The dig
            // camera often puts the aim on the rock at Pip's feet, and the tag sat on Pip's head (eval19 d4_s066)
            var ts = _target.layout.size;
            if (float.IsNaN(ts.x) || ts.x < 1f) ts = new Vector2(_target.text.Length * 10f + 20f, 26f);
            var spot = new Vector2(_reticle.x - ts.x * 0.5f, _reticle.y + 26f);
            if (_pipOn && _target.text.Length > 0)
            {
                Vector2 below = spot,
                        right = new Vector2(_reticle.x + 22f, _reticle.y - ts.y * 0.5f),
                        left = new Vector2(_reticle.x - 22f - ts.x, _reticle.y - ts.y * 0.5f),
                        above = new Vector2(_reticle.x - ts.x * 0.5f, _reticle.y - 26f - ts.y);
                // Pip's side of the crosshair last: the tag goes to the open side first
                bool pipLeft = _pipRect.center.x < _reticle.x;
                var order = _tagSpots;   // (a field: no garbage per frame)
                order[0] = below; order[1] = pipLeft ? right : left; order[2] = pipLeft ? left : right; order[3] = above;
                _tagOnPip = true;
                for (int i = 0; i < order.Length; i++)
                {
                    var r = new Rect(order[i], ts);
                    if (r.Overlaps(_pipRect) || !OnScreen(r)) continue;
                    spot = order[i]; _tagOnPip = false;
                    break;
                }
            }
            else _tagOnPip = false;
            _target.style.translate = new Translate(0f, 0f);
            _target.style.left = spot.x; _target.style.top = spot.y;
            _tagRect = new Rect(spot, ts);

            // while the crosshair eases down under a new card, its tags step aside rather than overlap it
            HideIfUnder(_target, Vector2.zero, new Vector2(0f, spot.y - _reticle.y), stackBottom);
        }
        bool _tagOnPip;
        Rect _tagRect;
        int _tagOnPipLogs;
        readonly Vector2[] _tagSpots = new Vector2[4];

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

        void UpdateHomeMarker(ShiftController sc, ShiftState sh, float air, float used, float cap)
        {
            if (!sc.Pip || !ToPanel(sc.BoardPoint + sc.PadUp * 4.5f, out var p, out bool behind)) return;
            var size = root.layout.size;
            if (float.IsNaN(size.x) || size.x < 10) return;
            float dist = Vector3.Distance(sc.Pip.transform.position, sc.BoardPoint);
            // the way home is drawn in the world when it's time to go (a full pouch, thin air, or far out); the rest
            // of the time the minimap's orange dot and "HOME 12 m" carry it. Up all shift long it was one more label
            // over the dig (eval18: "floating world labels clustered around Pip")
            bool time = used >= cap * 0.85f || air < sh.airMax * 0.35f || air < sc.BungeeEta + 15f || dist > 40f
                        || sc.State != ShiftController.Phase.Playing;
            bool near = dist < 6f || !time;
            UIKit.Show(_homeMarker, !near);
            if (near) return;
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
            // 130 wide: the name's chip ("HOME 130m" at 15 px) overflowed a 100 px box
            var tl = Unblock(new Vector2(p.x - 65, p.y - 20), new Vector2(130, 50), size.x);
            // keeps its spot even if crowded (home matters most), but never on Pip: there it waits a frame
            if (!near && !Place(ref tl, new Vector2(130, 50)) && _pipOn && new Rect(tl, new Vector2(130, 50)).Overlaps(_pipRect))
                UIKit.Show(_homeMarker, false);
            _homeMarker.style.left = tl.x; _homeMarker.style.top = tl.y;
            _homeMarker.style.width = 130;
            var lbl = _homeDist;
            long khm = Mathf.RoundToInt(dist);
            if (lbl != null && khm != _kHomeMk) { _kHomeMk = khm; lbl.text = $"HOME {khm}m"; }
        }

        // ─────────── world labels stay off the HUD panels ───────────
        void CollectPanelRects()
        {
            _panelRects.Clear();
            AddRect(_requestCard); AddRect(_radarBox); AddRect(_cargoBox); AddRect(_pill);
            AddRect(_subtitle); AddRect(_prompt); AddRect(_radarNews);
            // full-width rows: use their (centred) children, not the whole strip
            for (int i = 0; i < _bottomCenter.childCount; i++) AddRect(_bottomCenter[i]);
            AddRect(_alert); AddRect(_eventBanner); AddRect(_eventRail); AddRect(_coach);
            for (int i = 0; i < _callouts.childCount; i++) AddRect(_callouts[i]);
            if (_hints.resolvedStyle.opacity > 0.05f) AddRect(_hints);
            AddRect(_target); AddRect(_crosshair);
            // the corner toasts live outside the HUD but share its screen: world labels used to slide under them
            var th = Toasts.Host;
            if (th != null) for (int i = 0; i < th.childCount; i++) AddRect(th[i]);
        }

        /// <summary>Measures Pip's on-screen box (feet to ear tips, plus a margin), which world labels and the
        /// crosshair's tag go round.</summary>
        void MeasurePip(ShiftController sc)
        {
            _pipOn = _pipSeen = false;
            var pip = sc.Pip; var cam = game.Cam;
            if (!pip || !cam || root.panel == null) return;
            var scr = root.layout.size;
            if (float.IsNaN(scr.x) || scr.x < 10f) return;
            var up = pip.Up; var side = cam.transform.right; var camUp = cam.transform.up;
            var feet = pip.transform.position;
            var belly = feet + up * 0.9f;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            int got = 0;
            for (int i = 0; i < 8; i++)
            {
                // boots, belly and ear tips either side (the suit, pack and ears stand ~1.8 m), and the belly a step
                // up and down the screen: seen from above, Pip's own up axis points at the lens and the first six
                // fold into a dot (eval18 prep: a CURIO tag sat on a top-down Pip, bot d2_s034)
                var w = i < 6 ? feet + up * (i < 2 ? -0.1f : i < 4 ? 0.9f : 1.85f) + side * ((i & 1) == 0 ? -0.62f : 0.62f)
                              : belly + camUp * (i == 6 ? 0.8f : -0.8f);
                var sp = cam.WorldToScreenPoint(w);
                if (sp.z < 0.3f) continue;   // at or behind the lens plane: its projection flies off to infinity
                var p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y));
                x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y);
                got++;
            }
            // and the head and ears where the rig has them now: digging, Pip leans into the hole and the ears swing
            // forward, which the steep dig camera shows higher up the screen than the upright points above (bot
            // d4_s062: the crosshair's tag across Pip's ears, in a spot this box called clear)
            var model = sc.Visual ? sc.Visual.Model : null;
            if (model != _rigModel)
            {
                _rigModel = model;
                for (int k = 0; k < RigPoints.Length; k++) _rigBones[k] = model ? Shatterday.Visual.PipVisual.FindDeep(model, RigPoints[k]) : null;
            }
            for (int k = 0; k < _rigBones.Length; k++)
            {
                var bone = _rigBones[k];
                if (!bone) continue;
                var sp = cam.WorldToScreenPoint(bone.position);
                if (sp.z < 0.3f) continue;
                var p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y));
                x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y);
                got++;
            }
            if (got < 2) return;
            // Pip's head in frame: only then is Pip "behind" a panel (event beats drop Pip below the bottom edge,
            // where the clamped box still touched the air gauge and faded it over empty sky, 13_sneeze_warning)
            var hs = cam.WorldToScreenPoint(feet + up * 1.3f);
            if (hs.z > 0.3f)
            {
                var hp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(hs.x, Screen.height - hs.y));
                _pipSeen = hp.x > 0f && hp.x < scr.x && hp.y > 0f && hp.y < scr.y;
            }
            // never smaller than Pip's body (a 0.8 m ball round the belly) at this distance
            var bs = cam.WorldToScreenPoint(belly);
            if (bs.z > 0.3f)
            {
                var bp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(bs.x, Screen.height - bs.y));
                float r = 0.8f / (bs.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * scr.y * 0.5f;
                x0 = Mathf.Min(x0, bp.x - r); y0 = Mathf.Min(y0, bp.y - r); x1 = Mathf.Max(x1, bp.x + r); y1 = Mathf.Max(y1, bp.y + r);
            }
            const float m = 10f;
            _pipRect = Rect.MinMaxRect(Mathf.Max(-m, x0 - m), Mathf.Max(-m, y0 - m), Mathf.Min(scr.x + m, x1 + m), Mathf.Min(scr.y + m, y1 + m));
            if (_pipRect.width < 1f || _pipRect.height < 1f) return;
            _pipOn = true;
        }
        Rect _pipRect; bool _pipOn, _pipSeen;
        // the rig's head and the tops of both ears (pip_build.py: Ear_*_3 starts at the top of the ear and flops sideways)
        static readonly string[] RigPoints = { "Head", "Ear_L_2", "Ear_R_2", "Ear_L_3", "Ear_R_3" };
        readonly Transform[] _rigBones = new Transform[5];
        Transform _rigModel;

        // ─────────── pass 86: zones, the pouch pulse, the minimap legend, day 1 one thing at a time ───────────
        Label _reqProgress, _pouchGain, _deepChip, _radarNews;
        VisualElement _barGain, _legend;
        readonly VisualElement[] _legendItems = new VisualElement[5], _legendDots = new VisualElement[5];
        readonly Label[] _legendText = new Label[5];
        static readonly Color HomeInk = new Color(1f, 0.48f, 0.18f);
        long _kReqProg = long.MinValue, _kGain = long.MinValue, _kDeep = long.MinValue;
        float _targetAt = -10f, _newsUntil = -1f, _railTop = 14f;
        // the pouch pulse: the stretch of bar this burst of digging filled, and the burst's running total
        float _gainFrom, _gainLastUse = -10f, _gainUnits, _gainValue, _gainTextAt = -10f;
        int _gainOre = -1, _gainLastOre = -1; bool _gainMixed;
        readonly List<(int ore, VisualElement row)> _cargoRows = new List<(int, VisualElement)>();
        // day 1: the controls card first; the minimap once it has done its job; Clover (and the request) after the first ore
        bool _d1, _d1Open, _introSaid;
        float _learnedAt = -1f, _firstOreAt = -1f;
        // minimap: one dot per vein (blips within a few pixels of a same-ore dot fold into it), and which ores are shown
        readonly Vector2[] _dotPos = new Vector2[48];
        readonly byte[] _dotMat = new byte[48];
        readonly List<byte> _legendOres = new List<byte>(4);
        bool _legendGeode, _legendCurio, _legendFlag;
        // pass 93: the corners say things when they change, then step back
        const float ChipSeconds = 3.5f, ListSeconds = 3.5f, LegendSeconds = 5f;
        float _deepAt = -10f, _listAt = -10f, _legendAt = -10f, _gadgetAt = -10f, _radarShowA;
        long _kCargoKinds = long.MinValue, _kLegend = long.MinValue;
        int _radarBlips, _radarPings;
        bool _radarShown;

        // ─────────── self-check for the play bot (only while its telemetry is on) ───────────
        readonly List<Rect> _auditRects = new List<Rect>();
        readonly List<int> _auditGroup = new List<int>();
        readonly List<VisualElement> _auditEls = new List<VisualElement>();
        int _labelOnPipLogs, _auditFrame = -10;

        /// <summary>
        /// Measures what's actually on screen (the laid-out boxes, not the planned ones) and counts frames where a
        /// world label sits on Pip, on a HUD panel or on another world label: hudFrames, hudLabelOnPip,
        /// hudLabelOnPanel, hudLabelOverlap. Runs at the start of the next tick, against the Pip box the labels
        /// were placed round, once UI Toolkit has laid out what the last frame drew.
        /// </summary>
        void AuditLabels()
        {
            if (!Telemetry.On) return;
            _auditRects.Clear(); _auditGroup.Clear(); _auditEls.Clear();
            // a marker's arrow and its own chip touch by design: same group, not counted against each other
            for (int i = 0; i < _homeMarker.childCount; i++) AuditAdd(_homeMarker[i], 1);
            for (int i = 0; i < _eventMarker.childCount; i++) AuditAdd(_eventMarker[i], 2);
            for (int i = 0; i < _blipLabels.Count; i++) AuditAdd(_blipLabels[i], 0);
            for (int i = 0; i < _curioLabels.Count; i++) AuditAdd(_curioLabels[i], 0);
            for (int i = 0; i < _livePopups.Count; i++) AuditAdd(_livePopups[i].el, 0);
            Telemetry.Count("hudFrames");
            var pip = _pipOn ? Rect.MinMaxRect(_pipRect.xMin + 10f, _pipRect.yMin + 10f, _pipRect.xMax - 10f, _pipRect.yMax - 10f) : default;
            bool onPip = false, onPanel = false, overlap = false;
            int pipHit = -1;
            for (int i = 0; i < _auditRects.Count; i++)
            {
                var r = _auditRects[i];
                if (_pipOn && r.Overlaps(pip)) { onPip = true; if (pipHit < 0) pipHit = i; }
                for (int k = 0; k < _panelRects.Count && !onPanel; k++)
                {
                    var pr = _panelRects[k];   // stored 6 px fat: test the panel itself
                    if (r.Overlaps(Rect.MinMaxRect(pr.xMin + 6f, pr.yMin + 6f, pr.xMax - 6f, pr.yMax - 6f))) onPanel = true;
                }
                for (int j = i + 1; j < _auditRects.Count; j++)
                    if ((_auditGroup[i] == 0 || _auditGroup[i] != _auditGroup[j]) && r.Overlaps(_auditRects[j])) overlap = true;
            }
            if (onPip)
            {
                Telemetry.Count("hudLabelOnPip");
                // which label, for the log (pass 93: the counter alone didn't say what sat on Pip)
                if (_labelOnPipLogs < 6)
                {
                    _labelOnPipLogs++;
                    var e = _auditEls[pipHit];
                    Debug.Log($"[SHATTERDAY] hud: label on Pip, '{(e is Label lb ? lb.text : e.name)}' {_auditRects[pipHit]} group {_auditGroup[pipHit]} pip {_pipRect}");
                }
            }
            if (onPanel) Telemetry.Count("hudLabelOnPanel");
            if (overlap) Telemetry.Count("hudLabelOverlap");
            // how much of the screen the HUD's plates cover, in thousandths, summed over hudFrames (pass 93: the
            // eval19 critic's "the HUD covers roughly a third of the play screen", measured). Plates never overlap,
            // so their areas add up; the rects are stored 6 px fat on each side.
            var scr = root.layout.size;
            if (!float.IsNaN(scr.x) && scr.x > 10f && scr.y > 10f)
            {
                float area = 0f;
                for (int k = 0; k < _panelRects.Count; k++) area += Mathf.Max(0f, _panelRects[k].width - 12f) * Mathf.Max(0f, _panelRects[k].height - 12f);
                Telemetry.Count("hudCoverPermille", Mathf.Clamp(Mathf.RoundToInt(1000f * area / (scr.x * scr.y)), 0, 1000));
            }
            if (_tagOnPip) Telemetry.Count("hudTagHiddenForPip");
            // and the tag shown over Pip anyway (pass 93: bot frames caught it there twice after the first fixes)
            if (_pipOn && _target.style.display.value == DisplayStyle.Flex && _target.text.Length > 0 && _tagRect.Overlaps(pip))
            {
                Telemetry.Count("hudTagOnPip");
                if (_tagOnPipLogs < 4)
                {
                    _tagOnPipLogs++;
                    Debug.Log($"[SHATTERDAY] hud: tag on Pip, tag {_tagRect} pip {_pipRect} reticle {_reticle} spots {_tagSpots[0]} {_tagSpots[1]} {_tagSpots[2]} {_tagSpots[3]}");
                }
            }
        }

        void AuditAdd(VisualElement e, int group)
        {
            for (var p = e; p != null && p != root; p = p.parent)
            {
                var rs = p.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden || rs.opacity < 0.2f) return;
            }
            if (e is Label l && string.IsNullOrEmpty(l.text)) return;
            var wb = e.worldBound; var rp = root.worldBound;
            if (float.IsNaN(wb.width) || wb.width < 2f || wb.height < 2f) return;
            // 2 px in from each edge: chips that merely touch aren't on each other
            _auditRects.Add(new Rect(wb.x - rp.x + 2f, wb.y - rp.y + 2f, wb.width - 4f, wb.height - 4f));
            _auditGroup.Add(group);
            _auditEls.Add(e);
        }

        /// <summary>True while Pip stands behind this panel on screen (event beats drop Pip to the bottom edge).</summary>
        bool PipBehind(VisualElement e)
        {
            if (!_pipOn || !_pipSeen || e == null || e.resolvedStyle.display == DisplayStyle.None || e.panel == null) return false;
            var wb = e.worldBound; var rp = root.worldBound;
            if (float.IsNaN(wb.width) || wb.width < 1f) return false;
            // the box itself, without the margin the labels keep
            var pr = Rect.MinMaxRect(_pipRect.xMin + 10f, _pipRect.yMin + 10f, _pipRect.xMax - 10f, _pipRect.yMax - 10f);
            return pr.Overlaps(new Rect(wb.x - rp.x, wb.y - rp.y, wb.width, wb.height)) && PipInSight();
        }

        // once a frame at most, and only when a panel overlaps Pip: is Pip's head in the lens's line of sight, or is
        // the Teacup or a ridge in front (the gauge faded over the Teacup with Pip behind it, 15c_satellite_warning)
        int _sightFrame = -1; bool _sight;
        bool PipInSight()
        {
            if (_sightFrame == Time.frameCount) return _sight;
            _sightFrame = Time.frameCount;
            _sight = true;
            var pip = game.Shift.Pip; var cam = game.Cam;
            if (!pip || !cam) return _sight;
            var head = pip.transform.position + pip.Up * 1.3f;
            if (Physics.Linecast(cam.transform.position, head, out var hit, ~0, QueryTriggerInteraction.Ignore))
                _sight = hit.transform == pip.transform || hit.transform.IsChildOf(pip.transform);
            return _sight;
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
            if (!Blocked(Gap(r))) { _placed.Add(r); return true; }
            // nudged a line at a time, up first (a label belongs above what it names), then down, then aside
            for (int i = 1; i <= 4; i++)
            {
                var a = new Rect(topLeft + new Vector2(0, -(size.y + LabelGap) * i), size);
                if (OnScreen(a) && !Blocked(Gap(a))) { _placed.Add(a); topLeft = a.position; return true; }
                var b = new Rect(topLeft + new Vector2(0, (size.y + LabelGap) * i), size);
                if (OnScreen(b) && !Blocked(Gap(b))) { _placed.Add(b); topLeft = b.position; return true; }
            }
            for (int s = -1; s <= 1; s += 2)
            {
                var c = new Rect(topLeft + new Vector2(s * (size.x * 0.6f + LabelGap), 0), size);
                if (OnScreen(c) && !Blocked(Gap(c))) { _placed.Add(c); topLeft = c.position; return true; }
            }
            return false;
        }

        /// <summary>Clear space kept between two world labels, so chips never touch (eval16 d5_s071).</summary>
        const float LabelGap = 6f;
        static Rect Gap(Rect r) => new Rect(r.x - LabelGap * 0.5f, r.y - LabelGap * 0.5f, r.width + LabelGap, r.height + LabelGap);

        bool OnScreen(Rect r)
        {
            var scr = root.layout.size;
            if (float.IsNaN(scr.x) || scr.x < 10f) return true;
            return r.xMin >= 8f && r.yMin >= 8f && r.xMax <= scr.x - 8f && r.yMax <= scr.y - 8f;
        }

        /// <summary>Slide a marker rect sideways toward the screen centre until it clears the panels.</summary>
        Vector2 Unblock(Vector2 topLeft, Vector2 size, float screenW)
        {
            var r = new Rect(topLeft, size);
            if (!OverPanel(r)) return topLeft;
            float dir = topLeft.x + size.x * 0.5f < screenW * 0.5f ? 1f : -1f;
            // (never off the screen: "straight down" from a marker pinned to the bottom edge over the bank-trip prompt
            // took the HOME arrow below the frame, bot d5_s086)
            bool upFirst = topLeft.y + size.y * 0.5f > root.layout.size.y * 0.5f;
            for (int i = 1; i <= 12; i++)
            {
                // try sideways toward the middle, then straight down (under a top-centre card; up, over a bottom
                // one), then away
                var a = new Rect(topLeft + new Vector2(dir * 40f * i, 0), size);
                if (!OverPanel(a) && OnScreen(a)) return a.position;
                var b = new Rect(topLeft + new Vector2(0, (upFirst ? -24f : 24f) * i), size);
                if (!OverPanel(b) && OnScreen(b)) return b.position;
                var c = new Rect(topLeft + new Vector2(-dir * 40f * i, 0), size);
                if (!OverPanel(c) && OnScreen(c)) return c.position;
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
                    if (bd > 30f) continue;   // far veins keep their radar dot; a name over the horizon points at nothing
                    if (!ToPanel(b.pos, out var p, out bool behind) || behind) continue;
                    if (HiddenByHill(b.pos)) continue;
                    _labelled.Add(b.material);
                    var l = n < _blipLabels.Count ? _blipLabels[n] : NewBlipLabel();
                    var info = VoxelMaterials.Get(b.material);
                    SetText(l, info.displayName);
                    if (!PlaceStemmed(p, out var btl)) continue;   // no clear spot over its own vein: the radar dot does
                    l.style.left = btl.x; l.style.top = btl.y;
                    var col = (Color)VoxelMaterials.DisplayColor(b.material);
                    l.style.color = col;
                    // far veins' names step back (eval19: "fade world labels by distance")
                    float fade = Mathf.Clamp01((8f - sc.BlipAge) / 1.5f) * Mathf.Lerp(1f, 0.4f, Mathf.InverseLerp(8f, 30f, bd));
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

        // where an ore tag may sit over its vein: straight up, then slid half a chip aside (the stem still lands
        // under the chip), then a line higher. In chip widths, and in lines above the 40 px default.
        static readonly Vector2[] BlipSpots = { new Vector2(0f, 0f), new Vector2(-0.4f, 0f), new Vector2(0.4f, 0f), new Vector2(0f, 1f), new Vector2(-0.4f, 1f), new Vector2(0.4f, 1f) };
        static readonly Vector2 BlipSize = new Vector2(120f, 24f);

        /// <summary>
        /// A scan tag and its stem down to the vein, both clear of panels, Pip and every label placed so far. Two
        /// veins side by side used to stack their tags a line apart with the upper stem running through the lower
        /// chip (eval16 d5_s071 Rustroot/Starjam, d5_s083 Glowmoss/Starjam).
        /// </summary>
        bool PlaceStemmed(Vector2 vein, out Vector2 topLeft)
        {
            topLeft = default;
            var scr = root.layout.size;
            if (float.IsNaN(scr.x) || scr.x < 10f || vein.x < 0f || vein.x > scr.x || vein.y < 0f || vein.y > scr.y) return false;
            for (int i = 0; i < BlipSpots.Length; i++)
            {
                var tl = new Vector2(vein.x - BlipSize.x * (0.5f - BlipSpots[i].x), vein.y - 40f - BlipSpots[i].y * (BlipSize.y + LabelGap + 4f));
                var chip = new Rect(tl, BlipSize);
                if (!OnScreen(chip)) continue;
                if (vein.x < chip.xMin + 10f || vein.x > chip.xMax - 10f) continue;   // the stem must hang from the chip
                var stem = Rect.MinMaxRect(vein.x - 3f, chip.yMax, vein.x + 3f, vein.y + 2f);
                if (Blocked(Gap(chip)) || Blocked(stem)) continue;
                _placed.Add(chip); _placed.Add(stem);
                topLeft = tl;
                return true;
            }
            return false;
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
            if (show && !big) DockRail();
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

        /// <summary>The event card sits under the corner toasts, in the top-right zone, sliding as they come and go.</summary>
        void DockRail()
        {
            float top = 14f;
            var th = Toasts.Host;
            if (th != null && th.panel != null && th.resolvedStyle.display != DisplayStyle.None)
            {
                var wb = th.worldBound;
                if (!float.IsNaN(wb.height) && wb.height > 1f) top = wb.yMax - root.worldBound.y + 4f;
            }
            // a new toast pushes it down at once (sliding, it would sit on the toast for a few frames); it eases back up
            _railTop = top > _railTop || Mathf.Abs(_railTop - top) < 0.5f ? top : Mathf.Lerp(_railTop, top, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            _eventRail.style.top = _railTop;
        }

        void UpdateCurioPings(ShiftController sc)
        {
            var f = sc.Finds;
            int n = 0, m = 0;
            _legendGeode = _legendCurio = false;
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
            _radarPings = n;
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
            if (alpha > 0.05f) { if (geode) _legendGeode = true; else _legendCurio = true; }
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
                // and a far find's tag steps back too (eval19 d5_s072: "CURIO 7m down" as loud as the ore at hand)
                l.style.opacity = alpha * Mathf.Lerp(1f, 0.45f, Mathf.InverseLerp(10f, 45f, d.magnitude));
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
            // a plate sized to the words and centred on the spot (translate -50%): bare outlined text vanished on
            // ground of its own colour (eval16: orange on orange). No fixed width, so a long curio name still fits.
            l.style.position = Position.Absolute; l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.translate = new Translate(Length.Percent(-50f), 0f);
            l.style.color = c;
            l.pickingMode = PickingMode.Ignore;
            // unseen until UpdatePopups places it: a dig that lands after the HUD's update drew its popup for one
            // frame at the screen's top-left corner, half off the edge and over Clover's line (pass 93, bot_s7 log)
            l.style.opacity = 0f;
            _livePopups.Add((l, world, Time.time));
            if (_livePopups.Count > 6) { _livePopups[0].el.RemoveFromHierarchy(); _livePopups.RemoveAt(0); }
        }

        // ─────────── the pouch pulse (was a "+12 Rustroot · $72" plate floating over the pouch) ───────────
        /// <summary>
        /// The ore a dig sends home is announced by the pouch itself: the header says "+7 · $20" in the ore's colour,
        /// the bar's freshly filled stretch glows, and that ore's row lights up. ShiftController still raises its
        /// Haul event for every chunk, so the play bot's reward clock counts these as it did.
        /// </summary>
        void OnHaul(int ore, float units)
        {
            if (!Visible || ore < 0 || units <= 0f) return;
            if (Time.time - _gainTextAt > 2.5f) { _gainUnits = 0f; _gainValue = 0f; _gainOre = ore; _gainMixed = false; }
            if (ore != _gainOre) _gainMixed = true;
            _gainLastOre = ore;
            _gainUnits += units;
            _gainValue += S.MarginalValue(ore, units);
            _gainTextAt = Time.time;
            int n = Mathf.Max(1, Mathf.RoundToInt(_gainUnits));
            long k = n * 10000000L + Mathf.RoundToInt(_gainValue);
            if (k != _kGain) { _kGain = k; _pouchGain.text = $"+{n}  ·  ${_gainValue:N0}"; }
            _pouchGain.style.color = _gainMixed ? new Color(1f, 0.84f, 0.36f) : (Color)VoxelMaterials.DisplayColor((byte)(VoxelMaterials.FirstOre + ore));
        }

        void UpdatePouchPulse(float used, float cap)
        {
            float now = Time.time;
            cap = Mathf.Max(1f, cap);
            // a new burst starts from where the bar stood before it (banking empties the bar and ends any burst)
            if (used < _lastUsed - 0.05f) { _gainLastUse = -10f; _barGain.style.opacity = 0f; }
            else if (used > _lastUsed + 0.05f)
            {
                if (now - _gainLastUse > 2.5f) _gainFrom = Mathf.Clamp01(_lastUsed / cap);
                _gainLastUse = now;
            }
            float idle = now - _gainLastUse;
            float ga = idle < 0.9f ? 1f : Mathf.Clamp01(1f - (idle - 0.9f) / 0.6f);
            if (ga > 0f)
            {
                float to = Mathf.Clamp01(used / cap), from = Mathf.Min(_gainFrom, to);
                _barGain.style.left = Length.Percent(from * 100f);
                _barGain.style.width = Length.Percent(Mathf.Max(0.5f, (to - from) * 100f));
                // a quick flash as each chunk lands, settling to a warm glow
                _barGain.style.opacity = ga * (idle < 0.15f ? 1f : 0.75f);
            }
            else _barGain.style.opacity = 0f;
            float ti = now - _gainTextAt;
            _pouchGain.style.opacity = ti < 2.2f ? 1f : Mathf.Clamp01(1f - (ti - 2.2f) / 0.4f);
            _pouchGain.style.scale = new Scale(Vector3.one * (ti < 0.15f ? 1f + 0.25f * (1f - ti / 0.15f) : 1f));
            // and the ore's own row in the list
            for (int i = 0; i < _cargoRows.Count; i++)
            {
                var (o, row) = _cargoRows[i];
                float a = o == _gainLastOre ? Mathf.Clamp01(1f - ti / 1.6f) * 0.16f : 0f;
                row.style.backgroundColor = new Color(1f, 1f, 1f, a);
            }
        }

        // ─────────── the request card says what's left ───────────
        void UpdateRequestProgress(RequestState rq, ShiftState sh, float padDepth)
        {
            float left = 0f; long key; string unit = null;
            switch (rq.kind)
            {
                // from the depth the pouch shows, so "5 m below the pad" and "1 m to go" add up to the 6 m asked
                case "depth": left = rq.amount - ShownDepth(padDepth); key = 1; unit = "m"; break;
                case "distance": left = rq.amount - sh.distance; key = 2; unit = "m"; break;
                case "dig": case "rock": left = rq.amount - rq.progress; key = 3; unit = "m³"; break;
                case "ore": left = rq.amount - rq.progress; key = 4; break;
                default: key = 0; break;
            }
            if (rq.complete || key == 0) key = 0;
            else key = key * 100000L + Mathf.Max(1, Mathf.CeilToInt(left - 0.01f));
            if (key == _kReqProg) return;
            _kReqProg = key;
            UIKit.Show(_reqProgress, key != 0);
            if (key == 0) return;
            int n = Mathf.Max(1, Mathf.CeilToInt(left - 0.01f));
            if (rq.kind == "ore")
            {
                int oi = S.Data.OreIndex(rq.target);
                _reqProgress.text = $"{n} more {(oi >= 0 ? S.Data.ores[oi].name : "ore")} to go";
            }
            else _reqProgress.text = $"{n:N0} {unit} to go";
        }

        /// <summary>The share of the Grumble gone, as the hub's top bar writes it ("0.41%", "12%").</summary>
        static string GonePct(float p) => (p < 0.0005f ? "0" : p >= 10f ? p.ToString("0") : p >= 1f ? p.ToString("0.0") : p >= 0.1f ? p.ToString("0.00") : p.ToString("0.000")) + "%";

        /// <summary>The whole metres the pouch shows (standing on the pad, a hair above it, reads "At pad level").</summary>
        static int ShownDepth(float padDepth) => Mathf.FloorToInt(padDepth + 0.25f);

        /// <summary>Pip's depth below the landing pad, signed (negative = up a hill above pad level).</summary>
        float PadDepth(ShiftController sc)
        {
            var w = game.World;
            if (!sc.Pip || w == null) return 0f;
            var c = w.Center;
            return (sc.PadPos - c).magnitude - (sc.Pip.transform.position - c).magnitude;
        }

        // ─────────── day 1, one thing at a time ───────────
        /// <summary>
        /// The first shift opens with the controls card, the air and the pouch. Once the card has done its job the
        /// minimap joins in; Clover says hello (and the request card appears) a moment after the first ore lands in
        /// the pouch. Eval18 d1_s011 had Clover's greeting, the controls card, the request, the crack meter, a NEW
        /// ORE toast, a Groove tag, an ore label, a haul popup, the pouch, air, jet, the minimap and two markers up
        /// in the very first dig frame.
        /// </summary>
        void DayOneSteps(ShiftController sc, ShiftState sh)
        {
            if (sc.State != ShiftController.Phase.Playing) return;
            float t = sc.PhaseTime;
            if (_learnedAt < 0f && sh.distance >= 8f && sh.dugByHand >= 2f && t > 6f) _learnedAt = t;
            if (!_d1Open && (_learnedAt >= 0f ? t > _learnedAt + 1.2f : t > 21.2f)) _d1Open = true;
            if (_firstOreAt < 0f && (S.CargoUsed() >= 0.5f || sh.banked > 0f)) _firstOreAt = t;
            // the NEW ORE! toast has its moment first; on a slow start Clover chimes in anyway
            if (!_introSaid && _d1Open && (_firstOreAt >= 0f && t > _firstOreAt + 1.5f || t > 40f))
            {
                _introSaid = true;
                Sfx.Say("clover.intro", true);
            }
        }

        // ─────────── first-time callouts: each mechanic explains itself once (per save) ───────────
        Label _coachChip;
        readonly List<(int id, float at)> _intros = new List<(int, float)>(4);
        int _introOn = -1; float _introFor;
        const float IntroSeconds = 6.5f, IntroStale = 15f;
        // save flags, kept as strings once (the HUD runs every frame)
        static readonly string[] IntroFlags = { "intro_groove", "intro_deep", "intro_closecall", "intro_lostore" };
        enum Intro { Groove, Deep, CloseCall, LostOre }

        /// <summary>Queues a mechanic's one-time callout the moment it first applies (and it hasn't been explained).</summary>
        void CheckIntros(ShiftController sc, ShiftState sh)
        {
            if (sc.State != ShiftController.Phase.Playing || !Settings.Current.coachTips) return;
            if (sh.groove > 1.12f) QueueIntro(Intro.Groove);
            if (S.DeepMul > 1f) QueueIntro(Intro.Deep);
            if (S.CloseCallNow && S.CargoUsed() >= 1f) QueueIntro(Intro.CloseCall);
            if (S.CargoUsed() >= S.CargoCapacity - 0.5f)
            {
                float lost = 0f;
                for (int i = 0; i < sh.lost.Length; i++) lost += sh.lost[i];
                if (lost >= 0.5f) QueueIntro(Intro.LostOre);
            }
        }

        void QueueIntro(Intro which)
        {
            int id = (int)which;
            if (_introOn == id) return;
            for (int i = 0; i < _intros.Count; i++) if (_intros[i].id == id) return;
            if (S.S.HasFlag(IntroFlags[id])) return;
            _intros.Add((id, Time.time));
        }

        /// <summary>The callout to show now, while the floor is free: each stays up for its few seconds and is then
        /// retired for good. One that waited too long is dropped (it comes back the next time it applies).</summary>
        string NextIntro()
        {
            if (_introOn < 0)
            {
                for (int i = _intros.Count - 1; i >= 0; i--) if (Time.time - _intros[i].at > IntroStale) _intros.RemoveAt(i);
                if (_intros.Count == 0) return null;
                _introOn = _intros[0].id; _introFor = 0f;
                _intros.RemoveAt(0);
                Telemetry.Count(IntroFlags[_introOn]);   // proof in play: the bot's telemetry lists each one shown
            }
            _introFor += Time.deltaTime;
            // read: done for good (a shift that ends in the first seconds brings it back next time)
            if (_introFor > 3f) S.S.SetFlag(IntroFlags[_introOn]);
            if (_introFor > IntroSeconds) { _introOn = -1; return NextIntro(); }
            return IntroText(_introOn);
        }

        string _introGrooveText;
        static readonly string DeepIntro = $"<b>Deep veins</b>: ore dug {GameSession.DeepAt:0} m or more below the pad counts ×{GameSession.DeepMulAt(GameSession.DeepAt):0.##}, and ×{GameSession.DeepMulAt(GameSession.DeeperAt):0.##} from {GameSession.DeeperAt:0} m down.";
        // the rule's own numbers (GameSession.BankCargo and the shift's end both pay it), so the words can't drift
        static readonly string CloseCallIntro = $"<b>Close call</b>: under {GameSession.CloseCallAir * 100f:0}% air left! Bank this load at the Teacup or fly home now and Clover adds {GameSession.CloseCallBonus * 100f:0}% more ore.";
        string IntroText(int id)
        {
            switch ((Intro)id)
            {
                case Intro.Groove:
                    return _introGrooveText ??= $"<b>Groove</b>: dig without a break and every bite brings more ore, up to ×{S.GrooveMax:0.0#}. Pause and it cools off.";
                case Intro.Deep:
                    return DeepIntro;
                case Intro.CloseCall:
                    return CloseCallIntro;
                default:
                    return "<b>Ore that didn't fit</b>: the pouch is full, so what you dig now is lost. Bank it at the Teacup first.";
            }
        }

        // ─────────── the minimap's legend ───────────
        void UpdateLegend(ShiftController sc)
        {
            int n = 0;
            for (int i = 0; i < _legendOres.Count && n < 3; i++)
                LegendItem(n++, VoxelMaterials.DisplayColor(_legendOres[i]), VoxelMaterials.Get(_legendOres[i]).displayName);
            if (_legendGeode && n < _legendItems.Length) LegendItem(n++, GeodeInk, "geode");
            if (_legendCurio && n < _legendItems.Length) LegendItem(n++, CurioInk, "curio");
            if (_legendFlag && n < _legendItems.Length) LegendItem(n++, Color.white, "flag");
            for (int i = n; i < _legendItems.Length; i++) UIKit.Show(_legendItems[i], false);
            // the legend names what a new scan or ping put on the map, then steps back (eval19: "auto-hide the
            // minimap legend when nothing changes"); the dots keep their colours
            long key = n;
            for (int i = 0; i < _legendOres.Count && i < 3; i++) key = key * 257L + _legendOres[i];
            key = key * 8L + (_legendGeode ? 1 : 0) + (_legendCurio ? 2 : 0) + (_legendFlag ? 4 : 0);
            if (key != _kLegend) { if (n > 0 && (_legendOres.Count > 0 || _legendGeode || _legendCurio)) _legendAt = Time.time; _kLegend = key; }
            UIKit.Show(_legend, n > 0 && _radarShown && Time.time - _legendAt < LegendSeconds);
        }

        /// <summary>
        /// The minimap circle comes up when there is something on it (a scan's veins, a curio or geode ping), when
        /// it's time to go home (low air, the bungee) and with scanner news, and folds away again when they fade:
        /// an empty circle was one more panel in the corner. HOME and its distance stay as a small chip.
        /// </summary>
        void UpdateRadarShow(ShiftController sc, ShiftState sh, float air)
        {
            bool live = _radarBlips > 0 || _radarPings > 0 || sc.BungeeHold > 0.01f || air < sh.airMax * 0.35f
                        || _newsUntil > Time.time;
            _radarShowA = Mathf.MoveTowards(_radarShowA, live ? 1f : 0f, Time.deltaTime * (live ? 5f : 1.5f));
            _radarShown = _radarShowA > 0.01f;
            UIKit.Show(_radar, _radarShown);
            _radar.style.opacity = _radarShowA;
        }

        void LegendItem(int i, Color c, string text)
        {
            UIKit.Show(_legendItems[i], true);
            _legendDots[i].style.backgroundColor = c;
            SetText(_legendText[i], text);
        }

        // ─────────── scanner news, by the minimap that shows it ───────────
        static bool IsScannerNews(string t) => t.Contains("is nearby") || t.StartsWith("Psst") || t.Contains("sounds hollow") || t.Contains("buried here");

        void RadarNews(string text, Color c)
        {
            SetText(_radarNews, text);
            _radarNews.style.color = c;
            _radarNews.style.borderLeftColor = c;
            UIKit.Show(_radarNews, true);
            _newsUntil = Time.time + 4.5f;
            _radarWoke = Time.time;
        }

        void UpdateRadarNews()
        {
            if (_newsUntil < 0f) return;
            float left = _newsUntil - Time.time;
            if (left <= 0f) { _newsUntil = -1f; UIKit.Show(_radarNews, false); return; }
            _radarNews.style.opacity = Mathf.Clamp01(left / 0.35f);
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
                // the plate's own width once laid out; a guess for its first frame
                float tw = el.layout.width;
                if (float.IsNaN(tw) || tw < 1f) tw = el.text.Length * 13f + 32f;
                if (!float.IsNaN(size.x) && size.x > 400)
                {
                    // stay right where the rock broke; only keep clear of the screen edges and the HUD panels
                    float mx = Mathf.Max(Mathf.Clamp(size.x * 0.1f, 140f, 220f), tw * 0.5f + 8f);
                    p.x = Mathf.Clamp(p.x, mx, size.x - mx);
                    p.y = Mathf.Clamp(p.y, 120f, size.y - 160f);
                }
                var rr = new Rect(p.x - tw * 0.5f, p.y - 30 - age * 36f - slot * 34f, tw, 34f);
                // off Pip, other labels and the panels: up a line at a time first (text rises), then down
                if (OverPanel(rr) || Overlapping(rr))
                {
                    float y0 = rr.y, bottom = float.IsNaN(size.y) ? 9999f : size.y - 150f;
                    bool found = false;
                    for (int k = 1; k <= 8 && !found; k++)
                    {
                        rr.y = y0 - 36f * k;
                        found = rr.y > 100f && !OverPanel(rr) && !Overlapping(rr);
                        if (found) break;
                        rr.y = y0 + 36f * k;
                        found = rr.yMax < bottom && !OverPanel(rr) && !Overlapping(rr);
                    }
                    // nowhere clear: it sits this frame out rather than land on a panel or on Pip (a CLOSE CALL!
                    // covered the request card, bot d2_s035)
                    if (!found) { el.style.opacity = 0f; slot++; continue; }
                }
                el.style.left = p.x; el.style.top = rr.y;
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
            long bonus = (long)Mathf.Round(m.bonus * S.Diff.priceMul);   // as GameSession pays it (its toast is swallowed in a shift)
            OnCallout(bonus > 0 ? $"★ {m.name.ToUpperInvariant()} ★  +${bonus:N0}" : $"★ {m.name.ToUpperInvariant()} ★", new Color(1f, 0.83f, 0.3f));
            Sfx.Play("achievement_fanfare", 0.7f);
            game.Shift.CamRig?.Shake(0.15f);
        }

        // ─────────── centre messages: one at a time, queued behind an event headline ───────────
        float _grooveAt = -10f;
        readonly List<(string text, Color c, float at)> _pendingCallouts = new List<(string, Color, float)>();

        /// <summary>Drops every live or queued centre line containing <paramref name="part"/>: its news went stale.</summary>
        void DropCallouts(string part)
        {
            if (_newsUntil > 0f && _radarNews.text.Contains(part)) { _newsUntil = -1f; UIKit.Show(_radarNews, false); }
            for (int i = _pendingCallouts.Count - 1; i >= 0; i--)
                if (_pendingCallouts[i].text.Contains(part)) _pendingCallouts.RemoveAt(i);
            for (int i = _liveCallouts.Count - 1; i >= 0; i--)
                if (_liveCallouts[i].el.text.Contains(part)) { _liveCallouts[i].el.RemoveFromHierarchy(); _liveCallouts.RemoveAt(i); }
        }

        void OnCallout(string text, Color c)
        {
            // the geode it pointed at is open now
            if (text.Contains("JACKPOT")) DropCallouts("geode is nearby");
            // the centre is for real news (a jackpot, a milestone, a bank trip, an event). A full pouch is said by the
            // pouch itself (its bar turns red) and the prompt under the air gauge; scanner finds go to the minimap that
            // shows them (eval18: "keep centre-screen banners for real events")
            if (text.StartsWith("POUCH ")) return;
            // (day 1 keeps it until the minimap is up: news about a map that isn't there yet just adds a plate)
            if (IsScannerNews(text)) { if (_d1Open) RadarNews(text, c); return; }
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
            // edged in its own colour on a solid plate: a bare purple plate vanished into purple rock (eval18 d1_s016)
            var edge = new Color(c.r, c.g, c.b, 0.85f);
            l.style.borderTopColor = l.style.borderBottomColor = l.style.borderLeftColor = l.style.borderRightColor = edge;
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
            // ("POUCH FULL!" and "POUCH NEARLY FULL!" alike)
            if (S.Shift != null && S.CargoUsed() < S.CargoCapacity * 0.9f) DropCallouts("POUCH ");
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
                el.style.opacity = Mathf.Clamp01((3f - age) / 0.3f);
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
