using System;
using System.IO;
using System.IO.Compression;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Core
{
    /// <summary>JSON save + gzip'd voxel snapshot in persistentDataPath.</summary>
    public static class SaveSystem
    {
        public static string Dir => Path.Combine(Application.persistentDataPath, "saves");
        static string StatePath(int slot) => Path.Combine(Dir, $"slot{slot}.json");
        static string VoxelPath(int slot) => Path.Combine(Dir, $"slot{slot}.vox.gz");

        public static bool Exists(int slot = 0) => File.Exists(StatePath(slot)) && File.Exists(VoxelPath(slot));

        public static void Save(SaveState s, VoxelWorld world, int slot = 0)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                s.savedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var tmp = StatePath(slot) + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(s));
                if (File.Exists(StatePath(slot))) File.Delete(StatePath(slot));
                File.Move(tmp, StatePath(slot));
                if (world != null && world.Density.IsCreated)
                {
                    var vtmp = VoxelPath(slot) + ".tmp";
                    using (var fs = File.Create(vtmp))
                    using (var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
                    using (var bw = new BinaryWriter(gz))
                    {
                        bw.Write(0x5348_4154); // 'SHAT'
                        bw.Write(world.Size);
                        bw.Write(world.Density.ToArray());
                        bw.Write(world.Material.ToArray());
                    }
                    if (File.Exists(VoxelPath(slot))) File.Delete(VoxelPath(slot));
                    File.Move(vtmp, VoxelPath(slot));
                }
            }
            catch (Exception e) { Debug.LogError("Save failed: " + e); }
        }

        public static SaveState LoadState(int slot = 0)
        {
            try
            {
                if (!File.Exists(StatePath(slot))) return null;
                return JsonUtility.FromJson<SaveState>(File.ReadAllText(StatePath(slot)));
            }
            catch (Exception e) { Debug.LogError("Load failed: " + e); return null; }
        }

        public static bool LoadVoxels(VoxelWorld world, int slot = 0)
        {
            try
            {
                using (var fs = File.OpenRead(VoxelPath(slot)))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                using (var br = new BinaryReader(gz))
                {
                    if (br.ReadInt32() != 0x5348_4154) return false;
                    int size = br.ReadInt32();
                    if (size != world.Size) return false;
                    int n = size * size * size;
                    world.Density.CopyFrom(br.ReadBytes(n));
                    world.Material.CopyFrom(br.ReadBytes(n));
                }
                return true;
            }
            catch (Exception e) { Debug.LogError("Voxel load failed: " + e); return false; }
        }

        public static void Delete(int slot = 0)
        {
            if (File.Exists(StatePath(slot))) File.Delete(StatePath(slot));
            if (File.Exists(VoxelPath(slot))) File.Delete(VoxelPath(slot));
        }
    }
}
