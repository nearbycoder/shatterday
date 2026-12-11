using System.IO;
using UnityEngine;
using Shatterday.Visual;

namespace Shatterday.Testing
{
    /// <summary>
    /// The section cap's diagnostics (pass 100), off unless the player is started with <c>-cutlab</c>. For each bot film
    /// frame or tour shot taken with a tunnel cut-away open, it renders the same frame again as the cut looked before pass
    /// 100 (<c>_cutold</c>), with debug tints (<c>_cutdebug</c>: the cap magenta, any back face the cap misses red),
    /// with the plain cap (<c>_cutplain</c>: its depth band only) and without the cave fog and the lantern's tail
    /// (<c>_cutnofog</c>), and times the new cut and the plain cap against the old cut with synced, interleaved renders.
    /// It also films the first frames after a cut opens, new and old (<c>open_eN_fM</c>, <c>..._old</c>), to check the
    /// cut doesn't flash as it opens. At the tour's tunnel shot it stages eval20's d4_s067 too: a lens under the landing
    /// pad, looking up at it through a cut (<c>pad_under_cut*</c>), where the pad's steel plates hung as a dark grid.
    /// </summary>
    public static class CutLab
    {
        static int _on = -1;
        public static bool On
        {
            get
            {
                if (_on < 0) _on = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-cutlab") >= 0 ? 1 : 0;
                return _on == 1;
            }
        }

        static readonly int CutCamId = Shader.PropertyToID("_CutCam");
        static Texture2D _read, _px;
        static RenderTexture _rt;
        static string _dir;
        static int _timed;
        static double _newSum, _plainSum;
        static int _timeN;
        static readonly double[] _dNew = new double[10], _dPlain = new double[10];

        static void Log(string m) => Debug.Log("[SHATTERDAY] cutlab: " + m);

        /// <summary>After a film frame or tour shot (ShotLab.Run): the variants, if a cut is open.</summary>
        public static void Run(Camera cam, RenderTexture rt, string dir, string name)
        {
            if (!On || !cam || !rt) return;
            _dir = dir;
            if (Shader.GetGlobalVector(CutCamId).w < 0.05f) return;
            Directory.CreateDirectory(dir);
            if (_read == null || _read.width != rt.width) _read = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            var look = CutCap.Look;
            Save(cam, rt, dir, name + "_cutnew", true);
            CutCap.Mode = 1; CutCap.Apply(); Save(cam, rt, dir, name + "_cutold", true);
            CutCap.Mode = 2; CutCap.Apply(); Save(cam, rt, dir, name + "_cutdebug", false);
            CutCap.Mode = 3; CutCap.Apply(); Save(cam, rt, dir, name + "_cutplain", false);
            CutCap.Mode = 0; CutCap.Look = look; CutCap.DeepOn = false; CutCap.Apply(); Save(cam, rt, dir, name + "_cutnofog", false);
            CutCap.DeepOn = true; CutCap.Apply();
            if (_timed < 10) { _timed++; Time(cam, rt, name); }
            if (name == "19_tunnel_cutaway") PadUnder(cam, rt, dir);
        }

        static readonly int CutPipId = Shader.PropertyToID("_CutPip"), CullId = Shader.PropertyToID("_Cull");

        /// <summary>eval20 d4_s067: from a tunnel 6 m under the pad, the cut showed the pad's plates from behind, a dark
        /// grid in the void. The lens goes 6 m under the pad and 5 m to the side, looks up at the pad, and the cut opens
        /// 3.5 m out; the same frame new, old and in debug tints. Everything is put back after.</summary>
        static void PadUnder(Camera cam, RenderTexture rt, string dir)
        {
            var sc = Object.FindAnyObjectByType<Shatterday.Game.ShiftController>();
            if (sc == null) return;
            Vector3 up = sc.PadUp, pad = sc.PadPos;
            Vector3 side = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 lens = pad - up * 6f + side * 5f;
            Vector3 look = (pad - up * 0.5f - lens).normalized;
            Vector3 pivot = lens + look * 4f;
            var t = cam.transform;
            Vector3 p0 = t.position; Quaternion r0 = t.rotation;
            Vector4 cc0 = Shader.GetGlobalVector(CutCamId), cp0 = Shader.GetGlobalVector(CutPipId);
            float cull0 = Mats.Terrain.GetFloat(CullId);
            t.SetPositionAndRotation(lens, Quaternion.LookRotation(look, up));
            Shader.SetGlobalVector(CutCamId, new Vector4(lens.x, lens.y, lens.z, 1f));
            Shader.SetGlobalVector(CutPipId, new Vector4(pivot.x, pivot.y, pivot.z, 3.5f));
            Mats.Terrain.SetFloat(CullId, 0f);
            Save(cam, rt, dir, "pad_under_cutnew", true);
            CutCap.Mode = 1; CutCap.Apply(); Save(cam, rt, dir, "pad_under_cutold", true);
            CutCap.Mode = 2; CutCap.Apply(); Save(cam, rt, dir, "pad_under_cutdebug", false);
            CutCap.Mode = 0; CutCap.Apply();
            t.SetPositionAndRotation(p0, r0);
            Shader.SetGlobalVector(CutCamId, cc0); Shader.SetGlobalVector(CutPipId, cp0);
            Mats.Terrain.SetFloat(CullId, cull0);
            Log($"pad under: pad {pad}, lens {lens}, saved pad_under_cut*");
        }

        static void Render(Camera cam, RenderTexture target)
        {
            var prev = cam.targetTexture;
            cam.targetTexture = target;
            cam.Render();
            cam.targetTexture = prev;
        }

        static void Save(Camera cam, RenderTexture target, string dir, string name, bool png)
        {
            Render(cam, target);
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            _read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            _read.Apply(false);
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(dir, name + (png ? ".png" : ".jpg")), png ? _read.EncodeToPNG() : _read.EncodeToJPG(88));
        }

        static double Sync(Camera cam, RenderTexture rt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Render(cam, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            _px.ReadPixels(new Rect(rt.width / 2, rt.height / 2, 1, 1), 0, 0, false);
            _px.Apply(false);
            RenderTexture.active = prev;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>The new cut and the plain cap against the old cut: 10 rounds of three renders in a rotating order, each
        /// synced by a 1-pixel read; the medians of the per-round differences (the machine is shared: a mean swings).</summary>
        static void Time(Camera cam, RenderTexture rt, string name)
        {
            _px ??= new Texture2D(1, 1, TextureFormat.RGBA32, false);
            Sync(cam, rt);
            double tn = 0, to = 0;
            for (int k = 0; k < 10; k++)
            {
                double n = 0, p = 0, o = 0;
                for (int j = 0; j < 3; j++)
                {
                    int m = (j + k) % 3;                      // 0 new, 1 old, 2 plain
                    CutCap.Mode = m == 2 ? 3 : m; CutCap.Apply();
                    double t = Sync(cam, rt);
                    if (m == 0) n = t; else if (m == 1) o = t; else p = t;
                }
                _dNew[k] = n - o; _dPlain[k] = p - o; tn += n; to += o;
            }
            CutCap.Mode = 0; CutCap.Apply();
            System.Array.Sort(_dNew); System.Array.Sort(_dPlain);
            double dn = (_dNew[4] + _dNew[5]) * 0.5, dp = (_dPlain[4] + _dPlain[5]) * 0.5;
            _newSum += dn; _plainSum += dp; _timeN++;
            Log($"time {name}: new {tn / 10:0.00} ms, old {to / 10:0.00} ms, median delta new {dn:+0.00;-0.00} ms, plain cap {dp:+0.00;-0.00} ms " +
                $"(running mean of medians: new {_newSum / _timeN:+0.00;-0.00}, plain {_plainSum / _timeN:+0.00;-0.00} over {_timeN})");
        }

        // ── the first frames after a cut opens ──
        static float _lastW;
        static int _events, _frame = -1;
        static readonly int[] OpenFrames = { 0, 1, 2, 3, 5, 8, 12 };

        /// <summary>Every playing frame (DeepLight.Tick): when a cut opens, film its first frames.</summary>
        public static void Frame(Camera cam)
        {
            if (!On || !cam) return;
            float w = Shader.GetGlobalVector(CutCamId).w;
            if (_frame < 0 && _lastW < 0.01f && w >= 0.01f && _events < 6 && _dir != null) { _frame = 0; _events++; }
            _lastW = w;
            if (_frame < 0) return;
            if (System.Array.IndexOf(OpenFrames, _frame) >= 0)
            {
                if (_rt == null) _rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing) };
                if (_read == null || _read.width != _rt.width) _read = new Texture2D(_rt.width, _rt.height, TextureFormat.RGBA32, false);
                Directory.CreateDirectory(_dir);
                string n = $"open_e{_events}_f{_frame}_w{w:0.00}_t{CutCap.OpenTime * 1000f:000}";
                Save(cam, _rt, _dir, n, false);
                CutCap.Mode = 1; CutCap.Apply();
                Save(cam, _rt, _dir, n + "_old", false);
                CutCap.Mode = 0; CutCap.Apply();
            }
            _frame++;
            if (_frame > 12) _frame = -1;
        }
    }
}
