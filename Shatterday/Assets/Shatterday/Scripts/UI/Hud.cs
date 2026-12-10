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
        // events + curios
        VisualElement _eventBanner, _flare, _eventMarker, _coach, _stack, _callouts;
        readonly List<(Label el, float born)> _liveCallouts = new List<(Label, float)>();
        Label _coachText;
        Label _eventTitle, _eventSub, _shelterChip, _eventMarkerText;
        readonly List<VisualElement> _curioDots = new List<VisualElement>();
        readonly List<Label> _curioLabels = new List<Label>();

        public Hud(GameRoot g, VisualElement parent) : base(g, parent, "hud")
        {
            Build();
            AudioManager.Subtitle += OnSubtitle;
            g.Shift.Popup += OnPopup;
            g.Shift.Callout += OnCallout;
        }

        void Build()
        {
            // low-air vignette + blackout live at the back
            _lowAir = El("fill", root);
            _lowAir.pickingMode = PickingMode.Ignore;
            _lowAir.style.borderLeftWidth = _lowAir.style.borderRightWidth = _lowAir.style.borderTopWidth = _lowAir.style.borderBottomWidth = 46;
            var red = new Color(0.9f, 0.15f, 0.3f, 0.45f);
            _lowAir.style.borderLeftColor = _lowAir.style.borderRightColor = _lowAir.style.borderTopColor = _lowAir.style.borderBottomColor = red;
            _lowAir.style.opacity = 0;

            // sun-sneeze flare: a warm white wash over the whole view
            _flare = El("fill", root);
            _flare.pickingMode = PickingMode.Ignore;
            _flare.style.backgroundColor = new Color(1f, 0.84f, 0.6f);   // warm sun-wash, not a white-out
            _flare.style.opacity = 0;

            // top centre: odometer
            var top = El("hud-top-center col", root);
            var pill = El("hud-pill col", top);
            _odometer = Text("0.00%", "odometer", pill, true);
            _day = Text("", "hud-day", pill, true);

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
            _airText = Text("60", "air-text", bc, true);
            var (ab, af) = Bar("air-bar", null, bc); _airFill = af;
            var (jb, jf) = Bar("jet-bar", "orange", bc); _jetFill = jf;
            var (bb, bf) = Bar("jet-bar", "green", bc); _bungeeBar = bb; _bungeeFill = bf;
            UIKit.Show(_bungeeBar, false);

            // bottom right: pouch
            var cargo = El("hud-cargo panel col", root);
            cargo.style.paddingTop = 10; cargo.style.paddingBottom = 10;
            var crow = El("row", cargo);
            Text("POUCH", "small grow", crow, true);
            _cargoText = Text("0 / 40", "small", crow, true);
            var (cb, cf) = Bar("", null, cargo); _cargoFill = cf;
            _cargoList = El("col", cargo);
            _depth = Text("", "tiny", cargo);

            // bottom left: radar
            var rc = El("hud-radar col", root);
            _radar = El("radar", rc);
            var me = El(null, _radar);
            me.style.position = Position.Absolute; me.style.width = 12; me.style.height = 12; me.style.left = 99; me.style.top = 99;
            me.style.backgroundColor = new Color(0.96f, 0.94f, 0.89f);
            me.style.borderTopLeftRadius = me.style.borderTopRightRadius = me.style.borderBottomLeftRadius = me.style.borderBottomRightRadius = 3;
            _radarHome = RadarDot(new Color(1f, 0.48f, 0.18f), 16);
            _homeLabel = Text("", "hud-label", rc);
            _gadget = Text("", "hud-label", rc);

            // home marker in the world
            _homeMarker = El("col", root);
            _homeMarker.style.position = Position.Absolute;
            _homeMarker.style.alignItems = Align.Center;
            var homeIcon = Text("▼", "h3 orange", _homeMarker, true);
            homeIcon.style.fontSize = 22;
            var hl = Text("HOME", "tiny", _homeMarker, true);
            hl.name = "home-dist";

            _prompt = Text("", "prompt", root, true);
            UIKit.Show(_prompt, false);

            _subtitle = El("subtitle row", root);
            _subtitlePortrait = new Image { scaleMode = ScaleMode.ScaleToFit };
            _subtitlePortrait.style.width = 56; _subtitlePortrait.style.height = 56; _subtitlePortrait.style.marginRight = 10;
            _subtitle.Add(_subtitlePortrait);
            _subtitleText = Text("", "h3 grow", _subtitle);
            _subtitleText.style.whiteSpace = WhiteSpace.Normal;
            _subtitleText.style.unityTextAlign = TextAnchor.MiddleLeft;
            UIKit.Show(_subtitle, false);

            _hints = Text("", "small", root);
            _hints.style.position = Position.Absolute; _hints.style.left = 14; _hints.style.top = 150;
            _hints.style.whiteSpace = WhiteSpace.Normal; _hints.style.width = 300;
            _hints.style.backgroundColor = new Color(0.14f, 0.11f, 0.23f, 0.75f);
            _hints.style.paddingLeft = _hints.style.paddingRight = 12; _hints.style.paddingTop = _hints.style.paddingBottom = 8;
            _hints.style.borderTopLeftRadius = _hints.style.borderTopRightRadius = _hints.style.borderBottomLeftRadius = _hints.style.borderBottomRightRadius = 12;

            // top-centre stack under the odometer: alert → event banner → callouts → coach tip.
            // One flex column, so these never draw over each other however many are up.
            _stack = El("hud-stack col", root);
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
            foreach (var c in _liveCallouts) c.el.RemoveFromHierarchy();
            _liveCallouts.Clear();
            _blackout.style.opacity = 0;
            bool early = S.S.day <= 3;
            _hints.text = early
                ? (InputReader.Instance.UsingTouch ? "" : "<b>WASD</b> move\n<b>Space</b> jump · hold for jetpack\n<b>Left mouse</b> mine\n<b>Hold R</b> bungee home\n<b>E</b> board the Teacup\n<b>C</b> scan for ore · <b>G</b> popper")
                : "";
            _hints.enableRichText = true;
            _hints.style.opacity = 1f;
            _flare.style.opacity = 0;
            Coach.BeginShift();
            UIKit.Show(_coach, false);
            UIKit.Show(_eventBanner, false);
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
            _odometer.text = $"{_odoShown * 100f:0.000}%";
            _day.text = S.Diff.deadline ? $"DAY {S.S.day} · {Mathf.Max(0, S.DaysLeft)} DAYS UNTIL SHATTERDAY" : $"DAY {S.S.day}";

            // request
            var rq = S.S.activeRequest;
            UIKit.Show(_requestCard, rq != null);
            if (rq != null)
            {
                _requestText.text = rq.complete ? "✔ " + rq.text + " — done!" : rq.text;
                SetFill(_requestFill, rq.amount > 0 ? rq.progress / rq.amount : 0);
            }

            // air
            float air = Mathf.Max(0, sh.air);
            _airText.text = air >= 10 ? $"{Mathf.CeilToInt(air)}" : $"{air:0.0}";
            SetFill(_airFill, air / Mathf.Max(1f, sh.airMax));
            _airFill.EnableInClassList("red", air < 10f);
            _airFill.EnableInClassList("orange", air >= 10f && air < sh.airMax * 0.3f);
            _airText.style.color = air < 10f ? new Color(1f, 0.42f, 0.48f) : new Color(0.96f, 0.94f, 0.89f);
            var pip = sc.Pip;
            if (pip) SetFill(_jetFill, pip.Fuel / Mathf.Max(0.01f, pip.FuelMax));
            UIKit.Show(_bungeeBar, sc.BungeeHold > 0.01f);
            SetFill(_bungeeFill, sc.BungeeHold);
            bool flash = !Settings.Current.reduceFlashing;
            _lowAir.style.opacity = air < 10f && air > 0 ? (flash ? 0.55f + 0.45f * Mathf.Sin(Time.time * 6f) : 0.6f) : 0f;

            // pouch
            float used = S.CargoUsed(), cap = S.CargoCapacity;
            _cargoText.text = $"{used:0} / {cap:0}";
            SetFill(_cargoFill, used / Mathf.Max(1f, cap));
            _cargoFill.EnableInClassList("red", used >= cap - 0.01f);
            UpdateCargoList(sh);
            _depth.text = $"Depth {sc.Depth:0} m · Travelled {sh.distance:0} m";

            // aim
            var tool = sc.Tool;
            if (tool && tool.HasTarget && tool.TargetMaterial != 0)
            {
                var info = VoxelMaterials.Get(tool.TargetMaterial);
                _target.text = tool.TargetTooHard ? info.displayName + " — too hard!" : info.displayName + (info.isOre ? $"  ·  ${S.Price(S.OreIndexOf(tool.TargetMaterial)):0}" : "");
                _target.style.color = tool.TargetTooHard ? new Color(1f, 0.42f, 0.48f) : (Color)VoxelMaterials.DisplayColor(tool.TargetMaterial);
            }
            else _target.text = "";
            UIKit.Show(_target, _target.text.Length > 0);
            _crosshair.style.opacity = tool && tool.HasTarget ? 1f : 0.45f;
            _groove.text = sh.groove > 1.02f ? $"GROOVE ×{sh.groove:0.0}" : "";

            // alert: blocked / no gadget
            bool showAlert = Time.time - sc.LastBlockedTime < 2.2f;
            UIKit.Show(_alert, showAlert);
            if (showAlert) _alert.text = sc.LastBlockedText;

            // prompts
            string prompt = null;
            if (sc.State == ShiftController.Phase.Playing)
            {
                if (sc.NearTeacup) prompt = InputReader.Instance.UsingGamepad ? "Ⓧ Board the Teacup (end shift)" : "E — Board the Teacup and head home";
                else if (air < sc.BungeeEta + 6f && air > 0) prompt = InputReader.Instance.UsingGamepad ? "Hold LB to bungee home!" : "Hold R to bungee home!";
            }
            UIKit.Show(_prompt, prompt != null);
            if (prompt != null) _prompt.text = prompt;

            UpdateRadar(sc);
            UpdateHomeMarker(sc);
            UpdateBlips(sc);
            UpdateEvents(sc);
            UpdateCurioPings(sc);
            var tip = Coach.ShiftTip(S, sc, Time.deltaTime);
            bool showTip = tip != null && _eventBanner.resolvedStyle.display == DisplayStyle.None;
            UIKit.Show(_coach, showTip);
            if (showTip) _coachText.text = tip.text;
            UpdatePopups();
            UpdateCallouts();

            // gadget line
            var sel = sc.Gadgets ? sc.Gadgets.Selected : null;
            var pdef = sel != null ? S.Data.Popper(sel) : null;
            _gadget.text = pdef != null ? $"G: {pdef.name} ×{S.PopperCount(sel)}" : "";
            UIKit.Show(_gadget, _gadget.text.Length > 0);

            if (Time.unscaledTime > _subtitleUntil) UIKit.Show(_subtitle, false);
            // the controls card has done its job after half a minute; fade it so the view opens up
            if (_hints.resolvedStyle.display == DisplayStyle.Flex)
                _hints.style.opacity = Mathf.Clamp01(1f - (sc.PhaseTime - 35f) / 2f);
            _blackout.style.opacity = sc.BlackoutFade;
        }

        readonly List<(int ore, float units)> _cargoTmp = new List<(int, float)>();
        float _cargoListTimer;
        void UpdateCargoList(ShiftState sh)
        {
            _cargoListTimer -= Time.deltaTime;
            if (_cargoListTimer > 0) return;
            _cargoListTimer = 0.4f;
            _cargoTmp.Clear();
            for (int i = 0; i < S.OreCount; i++) if (sh.cargo[i] + sh.hold[i] > 0.05f) _cargoTmp.Add((i, sh.cargo[i] + sh.hold[i]));
            _cargoTmp.Sort((a, b) => (b.units * S.Price(b.ore)).CompareTo(a.units * S.Price(a.ore)));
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
            _homeLabel.text = $"HOME {dist:0} m · {sc.BungeeEta:0}s by bungee";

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
            _homeMarker.style.left = p.x - 30; _homeMarker.style.top = p.y - 20;
            _homeMarker.style.width = 60;
            var lbl = _homeMarker.Q<Label>("home-dist");
            if (lbl != null) lbl.text = $"HOME {dist:0}m";
        }

        void UpdateBlips(ShiftController sc)
        {
            int n = 0;
            if (sc.BlipAge < 8f && S.ScannerLabels)
            {
                foreach (var b in sc.Blips)
                {
                    if (n >= 14) break;
                    if (!ToPanel(b.pos, out var p, out bool behind) || behind) continue;
                    var l = n < _blipLabels.Count ? _blipLabels[n] : NewBlipLabel();
                    var info = VoxelMaterials.Get(b.material);
                    l.text = info.displayName;
                    l.style.left = p.x - 60; l.style.top = p.y - 12;
                    l.style.color = VoxelMaterials.DisplayColor(b.material);
                    l.style.opacity = Mathf.Clamp01((8f - sc.BlipAge) / 1.5f);
                    UIKit.Show(l, true);
                    n++;
                }
            }
            for (int i = n; i < _blipLabels.Count; i++) UIKit.Show(_blipLabels[i], false);
        }

        void UpdateEvents(ShiftController sc)
        {
            var ev = sc.Events;
            bool show = ev != null && !string.IsNullOrEmpty(ev.Title) && (ev.Phase == ShiftEvents.Stage.Warning || ev.Phase == ShiftEvents.Stage.Active);
            UIKit.Show(_eventBanner, show);
            if (show)
            {
                _eventTitle.text = ev.Title;
                _eventSub.text = ev.Sub;
                UIKit.Show(_shelterChip, ev.ShowShelter);
                if (ev.ShowShelter)
                {
                    _shelterChip.text = ev.Sheltered ? "SHELTERED" : "EXPOSED";
                    _shelterChip.EnableInClassList("safe", ev.Sheltered);
                    _shelterChip.EnableInClassList("exposed", !ev.Sheltered);
                }
                _eventBanner.EnableInClassList("hot", ev.Phase == ShiftEvents.Stage.Active);
            }
            float flare = ev != null ? ev.Flare : 0f;
            if (Settings.Current.reduceFlashing) flare *= 0.4f;
            _flare.style.opacity = flare;

            // marker for an event find (fallen satellite)
            Vector2 p = default; bool behind = true;
            bool mark = ev != null && ev.Marker.HasValue && sc.Pip && ToPanel(ev.Marker.Value + sc.Pip.Up * 1.6f, out p, out behind) && !behind;
            UIKit.Show(_eventMarker, mark);
            if (mark)
            {
                _eventMarker.style.left = p.x - 40; _eventMarker.style.top = p.y - 24; _eventMarker.style.width = 80;
                _eventMarkerText.text = $"SPROUT-1 {Vector3.Distance(sc.Pip.transform.position, ev.Marker.Value):0}m";
            }
        }

        void UpdateCurioPings(ShiftController sc)
        {
            var f = sc.Finds;
            int n = 0, m = 0;
            if (f != null && f.PingAge < 12f && sc.Pip)
            {
                float alpha = Mathf.Clamp01((12f - f.PingAge) / 2f);
                var pip = sc.Pip; var cam = game.Cam;
                var up = pip.Up;
                var fwd = Vector3.ProjectOnPlane(cam.transform.forward, up).normalized;
                var right = Vector3.Cross(up, fwd);
                float range = Mathf.Max(20f, S.ScannerRange);
                foreach (var w in f.Pings)
                {
                    // radar: a big gold dot
                    var d = w - pip.transform.position;
                    var v = new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd)) / range * 99f;
                    if (v.magnitude > 93f) v = v.normalized * 93f;
                    var dot = n < _curioDots.Count ? _curioDots[n] : AddCurioDot();
                    dot.style.left = 105 + v.x - 7; dot.style.top = 105 - v.y - 7;
                    dot.style.opacity = alpha;
                    UIKit.Show(dot, true);
                    n++;
                    // world: "CURIO 12m" label (buried ones say how deep to dig)
                    if (ToPanel(w, out var p, out bool behind) && !behind)
                    {
                        var l = m < _curioLabels.Count ? _curioLabels[m] : NewCurioLabel();
                        float depth = Vector3.Dot(pip.transform.position - w, up);
                        l.text = depth > 1.5f ? $"CURIO  {depth:0}m down" : $"CURIO  {d.magnitude:0}m";
                        l.style.left = p.x - 70; l.style.top = p.y - 12;
                        l.style.opacity = alpha;
                        UIKit.Show(l, true);
                        m++;
                    }
                }
            }
            for (int i = n; i < _curioDots.Count; i++) UIKit.Show(_curioDots[i], false);
            for (int i = m; i < _curioLabels.Count; i++) UIKit.Show(_curioLabels[i], false);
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
            var l = Text("", "small", root, true);
            l.style.position = Position.Absolute; l.style.width = 120; l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.pickingMode = PickingMode.Ignore;
            _blipLabels.Add(l);
            return l;
        }

        void OnPopup(Vector3 world, string text, Color c)
        {
            var l = Text(text, "h3", root, true);
            l.style.position = Position.Absolute; l.style.width = 240; l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.color = c;
            l.pickingMode = PickingMode.Ignore;
            _livePopups.Add((l, world, Time.time));
            if (_livePopups.Count > 12) { _livePopups[0].el.RemoveFromHierarchy(); _livePopups.RemoveAt(0); }
        }

        void UpdatePopups()
        {
            for (int i = _livePopups.Count - 1; i >= 0; i--)
            {
                var (el, w, born) = _livePopups[i];
                float age = Time.time - born;
                if (age > 1.3f) { el.RemoveFromHierarchy(); _livePopups.RemoveAt(i); continue; }
                if (!ToPanel(w, out var p, out bool behind) || behind) { UIKit.Show(el, false); continue; }
                UIKit.Show(el, true);
                var size = root.layout.size;
                if (!float.IsNaN(size.x) && size.x > 400)
                {
                    float mx = Mathf.Min(Mathf.Max(size.x * 0.29f, 300f), size.x * 0.5f);
                    p.x = Mathf.Clamp(p.x, mx, size.x - mx);
                    p.y = Mathf.Clamp(p.y, Mathf.Max(250f, _stack.layout.yMax + 50f), size.y - 250f);
                }
                el.style.left = p.x - 120; el.style.top = p.y - 30 - age * 50f;
                el.style.opacity = Mathf.Clamp01((1.3f - age) / 0.4f);
                el.style.scale = new Scale(Vector3.one * (age < 0.12f ? Mathf.Lerp(0.6f, 1.15f, age / 0.12f) : 1f));
            }
        }

        void OnCallout(string text, Color c)
        {
            for (int i = 0; i < _liveCallouts.Count; i++)
                if (_liveCallouts[i].el.text == text) { _liveCallouts[i] = (_liveCallouts[i].el, Time.time); return; }
            var l = Text(text, "callout", _callouts, true);
            l.style.color = c;
            l.pickingMode = PickingMode.Ignore;
            _liveCallouts.Add((l, Time.time));
            if (_liveCallouts.Count > 2) { _liveCallouts[0].el.RemoveFromHierarchy(); _liveCallouts.RemoveAt(0); }
        }

        void UpdateCallouts()
        {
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
