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

        // one long-lived buffer for the voxel snapshot: ToArray()/ReadBytes() made 12 MB of garbage per save, which
        // tripped a collection at nearly every day's end
        static byte[] _scratch;
        static byte[] Scratch(int n) => _scratch != null && _scratch.Length == n ? _scratch : (_scratch = new byte[n]);

        static int ReadFully(BinaryReader br, byte[] buf, int n)
        {
            int got = 0;
            while (got < n)
            {
                int r = br.Read(buf, got, n - got);
                if (r <= 0) break;
                got += r;
            }
            return got;
        }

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
                        int n = world.Density.Length;
                        var buf = Scratch(n);
                        world.Density.CopyTo(buf); bw.Write(buf, 0, n);
                        world.Material.CopyTo(buf); bw.Write(buf, 0, n);
                        if (world.Wear.IsCreated && world.Wear.Length == n) { world.Wear.CopyTo(buf); bw.Write(buf, 0, n); }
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
                    var buf = Scratch(n);
                    if (ReadFully(br, buf, n) != n) return false;
                    world.Density.CopyFrom(buf);
                    if (ReadFully(br, buf, n) != n) return false;
                    world.Material.CopyFrom(buf);
                    // older saves stop here: their craters come back weathered
                    if (world.Wear.IsCreated)
                    {
                        if (ReadFully(br, buf, n) == n) world.Wear.CopyFrom(buf);
                        else world.ClearWear();
                    }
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
