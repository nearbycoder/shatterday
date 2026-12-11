using System.Collections.Generic;

namespace Shatterday.Core
{
    public class CurioDef
    {
        public string id, name, flavor, hint;
        public long cash;
        public string source;   // "buried", "surface", "ore:<oreId>", "floating", "core", "event"
        public float depth01;   // for buried: 0 surface .. 1 core
        public int site = -1;   // landing-site index the hint refers to (-1 = anywhere)
    }

    public class CurioSet
    {
        public string id, name, bonusText, bonusStat;
        public float bonusValue;
        public CurioDef[] items;
    }

    /// <summary>Clover's Curio Cabinet: 36 collectibles in 7 sets. Completing a set grants a permanent bonus.</summary>
    public static class Curios
    {
        static CurioDef C(string id, string name, long cash, string source, string flavor, string hint, float depth = 0, int site = -1)
            => new CurioDef { id = id, name = name, cash = cash, source = source, flavor = flavor, hint = hint, depth01 = depth, site = site };

        public static readonly CurioSet[] Sets =
        {
            new CurioSet { id = "lost_luggage", name = "Lost Luggage", bonusText = "+10 s of air", bonusStat = "air", bonusValue = 10, items = new[] {
                C("holey_sock", "Holey Sock", 25, "surface", "One sock. The other one is still in the dryer of the universe.", "Lying on the surface near Nose Ridge.", 0, 0),
                C("rubber_chicken", "Rubber Chicken", 25, "buried", "Squeaks in a vacuum. Somehow.", "A few metres under Left Cheek.", 0.06f, 1),
                C("space_lunchbox", "Space Lunchbox", 120, "buried", "Contains one (1) very old sandwich.", "Under Frown Crater, 15 m down.", 0.21f, 2),
                C("helmet_gnome", "Helmet Gnome", 200, "floating", "Sends postcards from everywhere. Currently: here.", "Drifting high above Brow Peak.", 0, 3),
            }},
            new CurioSet { id = "hollyhock_history", name = "Hollyhock History", bonusText = "+15% jetpack fuel", bonusStat = "jetpack", bonusValue = 0.15f, items = new[] {
                C("first_flag", "First Flag of Hollyhock", 50, "surface", "Planted upside down. Nobody noticed for 40 years.", "On the surface at Back Bumps.", 0, 5),
                C("carrot_rocket", "Carrot Rocket Prototype", 120, "buried", "Made it 3 metres. A national holiday.", "Chin Hollow, about 15 m down.", 0.2f, 4),
                C("clover_helmet", "Clover's Old Helmet", 180, "buried", "Still smells of chamomile.", "Deep under Nose Ridge.", 0.3f, 0),
                C("sprout_1", "Sprout-1 Satellite", 250, "event", "Hollyhock's first satellite. It only ever said 'beep'.", "Falls from orbit during a shift. Keep your eyes up!"),
                C("moon_boot", "Moon Boot", 220, "buried", "Size: enormous. Owner: unknown.", "Under Left Cheek, 25 m down.", 0.32f, 1),
                C("landing_photo", "First Landing Photo", 200, "buried", "Everyone blinked.", "Brow Peak, 20 m down.", 0.28f, 3),
            }},
            new CurioSet { id = "space_junk", name = "Space Junk", bonusText = "+20 m scanner range", bonusStat = "scanner", bonusValue = 20, items = new[] {
                C("tv_remote", "TV Remote", 30, "surface", "Channel 4,000,000: still nothing on.", "On the surface at Chin Hollow.", 0, 4),
                C("floppy_disk", "Floppy Disk", 40, "buried", "Holds 1.44 MB. Of what? Nobody dares to look.", "Frown Crater, 8 m down.", 0.1f, 2),
                C("lava_lamp", "Lava Lamp", 400, "buried", "Still bubbling. Groovy.", "Back Bumps, 30 m down.", 0.38f, 5),
                C("wobble_bot", "Wobble Bot", 400, "floating", "Wobbles. Does not fall down.", "Orbiting near Frown Crater.", 0, 2),
                C("fax_machine", "Fax Machine", 60, "buried", "Incoming fax: 'Are you still digging?'", "Under Brow Peak, 12 m down.", 0.15f, 3),
            }},
            new CurioSet { id = "snacks", name = "Snacks", bonusText = "+10% cargo space", bonusStat = "cargo", bonusValue = 0.10f, items = new[] {
                C("fossil_cookie", "Fossil Cookie", 100, "buried", "Best before: the dawn of time.", "Nose Ridge, 18 m down.", 0.22f, 0),
                C("moon_cheese", "Moon Cheese", 600, "buried", "Confirms an old rumour.", "Left Cheek, 35 m down.", 0.45f, 1),
                C("glow_donut", "Glow Donut", 300, "floating", "Sprinkles glow in the dark. Do not ask why.", "Drifting over Chin Hollow.", 0, 4),
                C("starjam_jar", "Jar of Starjam", 300, "ore:starjam", "Homemade. Grandma approves.", "Sometimes found while mining Starjam."),
            }},
            new CurioSet { id = "toys", name = "Toys & Games", bonusText = "+3% triple-hit chance", bonusStat = "crit", bonusValue = 0.03f, items = new[] {
                C("spinning_top", "Spinning Top", 30, "surface", "Still spinning. For 300 years.", "On the surface at Frown Crater.", 0, 2),
                C("yo_yo", "Yo-yo", 30, "buried", "Went down. Never came up.", "Under Back Bumps, 6 m down.", 0.08f, 5),
                C("dice_of_destiny", "Dice of Destiny", 1200, "buried", "Always rolls a 7.", "Chin Hollow, 40 m down.", 0.5f, 4),
                C("grumbleopoly", "Grumbleopoly", 1500, "buried", "Nobody has ever finished a game.", "Deep under Frown Crater.", 0.55f, 2),
                C("comet_kite", "Comet Kite", 250, "floating", "The string is 4 km long.", "Flying high above Back Bumps.", 0, 5),
            }},
            new CurioSet { id = "from_the_deep", name = "From the Deep", bonusText = "+5% Polish bonus", bonusStat = "polish", bonusValue = 0.05f, items = new[] {
                C("frozen_snowman", "Frozen Snowman", 50, "ore:frostcandy", "Carrot nose sold separately.", "Sometimes found while mining Frostcandy."),
                C("silver_thimble", "Silver Thimble", 60, "ore:pebblite", "For very small sewing emergencies.", "Sometimes found while mining Pebblite."),
                C("rusty_key", "Rusty Key", 80, "ore:rustroot", "Opens something. Somewhere.", "Sometimes found while mining Rustroot."),
                C("golden_spoon", "Golden Spoon", 400, "ore:starjam", "For eating Starjam. Obviously.", "Sometimes found while mining Starjam."),
                C("crystal_beetle", "Crystal Beetle", 800, "ore:sugarglass", "Sleeping. Let it sleep.", "Sometimes found while mining Sugarglass."),
                C("glow_shroom", "Glow Shroom", 1200, "ore:glowmoss", "Makes a nice night light.", "Sometimes found while mining Glowmoss."),
                C("void_plum_pit", "Void Plum Pit", 2500, "ore:voidberry", "If you plant it, you get a tiny void.", "Sometimes found while mining Voidberry."),
                C("moon_pearl", "Moon Pearl", 4000, "ore:moonmilk", "Hums a lullaby when you hold it.", "Sometimes found while mining Moonmilk."),
            }},
            new CurioSet { id = "grumble_diary", name = "Grumble's Diary", bonusText = "+10% tool damage", bonusStat = "damage", bonusValue = 0.10f, items = new[] {
                C("diary_1", "Diary Page I", 1500, "buried", "\"Day 4,000,000. Space is big. Nobody waves back.\"", "Nose Ridge, 45 m down.", 0.55f, 0),
                C("diary_2", "Diary Page II", 2500, "buried", "\"Saw a little green planet with flowers. They have a FESTIVAL.\"", "Left Cheek, 55 m down.", 0.65f, 1),
                C("diary_3", "Diary Page III", 4000, "buried", "\"I'll just drop by. Say hello. What could go wrong.\"", "Brow Peak, 60 m down.", 0.72f, 3),
                C("diary_4", "Diary Page IV", 8000, "buried", "\"A tiny miner is digging me. Is this... a friend?\"", "Back Bumps, near the core.", 0.85f, 5),
            }},
        };

        public static readonly CurioDef GrumbleTooth = C("grumble_tooth", "Grumble's First Tooth", 10000, "core", "It was wobbly anyway.", "At the very centre of the Grumble.", 1f);

        public static IEnumerable<CurioDef> All()
        {
            foreach (var s in Sets) foreach (var i in s.items) yield return i;
            yield return GrumbleTooth;
        }

        public static CurioDef Find(string id)
        {
            foreach (var c in All()) if (c.id == id) return c;
            return null;
        }

        public static CurioSet SetOf(string id)
        {
            foreach (var s in Sets) foreach (var i in s.items) if (i.id == id) return s;
            return null;
        }

        public const int TotalInSets = 36;
    }
}
