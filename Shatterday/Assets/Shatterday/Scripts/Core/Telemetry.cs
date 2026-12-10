using System.Collections.Generic;

namespace Shatterday.Core
{
    /// <summary>
    /// Cheap counters the play bot reads to measure feedback ("did this hit make a sound and a puff?").
    /// Off unless a test bot switches it on, so normal play pays for one bool check per call.
    /// </summary>
    public static class Telemetry
    {
        public static bool On;
        static readonly Dictionary<string, int> _counts = new Dictionary<string, int>();

        public static void Count(string key, int n = 1)
        {
            if (!On) return;
            _counts.TryGetValue(key, out var c);
            _counts[key] = c + n;
        }

        public static int Get(string key) => _counts.TryGetValue(key, out var c) ? c : 0;

        // ring of recent "what just happened" marks, so a slow frame can be blamed on something
        const int MarkCap = 32;
        static readonly string[] _markCat = new string[MarkCap], _markId = new string[MarkCap];
        static readonly int[] _markFrame = new int[MarkCap];
        static int _markN;

        public static void Mark(string cat, string id)
        {
            if (!On) return;
            int i = _markN++ % MarkCap;
            _markCat[i] = cat; _markId[i] = id; _markFrame[i] = UnityEngine.Time.frameCount;
        }

        /// <summary>Marks made in or after <paramref name="frame"/> ("load:Audio/x vo:clover.intro").</summary>
        public static string MarksSince(int frame)
        {
            var sb = new System.Text.StringBuilder();
            int n = System.Math.Min(_markN, MarkCap);
            for (int k = n; k >= 1; k--)
            {
                int i = (_markN - k) % MarkCap;
                if (_markFrame[i] < frame) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(_markCat[i]).Append(':').Append(_markId[i]);
            }
            return sb.ToString();
        }

        /// <summary>Times a scope; anything slower than 12 ms leaves a "slow" mark so a hitch names its culprit.</summary>
        public readonly struct Probe : System.IDisposable
        {
            readonly long _t0; readonly string _name;
            public Probe(string name) { _name = name; _t0 = On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0; }
            public void Dispose()
            {
                if (!On || _t0 == 0) return;
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - _t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (ms > 12.0) Mark("slow", _name + " " + ms.ToString("0"));
            }
        }
        public static Probe Watch(string name) => new Probe(name);
        public static IReadOnlyDictionary<string, int> All => _counts;
    }
}
