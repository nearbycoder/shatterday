using Shatterday.Voxel;
using Unity.Mathematics;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// The Big Grumble's face carved into the rock itself (pass 85): heavy brow ridges that overhang the eyes, deep
    /// sockets the eyeballs sit in, soft cheeks, and a scowling mouth groove between a thin upper lip and a jutting
    /// lower one. The features used to be models stuck on a lumpy rock: "disc eyes and flat extruded brow and mouth
    /// slabs" (eval18), and from the surface "strange dark slabs and teal discs on the horizon".
    /// Run once on a fresh asteroid (<c>WorldBuilder.Generate</c>), before the landing pads are stamped. The economy
    /// sim keeps the plain rock: the sculpt adds about 0.15% to the volume (733,590 -> 734,661 m³ on the tour's seed).
    /// </summary>
    public static class GrumbleSculpt
    {
        /// <summary>Face-local direction, the same convention as <see cref="GrumbleFace"/>'s pieces: <paramref name="ax"/>
        /// degrees across (+ is world +X, the left of the picture from the hub), <paramref name="ay"/> degrees up.</summary>
        public static Vector3 Dir(float ax, float ay) =>
            Quaternion.LookRotation(GrumbleFace.FaceDir, Vector3.up) * (Quaternion.Euler(-ay, ax, 0) * Vector3.forward);

        // ── the face, in face-local degrees (1° is about a metre on the rock) ──
        public const float EyeX = 15f, EyeY = 18f;
        /// <summary>Socket: a sphere this big, its centre this far out of the old surface.</summary>
        public const float SocketR = 7.4f, SocketOut = 1.1f;
        /// <summary>The scowl's middle line: <c>MouthY + MouthBend·(1-x²) + MouthSneer·x</c> for x in -1..1 across
        /// <c>±MouthHalf</c> degrees. A frown: the middle rides high, the corners droop.</summary>
        public const float MouthY = -20.5f, MouthBend = 3.4f, MouthSneer = 0.7f, MouthHalf = 15f;

        public static float MouthLine(float x) => MouthY + MouthBend * (1f - x * x) + MouthSneer * x;

        public static void Apply(VoxelWorld w)
        {
            if (w == null || !w.Density.IsCreated) return;
            float t0 = Time.realtimeSinceStartup;
            byte mat = SurfaceMaterial(w, Dir(0f, 10f));
            // every feature is placed on the untouched rock: measured first, then cut (a ridge measured after its own
            // first segment went in climbed up its own end cap)
            var ops = new System.Collections.Generic.List<(Vector3 a, Vector3 b, float ra, float rb, bool add, float k)>();
            Vector3 On(float ax, float ay, float outOff) { var d = Dir(ax, ay); return w.SurfacePoint(d) + d * outOff; }

            // cheeks: low swells under and outside the eyes, sloping up toward the temple (a sphere 4 m proud read as
            // "a ball stuck to the face" in the first try: these are capsules sunk deep, so only a soft crown shows)
            for (int s = -1; s <= 1; s += 2)
            {
                var a = On(s * 13.5f, 4f, -5.2f);
                var b = On(s * 22.5f, 7.5f, -5.6f);
                ops.Add((a, b, 6.6f, 6.2f, true, 4.5f));
            }

            // brow ridges: heavy logs over the eyes, inner ends low for the glower, thickest over the inner corner
            for (int s = -1; s <= 1; s += 2)
            {
                const int Seg = 6;
                Vector3 prev = default; float prevR = 0f;
                for (int k = 0; k <= Seg; k++)
                {
                    float u = k / (float)Seg;
                    float r = Mathf.Lerp(4.4f, 2.8f, u);
                    var p = On(s * Mathf.Lerp(4.5f, 26f, u), Mathf.Lerp(23.2f, 28.8f, u) + Mathf.Sin(u * Mathf.PI) * 1.4f, Mathf.Lerp(0.9f, 0.4f, u));
                    if (k > 0) ops.Add((prev, p, prevR, r, true, 2.6f));
                    prev = p; prevR = r;
                }
            }

            // lips: a thin upper lip and a jutting, pouting lower one, either side of the groove
            Lip(ops, On, +2.3f, 1.7f, -0.7f);
            Lip(ops, On, -3.0f, 2.7f, -0.5f);

            // eye sockets: bowls the eyeballs sit in, so the brow and the cheek frame them
            for (int s = -1; s <= 1; s += 2) { var c = On(s * EyeX, EyeY, SocketOut); ops.Add((c, c, SocketR, SocketR, false, 2.2f)); }

            // the mouth: a groove along the scowl, deepest in the middle
            {
                const int Seg = 14;
                Vector3 prev = default; float prevR = 0f;
                for (int k = 0; k <= Seg; k++)
                {
                    float x = -1f + 2f * k / Seg;
                    float taper = Mathf.Sqrt(Mathf.Max(0f, 1f - x * x));
                    float r = Mathf.Lerp(1.3f, 2.5f, taper);
                    var p = On(x * MouthHalf, MouthLine(x), 0.8f);
                    if (k > 0) ops.Add((prev, p, prevR, r, false, 1.4f));
                    prev = p; prevR = r;
                }
            }
            foreach (var o in ops) Shape(w, o.a, o.b, o.ra, o.rb, o.add, o.k, mat);
            Debug.Log($"[SHATTERDAY] face sculpted into the rock: {ops.Count} strokes in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
        }

        static void Lip(System.Collections.Generic.List<(Vector3, Vector3, float, float, bool, float)> ops, System.Func<float, float, float, Vector3> on, float offY, float radius, float outOff)
        {
            const int Seg = 12;
            Vector3 prev = default; float prevR = 0f;
            for (int k = 0; k <= Seg; k++)
            {
                float x = -0.92f + 1.84f * k / Seg;
                float taper = Mathf.Sqrt(Mathf.Max(0f, 1f - x * x));
                float r = radius * Mathf.Lerp(0.45f, 1f, taper);
                var p = on(x * MouthHalf, MouthLine(x) + offY, outOff);
                if (k > 0) ops.Add((prev, p, prevR, r, true, 1.8f));
                prev = p; prevR = r;
            }
        }

        static byte SurfaceMaterial(VoxelWorld w, Vector3 dir)
        {
            var p = w.SurfacePoint(dir) - dir * 1.5f;
            byte m = w.MaterialAt(p);
            return VoxelMaterials.IsRock(m) ? m : VoxelMaterials.Grumblestone;
        }

        /// <summary>
        /// Adds (or carves) a tapered capsule from <paramref name="a"/> to <paramref name="b"/>, smoothly blended with the
        /// rock: the rock's own signed distance comes from its density (the generator's 128 - sdf·110 ramp), and a
        /// polynomial smooth min/max over <paramref name="k"/> metres rounds the crease where the shape meets it.
        /// </summary>
        static void Shape(VoxelWorld w, Vector3 a, Vector3 b, float ra, float rb, bool add, float k, byte mat)
        {
            float pad = Mathf.Max(ra, rb) + k + 1.5f;
            var lo = Vector3.Min(a, b) - Vector3.one * pad;
            var hi = Vector3.Max(a, b) + Vector3.one * pad;
            var vlo = w.WorldToVoxel(lo); var vhi = w.WorldToVoxel(hi);
            int n = w.Size;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(vlo.x)), x1 = Mathf.Min(n - 1, Mathf.CeilToInt(vhi.x));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(vlo.y)), y1 = Mathf.Min(n - 1, Mathf.CeilToInt(vhi.y));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(vlo.z)), z1 = Mathf.Min(n - 1, Mathf.CeilToInt(vhi.z));
            var ab = b - a; float abl2 = Mathf.Max(1e-6f, ab.sqrMagnitude);
            var dens = w.Density; var mats = w.Material;
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = w.VoxelToWorld(new int3(x, y, z));
                float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / abl2);
                float sd = (p - (a + ab * t)).magnitude - Mathf.Lerp(ra, rb, t);
                if (sd > k + 1.2f) continue;
                int i = w.Index(x, y, z);
                byte d0 = dens[i];
                if (mats[i] == VoxelMaterials.Padstone) continue;
                float s0 = (128f - d0) / 110f;
                float s;
                if (add)
                {
                    float h = Mathf.Max(k - Mathf.Abs(s0 - sd), 0f) / k;
                    s = Mathf.Min(s0, sd) - h * h * k * 0.25f;
                }
                else
                {
                    float h = Mathf.Max(k - Mathf.Abs(s0 + sd), 0f) / k;
                    s = Mathf.Max(s0, -sd) + h * h * k * 0.25f;
                }
                int dn = Mathf.Clamp(Mathf.RoundToInt(128f - s * 110f), 0, 255);
                if (add ? dn <= d0 : dn >= d0) continue;
                dens[i] = (byte)dn;
                if (add && d0 < VoxelWorld.Iso && dn >= VoxelWorld.Iso && mat != 0) mats[i] = mat;
            }
        }
    }
}
