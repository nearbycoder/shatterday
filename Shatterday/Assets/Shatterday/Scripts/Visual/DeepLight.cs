using Shatterday.Game;
using Shatterday.Voxel;
using Unity.Mathematics;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Light in the deep (pass 90): every lighting global a shift hands the toon shader (Shaders/DeepLight.hlsl).
    ///  • Pip's lantern rides at Pip's shoulder and throws a warm pool on the rock nearby that falls off into the dark,
    ///    instead of shining from beside the lens like a camera flash (that lit every wall in view the same: the flat
    ///    purple of eval19 d4_s064-067).
    ///  • The shade gets darker and cooler the deeper the rock lies (per pixel, from the terrain's depth field; for Pip
    ///    and loose things from Pip's own depth), so depth changes how the place looks.
    ///  • The way out glows: the mouth of the shaft or tunnel Pip is in is a soft cool light ("sky window"), and in a
    ///    sun sneeze it blazes, so the light visibly floods in.
    ///  • Ore lights the rock round it: the nearest crystal clusters are small coloured point lights.
    /// ShiftController calls <see cref="Tick"/> every playing frame and <see cref="Off"/> when the shift ends.
    /// </summary>
    public static class DeepLight
    {
        /// <summary>A/B switch (-deeplight-off, and LightShots): the lighting as it was before pass 90.</summary>
        public static bool Legacy = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-deeplight-off") >= 0;

        static readonly int PipLampId = Shader.PropertyToID("_PipLamp"), PipLampColId = Shader.PropertyToID("_PipLampCol");
        static readonly int LampShapeId = Shader.PropertyToID("_PipLampShape");
        static readonly int DeepId = Shader.PropertyToID("_DeepLight");
        public static readonly int FacetBiasId = Shader.PropertyToID("_SunFacetBias");
        static readonly int WindowId = Shader.PropertyToID("_SkyWindow"), WindowColId = Shader.PropertyToID("_SkyWindowCol");
        static readonly int OreLightId = Shader.PropertyToID("_OreLight"), OreLightColId = Shader.PropertyToID("_OreLightCol");
        static readonly int OreBoundId = Shader.PropertyToID("_OreLightBound");
        static readonly int SneezeSunId = Shader.PropertyToID("_SneezeSun");

        // the lantern: warm amber (the old cream-white went grey on the blue deep bands)
        static readonly Color LampColor = new Color(1f, 0.7f, 0.32f);
        static readonly Color LegacyLampColor = new Color(1f, 0.86f, 0.64f);
        // the way out, on a normal day: a little cool sky light
        static readonly Color WindowSky = new Color(0.5f, 0.66f, 1f);
        // ...and in a sun sneeze: white-hot gold
        static readonly Color WindowSneeze = new Color(1f, 0.78f, 0.5f);

        public const int OreSlots = 6;
        static readonly Vector4[] _orePos = new Vector4[OreSlots];
        static readonly Vector4[] _oreCol = new Vector4[OreSlots];
        // a slot keeps its light while it stays in the top set, and fades in and out (no pops as Pip walks)
        static readonly Vector3[] _slotPos = new Vector3[OreSlots];
        static readonly Color[] _slotCol = new Color[OreSlots];
        static readonly float[] _slotRange = new float[OreSlots];
        static readonly float[] _slotOn = new float[OreSlots];
        static readonly float[] _slotWant = new float[OreSlots];

        const int MaxCand = 24;
        static readonly Vector3[] _candSum = new Vector3[MaxCand];
        static readonly int[] _candN = new int[MaxCand];
        static readonly byte[] _candMat = new byte[MaxCand];
        static readonly float[] _candScore = new float[MaxCand];
        static readonly bool[] _candUsed = new bool[MaxCand];

        static float _lampOn, _windowOn, _floodOn, _deepAtPip, _nextOreScan, _nextWindowScan, _nextDepthScan;
        // per-shift counts for the log (proof the lights run in play, not only in the test shots)
        static int _frames, _lampFrames, _windowFrames, _floodFrames, _oreFrames, _oreLightSum;
        static long _cpuTicks, _cpuMax;   // Tick's own cost (Stopwatch ticks), for the shift's log line
        static float _deepMax;
        static Vector3 _window, _windowWant;
        static float _pipFirstDepth = -1f;
        static Vector3 _pipFirstAt;          // where that depth was measured (the section cap's reference, pass 100)
        static bool _windowFound;

        /// <summary>Called when a shift starts (or the first Tick): forget the last shift's lights.</summary>
        public static void Reset()
        {
            _lampOn = 0f; _windowOn = 0f; _floodOn = 0f; _deepAtPip = 0f; _nextOreScan = 0f; _nextWindowScan = 0f; _nextDepthScan = 0f;
            _windowFound = false; _pipFirstDepth = -1f;
            for (int i = 0; i < OreSlots; i++) { _slotOn[i] = 0f; _slotWant[i] = 0f; _orePos[i] = Vector4.zero; _oreCol[i] = Vector4.zero; }
        }

        /// <summary>Outside a shift only the near-shade term is on (off under -deeplight-off).</summary>
        static Vector4 Idle => new Vector4(0f, 0f, 0f, Legacy ? 0f : 1f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            Shader.SetGlobalVector(DeepId, Idle); Shader.SetGlobalFloat(FacetBiasId, Legacy ? 0f : 1f);
            // the section cap's quad, made before the first cut so its shader is never first used mid-shift (pass 100)
            CutCap.EnsureQuad();
            CutCap.Idle();
        }

        /// <summary>Every light off (the hub, the title and the ending use none of them).</summary>
        public static void Off()
        {
            if (_frames > 0)
                Debug.Log($"[SHATTERDAY] deeplight: shift {_frames} frames, lantern {100f * _lampFrames / _frames:0}%, way out {100f * _windowFrames / _frames:0}%, " +
                          $"ore lights {100f * _oreFrames / _frames:0}% (avg {(float)_oreLightSum / _frames:0.0}), sneeze flood {_floodFrames} frames, deepest {_deepMax:0.00}, " +
                          $"cpu {1e6 * _cpuTicks / _frames / System.Diagnostics.Stopwatch.Frequency:0} us avg, {1e6 * _cpuMax / System.Diagnostics.Stopwatch.Frequency:0} us max");
            _frames = _lampFrames = _windowFrames = _floodFrames = _oreFrames = _oreLightSum = 0; _deepMax = 0f; _cpuTicks = _cpuMax = 0;
            Reset();
            Shader.SetGlobalColor(PipLampColId, Color.clear);
            Shader.SetGlobalVector(DeepId, Idle);
            Shader.SetGlobalFloat(FacetBiasId, Legacy ? 0f : 1f);
            Shader.SetGlobalColor(WindowColId, Color.clear);
            Shader.SetGlobalColor(SneezeSunId, Color.clear);
            Shader.SetGlobalVector(OreBoundId, Vector4.zero);
            Shader.SetGlobalVectorArray(OreLightId, _orePos);
            Shader.SetGlobalVectorArray(OreLightColId, _oreCol);
            CutCap.Idle();
        }

        /// <param name="enclosed">0..1, how much rock is round Pip's head (ShiftController's nine probes)</param>
        /// <param name="depth">Pip's depth under the pad (m)</param>
        public static void Tick(VoxelWorld world, Camera cam, Transform pip, Vector3 up, float enclosed, float depth,
                                int headlampLevel, ShiftEvents events, float dt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            TickLights(world, cam, pip, up, enclosed, depth, headlampLevel, events, dt);
            // the tunnel cut-away's section cap and the deep's fog (pass 100): the cap takes its depth bands from the
            // first surface over Pip
            bool measured = _pipFirstDepth >= 0f;
            CutCap.Tick(measured ? _pipFirstAt : pip.position, measured ? _pipFirstDepth : depth, Legacy ? 0f : _deepAtPip,
                        cam, pip.position + up * 0.75f, dt);
            Shatterday.Testing.CutLab.Frame(cam);
            long spent = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            if (!Legacy) { _cpuTicks += spent; if (spent > _cpuMax) _cpuMax = spent; }
        }

        static void TickLights(VoxelWorld world, Camera cam, Transform pip, Vector3 up, float enclosed, float depth,
                               int headlampLevel, ShiftEvents events, float dt)
        {
            var pipPos = pip.position;
            var head = pipPos + up * 1.2f;
            if (Legacy)
            {
                TickLegacy(cam, head, Mathf.Clamp01(Mathf.Max(enclosed * 1.4f - 0.15f, (depth - 2f) / 5f)), headlampLevel, dt);
                return;
            }
            // Pip's depth under the first surface, as the rock's depth field has it ("below the pad" is 10 m out on a
            // hill), a few times a second
            if (Time.time >= _nextDepthScan)
            {
                _nextDepthScan = Time.time + 0.2f;
                _pipFirstAt = pipPos + up * 0.5f;
                _pipFirstDepth = FirstDepth(world, _pipFirstAt);
            }
            float pd = _pipFirstDepth >= 0f ? _pipFirstDepth : depth;
            // how dark it is round Pip: rock about, or depth (the lantern and the way-out light follow it)
            float dark = Mathf.Clamp01(Mathf.Max(enclosed * 1.4f - 0.15f, (pd - 2f) / 5f));

            // ── the lantern ──
            float want = dark * (2.2f + 0.3f * headlampLevel);
            _lampOn = Mathf.MoveTowards(_lampOn, want, dt * 2.5f);
            // carried at the shoulder, a little up and a little toward the lens, so the side of Pip and of the rock
            // that the camera sees is the lit side, and the pool is centred on Pip, not on the lens
            var lampAt = head + up * 0.3f;
            if (cam)
            {
                var toCam = Vector3.ProjectOnPlane(cam.transform.position - head, up);
                float tc = toCam.magnitude;
                if (tc > 0.1f) lampAt += toCam / tc * Mathf.Min(0.6f, tc * 0.3f);
            }
            // (a tight reach and a bright core: 6-10 m lit every wall in view alike, which is the flat look again)
            float range = 4.5f + 1.0f * headlampLevel;
            Shader.SetGlobalVector(PipLampId, new Vector4(lampAt.x, lampAt.y, lampAt.z, range));
            Shader.SetGlobalColor(PipLampColId, new Color(LampColor.r * _lampOn, LampColor.g * _lampOn, LampColor.b * _lampOn, _lampOn));
            // pool gain, beam gain, wrap, the share Pip and props take
            Shader.SetGlobalVector(LampShapeId, new Vector4(1.6f, 0.45f, 0.22f, 0.55f));

            // ── how deep Pip is, for things that carry no depth field (Pip, loose rock, gems) ──
            float deepWant = Mathf.Max(enclosed * 0.5f, Smooth(1f, 11f, pd));
            _deepAtPip = Mathf.MoveTowards(_deepAtPip, deepWant, dt * 0.8f);

            // ── the sun sneeze: the way out blazes, and sunlit rock burns ──
            float flood = 0f;
            if (events != null && events.Current == ShiftEvents.Kind.SunSneeze && events.Phase == ShiftEvents.Stage.Active)
                flood = SunBillboard.Instance ? Mathf.Max(SunBillboard.Instance.Burst, 0.35f) : 0.6f;
            _floodOn = Mathf.MoveTowards(_floodOn, flood, dt * (flood > _floodOn ? 4f : 1.2f));

            // ── the way out ──
            if (Time.time >= _nextWindowScan)
            {
                _nextWindowScan = Time.time + 0.2f;
                _windowFound = FindWindow(world, head, up, out _windowWant);
            }
            if (_windowFound)
            {
                if (_windowOn <= 0.001f) _window = _windowWant;
                _window = Vector3.Lerp(_window, _windowWant, 1f - Mathf.Exp(-dt * 6f));
            }
            // (only a real way out: in a pit a metre or two deep the sky is all round and the ambient already has it)
            float winWant = _windowFound ? Mathf.Max(dark, _floodOn) * Smooth(2.5f, 6f, Vector3.Distance(head, _windowWant)) : 0f;
            _windowOn = Mathf.MoveTowards(_windowOn, winWant, dt * 1.5f);
            float winRange = Mathf.Max(14f, Vector3.Distance(head, _window) + 9f);
            var wc = Color.Lerp(WindowSky * 0.42f, WindowSneeze * 3.2f, _floodOn) * _windowOn;
            Shader.SetGlobalVector(WindowId, new Vector4(_window.x, _window.y, _window.z, winRange));
            Shader.SetGlobalColor(WindowColId, new Color(wc.r, wc.g, wc.b, _windowOn));
            var sun = WindowSneeze * (1.3f * _floodOn);
            Shader.SetGlobalColor(SneezeSunId, new Color(sun.r, sun.g, sun.b, _floodOn));

            // x = deep at Pip, y = pass 90 on, z = sneeze flood, w = near shaded rock kept rich
            Shader.SetGlobalVector(DeepId, new Vector4(_deepAtPip, 1f, _floodOn, 1f));
            Shader.SetGlobalFloat(FacetBiasId, 1f);

            // ── ore lights ──
            if (Time.time >= _nextOreScan)
            {
                _nextOreScan = Time.time + 0.25f;
                ScanOre(world, pipPos);
            }
            Vector3 bMin = new Vector3(1e9f, 1e9f, 1e9f), bMax = -bMin;
            bool any = false;
            for (int i = 0; i < OreSlots; i++)
            {
                _slotOn[i] = Mathf.MoveTowards(_slotOn[i], _slotWant[i], dt * 1.6f);
                float on = _slotOn[i];
                if (on <= 0.001f) { _oreCol[i] = Vector4.zero; _orePos[i] = Vector4.zero; continue; }
                var p = _slotPos[i]; float r = _slotRange[i];
                _orePos[i] = new Vector4(p.x, p.y, p.z, r);
                var c = _slotCol[i];
                _oreCol[i] = new Vector4(c.r * on, c.g * on, c.b * on, on);
                bMin = Vector3.Min(bMin, p - Vector3.one * r); bMax = Vector3.Max(bMax, p + Vector3.one * r);
                any = true;
            }
            Shader.SetGlobalVectorArray(OreLightId, _orePos);
            Shader.SetGlobalVectorArray(OreLightColId, _oreCol);
            if (any)
            {
                var bc = (bMin + bMax) * 0.5f;
                Shader.SetGlobalVector(OreBoundId, new Vector4(bc.x, bc.y, bc.z, (bMax - bMin).magnitude * 0.5f));
            }
            else Shader.SetGlobalVector(OreBoundId, Vector4.zero);

            _frames++;
            if (_lampOn > 0.5f) _lampFrames++;
            if (_windowOn > 0.2f) _windowFrames++;
            if (_floodOn > 0.1f) _floodFrames++;
            int lit = 0;
            for (int i = 0; i < OreSlots; i++) if (_slotOn[i] > 0.5f) lit++;
            if (lit > 0) _oreFrames++;
            _oreLightSum += lit;
            _deepMax = Mathf.Max(_deepMax, _deepAtPip);
        }

        /// <summary>One line for test logs: what the deep's lights are doing right now.</summary>
        public static string Describe()
        {
            int lit = 0;
            for (int i = 0; i < OreSlots; i++) if (_slotOn[i] > 0.5f) lit++;
            return Legacy ? $"legacy lamp {_lampOn:0.00}"
                          : $"lamp {_lampOn:0.00}, deep {_deepAtPip:0.00} ({_pipFirstDepth:0.0} m), way out {_windowOn:0.00} ({(_windowFound ? "found" : "none")}, {_window}), flood {_floodOn:0.00}, ore lights {lit}";
        }

        /// <summary>The lamp as passes 59-84 left it: beside the lens, cream-white, 7.5 m; no deep terms.</summary>
        static void TickLegacy(Camera cam, Vector3 head, float dark, int headlampLevel, float dt)
        {
            float want = dark * (1.5f + 0.4f * headlampLevel);
            _lampOn = Mathf.MoveTowards(_lampOn, want, dt * 2.5f);
            var lampAt = head;
            if (cam)
            {
                var toCam = cam.transform.position - head;
                float tc = toCam.magnitude;
                if (tc > 0.1f) lampAt = head + toCam / tc * Mathf.Min(1.4f, tc * 0.6f);
            }
            Shader.SetGlobalVector(PipLampId, new Vector4(lampAt.x, lampAt.y, lampAt.z, 7.5f + 2.5f * headlampLevel));
            Shader.SetGlobalColor(PipLampColId, new Color(LegacyLampColor.r * _lampOn * 0.8f, LegacyLampColor.g * _lampOn * 0.8f, LegacyLampColor.b * _lampOn * 0.8f, _lampOn));
            Shader.SetGlobalVector(LampShapeId, new Vector4(1.05f, 1.1f, 0.15f, 0.35f));
            Shader.SetGlobalVector(DeepId, Vector4.zero);
            Shader.SetGlobalFloat(FacetBiasId, 0f);
            Shader.SetGlobalColor(WindowColId, Color.clear);
            Shader.SetGlobalColor(SneezeSunId, Color.clear);
            Shader.SetGlobalVector(OreBoundId, Vector4.zero);
        }

        /// <summary>How far under the Grumble's first surface a point lies, as the mesher measures it for the rock's
        /// depth field (-1 when the world has no plan, as in an old save before pass 84).</summary>
        static float FirstDepth(VoxelWorld world, Vector3 p)
        {
            if (world == null || !world.Shape.IsCreated) return -1f;
            var shape = world.Shape;
            float R = shape[0].w;
            if (R <= 0f) return -1f;
            float3 pc = (float3)((p - world.Center) / world.voxelSize);
            float rr = math.length(pc);
            float3 dir = pc / math.max(rr, 1e-3f);
            float rs = R * (1f + AsteroidShape.Lump(dir, shape[0].xyz));
            return AsteroidShape.FaceCarved(AsteroidShape.Depth(pc, rr, rs, shape) * world.voxelSize, dir);
        }

        static float Smooth(float e0, float e1, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e0, e1, x));

        // upward fan: straight up, then two rings round it
        static readonly Vector3[] WindowDirs = BuildWindowDirs();
        static Vector3[] BuildWindowDirs()
        {
            var d = new Vector3[13];
            d[0] = Vector3.up;
            for (int i = 0; i < 6; i++)
            {
                float az = i * 60f * Mathf.Deg2Rad, az2 = (i * 60f + 30f) * Mathf.Deg2Rad;
                d[1 + i] = new Vector3(Mathf.Sin(az) * Mathf.Sin(0.6f), Mathf.Cos(0.6f), Mathf.Cos(az) * Mathf.Sin(0.6f));
                d[7 + i] = new Vector3(Mathf.Sin(az2) * Mathf.Sin(1.15f), Mathf.Cos(1.15f), Mathf.Cos(az2) * Mathf.Sin(1.15f));
            }
            return d;
        }
        static readonly Vector3[] MouthProbe = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back, new Vector3(0.7f, 0, 0.7f), new Vector3(-0.7f, 0, -0.7f) };

        /// <summary>Where the light gets in: the mouth of the shaft or tunnel round Pip. Rays fan up from Pip's head;
        /// of those that reach open sky, the one nearest the sun (or straight up) is walked out until the rock round it
        /// falls away. False when Pip is shut in.</summary>
        static bool FindWindow(VoxelWorld world, Vector3 head, Vector3 up, out Vector3 mouth)
        {
            mouth = head;
            if (world == null || !world.IsReady) return false;
            var rot = Quaternion.FromToRotation(Vector3.up, up);
            var toSun = -SceneDressing.SunDir;
            var prefer = Vector3.Dot(toSun, up) > 0.1f ? (up + toSun * 0.6f).normalized : up;
            float best = -2f; Vector3 bestDir = Vector3.zero;
            for (int i = 0; i < WindowDirs.Length; i++)
            {
                var dir = rot * WindowDirs[i];
                float s = Vector3.Dot(dir, prefer);
                if (s <= best) continue;
                if (world.RaycastVoxels(head + dir * 0.5f, dir, 30f, out _, out _)) continue;
                best = s; bestDir = dir;
            }
            if (best < -1f)
            {
                // round a bend: a side tunnel off a shaft gets its light from the shaft. Walk out along the tunnel a
                // few metres each way and look up from there; the light comes from that bend.
                for (int i = 0; i < 8; i++)
                {
                    float az = i * 45f * Mathf.Deg2Rad;
                    var dir = rot * new Vector3(Mathf.Sin(az) * 0.97f, 0.26f, Mathf.Cos(az) * 0.97f);
                    for (float t = 1.5f; t <= 9f; t += 1.5f)
                    {
                        var p = head + dir * t;
                        if (world.SampleDensity(p) > VoxelWorld.Iso) break;
                        if (world.RaycastVoxels(p, up, 30f, out _, out _)) continue;
                        mouth = p + up * 1.5f;
                        return true;
                    }
                }
                return false;
            }
            var r = Quaternion.FromToRotation(Vector3.up, bestDir);
            for (float t = 1f; t <= 26f; t += 1f)
            {
                var p = head + bestDir * t;
                int solid = 0;
                for (int k = 0; k < MouthProbe.Length; k++)
                    if (world.SampleDensity(p + r * MouthProbe[k] * 2.5f) > VoxelWorld.Iso) solid++;
                if (solid <= 1) { mouth = p; return true; }
            }
            mouth = head + bestDir * 26f;
            return true;
        }

        /// <summary>The nearest crystal clusters become the ore lights: anchors within 1.8 m of the same ore merge into
        /// one light that grows with the cluster; rarer, brighter ores light further.</summary>
        static void ScanOre(VoxelWorld world, Vector3 focus)
        {
            for (int i = 0; i < OreSlots; i++) _slotWant[i] = 0f;
            if (world == null || !world.IsReady || world.Chunks == null) return;
            const float Reach = 11f;
            float chunkR = VoxelWorld.ChunkSize * 0.9f;
            int nc = 0;
            var chunks = world.Chunks;
            for (int ci = 0; ci < chunks.Count; ci++)
            {
                var ch = chunks[ci];
                if (!ch || (ch.Center - focus).sqrMagnitude > (Reach + chunkR) * (Reach + chunkR) || !ch.HasCrystals) continue;
                var origin = ch.transform.position;
                var cr = ch.Crystals;
                for (int k = 0; k < cr.Length; k++)
                {
                    var a = cr[k];
                    if (a.w < 0f) continue;   // loose rocks, not gems
                    var p = origin + new Vector3(a.x, a.y, a.z);
                    if ((p - focus).sqrMagnitude > Reach * Reach) continue;
                    byte mat = (byte)a.w;
                    int j = 0;
                    for (; j < nc; j++)
                        if (_candMat[j] == mat && (_candSum[j] / _candN[j] - p).sqrMagnitude < 1.8f * 1.8f) break;
                    if (j < nc) { _candSum[j] += p; _candN[j]++; continue; }
                    if (nc >= MaxCand) continue;
                    _candSum[nc] = p; _candN[nc] = 1; _candMat[nc] = mat; nc++;
                }
            }
            for (int j = 0; j < nc; j++)
            {
                var p = _candSum[j] / _candN[j];
                float d2 = (p - focus).sqrMagnitude;
                _candScore[j] = OreWeight(_candMat[j]) * Mathf.Sqrt(_candN[j]) / (1f + d2 / 16f);
                _candUsed[j] = false;
            }
            // keep the lights already lit that are still in the set (they move to the cluster's new centre)
            for (int i = 0; i < OreSlots; i++)
            {
                if (_slotOn[i] <= 0.001f) continue;
                int bestJ = -1; float bestD = 1.5f * 1.5f;
                for (int j = 0; j < nc; j++)
                {
                    if (_candUsed[j]) continue;
                    float d = (_candSum[j] / _candN[j] - _slotPos[i]).sqrMagnitude;
                    if (d < bestD) { bestD = d; bestJ = j; }
                }
                if (bestJ < 0 || Rank(bestJ, nc) >= OreSlots) continue;   // out of the top six: fade it out
                _candUsed[bestJ] = true;
                SetSlot(i, bestJ);
            }
            // fill the free slots with the best of the rest
            for (int i = 0; i < OreSlots; i++)
            {
                if (_slotOn[i] > 0.001f && _slotWant[i] > 0f) continue;
                if (_slotOn[i] > 0.001f) continue;   // still fading out
                int bestJ = -1; float bestS = 0.02f;
                for (int j = 0; j < nc; j++)
                    if (!_candUsed[j] && _candScore[j] > bestS) { bestS = _candScore[j]; bestJ = j; }
                if (bestJ < 0) break;
                _candUsed[bestJ] = true;
                SetSlot(i, bestJ);
            }
        }

        static int Rank(int j, int nc)
        {
            int r = 0;
            for (int k = 0; k < nc; k++) if (_candScore[k] > _candScore[j]) r++;
            return r;
        }

        static void SetSlot(int i, int j)
        {
            var info = VoxelMaterials.Get(_candMat[j]);
            Color c = info.color;   // linear-ish from the sRGB palette; the shader wants linear
            c = c.linear;
            float w = OreWeight(_candMat[j]);
            float n = Mathf.Sqrt(_candN[j]);
            // a vivid version of the ore's colour: the light must tint the rock, not grey it
            float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b), 1e-3f);
            c = new Color(c.r / mx, c.g / mx, c.b / mx);
            float gain = Mathf.Min(1.6f, 0.55f + 0.35f * n) * w;
            _slotPos[i] = _candSum[j] / _candN[j];
            _slotCol[i] = new Color(c.r * gain, c.g * gain, c.b * gain);
            _slotRange[i] = Mathf.Min(4.5f, 2.4f + 0.5f * n) * Mathf.Lerp(0.8f, 1.1f, w);
            _slotWant[i] = 1f;
        }

        /// <summary>How brightly an ore lights the rock round it (pale Pebblite a little; the glowing rare ores most).</summary>
        static float OreWeight(byte mat)
        {
            if (mat == VoxelMaterials.Pebblite) return 0.4f;
            float glow = VoxelMaterials.Get(mat).color.a / 255f;
            return Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(glow * 1.4f));
        }
    }
}
