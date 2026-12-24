using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Shatterday.Voxel;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Shatterday.Core
{
    /// <summary>JSON save + gzip'd voxel snapshot in persistentDataPath. In a browser: the same two, in the page's
    /// own database (see <see cref="Web"/>), written together and skipping the voxels when the rock hasn't changed.</summary>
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

        public static bool Exists(int slot = 0) => Web.On ? Web.FileExists(StateKey(slot)) && Web.FileExists(VoxelKey(slot))
            : File.Exists(StatePath(slot)) && File.Exists(VoxelPath(slot));

        public static void Save(SaveState s, VoxelWorld world, int slot = 0)
        {
            try
            {
                if (Web.On) { SaveWeb(s, world, slot); return; }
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
                if (Web.On)
                {
                    var b = Web.FileRead(StateKey(slot));
                    return b == null ? null : Read(Encoding.UTF8.GetString(b));
                }
                if (!File.Exists(StatePath(slot))) return null;
                return Read(File.ReadAllText(StatePath(slot)));
            }
            catch (Exception e) { Debug.LogError("Load failed: " + e); return null; }
        }

        static SaveState Read(string json)
        {
            var s = JsonUtility.FromJson<SaveState>(json);
            // JsonUtility writes "no request picked" as an empty one, which came back as a request for nothing, worth $0
            if (s?.activeRequest != null && string.IsNullOrEmpty(s.activeRequest.kind)) s.activeRequest = null;
            return s;
        }

        public static bool LoadVoxels(VoxelWorld world, int slot = 0)
        {
            try
            {
                if (Web.On) return LoadVoxelsWeb(world, slot);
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
            if (Web.On) { Web.FileDelete(StateKey(slot)); Web.FileDelete(VoxelKey(slot)); Web.Commit(); _webSlot = -1; return; }
            if (File.Exists(StatePath(slot))) File.Delete(StatePath(slot));
            if (File.Exists(VoxelPath(slot))) File.Delete(VoxelPath(slot));
        }

        // ─────────────────────────── in a browser ───────────────────────────
        static string StateKey(int slot) => $"slot{slot}.json";
        static string VoxelKey(int slot) => $"slot{slot}.vox";
        static int _webSlot = -1, _webEdits = -1;     // the asteroid the page already has
        const int WebMagic = 0x5348_5731;             // 'SHW1'

        static void SaveWeb(SaveState s, VoxelWorld world, int slot)
        {
            s.savedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(s));
            Web.FilePut(StateKey(slot), json, json.Length);
            if (world != null && world.Density.IsCreated && (slot != _webSlot || world.Edits != _webEdits || !Web.FileExists(VoxelKey(slot))))
            {
                // long runs of the same byte go first (a few ms with Burst): 12 MB through gzip alone held the page for
                // a good part of a second
                var packed = new NativeList<byte>(1 << 20, Allocator.TempJob);
                new PackJob { a = world.Density, b = world.Material, c = world.Wear, o = packed }.Run();
                using (var ms = new MemoryStream(packed.Length / 2))
                {
                    using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                    using (var bw = new BinaryWriter(gz))
                    {
                        bw.Write(WebMagic); bw.Write(world.Size); bw.Write(packed.Length);
                        bw.Write(packed.AsArray().ToArray());
                    }
                    Web.FilePut(VoxelKey(slot), ms.GetBuffer(), (int)ms.Length);
                }
                packed.Dispose();
                _webSlot = slot; _webEdits = world.Edits;
            }
            Web.Commit();
        }

        static bool LoadVoxelsWeb(VoxelWorld world, int slot)
        {
            var file = Web.FileRead(VoxelKey(slot));
            if (file == null) return false;
            using (var gz = new GZipStream(new MemoryStream(file), CompressionMode.Decompress))
            using (var br = new BinaryReader(gz))
            {
                if (br.ReadInt32() != WebMagic || br.ReadInt32() != world.Size) return false;
                var buf = new byte[br.ReadInt32()];
                if (ReadFully(br, buf, buf.Length) != buf.Length) return false;
                var packed = new NativeArray<byte>(buf, Allocator.TempJob);
                var ok = new NativeArray<int>(1, Allocator.TempJob);
                new UnpackJob { i = packed, a = world.Density, b = world.Material, c = world.Wear, ok = ok }.Run();
                bool good = ok[0] == 1;
                packed.Dispose(); ok.Dispose();
                return good;
            }
        }

        /// <summary>Three grids as runs: the byte, then how many more of it (7 bits at a time).</summary>
        [BurstCompile]
        struct PackJob : IJob
        {
            [ReadOnly] public NativeArray<byte> a, b, c;
            public NativeList<byte> o;
            public void Execute() { Grid(a); Grid(b); Grid(c); }
            void Grid(NativeArray<byte> g)
            {
                int n = g.Length;
                for (int k = 0; k < n;)
                {
                    byte v = g[k];
                    int e = k + 1;
                    while (e < n && g[e] == v) e++;
                    o.Add(v);
                    uint more = (uint)(e - k - 1);
                    while (more >= 128) { o.Add((byte)(more | 128)); more >>= 7; }
                    o.Add((byte)more);
                    k = e;
                }
            }
        }

        [BurstCompile]
        struct UnpackJob : IJob
        {
            [ReadOnly] public NativeArray<byte> i;
            public NativeArray<byte> a, b, c;
            public NativeArray<int> ok;
            public void Execute()
            {
                int at = 0;
                ok[0] = Grid(ref at, a) && Grid(ref at, b) && Grid(ref at, c) && at == i.Length ? 1 : 0;
            }
            bool Grid(ref int at, NativeArray<byte> g)
            {
                for (int k = 0; k < g.Length;)
                {
                    if (at + 1 >= i.Length) return false;
                    byte v = i[at++];
                    uint more = 0; int shift = 0; byte x;
                    do { if (at >= i.Length || shift > 28) return false; x = i[at++]; more |= (uint)(x & 127) << shift; shift += 7; } while (x >= 128);
                    if (more >= (uint)(g.Length - k)) return false;
                    for (int e = k + (int)more; k <= e; k++) g[k] = v;
                }
                return true;
            }
        }
    }
}
