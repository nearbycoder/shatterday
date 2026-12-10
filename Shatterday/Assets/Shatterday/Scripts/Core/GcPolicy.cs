using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace Shatterday.Core
{
    /// <summary>
    /// Keeps garbage collection out of the action. At boot the managed heap is grown once (so small
    /// allocations don't keep tripping collections), then automatic collection is switched to manual
    /// in players: we collect at safe points (shift report, back at the Turnip) only once the heap has
    /// actually grown, and fall back to incremental collection if a shift ever runs hot.
    /// </summary>
    public static class GcPolicy
    {
        static long _baseline;
        static long _budget;
        static bool _manual;
        static float _nextCheck;

        public static long UsedBytes => Profiler.GetMonoUsedSizeLong();

        public static void Init()
        {
            bool mobile = Application.isMobilePlatform;
            PreGrow(mobile ? 24 : 64);
            _budget = (mobile ? 48L : 160L) * 1024 * 1024;
#if !UNITY_EDITOR
            try { GarbageCollector.GCMode = GarbageCollector.Mode.Manual; _manual = true; }
            catch (System.Exception) { _manual = false; }
#endif
            System.GC.Collect();
            _baseline = UsedBytes;
        }

        /// <summary>Allocate and drop a block of small arrays so the heap reserves room up front.</summary>
        static void PreGrow(int megabytes)
        {
            // small blocks, as Unity recommends, so the GC treats them as ordinary heap
            var tmp = new object[megabytes * 256];
            for (int i = 0; i < tmp.Length; i++) tmp[i] = new byte[4096 - 32];
            tmp = null;
        }

        /// <summary>A loading-screen-like moment: collect if the heap has grown enough to be worth it.</summary>
        public static void SafePoint(bool force = false)
        {
            long grown = UsedBytes - _baseline;
            if (!force && grown < _budget / 2) return;
            System.GC.Collect();
            _baseline = UsedBytes;
        }

        /// <summary>Per-frame guard: if a long shift allocates past the budget, collect in small slices.</summary>
        public static void Tick()
        {
            if (!_manual || Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 1f;
            if (UsedBytes - _baseline > _budget)
            {
                GarbageCollector.CollectIncremental(2_000_000);   // 2 ms slice
                _baseline = UsedBytes;
            }
        }
    }
}
