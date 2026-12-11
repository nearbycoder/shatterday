using System.Collections.Generic;

namespace Shatterday.Core
{
    public class AchievementDef { public string id, name, desc; }

    public static class Achievements
    {
        static AchievementDef A(string id, string name, string desc) => new AchievementDef { id = id, name = name, desc = desc };

        /// <summary>
        /// Real feats only (pass 103): a paycheck, a cup of tea, a bank trip, a first buy or a blackout unlocked on day
        /// one whatever you did, and "Achievement! Tea Time" over the first morning said nothing (eval20 fun critic:
        /// "drop cheap achievements"). An id dropped from here no longer unlocks (GameSession.Unlock checks Exists),
        /// and one an older save already holds isn't counted (Count).
        /// </summary>
        public static readonly AchievementDef[] All =
        {
            A("employee_of_the_month", "Burrowfolk of the Month", "Finish 10 Requests."),
            A("full_toolbox", "Full Toolbox", "Own every tool."),
            A("buddy_band", "Buddy Band", "Own all four Buddies."),
            A("hundred_grand", "Hundred Grand", "Have $100,000 at once."),
            A("millionaire", "Millionaire Mole", "Earn $1,000,000 in total."),
            A("mineralogist", "Mineralogist", "Find all nine ores."),
            A("one_percent", "A Little Off the Top", "Shatter a first sliver of the Grumble."),
            A("ten_percent", "Ten Percent Trim", "Shatter a tenth of the Grumble."),
            A("quarter", "Quarter Pounder", "Shatter a quarter of the Grumble."),
            A("halfway", "Halfway There", "Shatter half of the Grumble."),
            A("three_quarters", "Almost Pebble", "Shatter three quarters of the Grumble."),
            A("shattered", "SHATTERDAY!", "Shatter the Big Grumble before impact."),
            A("deep_25", "Down the Burrow", "Reach 25 m below a landing pad."),
            A("deep_50", "Fifty Down", "Reach 50 m below a landing pad."),
            A("core", "Heart to Heart", "Reach the centre of the Grumble."),
            A("hand_digger", "Hand Made", "Dig 100,000 m³ yourself."),
            A("ten_finds", "Collector", "Find 10 curios."),
            A("all_finds", "Curator", "Fill Clover's Curio Cabinet."),
            A("first_set", "Complete Set", "Complete a curio set."),
            A("diary", "Dear Diary", "Read all of Grumble's Diary."),
            A("moonmilk_pop", "Pop Goes the Moonmilk", "Pop a Moonmilk crystal."),
            A("airborne", "Frequent Flyer", "Stay airborne for 15 seconds."),
            A("survivor", "Weathered", "Survive a Pebble Shower and a Sun Sneeze."),
            A("bungee", "On a Leash", "Bungee home from 50 m away."),
            A("close_call", "Close Call", "Get home with less than 3 seconds of air."),
            A("no_blackouts", "Never Napped", "Shatter the Grumble without ever blacking out."),
            A("big_sale", "Big Sale", "Make a $100,000 sale in one go."),
        };

        static HashSet<string> _ids;
        public static bool Exists(string id)
        {
            if (_ids == null) { _ids = new HashSet<string>(); foreach (var a in All) _ids.Add(a.id); }
            return _ids.Contains(id);
        }

        /// <summary>How many of <paramref name="ids"/> are achievements today (an old save may hold retired ones).</summary>
        public static int Count(List<string> ids)
        {
            int n = 0;
            if (ids != null) foreach (var id in ids) if (Exists(id)) n++;
            return n;
        }

        public static AchievementDef Get(string id)
        {
            foreach (var a in All) if (a.id == id) return a;
            return null;
        }
    }
}
