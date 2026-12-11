using System;
using System.Collections.Generic;
using UnityEngine;

namespace Shatterday.Core
{
    [Serializable] public class LevelEntry { public string id; public int level; }
    [Serializable] public class CountEntry { public string id; public int count; }
    /// <summary>A jackpot geode (see Game/Geodes.cs): hollow, crystal-lined, with a cache of rarer ore inside.</summary>
    [Serializable] public class GeodeState { public Vector3 pos; public float radius; public byte material, cache; public bool cracked; }

    [Serializable]
    public class RequestState
    {
        public string kind;      // dig, ore, depth, distance, rock, geode, curio, satellite, shelter, comet, hiccup
        public string target;    // ore id / rock id / curio id / event kind
        public float amount;
        public long reward;
        public string difficulty; // easy / medium / hard, or "dare" (pass 105)
        public string text;
        public float progress;
        public bool complete;
        /// <summary>A dare (pass 105): Clover keeps this much if it's missed, and there's no half pay. 0 = not a dare.</summary>
        public long stake;
        /// <summary>A dare's tighter limit, where it has one (the satellite dare: seconds after the crash).</summary>
        public float limit;
    }

    [Serializable]
    public class MarketEntry
    {
        public float swing = 1f;      // daily random-walk multiplier around the usual price
        public float lastChange;      // % change vs yesterday (for ▲▼)
        public float saturation;      // 0..0.95, from your own sales
    }

    [Serializable]
    public class DayStat
    {
        public int day;
        public float dugByHand, dugByAuto;
        public long earned, spent;
        public float maxDepth;
        public long moneyEnd;
        public double remaining;
        public double dent;      // m³ the Grumble lost during this day's shift (0 in older saves)
        public bool blackout;
        public string request;   // the kind of Clover's request taken that day (the next two days offer other kinds)
    }

    /// <summary>Everything that persists between sessions (except the voxel grid, saved separately).</summary>
    [Serializable]
    public class SaveState
    {
        public int version = 1;
        public int seed;
        public string difficulty = "classic";
        public int day = 1;
        public int marketDay;          // last day the ore market moved (it moves at launch; see GameSession.BeginShift)
        public long money;
        public long totalEarned;
        public string currentTool = "pebble_pick";
        public List<string> toolsOwned = new List<string> { "pebble_pick" };
        public List<LevelEntry> levels = new List<LevelEntry>();
        public float[] oreStock;          // Turnip storage (units), indexed like GameData.ores
        public MarketEntry[] market;
        public List<string> slots = new List<string>();      // installed cannon ids, "" = open but empty
        public List<string> cannonStorage = new List<string>();
        public List<CountEntry> cannonCopiesBought = new List<CountEntry>();
        public List<CountEntry> popperStock = new List<CountEntry>();
        public List<string> finds = new List<string>();
        public List<string> achievements = new List<string>();
        public List<string> seenOres = new List<string>();
        public List<string> flags = new List<string>();      // story flags, tutorial steps
        public List<string> ritualsToday = new List<string>();
        public int fittedDay;          // the day Clover last fitted an upgrade (one fitting a morning, GameSession.FittingOffer)
        public string fittedId = "";   // which one
        public List<RequestState> offeredRequests = new List<RequestState>();
        public RequestState activeRequest;
        public int site;
        public int requestsCompleted;
        public int blackouts;
        public int milestone = -1;
        public string lastEvent = "";  // next rung of the dig ladder (-1 = old save: catch up silently)
        // the days the Grumble's events struck and which (pass 95: an event never comes back within three days)
        public List<int> eventDays = new List<int>();
        public List<string> eventKinds = new List<string>();
        public double initialVolume;
        public double remainingVolume;
        public float dugByHandTotal, dugByAutoTotal;
        public float maxDepthEver;
        public float emaDug = 40, emaOreUnits = 30, emaDistance = 120;
        public List<DayStat> history = new List<DayStat>();
        public bool won, lost;
        public int cracksSeen;      // how many of the Grumble's progress cracks the player has been shown
        public int bites;           // how many cracks have taken their bite out of the Grumble's rim (GrumbleBites)
        public bool faceSculpted;   // the face is carved into this rock (GrumbleSculpt, pass 85); older saves keep stuck-on features
        public float[] outline0;    // the Grumble's outline from the hub on day 1 (GrumbleBites.Outline), for the shift report
        public List<Vector4> digSpots = new List<Vector4>();  // where the digging went: xyz = direction from the centre, w = m³
        public int ngPlus;          // New Game+ round (0 = first run); curios + achievements carry over
        public List<Vector3> pads = new List<Vector3>();     // landing pad surface points (world space, asteroid at origin)
        public List<Vector3> padUps = new List<Vector3>();
        public List<Vector3> flags3d = new List<Vector3>();  // breadcrumb flags planted on the rock
        public List<GeodeState> geodes = new List<GeodeState>();
        public int geodesCracked;
        public long savedAtUnix;

        public int Level(string id)
        {
            foreach (var e in levels) if (e.id == id) return e.level;
            return 0;
        }

        public void SetLevel(string id, int level)
        {
            foreach (var e in levels) if (e.id == id) { e.level = level; return; }
            levels.Add(new LevelEntry { id = id, level = level });
        }

        public int Count(List<CountEntry> list, string id)
        {
            foreach (var e in list) if (e.id == id) return e.count;
            return 0;
        }

        public void SetCount(List<CountEntry> list, string id, int count)
        {
            foreach (var e in list) if (e.id == id) { e.count = count; return; }
            list.Add(new CountEntry { id = id, count = count });
        }

        public bool HasFlag(string f) => flags.Contains(f);
        public void SetFlag(string f) { if (!flags.Contains(f)) flags.Add(f); }
    }
}
