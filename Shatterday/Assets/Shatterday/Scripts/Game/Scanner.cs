using System;
using System.Collections.Generic;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>Ore sniffing: finds ore clusters near a point by sampling the voxel grid.</summary>
    public static class Scanner
    {
        public struct Blip
        {
            public Vector3 pos;
            public byte material;
            public int count;
        }

        /// <summary>Surface-ish ore voxels (any ore with density ≥ iso) within range, coarsely clustered.</summary>
        // scratch reused across scans (main thread only): a fresh dictionary, list and capturing sort lambda per
        // scan were steady garbage while digging
        static readonly List<Blip> _findBlips = new List<Blip>(256);
        static readonly Dictionary<int, (Vector3 sum, int n, byte mat, int best)> _cells = new Dictionary<int, (Vector3, int, byte, int)>(512);
        static Vector3 _sortCenter;
        static readonly Comparison<Blip> ByDistance = (a, b) => (a.pos - _sortCenter).sqrMagnitude.CompareTo((b.pos - _sortCenter).sqrMagnitude);

        /// <summary>Sorts blips nearest-first from <paramref name="center"/> without allocating.</summary>
        public static void SortByDistance(List<Blip> blips, Vector3 center)
        {
            _sortCenter = center;
            blips.Sort(ByDistance);
        }

        public static void FindOre(VoxelWorld w, Vector3 center, float range, int step, int maxTier, List<Vector3> results, int max)
        {
            results.Clear();
            var blips = _findBlips;
            Scan(w, center, range, step, blips, maxTier);
            SortByDistance(blips, center);
            for (int i = 0; i < blips.Count && results.Count < max; i++) results.Add(blips[i].pos);
        }

        /// <summary>Clusters ore voxels into ~4 m cells. maxTier filters ore the caller can't dig (−1 = all).</summary>
        public static void Scan(VoxelWorld w, Vector3 center, float range, int step, List<Blip> blips, int maxTier = 99)
        {
            blips.Clear();
            if (!w.Density.IsCreated) return;
            var c = w.WorldToVoxel(center);
            int r = Mathf.CeilToInt(range / w.voxelSize);
            float r2 = r * r;
            var cells = _cells;
            cells.Clear();
            int cx0 = Mathf.RoundToInt(c.x), cy0 = Mathf.RoundToInt(c.y), cz0 = Mathf.RoundToInt(c.z);
            for (int z = -r; z <= r; z += step)
            for (int y = -r; y <= r; y += step)
            for (int x = -r; x <= r; x += step)
            {
                if (x * x + y * y + z * z > r2) continue;
                int vx = cx0 + x, vy = cy0 + y, vz = cz0 + z;
                if (!w.InBounds(vx, vy, vz)) continue;
                int i = w.Index(vx, vy, vz);
                if (w.Density[i] < VoxelWorld.Iso) continue;
                byte m = w.Material[i];
                if (!VoxelMaterials.IsOre(m)) continue;
                if (VoxelMaterials.Get(m).hardness > maxTier) continue;
                int key = ((vx >> 2) * 73856093) ^ ((vy >> 2) * 19349663) ^ ((vz >> 2) * 83492791) ^ m;
                var p = w.VoxelToWorld(new Vector3(vx, vy, vz));
                if (cells.TryGetValue(key, out var e)) cells[key] = (e.sum + p, e.n + 1, m, e.best);
                else cells[key] = (p, 1, m, 0);
            }
            foreach (var kv in cells)
                blips.Add(new Blip { pos = kv.Value.sum / kv.Value.n, material = kv.Value.mat, count = kv.Value.n * step * step * step });
        }

        /// <summary>Finds the solid voxels farthest from everything else — the last crumbs of the Grumble.</summary>
        public static bool NearestSolid(VoxelWorld w, Vector3 from, int step, out Vector3 pos)
        {
            pos = default;
            if (!w.Density.IsCreated) return false;
            float best = float.MaxValue;
            int n = w.Size;
            for (int z = 0; z < n; z += step)
            for (int y = 0; y < n; y += step)
            for (int x = 0; x < n; x += step)
            {
                int i = w.Index(x, y, z);
                if (w.Density[i] < VoxelWorld.Iso || w.Material[i] == VoxelMaterials.Padstone) continue;
                var p = w.VoxelToWorld(new Vector3(x, y, z));
                float d = (p - from).sqrMagnitude;
                if (d < best) { best = d; pos = p; }
            }
            return best < float.MaxValue;
        }
    }
}
