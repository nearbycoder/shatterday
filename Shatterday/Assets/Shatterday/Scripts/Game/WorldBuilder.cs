using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>Creates the Big Grumble: voxel field, landing pads, and the saved/loaded state.</summary>
    public static class WorldBuilder
    {
        public const int Chunks = 10;           // 10 × 16 = 160 voxels per axis (room for lumps on a 56-voxel radius)
        public const float VoxelSize = 1f;
        public const float Radius = 56f;         // voxels
        public const float PadRadius = 2.6f;

        public static VoxelWorld CreateWorld(Transform parent = null)
        {
            var go = new GameObject("BigGrumble");
            if (parent) go.transform.SetParent(parent, false);
            go.layer = Layers.Terrain;
            var w = go.AddComponent<VoxelWorld>();
            w.terrainMaterial = Mats.Terrain;
            w.Allocate(Chunks, VoxelSize);
            go.AddComponent<OreCrystals>().world = w;
            return w;
        }

        /// <summary>Fresh asteroid for a new game. Fills pad positions into the save.</summary>
        public static void Generate(VoxelWorld w, GameSession session)
        {
            var s = session.S;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            AsteroidGenerator.Generate(w, new AsteroidGenerator.Settings { seed = s.seed, radius = Radius, keepOut = SiteDirs(session) });
            long tRock = sw.ElapsedMilliseconds;
            GrumbleSculpt.Apply(w);   // the face's brows, sockets, cheeks and scowl, carved into the rock (pass 85)
            s.faceSculpted = true;
            w.ClearWear();
            s.pads.Clear(); s.padUps.Clear();
            foreach (var site in session.Data.sites)
            {
                var dir = site.Dir;
                var p = w.SurfacePoint(dir);
                // average the surface normal over a few nearby rays so the pad sits level-ish
                var up = dir.normalized;
                AsteroidGenerator.StampPad(w, p, up, PadRadius);
                AsteroidGenerator.ThinOreNear(w, p);
                s.pads.Add(p + up * 0.5f);
                s.padUps.Add(up);
            }
            Geodes.Stamp(w, s);
            long tCarved = sw.ElapsedMilliseconds;
            w.BuildAll();
            Debug.Log($"[SHATTERDAY] world: rock {tRock} ms, face, pads and geodes {tCarved - tRock} ms, surface {sw.ElapsedMilliseconds - tCarved} ms");
            s.initialVolume = w.InitialVolume;
            s.remainingVolume = w.RemainingVolume;
        }

        /// <summary>A new game on the asteroid the title is already showing: copies what <see cref="Generate"/> noted.</summary>
        public static void Adopt(SaveState s, SaveState from)
        {
            s.faceSculpted = from.faceSculpted;
            s.pads = from.pads; s.padUps = from.padUps; s.geodes = from.geodes;
            s.initialVolume = from.initialVolume; s.remainingVolume = from.remainingVolume;
        }

        /// <summary>Restores a saved asteroid. Returns false when the voxel file is missing or corrupt.</summary>
        public static bool Load(VoxelWorld w, GameSession session, int slot)
        {
            if (!SaveSystem.LoadVoxels(w, slot)) return false;
            // the first surface isn't saved: replay the seed for it (the mesher's depth bands)
            AsteroidGenerator.Describe(w, session.S.seed, Radius, SiteDirs(session));
            w.BuildAll();
            w.SetInitialVolume(session.S.initialVolume);
            session.S.remainingVolume = w.RemainingVolume;
            return true;
        }

        static Vector3[] SiteDirs(GameSession session)
        {
            var sites = session.Data.sites;
            var dirs = new Vector3[sites.Length];
            for (int i = 0; i < sites.Length; i++) dirs[i] = sites[i].Dir;
            return dirs;
        }

        public static Vector3 PadPosition(GameSession s, int site) => site < s.S.pads.Count ? s.S.pads[site] : Vector3.up * Radius;
        public static Vector3 PadUp(GameSession s, int site) => site < s.S.padUps.Count ? s.S.padUps[site].normalized : Vector3.up;
    }

    public static class Layers
    {
        public const int Default = 0;
        public const int Terrain = 0;   // voxel chunks + props share Default so raycasts stay simple
        public const int Player = 2;    // Ignore Raycast: Pip never blocks the camera or mining rays
    }
}
