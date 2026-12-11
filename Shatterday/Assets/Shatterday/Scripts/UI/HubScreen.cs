using System;
using System.Collections.Generic;
using System.Linq;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Game;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.UIElements;
using static Shatterday.UI.UIKit;

namespace Shatterday.UI
{
    /// <summary>The Turnip: top bar, Clover's requests, daily rituals, stations and the big LAUNCH button.</summary>
    public class HubScreen : UIScreen
    {
        Label _day, _daySub, _odo, _money, _stock;
        VisualElement[] _crackPips, _crackFill;
        VisualElement _goal, _goalFill; Label _goalName, _goalText;
        VisualElement _requests, _rituals, _stations, _bubble, _left, _right, _today;
        Label _todayReq, _todayBoost;
        Label _bubbleText; Image _bubblePortrait;
        float _bubbleUntil;
        VisualElement _modal, _modalBody, _modalTabs;
        Label _modalTitle, _modalMoney;
        string _station, _tab;
        readonly Dictionary<string, Button> _stationBtns = new Dictionary<string, Button>();
        Button _launchBtn;
        VisualElement _coach; Label _coachText;
        float _coachTimer; string _coachStation;
        long _shownMoney = -1;

        static readonly (string id, string label, string sub)[] Stations =
        {
            ("trade", "Trade Post", "sell ore"), ("workbench", "Workbench", "tools · poppers"), ("suit", "Suit Closet", "air · jetpack · bungee"),
            ("teacup", "Teacup", "cargo · landing"), ("garden", "Garden Deck", "cannons"), ("buddies", "Buddy Hutch", "helpers"),
            ("curios", "Curios", "collection"), ("log", "Logbook", "stats · awards"),
        };

        public HubScreen(GameRoot g, VisualElement parent) : base(g, parent, "hub")
        {
            Build();
            AudioManager.Subtitle += (speaker, text) =>
            {
                if (!Visible) return;
                _bubblePortrait.image = Resources.Load<Texture2D>("UI/portrait_" + speaker);
                _bubbleText.text = text;
                _bubble.EnableInClassList("left", _station != null);
                UIKit.Show(_bubble, _modal == null || _station != null);
                _bubbleUntil = Time.unscaledTime + Mathf.Clamp(text.Length * 0.07f, 3f, 10f);
            };
            g.Session.MoneyChanged += () => { if (Visible) RefreshTop(); };
        }

        void Build()
        {
            // ── top bar: four equal stat chips and a menu button, one row, never overlapping ──
            var top = El("hub-topbar", root);
            var c1 = El("stat", top);
            _day = Text("", "stat-title", c1, true);
            _daySub = Text("", "stat-sub", c1);
            var c2 = El("stat", top);
            // the cracks: the one progress metric (pass 103). "0.034% gone" beside them and "next crack in 337 m³"
            // under them were three numbers for one goal, and the tiny % read as "it never shrinks" (eval20 fun critic)
            _odo = Text("", "stat-title", c2, true);
            // the headline goal: the Grumble's cracks, one pip each, the next one filling as you dig
            var pips = El("crack-pips", c2);
            _crackPips = new VisualElement[Shatterday.Visual.GrumbleCracks.Thresholds.Length];
            _crackFill = new VisualElement[_crackPips.Length];
            for (int i = 0; i < _crackPips.Length; i++)
            {
                _crackPips[i] = El("crack-pip", pips);
                _crackFill[i] = El("crack-pip-fill", _crackPips[i]);
            }
            var c3 = El("stat", top);
            _money = Text("", "stat-title gold", c3, true);
            _stock = Text("", "stat-sub", c3);
            // savings goal: the next tool is the big milestone, so keep it in sight
            _goal = El("stat goal", top);
            _goalName = Text("", "stat-sub strong", _goal, true);
            var (gb, gf) = Bar("goal-bar", "orange", _goal);
            _goalFill = gf;
            _goalText = Text("", "stat-sub", _goal);
            _goal.RegisterCallback<ClickEvent>(_ => OpenStation(_goalStation ?? "workbench"));
            Btn("Menu", OpenMenu, "menu-btn", top);

            // ── today's picks: Clover's request and the morning boost are chosen in the plan that LAUNCH opens.
            // Six cards down the sides turned the room into wallpaper ("the hub HUD covers about half the screen",
            // eval14); the room keeps a small reminder of what's picked, which reopens the plan ──
            _today = El("today-pill col", root);
            _today.RegisterCallback<ClickEvent>(_ => OpenPlan(false));
            Text("TODAY", "side-title", _today, true);
            _todayReq = Text("", "mini-sub", _today);
            _todayBoost = Text("", "mini-sub", _today);
            UIKit.Show(_today, false);

            // ── Clover's speech: a dialogue box above the dock ──
            _bubble = El("hub-bubble", root);
            _bubble.pickingMode = PickingMode.Ignore;
            _bubblePortrait = new Image { scaleMode = ScaleMode.ScaleToFit };
            _bubblePortrait.AddToClassList("bubble-portrait");
            _bubble.Add(_bubblePortrait);
            _bubbleText = Text("", "bubble-text", _bubble);
            UIKit.Show(_bubble, false);

            // ── station dock ──
            _stations = El("hub-dock", root);
            foreach (var (id, label, sub) in Stations)
            {
                var sid = id;
                var b = Btn("", () => { if (_station == sid) CloseModal(); else OpenStation(sid); }, "station-btn", _stations);
                Text(label, "station-name", b, true).pickingMode = PickingMode.Ignore;
                Text(sub, "station-sub", b).pickingMode = PickingMode.Ignore;
                El("badge-dot", b).pickingMode = PickingMode.Ignore;
                _stationBtns[id] = b;
            }
            var launch = Btn("", OnLaunch, "station-btn launch", _stations);
            _launchBtn = launch;
            Text("LAUNCH!", "station-name", launch, true).pickingMode = PickingMode.Ignore;
            Text("start today's shift", "station-sub", launch).pickingMode = PickingMode.Ignore;

            // first-timer tip, floating just above the dock
            _coach = El("hub-coach row", root);
            _coach.pickingMode = PickingMode.Ignore;
            Text("TIP", "coach-chip", _coach, true);
            _coachText = Text("", "coach-text", _coach);
            UIKit.Show(_coach, false);
        }

        void UpdateCoach()
        {
            _coachTimer -= Time.unscaledDeltaTime;
            if (_coachTimer <= 0f)
            {
                _coachTimer = 0.25f;
                // one voice at a time: the tip waits until Clover's speech bubble has gone
                bool talking = _bubble != null && _bubble.resolvedStyle.display == DisplayStyle.Flex && Time.unscaledTime < _bubbleUntil;
                var tip = _modal == null && !talking ? Coach.HubTip(S) : null;
                UIKit.Show(_coach, tip != null);
                if (tip != null) _coachText.text = tip.text;
                _coachStation = tip?.station;
                foreach (var kv in _stationBtns)
                {
                    kv.Value.EnableInClassList("coach", kv.Key == _coachStation);
                    if (kv.Key == _coachStation) UIKit.Show(kv.Value, true);   // a tip never points at a hidden button
                }
                _launchBtn?.EnableInClassList("coach", _coachStation == "launch");
            }
            // gentle pulse on the highlighted button
            float k = 1f + Mathf.Sin(Time.unscaledTime * 5f) * 0.035f;
            foreach (var kv in _stationBtns) kv.Value.style.scale = kv.Key == _coachStation ? new Scale(new Vector3(k, k, 1f)) : new Scale(Vector3.one);
            if (_launchBtn != null) _launchBtn.style.scale = _coachStation == "launch" ? new Scale(new Vector3(k, k, 1f)) : new Scale(Vector3.one);
        }

        void OpenMenu()
        {
            CloseModal();
            var back = El("modal-backdrop", root);
            back.pickingMode = PickingMode.Position;
            var p = El("panel col menu-panel", back);
            Text("The Turnip", "h2", p, true).style.marginBottom = 8;
            Btn("Back to the Turnip", () => back.RemoveFromHierarchy(), "btn big teal", p);
            Btn("Settings", () => SettingsPanel.Open(root, p), "btn ghost", p);
            Btn("Save & quit to title", () => { back.RemoveFromHierarchy(); game.SaveNow(); game.ShowTitle(); }, "btn ghost", p);
        }

        public override void Show(bool show)
        {
            base.Show(show);
            if (!show) { CloseModal(); Cinematic(false); }
        }

        /// <summary>Fold the side panels and the speech box away while the camera looks up at the face
        /// (a new crack opening), so the panels don't cover the thing you're meant to watch.</summary>
        public void Cinematic(bool on)
        {
            _cinematic = on;
            RefreshToday();
            if (_bubble != null) _bubble.style.visibility = on ? Visibility.Hidden : Visibility.Visible;
        }

        bool _cinematic;

        /// <summary>The small "today" reminder: what's picked, shown only on the open room (no station, no plan).</summary>
        void RefreshToday()
        {
            if (_today == null) return;
            var s = S.S;
            string req = s.activeRequest != null ? $"{s.activeRequest.text} · {Money(s.activeRequest.reward)}" : null;
            string boost = null;
            foreach (var r in S.RitualOffer()) if (s.ritualsToday.Contains(r.id)) { boost = r.name; break; }
            bool show = (req != null || boost != null) && _modal == null && !_cinematic;
            UIKit.Show(_today, show);
            if (!show) return;
            _todayReq.text = req ?? "No request picked";
            _todayBoost.text = boost ?? "No boost picked";
        }

        public void Greet(bool firstDay)
        {
            if (firstDay) Sfx.Say("clover.morning", true);
            else
            {
                // milestone lines beat the regular morning chatter
                float d = S.Destroyed01 * 100f;
                foreach (var m in new[] { 90, 75, 50, 25, 10 })
                {
                    if (d >= m && !S.S.HasFlag("ms" + m))
                    {
                        S.S.SetFlag("ms" + m);
                        Sfx.Say("grumble.milestone." + m, true);
                        return;
                    }
                }
                Sfx.Say("clover.morning", true);
            }
        }

        public void Refresh()
        {
            using var __probe = Telemetry.Watch("Hub.Refresh");
            RefreshTop();
            RefreshRequests();
            RefreshRituals();
            RefreshToday();
            RefreshBadges();
            if (_modal != null && _station != null) RenderStation();
        }

        static string Pct(float p) => (p >= 10f ? p.ToString("0") : p >= 1f ? p.ToString("0.0") : p >= 0.1f ? p.ToString("0.00") : p.ToString("0.000")) + "%";

        void RefreshTop()
        {
            var s = S.S;
            _day.text = (S.Diff.deadline ? $"Day {s.day} of {S.Data.days}" : $"Day {s.day}") + (s.ngPlus > 0 ? $"  ·  NG+{s.ngPlus}" : "");
            // pass 94: where the player's pace lands them (GameSession.ProjectedFinishDay), so the deadline has teeth
            int finish = S.ProjectedFinishDay();
            bool late = S.Diff.deadline && finish > S.Data.days;
            // (one short line: pass 93's day chip ellipsizes a long one; "Day 12 of 90" above already says what's left)
            _daySub.text = finish <= 0 || s.won
                ? (S.Diff.deadline ? $"{Mathf.Max(0, S.DaysLeft)} days until Shatterday" : "no deadline · dig at your own pace")
                : late ? $"Late! At this pace: day {finish}"
                : S.Diff.deadline ? $"At this pace: day {finish} of {S.Data.days}" : $"At this pace: done by day {finish}";
            _daySub.EnableInClassList("bad", S.Diff.deadline && (S.DaysLeft <= 10 || late));
            var th = Shatterday.Visual.GrumbleCracks.Thresholds;
            float dd = S.Destroyed01;
            int stage = Shatterday.Visual.GrumbleCracks.StageFor(dd);
            _odo.text = stage >= th.Length ? $"All {th.Length} cracks!" : $"{stage} of {th.Length} cracks";
            for (int i = 0; i < _crackPips.Length; i++)
            {
                float lo = i == 0 ? 0f : th[i - 1];
                float f = i < stage ? 1f : i == stage ? Mathf.Clamp01((dd - lo) / Mathf.Max(1e-7f, th[i] - lo)) : 0f;
                _crackPips[i].EnableInClassList("on", i < stage);
                _crackFill[i].style.width = Length.Percent(i < stage ? 0f : f * 100f);
            }
            _money.text = Money(s.money);
            long sv = S.StockValue();
            _stock.text = sv > 0 ? $"+ {Money(sv)} of ore to sell" : "no ore in storage";
            if (_modalMoney != null) _modalMoney.text = Money(s.money);
            _shownMoney = s.money;
            // the goal bar points at the nearest buy that changes how a day plays (a tool, a cannon or its slot, the
            // first helper), not always the next tool: after the drill that read "$181 of $15,000" for days (eval10)
            bool any = PickGoal(out string goal, out long price, out _goalStation);
            UIKit.Show(_goal, any);
            if (any)
            {
                bool ready = s.money >= price;
                // the ore in storage counts once it's sold: say so, as the shift report does ("you can buy it!"
                // over "$269 of $700" here read as the two screens disagreeing, eval19 d2_summary vs d3_hub)
                bool afterSale = !ready && sv > 0 && s.money + sv >= price;
                _goalName.text = goal;
                SetFill(_goalFill, price <= 0 ? 1f : s.money / (float)price);
                _goalText.text = ready ? "Ready! Tap to buy it" : afterSale ? $"{Money(s.money)} of {Money(price)} · yours after selling ore"
                    : $"{Money(s.money)} of {Money(price)}";
                _goal.EnableInClassList("affordable", ready);
            }
        }

        string _goalStation;

        bool PickGoal(out string label, out long price, out string station) => S.NextGoal(out label, out price, out station, out _, out _);

        void RefreshRequests()
        {
            if (_requests == null || _requests.panel == null) return;
            _requests.Clear();
            var s = S.S;
            for (int i = 0; i < s.offeredRequests.Count; i++)
            {
                var r = s.offeredRequests[i];
                bool active = s.activeRequest == r || (s.activeRequest != null && s.activeRequest.text == r.text && s.activeRequest.kind == r.kind);
                // once one is picked the others fold away: the room (and the Grumble) gets the screen back
                if (s.activeRequest != null && !active) continue;
                var card = El("mini-card" + (active ? " selected" : ""), _requests);
                var info = El("col grow", card);
                Text(r.text, "mini-title", info);
                Text($"{r.difficulty} · reward {Money(r.reward)}", "mini-sub", info);
                int idx = i;
                if (!active) Btn("Pick", () => { S.ChooseRequest(idx); Sfx.Say("clover.request_offered"); RefreshRequests(); }, "btn mini-btn teal", card);
                else Text("Picked", "mini-done", card, true);
            }
        }

        void RefreshRituals()
        {
            if (_rituals == null || _rituals.panel == null) return;
            _rituals.Clear();
            bool chosen = S.RitualChosenToday;
            foreach (var r in S.RitualOffer())
            {
                bool done = S.S.ritualsToday.Contains(r.id);
                if (chosen && !done) continue;
                var card = El("mini-card" + (done ? " done" : chosen ? " passed" : ""), _rituals);
                var info = El("col grow", card);
                Text(r.name, "mini-title strong", info, true);
                Text(r.desc, "mini-sub", info);
                var id = r.id;
                var sfx = string.IsNullOrEmpty(r.sfx) ? "upgrade_buy" : r.sfx;
                if (!chosen) Btn("Pick", () =>
                {
                    S.DoRitual(id);
                    Sfx.Play(sfx);
                    if (id == "tea") Sfx.Play("kettle_whistle", 0.5f);
                    RefreshRituals();
                }, "btn mini-btn", card);
                else if (done) Text("Today", "mini-done", card, true);
            }
        }

        void RefreshBadges()
        {
            foreach (var kv in _stationBtns)
            {
                kv.Value.EnableInClassList("badge", StationHasAffordable(kv.Key));
                kv.Value.EnableInClassList("active", kv.Key == _station);
                // a station joins the dock once there's something in it (or it's open, or a tip points at it)
                UIKit.Show(kv.Value, StationInUse(kv.Key) || kv.Key == _station || kv.Key == _coachStation);
            }
        }

        /// <summary>
        /// Whether a station has anything for the player yet. Day 1 opened on nine buttons and five panels round the
        /// room (eval19 02_hub, d1_hub); the Garden Deck, Buddy Hutch, Curios and Logbook now join the dock as they
        /// fill: the cannons from day 2 (or when one is the goal), the helpers once one unlocks, the curio shelf at
        /// the first find, the logbook after the first day.
        /// </summary>
        bool StationInUse(string id)
        {
            var s = S.S;
            switch (id)
            {
                case "garden": return s.day >= 2 || S.InstalledCannons().Any() || _goalStation == "garden";
                case "buddies": return S.Data.upgrades.Any(u => u.group == "buddies" && (S.Lv(u.id) > 0 || S.Requirement(u)));
                case "curios": return s.finds.Count > 0;
                case "log": return s.day >= 2;
            }
            return true;
        }

        bool StationHasAffordable(string id)
        {
            switch (id)
            {
                case "trade": return S.StockValue() > 0;
                case "workbench":
                    var nt = S.NextTool();
                    if (nt != null && S.S.money >= nt.price) return true;
                    return GroupAffordable("tools") || S.FittingOffer().Any(u => S.CanBuy(u) == BuyResult.Ok);
                case "suit": return GroupAffordable("suit");
                case "teacup": return GroupAffordable("teacup");
                case "buddies": return GroupAffordable("buddies");
                case "garden":
                    return (S.SlotPrice >= 0 && S.FreeSlot() < 0 && S.S.money >= S.SlotPrice) || (S.FreeSlot() >= 0 && S.Data.cannons.Any(c => S.CannonPrice(c.id) <= S.S.money));
            }
            return false;
        }

        bool GroupAffordable(string group) => S.Data.upgrades.Any(u => u.group == group && S.CanBuy(u) == BuyResult.Ok);

        public void Tick()
        {
            UpdateCoach();
            // (and while a centred modal is up: the day-1 plan reaches down to where the box sits; Clover is still heard)
            if (Time.unscaledTime > _bubbleUntil || (_modal != null && _station == null)) UIKit.Show(_bubble, false);
            if (_shownMoney != S.S.money) RefreshTop();
        }

        public void Back()
        {
            if (_modal != null) CloseModal();
        }

        void OnLaunch()
        {
            Coach.Complete(S, "launch");
            // anything still to pick for today? The plan comes first (its own LAUNCH goes straight out)
            bool req = S.S.offeredRequests.Count > 0 && S.S.activeRequest == null;
            bool boost = !S.RitualChosenToday && S.RitualOffer().Count > 0;
            if (req || boost) { OpenPlan(true); return; }
            LaunchNow();
        }

        void LaunchNow()
        {
            if (S.Lv("site_picker") > 0) { OpenSitePicker(); return; }
            game.Launch(S.AutoSite());
        }

        /// <summary>Today's plan: Clover's requests on the left, the morning boost on the right, LAUNCH under them.</summary>
        public void OpenPlan(bool launching = true)
        {
            Telemetry.Mark("hub", "plan");
            using var __probe = Telemetry.Watch("Hub.OpenPlan");
            // (taller on day 1, for the how-to-play card above LAUNCH)
            OpenModal("Today's plan", false, S.S.day <= 1 && launching ? 82f : 52f);
            _modalTabs.Clear();
            var cols = El("row plan-cols", _modalBody);
            _left = El("col plan-col", cols);
            Text("CLOVER'S REQUESTS", "side-title", _left, true);
            Text("Pick one for today's bonus", "side-hint", _left);
            _requests = El("col", _left);
            _right = El("col plan-col", cols);
            Text("MORNING BOOST", "side-title", _right, true);
            Text("Pick one for today's shift", "side-hint", _right);
            _rituals = El("col", _right);
            RefreshRequests();
            RefreshRituals();
            // day 1: how to play, here before the launch instead of over the first dig (pass 103)
            if (S.S.day <= 1 && launching)
            {
                var notes = El("plan-notes col", _modalBody);
                Text("BEFORE YOU GO", "side-title", notes, true);
                var c = Text(Coach.Controls(), "plan-notes-keys", notes);
                c.enableRichText = true;
                foreach (var n in Coach.FirstShiftNotes) Text("• " + n, "plan-notes-text", notes);
            }
            var foot = El("row plan-foot", _modalBody);
            if (launching) Btn("LAUNCH!", () => { CloseModal(); LaunchNow(); }, "btn big", foot);
            else Btn("Done", CloseModal, "btn teal big", foot);
            RefitSoon();
        }

        void OpenSitePicker()
        {
            OpenModal("Where shall we land?");
            _modalTabs.Clear();
            for (int i = 0; i < S.Data.sites.Length; i++)
            {
                var site = S.Data.sites[i];
                int idx = i;
                var card = El("card row", _modalBody);
                Text(site.name, "h3 grow", card, true);
                Btn("Land here", () => { CloseModal(); game.Launch(idx); }, idx == S.S.site ? "btn teal" : "btn", card);
            }
            RefitSoon();
        }

        // ─────────────────────────── modal plumbing ───────────────────────────
        void OpenModal(string title, bool side = false, float heightPct = 86f)
        {
            CloseModal();
            VisualElement panel;
            if (side)
            {
                // station panel docks on the right between the top bar and the dock; the 3D station stays visible
                _modal = panel = El("panel col station-panel", root);
                _modal.pickingMode = PickingMode.Position;
            }
            else
            {
                _modal = El("modal-backdrop", root);
                _modal.pickingMode = PickingMode.Position;
                panel = El("panel modal col", _modal);
                panel.style.height = Length.Percent(heightPct);
            }
            var head = El("row modal-head", panel);
            _modalTitle = Text(title, "h2 grow", head, true);
            _modalMoney = Text(Money(S.S.money), "h3 gold", head, true);
            _modalMoney.style.marginRight = 12;
            Btn("Close", CloseModal, "btn ghost small-btn", head);
            _modalTabs = El("row tabs", panel);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("scroll");
            panel.Add(scroll);
            _modalBody = scroll.contentContainer;
            // a list that scrolls fades out at the bottom, over a "more below" chevron (pass 103, eval20 visual critic:
            // lists "cut off mid-row with no scroll cue"). Not text, so it never reads as words over the rows
            _fade = new VisualElement { pickingMode = PickingMode.Ignore };
            _fade.AddToClassList("scroll-fade");
            _fade.style.backgroundImage = FadeTexture();
            var chev = new VisualElement { pickingMode = PickingMode.Ignore };
            chev.AddToClassList("scroll-cue");
            _fade.Add(chev);
            scroll.hierarchy.Add(_fade);
            UIKit.Show(_fade, false);
            scroll.verticalScroller.valueChanged += _ => UpdateFade();
            // sized to what's in it: a fixed full-height panel was mostly empty (eval18 d1_garden, 02b_trade)
            _fitPanel = panel; _fitScroll = scroll; _fitSide = side; _fitPct = heightPct;
            _modalBody.RegisterCallback<GeometryChangedEvent>(_ => FitPanel());
            panel.RegisterCallback<GeometryChangedEvent>(_ => FitPanel());
        }

        VisualElement _fitPanel, _fade; ScrollView _fitScroll; bool _fitSide; float _fitPct;
        const float Peek = 30f;   // how much of the next row shows under the fade when a list scrolls

        static Texture2D _fadeTex;
        /// <summary>Clear at the top to the panel's own colour at the bottom.</summary>
        static Texture2D FadeTexture()
        {
            if (_fadeTex) return _fadeTex;
            _fadeTex = new Texture2D(1, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var panel = new Color32(36, 28, 58, 255);
            for (int y = 0; y < 32; y++)
            {
                float k = 1f - y / 31f;   // row 0 is the bottom
                _fadeTex.SetPixel(0, y, new Color32(panel.r, panel.g, panel.b, (byte)(255 * Mathf.SmoothStep(0f, 1f, k))));
            }
            _fadeTex.Apply(false, true);
            return _fadeTex;
        }

        void UpdateFade()
        {
            var sv = _fitScroll;
            if (sv == null || _fade == null) return;
            float content = sv.contentContainer.layout.height, view = sv.contentViewport.layout.height;
            bool more = !float.IsNaN(content) && !float.IsNaN(view) && content - view - sv.scrollOffset.y > 6f;
            UIKit.Show(_fade, more);
        }

        /// <summary>The lowest row edge at or above <paramref name="limit"/> in the list: the bottoms of its rows, and
        /// of the cards inside a tall group.</summary>
        static float RowEdge(VisualElement body, float limit)
        {
            float best = 0f;
            for (int i = 0; i < body.childCount; i++)
            {
                var c = body[i];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                var l = c.layout;
                float bottom = l.yMax + c.resolvedStyle.marginBottom;
                if (bottom <= limit) { best = Mathf.Max(best, bottom); continue; }
                if (l.yMin >= limit) break;
                // a group straddling the line: its own rows count
                for (int j = 0; j < c.childCount; j++)
                {
                    var cc = c[j];
                    if (cc.resolvedStyle.display == DisplayStyle.None) continue;
                    float b2 = l.yMin + cc.layout.yMax + cc.resolvedStyle.marginBottom;
                    if (b2 <= limit) best = Mathf.Max(best, b2);
                }
            }
            return best;
        }

        /// <summary>Refit over the next few frames: a rebuilt list doesn't always resize the scroll container.</summary>
        void RefitSoon() => _fitPanel?.schedule.Execute(FitPanel).Every(16).ForDuration(250);

        /// <summary>
        /// Fits the open panel's height to its content, up to the room it has: a station panel between the top bar
        /// and the dock, a centred modal up to its old fixed share of the screen. Longer lists still scroll.
        /// </summary>
        void FitPanel()
        {
            var panel = _fitPanel; var sv = _fitScroll;
            if (panel == null || sv == null || panel.panel == null || _modal == null) return;
            float rootH = root.layout.height;
            if (float.IsNaN(rootH) || rootH < 100f) return;
            // the content's natural height: the bottom of its last child (the viewport may stretch the container)
            var body = sv.contentContainer;
            float content = 0f;
            for (int i = 0; i < body.childCount; i++)
            {
                var c = body[i];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                var l = c.layout;
                if (float.IsNaN(l.yMax)) return;
                content = Mathf.Max(content, l.yMax + c.resolvedStyle.marginBottom);
            }
            content += body.resolvedStyle.paddingBottom;
            float svH = sv.layout.height, pH = panel.layout.height;
            if (float.IsNaN(svH) || float.IsNaN(pH)) return;
            float chrome = pH - svH;   // the header, tabs, padding and border around the list
            float max = _fitSide ? rootH - 98f - 116f : rootH * _fitPct / 100f;
            float want = Mathf.Clamp(chrome + content + 2f, Mathf.Min(220f, max), max);
            // a list that scrolls ends on a whole row and a short peek of the next under the fade, never mid-row
            if (chrome + content + 2f > max)
            {
                float edge = RowEdge(body, max - chrome - 2f - Peek);
                if (edge > 120f) want = chrome + edge + Peek + 2f;
            }
            UpdateFade();
            if (Mathf.Abs(want - pH) < 1.5f) return;
            if (_fitSide) panel.style.bottom = StyleKeyword.Auto;
            panel.style.height = want;
        }

        public void CloseModal()
        {
            if (_modal == null) return;
            Telemetry.Mark("hub", "close");
            using var __probe = Telemetry.Watch("Hub.CloseModal");
            _modal.RemoveFromHierarchy();
            _modal = null; _modalMoney = null;
            _fitPanel = null; _fitScroll = null; _fade = null;
            if (_station != null && Visible) game.FocusStation(null);
            _station = null;
            Toasts.Dock(Toasts.Anchor.HubCenter);
            if (Visible) { RefreshBadges(); RefreshTop(); RefreshToday(); }
        }

        public void OpenStation(string id)
        {
            Telemetry.Mark("hub", "open " + id);
            using var __probe = Telemetry.Watch("Hub.OpenStation " + id);
            var label = Stations.First(s => s.id == id).label;
            OpenModal(label, true);
            _station = id;
            Coach.StationOpened(S, id);
            // the station prop is framed on the left, so clear the room's reminder and the speech box away
            UIKit.Show(_today, false);
            UIKit.Show(_bubble, false);
            Toasts.Dock(Toasts.Anchor.HubLeft);
            RefreshBadges();
            game.FocusStation(id);
            _tab = null;
            if (id == "trade") Sfx.Say("mossby.greet");
            RenderStation();
        }

        void Tabs(params (string id, string label)[] tabs) => Tabs(null, tabs);

        /// <param name="deal">Which tabs hold something affordable. They get the station's green dot, and a
        /// station opens on the first of them: a lit Workbench dot that opened on a Tools page where nothing
        /// was affordable (the deal was under "Tool upgrades") read as a bug.</param>
        void Tabs(Func<string, bool> deal, params (string id, string label)[] tabs)
        {
            _modalTabs.Clear();
            if (_tab == null || tabs.All(t => t.id != _tab))
            {
                _tab = tabs[0].id;
                if (deal != null && !deal(_tab))
                    foreach (var t in tabs) if (deal(t.id)) { _tab = t.id; break; }
            }
            if (tabs.Length < 2) return;
            foreach (var (id, label) in tabs)
            {
                var tid = id;
                // the dot sits beside the button in a wrapper: a button with a child element stops sizing to its
                // text, and the dotted tabs collapsed into one smear of labels (eval13 02c_workbench)
                var wrap = El("tab-wrap", _modalTabs);
                var b = Btn(label, () => { _tab = tid; RenderStation(); }, "btn tab small-btn", wrap);
                b.EnableInClassList("active", id == _tab);
                if (deal != null && deal(id)) { wrap.AddToClassList("badge"); El("badge-dot", wrap).pickingMode = PickingMode.Ignore; }
            }
        }

        void RenderStation()
        {
            if (_modal == null || _station == null) return;
            float scroll = 0;
            var sv = _modalBody.parent?.parent as ScrollView;
            if (sv != null) scroll = sv.scrollOffset.y;
            _modalBody.Clear();
            _modalMoney.text = Money(S.S.money);
            switch (_station)
            {
                case "trade": RenderTrade(); break;
                case "workbench": RenderWorkbench(); break;
                case "suit": Tabs(("suit", "Suit")); Group("suit"); break;
                case "teacup": Tabs(("teacup", "Teacup")); Group("teacup"); break;
                case "buddies": Tabs(("buddies", "Buddies")); Group("buddies"); break;
                case "garden": RenderGarden(); break;
                case "curios": RenderCurios(); break;
                case "log": RenderLog(); break;
            }
            if (sv != null) sv.schedule.Execute(() => sv.scrollOffset = new Vector2(0, scroll));
            RefitSoon();
        }

        void Bought(BuyResult r, string what = null)
        {
            switch (r)
            {
                case BuyResult.Ok: Sfx.Play("upgrade_buy"); if (what != null) Toasts.Push("Bought!", what); break;
                case BuyResult.TooPoor: Sfx.Play("cant_afford"); if (_station == "trade" || UnityEngine.Random.value < 0.3f) Sfx.Say("mossby.cant_afford"); break;
                case BuyResult.NoSlot: Sfx.Play("cant_afford"); Toasts.Push("No free slot", "Open a Garden Deck slot first.", "warn"); break;
                default: Sfx.Play("cant_afford"); break;
            }
            RefreshTop();
            RenderStation();
        }

        // ─────────────────────────── stations ───────────────────────────
        void RenderTrade()
        {
            // the market tab waits until something in it unlocks (Polish comes with the drill): a day-1 tab of locked
            // cards read as clutter (eval16: "hide hub tabs until they unlock")
            bool market = S.Data.upgrades.Any(u => u.group == "market" && S.Requirement(u));
            if (market) Tabs(t => t == "sell" ? S.StockValue() > 0 : GroupAffordable("market"), ("sell", "Sell ore"), ("market", "Market upgrades"));
            else Tabs(("sell", "Sell ore"));
            if (_tab == "market") { Group("market"); return; }
            var top = El("row", _modalBody);
            long all = S.StockValue();
            var board = Text("Mossby's price board", "h3 gold grow", top, true);
            board.style.marginLeft = 4;
            var sellAll = Btn(all > 0 ? $"Sell everything  {Money(all)}" : "Nothing to sell", () =>
            {
                long got = S.SellAll();
                if (got > 0) Coach.Complete(S, "sell");
                if (got > 0) { Sfx.Play("sell_coins_cascade"); game.Diorama.Celebrate(); if (got >= 10000) Sfx.Say("mossby.big_sale"); }
                RefreshTop(); RenderStation();
            }, "btn teal", top);
            sellAll.SetEnabled(all > 0);
            // the explanation on its own line under the button: in the row beside it the wrapped text still sized
            // the row to one long line and pushed the panel into a sideways scroll
            var hint = Text("Prices drift every day (▲ up, ▼ down) and dip when you sell a lot of one ore. They recover overnight.", "small", _modalBody);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginLeft = 4; hint.style.marginBottom = 4;

            // Mossby's price board, cheapest first: every ore found so far, then the next few still to find, so the
            // ladder a new ore climbs is on the wall (eval16: "NEW ORE! Frostcandy pays $2, less than Pebblite")
            int peb = S.Data.OreIndex("pebblite");
            float basis = peb >= 0 ? Mathf.Max(0.01f, S.Data.ores[peb].usual) : 1f;
            int teasers = 0;
            foreach (int i in Enumerable.Range(0, S.OreCount).OrderBy(k => S.Data.ores[k].usual))
            {
                var o = S.Data.ores[i];
                float stock = S.S.oreStock[i];
                bool seen = S.S.seenOres.Contains(o.id);
                string ladder = i == peb ? "" : $" · ×{o.usual / basis:0.#} Pebblite";
                if (!seen && stock <= 0)
                {
                    if (teasers++ >= 3) continue;
                    var lc = El("card row locked", _modalBody);
                    var lsw = El(null, lc);
                    lsw.style.width = 22; lsw.style.height = 22; lsw.style.marginRight = 10;
                    lsw.style.backgroundColor = new Color(0.45f, 0.42f, 0.52f);
                    lsw.style.borderTopLeftRadius = lsw.style.borderTopRightRadius = lsw.style.borderBottomLeftRadius = lsw.style.borderBottomRightRadius = 6;
                    var li = El("col grow", lc);
                    Text($"{o.name} · not found yet", "h3", li, true);
                    byte mat = S.MaterialOfOre(i);
                    int hard = VoxelMaterials.Get(mat).hardness;
                    var cutter = S.Data.tools.FirstOrDefault(t => t.tier >= hard);
                    // where to look: the three cheapest ores live in the crust, the rest further down (AsteroidGenerator)
                    string where = hard > S.ToolTier && cutter != null ? $"cut it with the {cutter.name}" : i < 3 ? "in the crust, near any pad" : "deeper down";
                    Text($"usually {GameSession.PriceText(o.usual * S.Diff.priceMul)} each{ladder} · {where}", "tiny", li);
                    continue;
                }
                var card = El("card row", _modalBody);
                var sw = El(null, card);
                sw.style.width = 22; sw.style.height = 22; sw.style.marginRight = 10;
                sw.style.backgroundColor = VoxelMaterials.DisplayColor(S.MaterialOfOre(i));
                sw.style.borderTopLeftRadius = sw.style.borderTopRightRadius = sw.style.borderBottomLeftRadius = sw.style.borderBottomRightRadius = 6;
                var info = El("col grow", card);
                Text(o.name, "h3", info, true);
                var m = S.S.market[i];
                string trend = m.lastChange > 0.005f ? $"▲ {m.lastChange * 100:0}%" : m.lastChange < -0.005f ? $"▼ {-m.lastChange * 100:0}%" : "steady";
                // written the way the crosshair and the NEW ORE! card write it ("$11 ▼"): one price, said one way
                var tl = Text($"{GameSession.PriceText(S.Price(i))} each today ({trend}) · usual {GameSession.PriceText(o.usual * S.Diff.priceMul)}{ladder}", "tiny", info);
                tl.style.color = m.lastChange > 0.005f ? new Color(0.48f, 0.89f, 0.55f) : m.lastChange < -0.005f ? new Color(1f, 0.42f, 0.48f) : new Color(0.96f, 0.94f, 0.89f, 0.65f);
                Text(Units(stock), "h3", card, true).style.marginRight = 10;
                int ore = i;
                if (stock >= 1)
                {
                    float q = Mathf.Max(1, Mathf.Floor(stock * 0.25f));
                    Btn($"Sell {q:0}\n{Money(S.QuoteSell(ore, q))}", () => SellSome(ore, q), "btn small-btn ghost", card);
                    Btn($"Sell all\n{Money(S.QuoteSell(ore, stock))}", () => SellSome(ore, S.S.oreStock[ore]), "btn small-btn", card);
                }
            }
        }

        void SellSome(int ore, float qty)
        {
            long got = S.Sell(ore, qty);
            if (got > 0) Coach.Complete(S, "sell");
            if (got > 0) { Sfx.Play("cash_register"); game.Diorama.Celebrate(); if (got >= 10000) Sfx.Say("mossby.big_sale"); }
            RefreshTop(); RenderStation();
        }

        void RenderWorkbench()
        {
            // two tabs: the tool upgrades moved under the tools (eval16 d5_workbench showed the Drill, then a $15,000
            // Laser against a $619 purse, with the $700-$8,000 steps between them hidden in a second tab)
            Tabs(t => t == "tools" && ((S.NextTool() is ToolDef nt && S.S.money >= nt.price) || S.FittingOffer().Any(u => S.CanBuy(u) == BuyResult.Ok)),
                ("tools", "Tools"), ("poppers", "Poppers"));
            if (_tab == "poppers") { RenderPoppers(); return; }
            var cur = S.CurrentTool;
            var next = S.NextTool();
            float rateNow = Rate(cur);

            FittingRow();

            Section("In hand");
            var hand = El("card row selected", _modalBody);
            var hi = El("col grow", hand);
            Text($"{cur.name}  · tier {cur.tier}", "h3", hi, true);
            Text($"{cur.how} · {Hits(cur)} · reach {cur.reach:0} m · digs {rateNow:0.#} m³/s", "tiny", hi);
            Text("Equipped", "h3 teal", hand, true);

            if (next != null)
            {
                bool can = S.S.money >= next.price;
                Section("Next tool");
                var card = El("card row" + (can ? " affordable" : ""), _modalBody);
                var info = El("col grow", card);
                Text($"{next.name}  · tier {next.tier}", "h3", info, true);
                var d = Text(next.desc, "small", info); d.style.whiteSpace = WhiteSpace.Normal;
                float rateNext = Rate(next);
                string reach = Mathf.RoundToInt(next.reach) != Mathf.RoundToInt(cur.reach) ? $" · reach {cur.reach:0} → {next.reach:0} m" : "";
                float ratio = rateNext / Mathf.Max(0.01f, rateNow);
                string speed = ratio >= 1.15f ? $" ({ratio:0.#}× faster)" : "";
                Text($"{next.how} · digs {rateNow:0.#} → {rateNext:0.#} m³/s{speed}{reach}", "tiny teal", info);
                if (!can) Text($"{Money(S.S.money)} of {Money(next.price)} saved", "tiny", info);
                var tid = next.id; var tname = next.name;
                Btn(Money(next.price), () =>
                {
                    float before = Rate(S.CurrentTool);
                    var r = S.BuyTool(tid);
                    if (r == BuyResult.Ok)
                    {
                        var key = tid == "thumper_hammer" ? "hammer" : tid == "twirly_drill" ? "drill" : tid == "sunbeam_laser" ? "laser" : null;
                        if (key != null) Sfx.Say("clover.first_tool." + key, true);
                    }
                    Bought(r, $"{tname} · digs {before:0.#} → {Rate(S.CurrentTool):0.#} m³/s");
                }, "btn", card);
            }

            // the upgrades every tool shares, with the cheapest one flagged: from the drill to the laser there's
            // always a step in reach ($700 Lucky, $1,050 Oomph 2 ... $8,094 Swoosh 3)
            Section("Tool upgrades · for every tool");
            UpgradeDef step = null;
            if (next == null || S.S.money < next.price)
                foreach (var u in S.Data.upgrades.Where(u => u.group == "tools"))
                {
                    var st = S.CanBuy(u);
                    if (st != BuyResult.Ok && st != BuyResult.TooPoor) continue;
                    if (step == null || S.Price(u) < S.Price(step)) step = u;
                }
            // the flagged step leads the section so it sits right under the tools, not below the fold
            if (step != null) UpgradeCard(step, true);
            foreach (var u in S.Data.upgrades.Where(u => u.group == "tools" && u != step)) UpgradeCard(u);

            var old = S.Data.tools.Where(t => S.Owns(t.id) && t.id != cur.id).ToList();
            if (old.Count > 0)
            {
                Section("Old tools");
                foreach (var t in old)
                {
                    var row = El("card row owned", _modalBody);
                    var oi = El("col grow", row);
                    Text($"{t.name}  · tier {t.tier}", "h3", oi, true);
                    Text($"digs {Rate(t):0.#} m³/s · reach {t.reach:0} m", "tiny", oi);
                    var oid = t.id;
                    Btn("Equip", () => { S.S.currentTool = oid; Sfx.Play("upgrade_buy"); RenderStation(); }, "btn teal small-btn", row);
                }
            }
            int later = next == null ? 0 : S.Data.tools.Count(t => !S.Owns(t.id) && t.id != next.id);
            if (later > 0) Text(later == 1 ? "One more tool after that." : $"{later} more tools after that.", "tiny", _modalBody).style.marginTop = 6;
        }

        void Section(string label)
        {
            var h = Text(label, "small gold", _modalBody, true);
            h.style.marginTop = 8;
            h.style.marginLeft = 4;
        }

        /// <summary>Hits a second at full tilt (a Buzzy Saw spun up).</summary>
        float HitsPerSec(ToolDef t, string bump = null) => t.rate * t.SpinTop * (1 + (S.Lv("zip") + (bump == "zip" ? 1 : 0)) * S.Per("zip"));

        /// <summary>The hit rate for a tool card: "2.4 hits/s", or "1.3 → 3.0 hits/s as it spins up".</summary>
        string Hits(ToolDef t)
        {
            float top = HitsPerSec(t);
            return t.Spins ? $"{top * t.spinFrom / t.spinTo:0.#} → {top:0.#} hits/s as it spins up" : $"{top:0.#} hits/s";
        }

        /// <summary>m³ one hit takes out of soft rock, with the player's upgrades (one level up for <paramref name="bump"/>).</summary>
        float PerHit(ToolDef t, string bump = null) => Rate(t, bump) / Mathf.Max(0.01f, HitsPerSec(t, bump));

        // ───────────── the morning fitting (pass 94) ─────────────
        /// <summary>
        /// Clover's bench: three fittings a morning (a tool, a suit and a Teacup upgrade), and Pip takes one. It leads the
        /// Workbench, since it's the morning's decision; the Suit Closet and the Teacup list their ladders with the same
        /// rule ("Not on today's bench").
        /// </summary>
        void FittingRow()
        {
            var offer = S.FittingOffer();
            if (offer.Count == 0) return;
            bool fitted = S.FittedToday;
            // pass 104: once the morning's fitting is on, Clover will rush the others at ×3, then ×5 (eval20's
            // d5_workbench: $3,025 in hand and two $150-250 fittings "back on the shelf")
            int rushLeft = 0; foreach (var o in offer) if (!S.FittedTodayId(o.id) && S.Lv(o.id) < o.maxLevel) rushLeft++;
            Section(!fitted ? "Today's fitting · Clover fits one a morning at list price: pick one"
                  : rushLeft > 0 ? $"Today's fitting · done! A rush job on another costs ×{S.RushMul:0}"
                  : "Today's fittings · all done! Three new ones tomorrow");
            var row = El("row", _modalBody);
            row.style.flexWrap = Wrap.Wrap;
            row.style.alignItems = Align.Stretch;
            for (int i = 0; i < offer.Count; i++)
            {
                var u = offer[i];
                var st = S.CanBuy(u);
                bool mine = S.FittedTodayId(u.id);
                var card = El("card col" + (mine ? " selected" : st == BuyResult.Ok ? " affordable" : ""), row);
                card.style.flexGrow = 1; card.style.flexShrink = 1; card.style.flexBasis = 0; card.style.minWidth = 200;
                if (i < offer.Count - 1) card.style.marginRight = 8;
                Text(u.group == "tools" ? "TOOLS" : u.group == "suit" ? "SUIT" : "TEACUP", "tiny gold", card, true);
                Text(u.maxLevel > 1 ? $"{u.name} {S.Lv(u.id) + (mine ? 0 : 1)}" : u.name, "h3", card, true);
                var e = Text(mine ? u.desc : FitEffect(u), "small", card);
                e.style.whiteSpace = WhiteSpace.Normal;
                e.style.flexGrow = 1;
                if (mine) { Text(S.S.fittedId == u.id ? "Fitted today" : "Rushed today", "h3 teal", card, true); continue; }
                if (st == BuyResult.Maxed) { Text("MAX", "h3 teal", card, true); continue; }
                var id = u.id; var nm = u.name;
                var b = Btn(fitted ? $"Rush ×{S.RushMul:0} · {Money(S.Price(u))}" : Money(S.Price(u)), () =>
                {
                    string what = $"{nm}: {FitEffect(S.Data.Upgrade(id))}";
                    Bought(S.Buy(id), what);
                }, st == BuyResult.Ok ? "btn small-btn" : "btn small-btn ghost", card);
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 6;
            }
        }

        static string Num(float v) => v < 10f ? v.ToString("0.00") : v.ToString("0.#");

        /// <summary>What the next level of a fitting does, before → after, in numbers a shift feels.</summary>
        string FitEffect(UpgradeDef u)
        {
            float per = u.perLevel; int lv = S.Lv(u.id);
            var tool = S.CurrentTool;
            switch (u.id)
            {
                // (two decimals under 10 m³/s: +8% Zip on the pick read "digs 0.7 → 0.7", bot_f1 d2_workbench)
                case "oomph": case "swoosh": case "zip": return $"digs {Num(Rate(tool))} → {Num(Rate(tool, u.id))} m³/s";
                case "lucky": return $"triple hits {S.CritChance:P0} → {S.CritChance + per:P0}";
                case "tanks": return $"air {S.AirSeconds:0} → {S.AirSeconds + per * S.Diff.airMul:0} s a shift";
                case "puffpack": return $"jetpack {S.JetFuel:0.#} → {S.JetFuel + per * (1 + S.SetBonus("jetpack")):0.#} s";
                case "boots": return $"run and jump +{lv * per:P0} → +{(lv + 1) * per:P0}";
                case "sniffer": return $"scanner {S.ScannerRange:0} → {S.ScannerRange + per:0} m" + (lv == 0 ? ", names ores" : lv + 1 >= u.maxLevel ? ", finds curios" : "");
                case "bungee": return $"a reel up from 15 m: {S.BungeeAirCost(16f, 15f, lv):0} → {S.BungeeAirCost(16f, 15f, lv + 1):0} s of air";
                case "cargo": return $"pouch {S.CargoCapacity:0} → {S.CargoCapacity * per:0}";
                default: return u.desc;
            }
        }

        /// <summary>Dig speed for the Workbench cards. DigMath's closed form counts whole voxels around a grid-centred
        /// hit, so a +4.5% Swoosh that happens to cross a voxel shell read as "a hit 0.59 → 1.06 m³" (+80%) on a card
        /// that promises about +14%; real hits land off-grid and grow with r³, so the cards scale the tool's own radius
        /// that way. (EconomySim keeps the closed form, so the balance numbers don't move.)</summary>
        float Rate(ToolDef t, string bump = null)
        {
            int L(string id) => S.Lv(id) + (id == bump ? 1 : 0);
            float dmg = t.damage * (1 + L("oomph") * S.Per("oomph")) * (1 + S.SetBonus("damage")) * S.Diff.digMul;
            float grow = 1 + L("swoosh") * S.Per("swoosh");
            return DigMath.ShapeVolumePerHit(dmg * DigMath.DamageToDensity, t.radius, t.shape) * grow * grow * grow
                   * HitsPerSec(t, bump) * (t.kind == "swarm" ? 3f : 1f);
        }

        void RenderPoppers()
        {
            foreach (var p in S.Data.poppers)
            {
                int have = S.PopperCount(p.id), max = S.PopperMax(p.id);
                var card = El("card row" + (have >= max ? " owned" : S.S.money >= p.packPrice ? " affordable" : ""), _modalBody);
                var info = El("col grow", card);
                Text($"{p.name}  ({have}/{max})", "h3", info, true);
                var d = Text(p.desc, "small", info); d.style.whiteSpace = WhiteSpace.Normal;
                var pid = p.id;
                var b = Btn($"+{p.packSize} for {Money(p.packPrice)}", () => Bought(S.BuyPopperPack(pid)), "btn", card);
                b.SetEnabled(have < max);
            }
            var sep = Text("Popper upgrades", "h3", _modalBody, true); sep.style.marginTop = 10;
            Group("poppers_upgrades");
        }

        void Group(string group)
        {
            foreach (var u in S.Data.upgrades.Where(u => u.group == group)) UpgradeCard(u);
        }

        void UpgradeCard(UpgradeDef u, bool nextStep = false)
        {
            int lv = S.Lv(u.id);
            var state = S.CanBuy(u);
            string cls = state == BuyResult.Maxed ? " owned" : state == BuyResult.Ok ? " affordable" : state == BuyResult.Locked ? " locked" : "";
            var card = El("card row" + cls, _modalBody);
            var info = El("col grow", card);
            var head = El("row", info);
            Text(u.name, "h3", head, true);
            // the cheapest step on the Workbench, so the next thing to save for is never a $15,000 jump
            if (nextStep)
            {
                var tag = Text(state == BuyResult.Ok ? "NEXT STEP" : $"NEXT STEP · {Money(S.Price(u) - S.S.money)} to go", "tiny gold", head, true);
                tag.style.marginLeft = 10;
            }
            var d = Text(u.desc, "small", info); d.style.whiteSpace = WhiteSpace.Normal;
            if (u.maxLevel > 1) Pips(lv, Mathf.Min(u.maxLevel, 20), info);
            // what the next level does, in numbers you feel: a hit's bite and the dig speed for the tool upgrades,
            // triple-hit odds for Lucky
            var tool = S.CurrentTool;
            if (state != BuyResult.Maxed && state != BuyResult.Locked)
            {
                if (u.id == "oomph" || u.id == "swoosh")
                    Text($"a hit {PerHit(tool):0.##} → {PerHit(tool, u.id):0.##} m³ · digs {Rate(tool):0.#} → {Rate(tool, u.id):0.#} m³/s", "tiny teal", info);
                else if (u.id == "zip")
                    Text($"{HitsPerSec(tool):0.##} → {HitsPerSec(tool, u.id):0.##} hits/s · digs {Rate(tool):0.#} → {Rate(tool, u.id):0.#} m³/s", "tiny teal", info);
                else if (u.id == "lucky")
                    Text($"triple hits {S.CritChance:P0} → {S.CritChance + u.perLevel:P0}", "tiny teal", info);
            }
            if (state == BuyResult.Maxed) { Text(u.maxLevel > 1 ? "MAX" : "Owned", "h3 teal", card, true); return; }
            // one fitting a morning, from the three on Clover's bench (pass 94)
            if (state == BuyResult.NotToday || state == BuyResult.Fitted)
            {
                Text(state == BuyResult.NotToday ? "Not on today's bench" : S.S.fittedId == u.id ? "Fitted today" : "One fitting a morning", "tiny", card);
                return;
            }
            if (state == BuyResult.Locked)
            {
                Text((u.requires.StartsWith("tool:") ? "Unlocks with the " : "Needs ") + S.RequirementName(u), "tiny", card);
                return;
            }
            var id = u.id;
            Btn(Money(S.Price(u)), () =>
            {
                // the tool upgrades say what they changed, the felt number before and after (eval16: "upgrades are
                // bought but not felt")
                bool felt = id == "oomph" || id == "zip" || id == "swoosh";
                float before = felt ? Rate(S.CurrentTool) : 0f;
                var r = S.Buy(id);
                Bought(r, felt && r == BuyResult.Ok ? $"{u.name} {S.Lv(id)} · digs {before:0.#} → {Rate(S.CurrentTool):0.#} m³/s" : null);
            }, "btn", card);
        }

        void RenderGarden()
        {
            Tabs(t => t == "slots" ? S.SlotPrice >= 0 && S.FreeSlot() < 0 && S.S.money >= S.SlotPrice
                    : t == "cannons" ? S.FreeSlot() >= 0 && S.Data.cannons.Any(c => S.CannonPrice(c.id) <= S.S.money)
                    : GroupAffordable("garden_systems") || GroupAffordable("garden_upgrades"),
                ("slots", "Deck slots"), ("cannons", "Cannons"), ("systems", "Systems & upgrades"));
            if (_tab == "systems") { Group("garden_systems"); Group("garden_upgrades"); return; }
            if (_tab == "cannons")
            {
                var hint = Text("Cannons fire at the Grumble from the Turnip while Pip is out on a shift. Ore they knock loose is only kept with a Tractor Vine.", "small", _modalBody);
                hint.style.whiteSpace = WhiteSpace.Normal;
                foreach (var c in S.Data.cannons)
                {
                    long price = S.CannonPrice(c.id);
                    int copies = S.S.Count(S.S.cannonCopiesBought, c.id);
                    var card = El("card row" + (S.S.money >= price ? " affordable" : ""), _modalBody);
                    var info = El("col grow", card);
                    Text(c.name + (copies > 0 ? $"  ×{copies}" : ""), "h3", info, true);
                    var d = Text(c.desc, "small", info); d.style.whiteSpace = WhiteSpace.Normal;
                    Text($"blasts ~{DigMath.CannonRate(S, c):N0} m³/min · {c.radius:0.#} m craters", "tiny", info);
                    var cid = c.id;
                    Btn(Money(price), () => Bought(S.BuyCannon(cid), c.name), "btn", card);
                }
                return;
            }
            for (int i = 0; i < S.S.slots.Count; i++)
            {
                var id = S.S.slots[i];
                var card = El("card row", _modalBody);
                Text($"Slot {i + 1}", "h3", card, true).style.width = 90;
                if (string.IsNullOrEmpty(id))
                {
                    // an empty slot shows what would go in it, with the price (day 1 was "Slot 1 · empty" over a
                    // blank panel: nothing to want, eval15 d1_garden)
                    var first = S.Data.cannons.OrderBy(c => S.CannonPrice(c.id)).FirstOrDefault();
                    if (first == null) { Text("empty", "small grow", card); continue; }
                    long fp = S.CannonPrice(first.id);
                    var col = El("col grow", card);
                    Text($"Empty: room for a {first.name}", "h3", col, true);
                    var fd = Text($"{first.desc} Fires while Pip is out: about {DigMath.CannonRate(S, first):N0} m³ a minute.", "small", col);
                    fd.style.whiteSpace = WhiteSpace.Normal;
                    var fid = first.id;
                    Btn(Money(fp), () => Bought(S.BuyCannon(fid), first.name), S.S.money >= fp ? "btn" : "btn ghost", card);
                    continue;
                }
                var cdef = S.Data.Cannon(id);
                var udef = S.Data.Upgrade(id);
                Text(cdef != null ? cdef.name : udef != null ? udef.name : id, "h3 grow", card, true);
                int slot = i;
                if (cdef != null) Btn("Uninstall", () => { S.Uninstall(slot); RenderStation(); }, "btn small-btn ghost", card);
            }
            // (a second slot for sale while the first stands empty read as a trap: offer it once every slot is in use)
            if (S.SlotPrice >= 0 && S.FreeSlot() < 0)
                Btn($"Open slot {S.S.slots.Count + 1}  ·  {Money(S.SlotPrice)}", () => Bought(S.OpenSlot()), "btn", _modalBody);
            if (S.S.cannonStorage.Count > 0)
            {
                Text("In storage", "h3", _modalBody, true).style.marginTop = 10;
                foreach (var id in S.S.cannonStorage.ToList())
                {
                    var card = El("card row", _modalBody);
                    Text(S.Data.Cannon(id)?.name ?? id, "h3 grow", card, true);
                    var cid = id;
                    var b = Btn("Install", () => { S.InstallFromStorage(cid); RenderStation(); }, "btn small-btn teal", card);
                    b.SetEnabled(S.FreeSlot() >= 0);
                }
            }
        }

        void RenderCurios()
        {
            Text($"{S.S.finds.Count} of {Curios.TotalInSets + 1} curios found", "h3", _modalBody, true);
            foreach (var set in Curios.Sets)
            {
                int have = set.items.Count(c => S.S.finds.Contains(c.id));
                bool complete = have == set.items.Length;
                var card = El("card col" + (complete ? " owned" : ""), _modalBody);
                var head = El("row", card);
                Text(set.name, "h3 grow", head, true);
                Text($"{have}/{set.items.Length}", "h3", head, true);
                Text("Set bonus: " + set.bonusText, complete ? "small good" : "small", card);
                foreach (var c in set.items)
                {
                    bool found = S.S.finds.Contains(c.id);
                    var l = Text(found ? $"• {c.name} — {c.flavor}" : $"• ??? — {c.hint}", found ? "small" : "tiny", card);
                    l.style.whiteSpace = WhiteSpace.Normal;
                }
            }
        }

        void RenderLog()
        {
            Tabs(("stats", "Stats"), ("achievements", "Achievements"));
            var s = S.S;
            if (_tab == "achievements")
            {
                Text($"{Achievements.Count(s.achievements)} of {Achievements.All.Length} unlocked", "h3", _modalBody, true);
                foreach (var a in Achievements.All)
                {
                    bool got = s.achievements.Contains(a.id);
                    var card = El("card row" + (got ? " owned" : " locked"), _modalBody);
                    var info = El("col grow", card);
                    Text(a.name, "h3", info, true);
                    Text(a.desc, "small", info);
                    if (got) Text("★", "h2 gold", card, true);
                }
                return;
            }
            // compact rows, so the whole log fits without a scroll; progress in cracks, like everywhere else (pass 103)
            void Line(string k, string v) { var r = El("log-row row", _modalBody); Text(k, "log-key grow", r); Text(v, "log-val", r, true); }
            Line("Difficulty", S.Diff.name);
            int cracks = Shatterday.Visual.GrumbleCracks.StageFor(S.Destroyed01);
            Line("Cracks opened", $"{cracks} of {Shatterday.Visual.GrumbleCracks.Thresholds.Length}");
            Line("Money earned", Money(s.totalEarned));
            Line("Dug by Pip", $"{s.dugByHandTotal:N0} m³");
            Line("Dug by cannons & buddies", $"{s.dugByAutoTotal:N0} m³");
            Line("Deepest dig", $"{s.maxDepthEver:0} m");
            Line("Requests done", s.requestsCompleted.ToString());
            Line("Naps (blackouts)", s.blackouts.ToString());
            Line("Ores discovered", $"{s.seenOres.Count} / {S.Data.ores.Length}");
            Line("Seed", s.seed.ToString());
        }
    }
}
