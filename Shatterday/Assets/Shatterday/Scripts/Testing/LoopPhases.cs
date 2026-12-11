using Shatterday.Core;
using UnityEngine;
using UnityEngine.LowLevel;

namespace Shatterday.Testing
{
    /// <summary>
    /// Play bot only: where a slow frame's main-thread time went before rendering. Stamps the start of the player
    /// loop's Initialization, Update, PreLateUpdate and PostLateUpdate phases, and on a frame that took more than
    /// 30 ms up to PostLateUpdate leaves a "phase" mark (pre = input, physics and early systems; upd = Update and
    /// coroutines; late = LateUpdate and UI Toolkit's update), which the bot's hitch list prints. Pass 103: eval20's
    /// one hitch, "0s hub 221ms (loop 214 sync 7)", carried no mark at all, so nothing said what it was.
    /// </summary>
    public static class LoopPhases
    {
        static long _t0, _tUpd, _tLate;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-shatterday-playbot") < 0) return;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            Insert(ref loop, typeof(UnityEngine.PlayerLoop.Initialization), () => _t0 = Now());
            Insert(ref loop, typeof(UnityEngine.PlayerLoop.Update), () => _tUpd = Now());
            Insert(ref loop, typeof(UnityEngine.PlayerLoop.PreLateUpdate), () => _tLate = Now());
            Insert(ref loop, typeof(UnityEngine.PlayerLoop.PostLateUpdate), Stamp);
            PlayerLoop.SetPlayerLoop(loop);
        }

        static void Stamp()
        {
            if (!Telemetry.On) return;
            long t = Now();
            double total = Ms(_t0, t);
            if (total > 30.0) Telemetry.Mark("phase", $"pre{Ms(_t0, _tUpd):0}/upd{Ms(_tUpd, _tLate):0}/late{Ms(_tLate, t):0}");
            // off the shift (the hub, the report), every frame over 12 ms says itself in the log with what ran in it,
            // so a stall the 33 ms hitch line never caught still shows where the time goes (pass 103)
            var g = Shatterday.Game.GameRoot.I;
            if (total > 12.0 && g != null && g.Current != Shatterday.Game.GameRoot.Mode.Shift)
                Debug.Log($"[SHATTERDAY] slow {g.Current} frame {Time.frameCount}: {total:0} ms (pre{Ms(_t0, _tUpd):0}/upd{Ms(_tUpd, _tLate):0}/late{Ms(_tLate, t):0}) {Telemetry.MarksSince(Time.frameCount)}");
        }

        static long Now() => System.Diagnostics.Stopwatch.GetTimestamp();
        static double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        static void Insert(ref PlayerLoopSystem loop, System.Type phase, PlayerLoopSystem.UpdateFunction fn)
        {
            var subs = loop.subSystemList;
            for (int i = 0; i < subs.Length; i++)
            {
                if (subs[i].type != phase) continue;
                var inner = subs[i].subSystemList ?? new PlayerLoopSystem[0];
                var list = new PlayerLoopSystem[inner.Length + 1];
                list[0] = new PlayerLoopSystem { type = typeof(LoopPhases), updateDelegate = fn };
                System.Array.Copy(inner, 0, list, 1, inner.Length);
                subs[i].subSystemList = list;
                return;
            }
        }
    }
}
