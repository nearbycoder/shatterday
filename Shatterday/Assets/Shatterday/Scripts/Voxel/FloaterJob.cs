using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace Shatterday.Voxel
{
    /// <summary>
    /// Labels the solid rock into 6-connected pieces. Every piece's voxels land contiguously in
    /// <see cref="queue"/>, and <see cref="comps"/> holds (start, length) pairs, so the caller can keep the main
    /// body and clear the rest: bits of terrain that digging has cut free and left hanging in the sky
    /// (eval16 d5_s077-s080: "white islands floating over the planet").
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    public struct FloaterJob : IJob
    {
        [ReadOnly] public NativeArray<byte> density;
        public int size;
        public byte iso;
        public NativeArray<byte> visited;
        public NativeArray<int> queue;
        public NativeArray<int> comps;      // 2 ints per piece
        public NativeArray<int> count;      // [0] = pieces found (capped at comps.Length / 2)

        public void Execute()
        {
            int n = size * size * size, plane = size * size;
            for (int i = 0; i < n; i++) visited[i] = 0;
            int tail = 0, pieces = 0, maxPieces = comps.Length / 2;
            for (int s = 0; s < n; s++)
            {
                if (visited[s] != 0 || density[s] < iso) continue;
                int start = tail;
                visited[s] = 1;
                queue[tail++] = s;
                int head = start;
                while (head < tail)
                {
                    int i = queue[head++];
                    int x = i % size, y = (i / size) % size, z = i / plane;
                    if (x > 0) Visit(i - 1, ref tail);
                    if (x < size - 1) Visit(i + 1, ref tail);
                    if (y > 0) Visit(i - size, ref tail);
                    if (y < size - 1) Visit(i + size, ref tail);
                    if (z > 0) Visit(i - plane, ref tail);
                    if (z < size - 1) Visit(i + plane, ref tail);
                }
                // (past maxPieces the rest stay where they are, unlabelled)
                if (pieces < maxPieces) { comps[pieces * 2] = start; comps[pieces * 2 + 1] = tail - start; pieces++; }
            }
            count[0] = pieces;
        }

        void Visit(int j, ref int tail)
        {
            if (visited[j] != 0 || density[j] < iso) return;
            visited[j] = 1;
            queue[tail++] = j;
        }
    }
}
