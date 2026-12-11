using System.Linq;
using Shatterday.Core;
using Shatterday.Player;

namespace Shatterday.Game
{
    /// <summary>
    /// First-time-player coaching. Each tip is shown until the player actually does the thing, then a
    /// save flag ("tut_&lt;id&gt;") retires it forever. In a shift: walk → dig → find ore (→ scan) → head home.
    /// On the Turnip: pick a request → sell → buy the next tool → launch. Tips stop after day 5 either way.
    /// </summary>
    public static class Coach
    {
        public class Tip
        {
            public string id, text, station;   // station: hub dock button to highlight (null = none)
        }

        static bool Touch => InputReader.Instance != null && InputReader.Instance.UsingTouch;
        static bool Pad => InputReader.Instance != null && InputReader.Instance.UsingGamepad;

        // tips are asked for every frame: keep the flag names and Tip objects instead of rebuilding them
        static readonly System.Collections.Generic.Dictionary<string, string> _flags = new System.Collections.Generic.Dictionary<string, string>();
        static readonly System.Collections.Generic.Dictionary<string, Tip> _tips = new System.Collections.Generic.Dictionary<string, Tip>();
        static string Flag(string id) { if (!_flags.TryGetValue(id, out var f)) _flags[id] = f = "tut_" + id; return f; }
        static bool Done(GameSession s, string id) => s.S.HasFlag(Flag(id));
        public static void Complete(GameSession s, string id) => s.S.SetFlag(Flag(id));
        static bool Active(GameSession s) => s?.S != null && s.S.day <= 5 && !s.S.HasFlag("tut_off") && Settings.Current.coachTips;

        // per-shift scratch (reset in BeginShift)
        static float _noOreSince, _homeShown;

        public static void BeginShift() { _noOreSince = 0f; _homeShown = 0f; }

        // [air 0 / pouch 3] + [touch 0 / pad 1 / keys 2]: built once (the tip is asked for every frame)
        static readonly string[] HomeTips =
        {
            "Your air is running low! Walk back to the Teacup and tap BOARD, or hold HOME to bungee back.",
            "Your air is running low! Walk back to the Teacup and press Ⓧ, or hold LB to bungee back.",
            "Your air is running low! Walk back to the Teacup and press E, or hold R to bungee back.",
            "Your pouch is nearly full! Walk back to the Teacup and tap BOARD, or hold HOME to bungee back.",
            "Your pouch is nearly full! Walk back to the Teacup and press Ⓧ, or hold LB to bungee back.",
            "Your pouch is nearly full! Walk back to the Teacup and press E, or hold R to bungee back.",
        };

        // a tip that has been on screen this long has been read (or ignored): retire it either way
        const float MaxTipSeconds = 25f;
        static readonly System.Collections.Generic.Dictionary<string, float> _shownFor = new System.Collections.Generic.Dictionary<string, float>();
        static Tip Timed(GameSession s, string id, string text, float dt)
        {
            _shownFor.TryGetValue(id, out float t);
            t += dt; _shownFor[id] = t;
            if (t > MaxTipSeconds) { Complete(s, id); return null; }
            return T(id, text);
        }

        /// <summary>Advances the in-shift lesson and returns the tip to show right now (or null).</summary>
        public static Tip ShiftTip(GameSession s, ShiftController sc, float dt)
        {
            if (!Active(s) || s.Shift == null || sc == null) return null;
            var sh = s.Shift;
            if (sc.State == ShiftController.Phase.Leaving) { Complete(s, "home"); return null; }
            if (sc.State != ShiftController.Phase.Playing) return null;

            if (!Done(s, "move"))
            {
                if (sh.distance >= 8f) Complete(s, "move");
                else return T("move", Touch ? "Drag the left side of the screen to walk, and the right side to look around."
                                     : Pad ? "Walk with the left stick and look around with the right stick."
                                     : "Walk with WASD and look around with the mouse.");
            }
            if (!Done(s, "dig"))
            {
                if (sh.dugByHand >= 2f) Complete(s, "dig");
                else return T("dig", Touch ? "Hold the MINE button to dig the rock in front of you."
                                    : Pad ? "Hold the right trigger to dig the rock in front of you."
                                    : "Hold LEFT MOUSE to dig the rock in front of you.");
            }
            float frac = sh.air / UnityEngine.Mathf.Max(1f, sh.airMax);
            bool lowAir = frac < 0.4f, fullPouch = s.CargoUsed() >= s.CargoCapacity * 0.75f;
            // a bank trip is the lesson learned (the tip used to stay up through it, eval17 d1_s013-s019)
            if (!Done(s, "home") && sh.bankTrips > 0) Complete(s, "home");
            // and it's said for 8 s a shift, not every frame the pouch stays three-quarters full
            if (!Done(s, "home") && (lowAir || fullPouch) && _homeShown < 8f)
            {
                _homeShown += dt;
                // say why: a nearly full pouch with plenty of air isn't "air running low"
                return T("home", HomeTips[(lowAir ? 0 : 3) + (Touch ? 0 : Pad ? 1 : 2)]);
            }
            if (!Done(s, "ore"))
            {
                if (s.CargoUsed() >= 1f || sh.banked > 0f) { Complete(s, "ore"); Complete(s, "scan"); }
                else
                {
                    _noOreSince += dt;
                    if (_noOreSince > 14f && !Done(s, "scan"))
                    {
                        if (sc.BlipAge < 1f) Complete(s, "scan");
                        else return Timed(s, "scan", Touch ? "Can't see any ore? Tap SCAN to find glowing ore nearby." : Pad ? "Can't see any ore? Press Ⓨ to scan for ore nearby." : "Can't see any ore? Press C to scan for ore nearby.", dt);
                    }
                    var oreTip = Timed(s, "ore", "See the glowing, colourful rock? That's ore! Dig it to fill your pouch, then sell it back home.", dt);
                    if (oreTip != null) return oreTip;
                }
            }
            // (the Groove explains itself the first time it applies, on any day: the HUD's one-time "NEW" callouts,
            // pass 93. This tip was marked done at max Groove whether or not it had been shown, and it said swings
            // get faster: the Groove multiplies the ore a bite brings)
            return null;
        }

        /// <summary>
        /// The controls, for the pause menu's field notes and the day-1 plan. They used to be a six-line card over the
        /// first dig and a stream of tips in the shift (pass 103: "move tutorial text out of the shift", eval20).
        /// </summary>
        public static string Controls() => Touch
            ? "<b>Left stick</b> walk · <b>JUMP</b> jump, hold to fly · <b>MINE</b> dig · <b>SCAN</b> find ore · <b>BOARD</b> at the Teacup · hold <b>HOME</b> to bungee back"
            : Pad
            ? "<b>Left stick</b> walk · <b>Ⓐ</b> jump, hold to fly · <b>RT</b> dig · <b>Ⓨ</b> scan for ore · <b>Ⓧ</b> board the Teacup · hold <b>LB</b> to bungee home"
            : "<b>WASD</b> walk · <b>Space</b> jump, hold to fly · <b>Left mouse</b> dig · <b>C</b> scan for ore · <b>G</b> popper (V to switch) · <b>E</b> board the Teacup · hold <b>R</b> to bungee home";

        /// <summary>What a first shift needs to know, in three short lines.</summary>
        public static readonly string[] FirstShiftNotes =
        {
            "Glowing, colourful rock is ore: dig it into your pouch and sell it to Mossby back home.",
            "Watch your air. Walk back to the Teacup (or bungee) before it runs out, and bank a full pouch on the way.",
            "Dig without a break and your Groove builds: every bite brings more ore.",
        };

        // Clover's advice after the first days: shown until the player opens the station it points at (that day)
        static int _adviceSeenDay = -1;
        static string _adviceSeenStation;
        public static void StationOpened(GameSession s, string station)
        {
            if (s?.S == null || station != _lastAdviceStation) return;
            _adviceSeenDay = s.S.day; _adviceSeenStation = station;
            if (_lastAdviceId == "adv_save" && _lastAdviceTool != null) s.S.SetFlag("adv_save_" + _lastAdviceTool);   // once per tool
        }
        static string _lastAdviceStation, _lastAdviceId, _lastAdviceTool;

        /// <summary>
        /// Mid-game nudges toward automation: the thing players who "just keep digging" miss, and the reason
        /// the greedy economy bot runs out of days. Only when it's affordable right now.
        /// </summary>
        public static Tip AdviceTip(GameSession s)
        {
            if (s?.S == null || !Settings.Current.coachTips || s.S.HasFlag("tut_off")) return null;
            var S = s.S;
            if (S.day < 10 || !s.Diff.deadline || S.won || S.lost) return null;
            Tip tip = null;
            // 1) the big one: players who spend every coin on small upgrades get their next tool weeks late
            var next = s.NextTool();
            if (next != null && S.money < next.price && S.history.Count >= 3)
            {
                double income = 0; int n = 0;
                for (int i = S.history.Count - 1; i >= 0 && n < 3; i--, n++) income += S.history[i].earned;
                income /= System.Math.Max(1, n);
                double days = income > 1 ? (next.price - S.money) / income : 999;
                if (days <= 8 && S.day >= 8 && !S.HasFlag("adv_save_" + next.id))
                    tip = T("adv_save", $"Psst! The {next.name} is only about {System.Math.Max(1, (int)System.Math.Ceiling(days))} day{(days > 1 ? "s" : "")} of digging away. Save up for it. A new tool beats a pile of little upgrades!", "workbench");
            }
            bool anyCannon = s.InstalledCannons().Any();
            long cheapest = long.MaxValue;
            foreach (var c in s.Data.cannons) cheapest = System.Math.Min(cheapest, s.CannonPrice(c.id));
            if (tip == null && !anyCannon && S.money >= cheapest && s.FreeSlot() >= 0 && S.day >= 12)
                tip = T("adv_cannon", "Psst! A cannon on the Garden Deck chips at the Grumble all day long, even while you shop. Every little bit helps!", "garden");
            if (tip == null) return null;
            _lastAdviceStation = tip.station; _lastAdviceId = tip.id; _lastAdviceTool = next?.id;
            if (_adviceSeenDay == S.day && _adviceSeenStation == tip.station) return null;
            return tip;
        }

        /// <summary>The tip for the Turnip hub right now (or null). Completion is checked from save state.</summary>
        public static Tip HubTip(GameSession s)
        {
            if (!Active(s)) return AdviceTip(s);
            var S = s.S;
            if (!Done(s, "request"))
            {
                if (S.activeRequest != null) Complete(s, "request");
                else if (S.offeredRequests.Count > 0) return T("request", "Pick one of Clover's requests on the left for a bonus today.", null);
            }
            if (!Done(s, "sell"))
            {
                // (the Trade Post's sell buttons complete it; "First Paycheck" did too until pass 103 retired it)
                if (S.oreStock != null && S.oreStock.Any(v => v >= 1f)) return T("sell", "You brought ore home! Sell it to Mossby at the Trade Post.", "trade");
            }
            if (!Done(s, "tool"))
            {
                if (S.toolsOwned.Count >= 2) Complete(s, "tool");
                else
                {
                    var next = s.NextTool();
                    if (next != null && S.money >= next.price) return T("tool", $"You can afford the {next.name}! Buy it at the Workbench — it digs much faster.", "workbench");
                }
            }
            if (S.day >= 2 && !Done(s, "launch")) return T("launch", "When you're ready, press LAUNCH to fly down for today's shift.", "launch");
            return AdviceTip(s);
        }

        static Tip T(string id, string text, string station = null)
        {
            if (_tips.TryGetValue(id, out var t) && string.Equals(t.text, text) && t.station == station) return t;
            t = new Tip { id = id, text = text, station = station };
            _tips[id] = t;
            return t;
        }
    }
}
