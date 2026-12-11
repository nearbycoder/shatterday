using System.Collections.Generic;

namespace Shatterday.Core
{
    public class AchievementDef { public string id, name, desc; }

    public static class Achievements
    {
        static AchievementDef A(string id, string name, string desc) => new AchievementDef { id = id, name = name, desc = desc };

        public static readonly AchievementDef[] All =
        {
            A("first_paycheck", "First Paycheck", "Sell some ore to Mossby."),
            A("quota_met", "Quota Met", "Finish one of Clover's Requests."),
            A("employee_of_the_month", "Burrowfolk of the Month", "Finish 10 Requests."),
            A("tea_time", "Tea Time", "Have a cup of Clover's tea before a shift."),
            A("first_bank", "Round Trip", "Walk a pouchful back to the Teacup and bank it."),
            A("second_wind", "Second Wind", "Get saved by the emergency puff."),
            A("nap_time", "Nap Time", "Black out on the Grumble. Oops."),
            A("in_the_groove", "In the Groove", "Push your Groove to x1.5."),
            A("tool_thumper_hammer", "Thump!", "Buy the Thumper Hammer."),
            A("tool_twirly_drill", "Twirly Whirly", "Buy the Twirly Drill."),
            A("tool_buzzy_saw", "Bzzzzt!", "Buy the Buzzy Saw."),
            A("tool_sunbeam_laser", "Pew Pew", "Buy the Sunbeam Laser."),
            A("tool_plasma_whisk", "Whisk It", "Buy the Plasma Whisk."),
            A("tool_bumblebee_swarm", "Beehive", "Buy the Bumblebee Swarm."),
            A("full_toolbox", "Full Toolbox", "Own every tool."),
            A("first_buddy", "Buddy System", "Buy your first Buddy."),
            A("buddy_band", "Buddy Band", "Own all four Buddies."),
            A("first_cannon", "Veggie Artillery", "Install your first Garden Deck cannon."),
            A("hundred_grand", "Hundred Grand", "Have $100,000 at once."),
            A("millionaire", "Millionaire Mole", "Earn $1,000,000 in total."),
            A("mineralogist", "Mineralogist", "Find all nine ores."),
            A("one_percent", "A Little Off the Top", "Shatter 1% of the Grumble."),
            A("ten_percent", "Ten Percent Trim", "Shatter 10% of the Grumble."),
            A("quarter", "Quarter Pounder", "Shatter 25% of the Grumble."),
            A("halfway", "Halfway There", "Shatter 50% of the Grumble."),
            A("three_quarters", "Almost Pebble", "Shatter 75% of the Grumble."),
            A("shattered", "SHATTERDAY!", "Shatter the Big Grumble before impact."),
            A("deep_25", "Down the Burrow", "Reach 25 m below a landing pad."),
            A("deep_50", "Fifty Down", "Reach 50 m below a landing pad."),
            A("core", "Heart to Heart", "Reach the centre of the Grumble."),
            A("hand_digger", "Hand Made", "Dig 100,000 m³ yourself."),
            A("deep_breath", "Deep Breath", "Max out your Bubble Tanks."),
            A("first_find", "Finders Keepers", "Find your first curio."),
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

        public static AchievementDef Get(string id)
        {
            foreach (var a in All) if (a.id == id) return a;
            return null;
        }
    }
}
