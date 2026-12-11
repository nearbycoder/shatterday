using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shatterday.Testing;
using UnityEditor;
using UnityEngine;

namespace Shatterday.EditorTools
{
    /// <summary>
    /// Progression bot runs. tools/unity-batch.sh -executeMethod Shatterday.EditorTools.SimCI.Run [-sim-only a,b] [-sim-seed N] [-sim-out dir]
    /// </summary>
    public static class SimCI
    {
        public static List<EconomySim.Config> Matrix(int seed) => new List<EconomySim.Config>
        {
            new EconomySim.Config { name = "classic_balanced", difficulty = "classic", strategy = "balanced", skill = 0.85f, seed = seed },
            new EconomySim.Config { name = "classic_casual", difficulty = "classic", strategy = "balanced", skill = 0.55f, seed = seed },
            new EconomySim.Config { name = "classic_novice", difficulty = "classic", strategy = "balanced", skill = 0.4f, seed = seed },
            new EconomySim.Config { name = "classic_greedy", difficulty = "classic", strategy = "greedy", skill = 0.7f, seed = seed },
            new EconomySim.Config { name = "classic_coached", difficulty = "classic", strategy = "greedy", skill = 0.7f, seed = seed, followsCoach = true },
            new EconomySim.Config { name = "classic_toolrush", difficulty = "classic", strategy = "toolrush", skill = 0.85f, seed = seed },
            new EconomySim.Config { name = "tough_balanced", difficulty = "tough", strategy = "balanced", skill = 0.8f, seed = seed },
            new EconomySim.Config { name = "cozy_greedy", difficulty = "cozy", strategy = "greedy", skill = 0.5f, seed = seed, maxDays = 160 },
        };

        static string Arg(string name, string def)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
        }

        public static void Run()
        {
            int code = 0;
            try
            {
                int seed = int.Parse(Arg("-sim-seed", "4242"));
                string only = Arg("-sim-only", "");
                string outDir = Arg("-sim-out", Path.GetFullPath(Path.Combine(Application.dataPath, "../../builds/sim")));
                EconomySim.TraceDay = int.Parse(Arg("-sim-trace-day", "-1"));
                var m = new List<EconomySim.Config>();
                foreach (var sd in Arg("-sim-seeds", seed.ToString()).Split(','))
                {
                    int sv = int.Parse(sd);
                    foreach (var c in Matrix(sv)) { if (sv != seed || Arg("-sim-seeds", "") != "") c.name += "_s" + sv; m.Add(c); }
                }
                if (!string.IsNullOrEmpty(only))
                {
                    var names = only.Split(',');
                    m = m.Where(c => names.Any(n => c.name.StartsWith(n))).ToList();
                }
                // -sim-tweaks "a|b=1.2;c=0.9": each tweak set runs the whole matrix again (EconomySim.Config.tweak, for tuning)
                string tweaks = Arg("-sim-tweaks", "");
                if (tweaks != "")
                {
                    var all = new List<EconomySim.Config>();
                    foreach (var tw in tweaks.Split('|'))
                        foreach (var c in m)
                            all.Add(new EconomySim.Config { name = c.name + (tw == "" ? "" : "~" + tw.Replace(';', '+')), difficulty = c.difficulty, strategy = c.strategy, skill = c.skill, seed = c.seed, maxDays = c.maxDays, followsCoach = c.followsCoach, tweak = tw });
                    m = all;
                }
                EconomySim.RunMatrix(m, outDir);
                CI.Log("SIM done → " + outDir);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
