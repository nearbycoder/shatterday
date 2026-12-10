using UnityEngine;

namespace Shatterday.Voxel
{
    public struct VoxelMaterialInfo
    {
        public string id;
        public string displayName;
        public Color32 color;      // alpha = emission strength
        public int hardness;       // minimum tool tier able to dig it
        public float digSpeed;     // multiplier on removal rate
        public bool isOre;
        public bool explosive;     // Moonmilk pops when hit
    }

    /// <summary>
    /// Fixed material ids used by the voxel grid. Display names, prices and depth bands
    /// live in GameData (JSON) so the economy sim and the game share one source of truth.
    /// </summary>
    public static class VoxelMaterials
    {
        public const int MaxMaterials = 32;

        public const byte Air = 0;
        public const byte Fluffstone = 1;
        public const byte Grumblestone = 2;
        public const byte Bramblerock = 3;
        public const byte Sulkstone = 4;
        public const byte Heartshell = 5;
        public const byte Padstone = 6;
        public const byte Frostcandy = 7;
        public const byte Pebblite = 8;
        public const byte Rustroot = 9;
        public const byte Starjam = 10;
        public const byte Sugarglass = 11;
        public const byte Glowmoss = 12;
        public const byte Voidberry = 13;
        public const byte Moonmilk = 14;
        public const byte Grumbleheart = 15;

        public const byte FirstOre = Frostcandy;
        public const byte LastOre = Grumbleheart;
        public const byte FirstRock = Fluffstone;
        public const byte LastRock = Heartshell;

        static readonly VoxelMaterialInfo[] _infos = new VoxelMaterialInfo[MaxMaterials];

        static VoxelMaterials()
        {
            for (int i = 0; i < MaxMaterials; i++)
                _infos[i] = new VoxelMaterialInfo { id = "unused" + i, displayName = "?", color = new Color32(255, 0, 255, 0), hardness = 1, digSpeed = 1 };
            Set(Air, "air", "Nothing", new Color32(0, 0, 0, 0), 0, 1, false);
            Set(Fluffstone, "fluffstone", "Fluffstone", new Color32(186, 158, 174, 0), 1, 1.35f, false);
            Set(Grumblestone, "grumblestone", "Grumblestone", new Color32(120, 110, 152, 0), 1, 1.0f, false);
            Set(Bramblerock, "bramblerock", "Bramblerock", new Color32(104, 76, 112, 0), 2, 0.8f, false);
            Set(Sulkstone, "sulkstone", "Sulkstone", new Color32(60, 70, 106, 0), 3, 0.6f, false);
            Set(Heartshell, "heartshell", "Heartshell", new Color32(146, 48, 68, 30), 4, 0.5f, false);
            Set(Padstone, "padstone", "Landing Pad", new Color32(236, 224, 200, 0), 99, 0f, false);
            Set(Frostcandy, "frostcandy", "Frostcandy", new Color32(150, 222, 255, 90), 1, 1.2f, true);
            // cool slate silver, mid value: the cream read as dirt (eval14) and the bright pearl, with its glow, as
            // "unlit paper-white cutouts" that blew out the HUD (eval15, eval16). Against warm sand it stands out by hue.
            Set(Pebblite, "pebblite", "Pebblite", new Color32(170, 182, 212, 55), 1, 1.0f, true);
            Set(Rustroot, "rustroot", "Rustroot", new Color32(218, 78, 58, 80), 1, 0.95f, true);   // rust red: an orange vein vanished into the sandy crust (eval11)
            Set(Starjam, "starjam", "Starjam", new Color32(255, 196, 52, 150), 2, 0.8f, true);
            Set(Sugarglass, "sugarglass", "Sugarglass", new Color32(255, 132, 204, 160), 2, 0.85f, true);
            Set(Glowmoss, "glowmoss", "Glowmoss", new Color32(110, 255, 140, 210), 3, 0.75f, true);
            Set(Voidberry, "voidberry", "Voidberry", new Color32(140, 74, 236, 190), 3, 0.65f, true);
            Set(Moonmilk, "moonmilk", "Moonmilk", new Color32(246, 240, 255, 255), 3, 0.7f, true, explosive: true);
            Set(Grumbleheart, "grumbleheart", "Grumbleheart", new Color32(255, 58, 92, 255), 4, 0.55f, true);
        }

        static void Set(byte id, string key, string name, Color32 c, int hardness, float speed, bool ore, bool explosive = false)
        {
            _infos[id] = new VoxelMaterialInfo { id = key, displayName = name, color = c, hardness = hardness, digSpeed = speed, isOre = ore, explosive = explosive };
        }

        public static ref readonly VoxelMaterialInfo Get(byte id) => ref _infos[id];

        public static bool IsOre(byte id) => id >= FirstOre && id <= LastOre;
        public static bool IsRock(byte id) => id >= FirstRock && id <= LastRock;

        public static byte FromKey(string key)
        {
            for (int i = 0; i < MaxMaterials; i++) if (_infos[i].id == key) return (byte)i;
            return Air;
        }

        public static Color DisplayColor(byte id)
        {
            var c = _infos[id].color;
            return new Color(c.r / 255f, c.g / 255f, c.b / 255f, 1f);
        }
    }
}
