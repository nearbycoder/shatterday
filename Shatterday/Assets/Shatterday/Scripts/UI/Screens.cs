using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Game;
using Shatterday.Gameplay;
using UnityEngine;
using UnityEngine.UIElements;
using static Shatterday.UI.UIKit;

namespace Shatterday.UI
{
    public abstract class UIScreen
    {
        protected readonly GameRoot game;
        protected readonly VisualElement root;
        protected GameSession S => game.Session;

        protected UIScreen(GameRoot game, VisualElement parent, string cls)
        {
            this.game = game;
            root = El("fill " + cls, parent);
            root.pickingMode = PickingMode.Ignore;
            UIKit.Show(root, false);
        }

        public bool Visible { get; private set; }
        public virtual void Show(bool show) { Visible = show; UIKit.Show(root, show); }

        protected static Image Img(string resource, string cls, VisualElement parent)
        {
            var img = new Image { image = Resources.Load<Texture2D>(resource), scaleMode = ScaleMode.ScaleToFit };
            if (!string.IsNullOrEmpty(cls)) foreach (var c in cls.Split(' ')) img.AddToClassList(c);
            parent?.Add(img);
            return img;
        }
    }

    // ─────────────────────────────── Title ───────────────────────────────
    /// <summary>
    /// Menus never overlap: a modal opened over a menu hides that menu until it closes. The title's buttons used to
    /// show beside and through the New Game picker (eval18 01c_new_game), and Settings opened on top of the pause
    /// and hub menus.
    /// </summary>
    public static class ModalStack
    {
        public static void HideWhile(VisualElement under, VisualElement modal)
        {
            if (under == null || modal == null) return;
            under.style.visibility = Visibility.Hidden;
            modal.RegisterCallback<DetachFromPanelEvent>(_ => under.style.visibility = StyleKeyword.Null);
        }
    }

    public class TitleScreen : UIScreen
    {
        readonly VisualElement _menu, _col;
        Button _continue;
        VisualElement _modal;

        public TitleScreen(GameRoot g, VisualElement parent) : base(g, parent, "title-screen")
        {
            root.style.alignItems = Align.FlexStart;
            root.style.justifyContent = Justify.Center;
            root.style.paddingLeft = 70;
            var col = _col = El("col title-col", root);
            col.style.alignItems = Align.Center;
            var logo = Img("UI/logo", "logo", col);
            logo.style.width = 700; logo.style.height = 190;
            var tag = Text("The Big Grumble lands in 90 days. Dig it to pebbles first!", "title-tag", col);
            _menu = El("menu-col col", col);
            Build();
            var foot = Text("v0.1 · open source · made with love for small diggers", "tiny", root);
            foot.style.position = Position.Absolute; foot.style.bottom = 10; foot.style.right = 14;
        }

        void Build()
        {
            _menu.Clear();
            _continue = Btn("Continue", () => { if (!game.ContinueGame()) Toasts.Push("No save found", "Start a new game!", "warn"); }, "btn big teal", _menu);
            Btn("New Game", OpenNewGame, "btn big", _menu);
            Btn("Settings", () => SettingsPanel.Open(root, _col), "btn ghost", _menu);
            if (Web.On) { if (Web.CanFullscreen) Btn("Full screen", Web.ToggleFullscreen, "btn ghost", _menu); }
            else if (!Application.isMobilePlatform) Btn("Quit", game.QuitApp, "btn ghost", _menu);
        }

        public override void Show(bool show)
        {
            base.Show(show);
            if (show) UIKit.Show(_continue, game.HasSave);
            if (!show && _modal != null) { _modal.RemoveFromHierarchy(); _modal = null; }
        }

        /// <summary>Closes the New Game picker if it is open (the tour shows it, then backs out).</summary>
        public void CloseNewGame() { if (_modal != null) { _modal.RemoveFromHierarchy(); _modal = null; } }

        public void OpenNewGame()
        {
            if (_modal != null) _modal.RemoveFromHierarchy();
            _modal = El("modal-backdrop", root);
            _modal.pickingMode = PickingMode.Position;
            ModalStack.HideWhile(_col, _modal);
            var panel = El("panel modal col", _modal);
            panel.style.maxWidth = 760;
            Text("How do you like to dig?", "h2", panel, true);
            if (game.HasSave) Text("Starting over replaces your current save.", "small bad", panel);
            foreach (var d in S.Data.difficulties)
            {
                var card = El("card row", panel);
                var info = El("col grow", card);
                Text(d.name, "h3", info, true);
                Text(d.desc, "small", info);
                var id = d.id;
                Btn("Start", () => { _modal.RemoveFromHierarchy(); _modal = null; game.StartNewGame(id); }, id == "classic" ? "btn" : "btn teal", card);
            }
            // centred under the cards with clear space above it, not a full-width bar on the panel's edge (eval18 01c)
            var foot = El("modal-foot", panel);
            Btn("Back", () => { _modal.RemoveFromHierarchy(); _modal = null; }, "btn ghost", foot);
        }
    }

    // ─────────────────────────────── Settings ───────────────────────────────
    public static class SettingsPanel
    {
        public static void Open(VisualElement host, VisualElement under = null)
        {
            var st = Settings.Current;
            var back = El("modal-backdrop", host);
            back.pickingMode = PickingMode.Position;
            ModalStack.HideWhile(under, back);
            var panel = El("panel modal col", back);
            panel.style.maxWidth = 720;
            Text("Settings", "h2", panel, true);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("scroll");
            panel.Add(scroll);

            Slider(scroll, "Music volume", st.musicVolume, 0, 1, v => st.musicVolume = v);
            Slider(scroll, "Sound effects", st.sfxVolume, 0, 1, v => st.sfxVolume = v);
            Slider(scroll, "Voices", st.voiceVolume, 0, 1, v => st.voiceVolume = v);
            Slider(scroll, "Look sensitivity", st.lookSensitivity, 0.2f, 3f, v => st.lookSensitivity = v);
            Slider(scroll, "Text size", st.textScale, 0.8f, 1.4f, v => st.textScale = v);
            if (Device.Mobile) Slider(scroll, "Touch button size", st.touchButtonScale, 0.7f, 1.5f, v => st.touchButtonScale = v);
            Toggle(scroll, "Subtitles", st.subtitles, v => st.subtitles = v);
            Toggle(scroll, "Invert camera Y", st.invertY, v => st.invertY = v);
            Toggle(scroll, "Aim assist", st.aimAssist, v => st.aimAssist = v);
            Toggle(scroll, "Camera shake", st.cameraShake, v => st.cameraShake = v);
            Toggle(scroll, "Reduce flashing", st.reduceFlashing, v => st.reduceFlashing = v);
            Toggle(scroll, "Tap to start/stop mining (instead of holding)", st.holdToMineToggle, v => st.holdToMineToggle = v);
            Toggle(scroll, "Show tips (first days and pace advice)", st.coachTips, v => st.coachTips = v);
            Choice(scroll, "Graphics", GraphicsTier.Names, st.quality + 1, i => st.quality = i - 1);

            var foot = El("modal-foot", panel);
            Btn("Done", () => { Settings.Save(); back.RemoveFromHierarchy(); }, "btn teal", foot);
        }

        static void Slider(VisualElement parent, string label, float value, float min, float max, System.Action<float> set)
        {
            var row = El("card row", parent);
            var l = Text(label, "h3", row);
            l.style.width = 260;
            var s = new UnityEngine.UIElements.Slider(min, max) { value = value };
            s.style.flexGrow = 1;
            s.RegisterValueChangedCallback(e => { set(e.newValue); Settings.Save(); });
            row.Add(s);
        }

        static void Choice(VisualElement parent, string label, string[] options, int index, System.Action<int> set)
        {
            var row = El("card row", parent);
            var l = Text(label, "h3", row);
            l.style.width = 260;
            var group = El("row grow", row);
            var buttons = new List<Button>();
            for (int i = 0; i < options.Length; i++)
            {
                int k = i;
                var b = Btn(options[i], () =>
                {
                    set(k); Settings.Save(); Sfx.Play("ui_click");
                    for (int j = 0; j < buttons.Count; j++) buttons[j].EnableInClassList("teal", j == k);
                }, "btn small-btn" + (i == index ? " teal" : ""), group);
                b.style.marginRight = 6;
                buttons.Add(b);
            }
        }

        static void Toggle(VisualElement parent, string label, bool value, System.Action<bool> set)
        {
            var row = El("card row", parent);
            var l = Text(label, "h3 grow", row);
            var t = new UnityEngine.UIElements.Toggle { value = value };
            t.style.scale = new Scale(new Vector3(1.6f, 1.6f, 1));
            t.style.marginRight = 14;
            t.RegisterValueChangedCallback(e => { set(e.newValue); Settings.Save(); Sfx.Play("ui_click"); });
            row.Add(t);
        }
    }

    // ─────────────────────────────── Pause ───────────────────────────────
    public class PauseMenu : UIScreen
    {
        public PauseMenu(GameRoot g, VisualElement parent) : base(g, parent, "modal-backdrop")
        {
            root.pickingMode = PickingMode.Position;
            var panel = El("panel col", root);
            panel.style.width = 440;
            panel.style.alignItems = Align.Stretch;
            Text("Paused", "h1", panel, true);
            Btn("Keep digging", () => game.SetPaused(false), "btn big teal", panel);
            Btn("Settings", () => SettingsPanel.Open(root, panel), "btn ghost", panel);
            Btn("Quit to title", () =>
            {
                ConfirmPanel.Open(root, "Quit this shift?", "Today's digging is lost and the day starts over.", () => game.Behind("Putting the rock back", () => { game.SetPaused(false); game.QuitToTitle(); }), panel);
            }, "btn ghost", panel);
            // field notes: the controls and the rules a shift runs on, kept here instead of over the dig (pass 103)
            Btn("Field notes", () => FieldNotes.Open(root, panel), "btn ghost", panel);
            _keys = Text("", "small pause-keys", panel);
            _keys.enableRichText = true;
            _keys.style.marginTop = 14; _keys.style.whiteSpace = WhiteSpace.Normal; _keys.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        readonly Label _keys;

        public override void Show(bool on)
        {
            base.Show(on);
            if (on && _keys != null) _keys.text = Shatterday.Game.Coach.Controls();
        }
    }

    /// <summary>The pause menu's field notes: the controls, and each rule of a shift in a line or two.</summary>
    public static class FieldNotes
    {
        public static void Open(VisualElement host, VisualElement under)
        {
            var back = El("modal-backdrop", host);
            back.pickingMode = PickingMode.Position;
            ModalStack.HideWhile(under, back);
            var p = El("panel col", back);
            p.style.width = 720; p.style.maxWidth = Length.Percent(92); p.style.maxHeight = Length.Percent(90);
            Text("Field notes", "h2", p, true);
            var scroll = new ScrollView(); scroll.AddToClassList("scroll"); p.Add(scroll);
            var keys = Text(Shatterday.Game.Coach.Controls(), "field-keys", scroll);
            keys.enableRichText = true;
            void Note(string head, string body)
            {
                var row = El("field-note col", scroll);
                Text(head, "field-head", row, true);
                Text(body, "field-text", row);
            }
            Note("Ore", "Glowing, colourful rock is ore. Dig it into your pouch and sell it to Mossby back on the Turnip. Prices drift every day.");
            Note("Air", "Your air runs down all shift. Walk back to the Teacup and board it, or hold the bungee, before it runs out, or Clover reels you home and half the pouch spills.");
            Note("Bank trips", "A full pouch drops what you dig. Board the Teacup mid-shift to bank the load and head straight back out.");
            Note("Groove", $"Dig without a break and every bite brings more ore, up to ×{(Shatterday.Game.GameRoot.I != null ? Shatterday.Game.GameRoot.I.Session.Data.grooveMax : 1.5f):0.0#}. Pause and it cools off.");
            Note("Deep veins", $"Ore dug {GameSession.DeepAt:0} m or more below the pad counts ×{GameSession.DeepMulAt(GameSession.DeepAt):0.##}, and ×{GameSession.DeepMulAt(GameSession.DeeperAt):0.##} from {GameSession.DeeperAt:0} m down.");
            Note("Close calls", $"Bank a load or fly home with under {GameSession.CloseCallAir * 100f:0}% air left and Clover adds {GameSession.CloseCallBonus * 100f:0}% more ore.");
            Note("Cracks", "Every crack you dig open knocks a chunk off the Grumble's rim the next morning. Open them all and dig it down to a pebble before Shatterday.");
            var foot = El("modal-foot", p);
            Btn("Back", () => back.RemoveFromHierarchy(), "btn teal", foot);
        }
    }

    public static class ConfirmPanel
    {
        public static void Open(VisualElement host, string title, string body, System.Action yes, VisualElement under = null)
        {
            var back = El("modal-backdrop", host);
            back.pickingMode = PickingMode.Position;
            ModalStack.HideWhile(under, back);
            var p = El("panel col", back);
            p.style.width = 520;
            Text(title, "h2", p, true);
            var b = Text(body, "small", p); b.style.whiteSpace = WhiteSpace.Normal; b.style.marginBottom = 12;
            var row = El("row", p);
            row.style.justifyContent = Justify.FlexEnd;
            Btn("Cancel", () => back.RemoveFromHierarchy(), "btn ghost", row);
            Btn("Yes", () => { back.RemoveFromHierarchy(); yes(); }, "btn", row);
        }
    }

    // ─────────────────────────────── Shift summary ───────────────────────────────
    /// <summary>
    /// The night's report (pass 103): docked right over a light veil, with the live Grumble and its cracks framed on
    /// the left, four headline tiles (the ore to sell, Clover's request, today's finds, the cracks), the one new thing
    /// to know, and the purse. Every line of the day is a "Details" tap away. Eval20 fun critic: "a 12-line report ...
    /// three or four big lines with a details toggle", and the visual critic: "a blurred void behind it".
    /// </summary>
    public class SummaryScreen : UIScreen
    {
        readonly VisualElement _panel;
        public SummaryScreen(GameRoot g, VisualElement parent) : base(g, parent, "modal-backdrop")
        {
            root.pickingMode = PickingMode.Position;
            // the top band is the toast's (Toasts.Anchor.Report): a longer report reached up under the toast still
            // showing from the shift, "NEW ORE!" on the panel's corner (pass 93, tour 09_summary)
            root.AddToClassList("report-backdrop");
            _panel = El("panel modal col report-panel", root);
        }

        VisualElement _brief, _details, _body;
        Button _toggle;
        bool _showDetails;

        public void Present(GameSession.ShiftSummary sum)
        {
            _panel.Clear();
            _rows.Clear();
            _showDetails = false;
            // the camera backs off and slides the Grumble into the free left half (the orbit glides there)
            game.HubCam.distance = 178f; game.HubCam.height = 22f; game.HubCam.speed = 2f;
            game.HubCam.screenOffset = new Vector3(74f, -2f, 0f);
            var day = S.S.day - 1;
            var head = El("row report-head", _panel);
            Text(sum.blackout ? $"Day {day}: Nap time!" : $"Day {day}: Shift report", "h1 report-title grow", head, true);
            if (S.Diff.deadline) Text($"{Mathf.Max(0, S.DaysLeft)} days to Shatterday", "report-days" + (S.DaysLeft < 10 ? " bad" : ""), head, true);
            if (sum.blackout)
            {
                var t = Text($"Pip ran out of air and Grandma Clover reeled them home. Half the pouch spilled ({Units(sum.cargoLostToBlackout)}).", "small bad", _panel);
                t.style.whiteSpace = WhiteSpace.Normal;
            }
            _body = El("col report-body", _panel);
            _brief = El("col", _body);
            Tiles(_brief, sum);
            NewLines(_brief, sum);
            _details = El("col report-details", _body);
            UIKit.Show(_details, false);
            _detailsSum = sum;
            CashIn(sum);
            var foot = El("row report-foot", _panel);
            _toggle = Btn("Details", ToggleDetails, "btn ghost report-toggle", foot);
            Btn(S.S.won ? "It's over!" : S.S.lost ? "Uh oh…" : "Back to the Turnip", game.AfterSummary, "btn big teal grow", foot);
            Sfx.Play(sum.blackout ? "sleep_snore" : "cash_register", 0.8f);
        }

        GameSession.ShiftSummary _detailsSum;

        void ToggleDetails()
        {
            _showDetails = !_showDetails;
            // built the first time it's asked for: most nights nobody opens it
            if (_showDetails && _details.childCount == 0 && _detailsSum != null) BuildDetails(_details, _detailsSum);
            UIKit.Show(_brief, !_showDetails);
            UIKit.Show(_details, _showDetails);
            _toggle.text = _showDetails ? "Summary" : "Details";
            Sfx.Play("ui_click");
        }

        /// <summary>The four headline tiles. Each is one number a player acts on, and what it is.</summary>
        void Tiles(VisualElement parent, GameSession.ShiftSummary sum)
        {
            var grid = El("report-tiles", parent);
            void Tile(string label, string big, string sub, string cls)
            {
                var t = El("report-tile col " + cls, grid);
                Text(label, "report-tile-label", t, true);
                Text(big, "report-tile-big", t, true);
                if (!string.IsNullOrEmpty(sub)) Text(sub, "report-tile-sub", t);
            }
            // 1. the ore: what it will sell for at Mossby's (the purse grows when it's sold)
            float units = sum.cargoUnits + sum.holdUnits;
            long ore = S.StockValue();
            Tile("ORE TO SELL", ore > 0 ? "≈ " + Money(ore) : "$0",
                units >= 0.5f ? $"{Units(units)} came home today" + (sum.bankTrips > 0 ? $", {sum.bankTrips} bank trip{(sum.bankTrips > 1 ? "s" : "")}" : "")
                              : ore > 0 ? "from earlier days" : "no ore came home today", "ore");
            // 2. Clover's request
            if (sum.requestDone) Tile("CLOVER'S REQUEST", "+" + Money(sum.requestReward), "done!", "gold");
            else if (sum.requestPartial > 0) Tile("CLOVER'S REQUEST", "+" + Money(sum.requestPartial), "halfway: " + sum.requestMissed, "gold");
            else if (!string.IsNullOrEmpty(sum.requestMissed)) Tile("CLOVER'S REQUEST", "missed", sum.requestMissed, "bad");
            else Tile("CLOVER'S REQUEST", "—", "none today", "dim");
            // 3. what was found: curios and the satellite's salvage as one line each ("Satellite salvage +$75" and
            // "Found: Sprout-1 Satellite +$250" were two rows for one wreck, eval20)
            long found = sum.salvage; string what = null; int n = 0;
            foreach (var f in sum.finds)
            {
                var c = Curios.Find(f);
                if (c == null) continue;
                found += c.cash; n++;
                what = what == null ? c.name : n == 2 ? what + " & " + c.name : what;
            }
            if (n > 2) what += $" +{n - 2} more";
            if (sum.salvage > 0 && !sum.finds.Contains("sprout_1")) what = what == null ? "satellite salvage" : what + " & salvage";
            else if (sum.salvage > 0) what += " (with salvage)";
            if (what != null) Tile("FOUND", found > 0 ? "+" + Money(found) : "a curio!", what, "teal");
            else if (sum.milestoneBonus > 0) Tile("DIG MILESTONES", "+" + Money(sum.milestoneBonus), "for digging deep and wide", "teal");
            else Tile("DUG TODAY", $"{sum.dugByHand:N0} m³", "by Pip's own tools", "teal");
            // 4. the cracks: how many of all of them, and how near the next is (never a % that reads as the whole goal)
            var th = Shatterday.Visual.GrumbleCracks.Thresholds;
            int cracks = Shatterday.Visual.GrumbleCracks.StageFor(S.Destroyed01);
            int fresh = Mathf.Max(0, cracks - S.S.cracksSeen);
            string crackSub = fresh > 0 ? (fresh == 1 ? "a new crack! A chunk breaks off at dawn" : $"{fresh} new cracks! Chunks break off at dawn")
                : cracks >= th.Length ? "every crack is open"
                : $"the next crack is {Mathf.FloorToInt(Mathf.Clamp01((S.Destroyed01 - (cracks == 0 ? 0f : th[cracks - 1])) / Mathf.Max(1e-7f, th[cracks] - (cracks == 0 ? 0f : th[cracks - 1]))) * 100f)}% dug";
            Tile("THE GRUMBLE", $"{cracks} of {th.Length} cracks", crackSub, "crack");
        }

        /// <summary>Every line of the day, as the report used to show it, behind the Details toggle.</summary>
        void BuildDetails(VisualElement parent, GameSession.ShiftSummary sum)
        {
            // the Grumble on day 1 and tonight, with today's chunk breaking off (pass 85)
            GrumblePicture.Add(parent, game.World, S);
            var scroll = new ScrollView(); scroll.AddToClassList("scroll"); scroll.AddToClassList("tight"); parent.Add(scroll);
            var cc = scroll.contentContainer;
            cc.style.flexDirection = FlexDirection.Row; cc.style.flexWrap = Wrap.Wrap; cc.style.justifyContent = Justify.SpaceBetween;
            double vol0 = S.S.initialVolume;
            float M3(float pct) => (float)(pct / 100.0 * vol0);
            float todayM3 = M3(sum.pctToday);
            if (todayM3 >= 1f)
            {
                var parts = new System.Collections.Generic.List<string>();
                if (M3(sum.pctPip) >= 1f) parts.Add($"Pip {M3(sum.pctPip):N0}");
                if (M3(sum.pctAuto) >= 1f) parts.Add($"cannons {M3(sum.pctAuto):N0}");
                if (M3(sum.pctOther) >= 1f) parts.Add($"craters & events {M3(sum.pctOther):N0}");
                Line(scroll, $"Dug away today: {todayM3:N0} m³", string.Join(" · ", parts), "teal", wide: true);
            }
            else Line(scroll, "Rock dug by Pip", $"{sum.dugByHand:N0} m³");
            Line(scroll, "Ore brought home", Units(sum.cargoUnits + sum.holdUnits));
            if (sum.bankTrips > 0) Line(scroll, sum.bankTrips == 1 ? "…of it banked mid-shift (1 trip)" : $"…of it banked mid-shift ({sum.bankTrips} trips)", Units(sum.bankedUnits), "teal");
            if (sum.closeCalls > 0 && sum.closeCallUnits >= 0.5f) Line(scroll, sum.closeCalls == 1 ? "Close call bonus" : $"Close call bonus ×{sum.closeCalls}", $"+{sum.closeCallUnits:N0} ore", "orange");
            if (sum.lostUnits > 0.5f) Line(scroll, "Ore that didn't fit", Units(sum.lostUnits), "bad");
            if (sum.bonks > 0) Line(scroll, $"{(string.IsNullOrEmpty(sum.eventName) ? "Pebbles" : sum.eventName)}: {sum.bonks} BONK{(sum.bonks > 1 ? "S" : "")}", $"−{sum.bonkAir:0} s air · −{sum.bonkOre:0} ore", "bad");
            if (sum.sunAir >= 0.5f) Line(scroll, "Caught in the sun sneeze", $"−{sum.sunAir:0} s air", "bad");
            if (sum.rubbleEarned > 0) Line(scroll, "Mossby bought the rubble", Money(sum.rubbleEarned), "gold");
            if (sum.requestDone) Line(scroll, "Clover's request", "+" + Money(sum.requestReward), "gold");
            else if (sum.requestPartial > 0) Line(scroll, "Halfway there: " + sum.requestMissed, "+" + Money(sum.requestPartial), "gold");
            else if (!string.IsNullOrEmpty(sum.requestMissed)) Line(scroll, "Request missed: " + sum.requestMissed, "try again", "bad");
            if (sum.milestoneBonus > 0) Line(scroll, "Dig milestones", "+" + Money(sum.milestoneBonus), "gold");
            // one line per find; the satellite's salvage rides on Sprout-1's own line when it came home the same day
            bool salvageShown = false;
            foreach (var f in sum.finds)
            {
                var c = Curios.Find(f);
                if (c == null) continue;
                long cash = c.cash;
                if (f == "sprout_1" && sum.salvage > 0) { cash += sum.salvage; salvageShown = true; }
                Line(scroll, "Found: " + c.name + (f == "sprout_1" && salvageShown ? " (with salvage)" : ""), cash > 0 ? "+" + Money(cash) : "", "teal");
            }
            if (sum.salvage > 0 && !salvageShown) Line(scroll, "Satellite salvage", "+" + Money(sum.salvage), "gold");
            EmitRows(scroll);
        }

        /// <summary>
        /// The pay-off: today's cash counts up into the purse, the ore in storage is valued at Mossby's
        /// prices, and a bar fills toward the next tool so you can see tomorrow's purchase coming.
        /// </summary>
        void CashIn(GameSession.ShiftSummary sum)
        {
            long gained = sum.rubbleEarned + (sum.requestDone ? sum.requestReward : sum.requestPartial) + sum.milestoneBonus + sum.salvage;
            foreach (var f in sum.finds) { var c = Curios.Find(f); if (c != null) gained += c.cash; }
            long now = S.S.money, from = System.Math.Max(0, now - gained);
            long ore = S.StockValue();
            // the same goal the hub's goal bar names (tool, cannon, slot or helper, whichever is cheapest),
            // not always the next tool: "Next cannon" in the hub against "Next: Twirly Drill" here disagreed
            bool hasGoal = S.NextGoal(out string goalName, out long goalPrice, out _, out _, out _);

            var box = El("cashin col", _panel);
            box.style.flexShrink = 0;
            var top = El("row", box);
            Text("PURSE", "cashin-label", top, true);
            var purse = Text(Money(from), "cashin-purse grow", top, true);
            // (the ore's value is the first tile above: said once)
            Label goalText = null; VisualElement fill = null;
            if (hasGoal)
            {
                var g = El("row", box);
                g.style.marginTop = 6;
                Text(goalName, "cashin-goal", g, true);
                var (bar, f) = Bar("cashin-bar grow", "gold", g);
                fill = f;
                goalText = Text("", "cashin-goal-text", g, true);
            }
            float t0 = Time.unscaledTime;
            const float dur = 1.3f;
            long lastShown = -1;
            box.schedule.Execute(() =>
            {
                float k = Mathf.Clamp01((Time.unscaledTime - t0 - 0.35f) / dur);
                float e = 1f - Mathf.Pow(1f - k, 3f);
                long shown = from + (long)System.Math.Round((now - from) * e);
                if (shown != lastShown)
                {
                    lastShown = shown;
                    purse.text = Money(shown);
                    if (k > 0f && k < 1f) Sfx.Play("ui_click", 0.25f, 1.4f + 0.5f * e, 0.06f);
                }
                if (hasGoal)
                {
                    // the purse alone, or the purse once the ore is sold: say which. "You can buy it!" over a purse
                    // that couldn't, beside a hub reading "$269 of $700" until the ore was sold (eval19 d2_summary)
                    float have = shown + ore;
                    SetFill(fill, goalPrice <= 0 ? 1f : Mathf.Clamp01(have / goalPrice));
                    bool now = shown >= goalPrice, after = have >= goalPrice;
                    goalText.text = now ? "you can buy it!" : after ? "yours after selling ore" : ore > 0 ? $"{Money((long)have)} / {Money(goalPrice)} with ore sold" : $"{Money((long)have)} / {Money(goalPrice)}";
                    goalText.EnableInClassList("ready", now || after);
                }
            }).Every(16).Until(() => Time.unscaledTime - t0 > dur + 0.5f);
        }

        static string Pct(float p) => p >= 0.1f ? $"{p:0.00}%" : $"{p:0.000}%";

        // the report's rows, gathered first and laid out by EmitRows
        readonly List<(string label, string value, string cls, int kind)> _rows = new List<(string, string, string, int)>();

        /// <summary>
        /// One row: the label on the left, the value right-aligned on one line. Neither wraps (a label squeezed by a
        /// long value wrapped onto three lines and pushed its neighbour's value off-centre, eval19 d3_summary); a
        /// row whose words won't fit half the report takes the whole width instead.
        /// </summary>
        void Line(VisualElement parent, string label, string value, string cls = null, bool wide = false)
        {
            _rows.Add((label, value, cls, wide ? 0 : label.Length + value.Length > 44 ? 2 : 1));
        }

        /// <summary>
        /// The details: the wide rows across the top (today's dig), then the rest in two columns, with any row too long for half the width after them: a long "Request missed: …"
        /// in the middle of the grid left a hole beside its neighbour, and a note at the end sat under the fold.
        /// </summary>
        void EmitRows(VisualElement parent)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var (label, value, cls, kind) in _rows)
                {
                    if (kind != (pass == 0 ? 0 : pass == 1 ? 1 : 2)) continue;
                    var row = El("report-line", parent);
                    row.style.width = Length.Percent(kind == 1 ? 49.3f : 100f);
                    Text(label, "report-text grow", row);
                    Text(value, "report-value " + (cls ?? ""), row, true);
                }
            }
            _rows.Clear();
        }

        /// <summary>
        /// The first time a report line names something the game never explained, a note under the headline says
        /// what it is, once per save (eval19 fun critic: "'Close call bonus', 'Ore that didn't fit' and 'Mossby
        /// bought the rubble' are never introduced"). One a night; the rest wait for a later report.
        /// </summary>
        void NewLines(VisualElement parent, GameSession.ShiftSummary sum)
        {
            int shown = 0;
            void Note(bool applies, string id, string text)
            {
                if (!applies || shown >= 1 || S.S.HasFlag("intro_" + id)) return;
                S.S.SetFlag("intro_" + id);
                Telemetry.Count("note_" + id);
                shown++;
                var row = El("report-note", parent);
                Text("NEW", "report-note-chip", row, true);
                Text(text, "report-note-text", row);
            }
            // pass 103: the Groove and the deep veins explain themselves here, the night after the shift met them, not
            // as a card over the dig ("move tutorial text out of the shift", eval20 visual critic)
            Note(S.S.HasFlag(Hud.MetGroove), "groove", $"Groove: dig without a break and every bite brings more ore, up to ×{S.GrooveMax:0.0#}. Pause and it cools off.");
            Note(S.S.HasFlag(Hud.MetDeep), "deep", $"Deep veins: ore dug {GameSession.DeepAt:0} m or more below the pad counts ×{GameSession.DeepMulAt(GameSession.DeepAt):0.##}, and ×{GameSession.DeepMulAt(GameSession.DeeperAt):0.##} from {GameSession.DeeperAt:0} m down.");
            // (the rarer ones first: the rubble is sold every night, so its note can wait a day)
            Note(sum.closeCalls > 0 && sum.closeCallUnits >= 0.5f, "closecall", $"Close call bonus: a load banked or flown home with under {GameSession.CloseCallAir * 100f:0}% air left earns {GameSession.CloseCallBonus * 100f:0}% more ore.");
            Note(sum.lostUnits > 0.5f, "lostore", "Ore that didn't fit: a full pouch drops what you dig. Bank it at the Teacup mid-shift, or buy a bigger Cargo Pouch.");
            Note(sum.rubbleEarned > 0, "rubble", "Mossby bought the rubble: every m³ of plain rock dug sells to Mossby for a little, at the end of each day.");
        }
    }

    // ─────────────────────────────── Ending ───────────────────────────────
    public class EndingScreen : UIScreen
    {
        readonly VisualElement _panel;
        public EndingScreen(GameRoot g, VisualElement parent) : base(g, parent, "modal-backdrop")
        {
            root.pickingMode = PickingMode.Position;
            _panel = El("panel modal col", root);
            _panel.style.maxWidth = 860;
            _panel.style.alignItems = Align.Center;
        }

        public void Present(bool won)
        {
            _panel.Clear();
            var s = S.S;
            // the win card docks right, over a lighter veil, so the little happy pebble stays in view on the left
            root.style.backgroundColor = won ? new Color(0.04f, 0.02f, 0.08f, 0.28f) : new StyleColor(StyleKeyword.Null);
            root.style.alignItems = won ? Align.FlexEnd : Align.Center;
            root.style.paddingRight = won ? Length.Percent(3) : 0;
            _panel.style.maxWidth = won ? 760 : 860;
            _panel.style.width = won ? Length.Percent(56) : Length.Percent(92);
            if (won)
            {
                game.HubCam.screenOffset = new Vector3(34f, -1f, 0f);
                Sfx.Music("victory_festival");
                Text("SHATTERED!", "h1 gold", _panel, true);
                Portrait("UI/portrait_pebble");
                Para("The Big Grumble is just a pebble now — a tiny, happy one. It rides down to Hollyhock in Pip's pocket, " +
                     "and on Shatterday the whole garden throws a flower festival instead of hiding in the cellar.");
                Stats(s, Mathf.Min(s.day - 1, S.Data.days));
                Sfx.Say("clover.ending.win", true);
            }
            else
            {
                Sfx.Music("impact_sad");
                Text("Shatterday came…", "h1", _panel, true);
                Portrait("UI/portrait_clover");
                Para("The Big Grumble skimmed so close to Hollyhock that it knocked every acorn off the Great Oak. Everyone was safe " +
                     "in their burrows, but Grandma Clover's turnip patch will never be the same — and the Grumble is swinging round for another pass.");
                // in cracks, the one progress metric (pass 103)
                int cr = Shatterday.Visual.GrumbleCracks.StageFor(S.Destroyed01), crAll = Shatterday.Visual.GrumbleCracks.Thresholds.Length;
                Para($"Pip opened {cr} of the Grumble's {crAll} cracks. So close!");
                Stats(s, s.day - 1);
                Sfx.Say("clover.ending.lose", true);
            }
            var row = El("row", _panel);
            row.style.justifyContent = Justify.Center;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginTop = 6;
            if (won)
                Btn($"New Game+ ★  (keep your {s.finds.Count} curios)", () => game.Behind("Shaping a new Grumble", game.NewGamePlus), "btn big teal", row);
            else
            {
                Btn("Keep digging (no deadline)", () => game.KeepDigging(), "btn big teal", row);
                Btn($"Try again  (keep your {s.finds.Count} curios)", () => game.Behind("Shaping a new Grumble", game.NewGamePlus), "btn big", row);
            }
            Btn("Back to title", () => { SaveSystem.Delete(game.Slot); game.Session.S = null; game.Behind("Heading back out", game.ShowTitle); }, "btn big ghost", row);
            foreach (var b in row.Children()) { b.style.marginLeft = 6; b.style.marginRight = 6; b.style.marginBottom = 8; }
            if (won)
            {
                var hint = Text(s.ngPlus > 0 ? $"NG+{s.ngPlus + 1}: your curio set bonuses work from day 1, and the Grumble gets even grumpier."
                                              : "New Game+: your curio set bonuses work from day 1, but the Grumble gets grumpier (more Pebble Showers and Sun Sneezes).", "small", _panel);
                hint.style.whiteSpace = WhiteSpace.Normal; hint.style.unityTextAlign = TextAnchor.MiddleCenter;
            }
        }

        void Stats(SaveState s, int days)
        {
            float hand = 0, auto = 0;
            foreach (var h in s.history) { hand += h.dugByHand; auto += h.dugByAuto; }
            // 3 × 2 grid: wide enough for "$4,451,063", never a lonely card on its own row
            var grid = El("row", _panel);
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.Center;
            grid.style.alignSelf = Align.Stretch;
            grid.style.marginBottom = 12;
            void Cell(string big, string small)
            {
                var c = El("card col", grid);
                c.style.alignItems = Align.Center;
                c.style.width = Length.Percent(31); c.style.marginLeft = c.style.marginRight = Length.Percent(1);
                c.style.marginBottom = 8;
                c.style.paddingTop = 6; c.style.paddingBottom = 6;
                var b = Text(big, "h2 gold", c, true);
                b.style.fontSize = 26;
                Text(small, "small", c, true);
            }
            Cell(days.ToString(), "days");
            Cell(Money(s.totalEarned), "earned");
            Cell($"{hand:N0} m³", "dug by Pip");
            Cell($"{auto:N0} m³", "dug by helpers");
            Cell($"{s.finds.Count}/{Curios.TotalInSets + 1}", "curios");
            Cell(Achievements.Count(s.achievements).ToString(), "achievements");
        }

        void Portrait(string resource)
        {
            var tex = Resources.Load<Texture2D>(resource);
            var v = El(null, _panel);
            v.style.width = v.style.height = 170;
            v.style.backgroundImage = tex;
            v.style.borderTopLeftRadius = v.style.borderTopRightRadius = v.style.borderBottomLeftRadius = v.style.borderBottomRightRadius = 85;
            v.style.borderLeftWidth = v.style.borderRightWidth = v.style.borderTopWidth = v.style.borderBottomWidth = 4;
            var gold = new Color(1f, 0.82f, 0.36f);
            v.style.borderLeftColor = v.style.borderRightColor = v.style.borderTopColor = v.style.borderBottomColor = gold;
            v.style.marginBottom = 10;
        }

        void Para(string text)
        {
            var l = Text(text, "h3", _panel);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.marginBottom = 10;
        }
    }

    // ─────────────────────────────── Toasts ───────────────────────────────
    public static class Toasts
    {
        static VisualElement _host;
        static readonly List<(VisualElement el, float until)> _live = new List<(VisualElement, float)>();
        static GameRoot _game;

        /// <summary>The toast stack (the HUD keeps world labels out from under it).</summary>
        public static VisualElement Host => _host;

        /// <summary>True = this (title, body) is already being said elsewhere on screen: don't toast it too.</summary>
        public static System.Func<string, string, bool> Swallow;

        /// <summary>Takes a toast somewhere else (the shift HUD's message lane): true = taken, don't show it here.</summary>
        public static System.Func<string, string, string, bool> Divert;

        public static void Init(GameRoot game, VisualElement parent)
        {
            _game = game;
            _host = El("hud-toasts", parent);
            _host.pickingMode = PickingMode.Ignore;
            game.Session.Toast += (t, b) => { if (Swallow == null || !Swallow(t, b)) Push(t, b); };
            game.Session.AchievementUnlocked += id =>
            {
                var a = Achievements.Get(id);
                if (a == null) return;
                Push("Achievement!", a.name, "achievement");
                Sfx.Play("achievement_fanfare", 0.8f);
            };
            CurioDrops.Collected += (c, set) =>
            {
                Push("Found a curio!", c.name, "achievement");
                Sfx.Play(set ? "collection_complete" : "find_curio");
            };
        }

        public enum Anchor { TopRight, HubCenter, HubLeft, Report }

        /// <summary>Move the toast stack into whatever space the current screen leaves free. (HubCenter, the open
        /// room, now docks under the top bar's right end: centred, it sat on the Grumble's brow and on the Turnip,
        /// eval16 12_turnip_deck. The top-left belongs to the TODAY pill.)</summary>
        public static void Dock(Anchor a)
        {
            if (_host == null) return;
            _host.EnableInClassList("hub-center", a == Anchor.HubCenter);
            _host.EnableInClassList("hub-left", a == Anchor.HubLeft);
            _host.EnableInClassList("report", a == Anchor.Report);
        }

        // one toast at a time: the rest wait their turn, and a waiting line shortens the one on screen. Two stacked
        // toasts ("NEW ORE!" over "HALFWAY!") were two more panels over the dig (eval19 d5_s072)
        const float ToastSeconds = 3.6f, ToastSecondsQueued = 2.4f, ToastStale = 10f;
        static readonly List<(string title, string body, string cls, float at)> _queue = new List<(string, string, string, float)>();
        static float _shownAt;

        /// <summary>A new screen: news still waiting from the last one is dropped, not shown late ("HALFWAY! 5 of
        /// 6 m down" turning up over the shift report). An achievement or a find still waiting is kept: it is news
        /// on any screen. The toast already on screen finishes its time.</summary>
        public static void DropWaiting()
        {
            for (int i = _queue.Count - 1; i >= 0; i--) if (_queue[i].cls != "achievement") _queue.RemoveAt(i);
        }

        public static void Push(string title, string body, string cls = null)
        {
            if (_host == null) return;
            if (Divert != null && Divert(title, body, cls)) return;
            // the same news already waiting isn't queued twice
            for (int i = 0; i < _queue.Count; i++) if (_queue[i].title == title && _queue[i].body == body) return;
            if (_live.Count > 0) { _queue.Add((title, body, cls, Time.unscaledTime)); if (_queue.Count > 4) _queue.RemoveAt(0); return; }
            ShowNow(title, body, cls);
        }

        static void ShowNow(string title, string body, string cls)
        {
            var t = El("toast" + (cls != null ? " " + cls : ""), _host);
            Text(title, "toast-title", t, true);
            if (!string.IsNullOrEmpty(body)) Text(body, "toast-body", t);
            _shownAt = Time.unscaledTime;
            _live.Add((t, _shownAt + ToastSeconds));
            Sfx.Play("toast_pop", 0.5f);
        }

        public static void Tick()
        {
            float now = Time.unscaledTime;
            for (int i = _queue.Count - 1; i >= 0; i--) if (now - _queue[i].at > ToastStale) _queue.RemoveAt(i);
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var (el, until) = _live[i];
                // someone waiting: this one has had its say sooner
                if (_queue.Count > 0) until = Mathf.Min(until, _shownAt + ToastSecondsQueued);
                float left = until - now;
                el.style.opacity = left < 0.3f ? Mathf.Clamp01(left / 0.3f) : 1f;
                if (left <= 0) { el.RemoveFromHierarchy(); _live.RemoveAt(i); }
            }
            if (_live.Count == 0 && _queue.Count > 0)
            {
                var (t, b, c, _) = _queue[0];
                _queue.RemoveAt(0);
                ShowNow(t, b, c);
            }
        }
    }
}
