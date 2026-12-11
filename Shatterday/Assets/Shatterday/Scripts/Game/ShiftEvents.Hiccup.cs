using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shatterday.Game
{
    /// <summary>
    /// The Grumble's hiccups (pass 105). The ground trembles and spits dust for a few seconds, then HIC!: Pip is bounced
    /// off their feet and a dozen loose rocks and a handful of ore gems jump out of the ground round Pip, on ground the
    /// camera can see, and hang there, bobbing. Grab the gems (walk under one, or hop). A smaller hic halfway bounces
    /// everything again. Near the end red rings mark where each rock will land, and the last HIC! drops them all back
    /// where they came from: a rock on Pip is a BONK, and any gem still in the air shatters.
    /// It's the first week's day-1 trouble, the Grumble noticing Pip, and comes back later on.
    /// </summary>
    public partial class ShiftEvents
    {
        const float HiccupWarn = 3f, HiccupLength = 10f, HiccupSecond = 5f, HiccupRings = 8.3f, GemUnits = 4f;
        const int HiccupRocks = 12, HiccupGems = 6;
        const string UpSub = "Something's coming up";

        class Floater
        {
            public Transform t;
            public Renderer[] rends;
            public Vector3 ground, up, spinAxis;
            public float hang, size, phase, popAt, bump, dropAt, downAt;
            public bool gem, popped, taken, dropping, down;
            public int ore;
        }

        readonly List<Floater> _floaters = new List<Floater>();
        readonly List<Vector3> _hicSpots = new List<Vector3>(24);
        MaterialPropertyBlock _rockMpb;
        float _hicDustAt, _hicThumpAt;
        bool _hicSecond, _hicRings, _hicSeen;
        int _gemsCaught;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>The nearest gem still hanging in the air (the play bot walks under it), or false.</summary>
        public bool NearestGem(Vector3 from, float range, out Vector3 at)
        {
            at = default; float best = range * range;
            foreach (var f in _floaters)
            {
                if (!f.gem || !f.popped || f.taken || f.dropping || f.down || !f.t.gameObject.activeSelf) continue;
                float d = (f.t.position - from).sqrMagnitude;
                if (d < best) { best = d; at = f.t.position; }
            }
            return best < range * range;
        }

        void BuildHiccup()
        {
            if (_floaters.Count > 0) return;
            var rockMat = Mats.Toon(new Color(0.8f, 0.68f, 0.64f));
            for (int i = 0; i < HiccupRocks; i++)
            {
                var go = new GameObject("HiccupRock");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = FX.SharedRock(i);
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = rockMat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                go.SetActive(false);
                _floaters.Add(new Floater { t = go.transform, rends = new Renderer[] { mr }, gem = false });
            }
            // the gems: the cheapest ores past Pebblite that the tool in hand could cut (the hiccup brings up what's near
            // the surface), glowing so they read as treasure among the rocks
            var ores = new List<int>(3);
            int peb = session.Data.OreIndex("pebblite");
            for (int i = 0; i < session.OreCount && ores.Count < 2; i++)
            {
                if (i == peb || VoxelMaterials.Get(session.MaterialOfOre(i)).hardness > session.ToolTier) continue;
                ores.Add(i);
            }
            if (ores.Count == 0) ores.Add(Mathf.Max(0, peb));
            for (int i = 0; i < HiccupGems; i++)
            {
                int ore = ores[i % ores.Count];
                var root = new GameObject("HiccupGem").transform;
                root.SetParent(transform, false);
                string id = session.Data.ores[ore].id;
                var model = Mats.Spawn("Ore_" + char.ToUpperInvariant(id[0]) + id.Substring(1), root);
                Color32 oc = VoxelMaterials.DisplayColor(session.MaterialOfOre(ore));
                if (model == null)
                {
                    model = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(model.GetComponent<Collider>());
                    model.transform.SetParent(root, false);
                    model.transform.localRotation = Quaternion.Euler(35f, 45f, 0f);
                }
                foreach (var col in model.GetComponentsInChildren<Collider>(true)) Destroy(col);
                PipVisual.FitLongest(model.transform, 0.85f);
                Color c = oc;
                var glow = Mats.Toon(c, c * 0.9f);
                var rends = model.GetComponentsInChildren<Renderer>(true);
                foreach (var r in rends)
                {
                    var mats = r.sharedMaterials;
                    for (int k = 0; k < mats.Length; k++) mats[k] = glow;
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = ShadowCastingMode.On;
                }
                root.gameObject.SetActive(false);
                _floaters.Add(new Floater { t = root, rends = rends, gem = true, ore = ore });
            }
        }

        void EndHiccup()
        {
            foreach (var f in _floaters) { if (f.t) f.t.gameObject.SetActive(false); f.popped = f.dropping = f.down = f.taken = false; }
        }

        void StartHiccup()
        {
            StageLeft = HiccupWarn * WarningScale;
            Title = "THE GRUMBLE HAS HICCUPS!"; Sub = UpSub;
            Sfx.Play("grumble_rumble", 0.7f, 0.8f);
            BuildHiccup();
            _hicSecond = _hicRings = _hicSeen = false; _gemsCaught = 0; _hicDustAt = 0f; _hicThumpAt = 0f;
            var pip = shift.Pip;
            // where the rocks will come up: ground the camera can see, round Pip (the dig camera looks down into pits,
            // so anything spread round Pip falls out of frame)
            _hicSpots.Clear();
            for (int i = 0; i < _floaters.Count; i++)
            {
                if (!FrameGround(pip, 2.6f, 13f, out var at) || TooClose(at, 1.6f))
                {
                    var pp = pip.transform.position;
                    var up = (pp - world.Center).normalized;
                    var fwd = shift.CamRig ? shift.CamRig.transform.forward : pip.transform.forward;
                    var t = Vector3.ProjectOnPlane(Random.onUnitSphere * 0.9f + fwd, up).normalized;
                    float arc = Random.Range(2.8f, 9f), rad = Mathf.Max(10f, (pp - world.Center).magnitude);
                    at = world.SurfacePoint(Quaternion.AngleAxis(arc / rad * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up);
                }
                _hicSpots.Add(at);
            }
            // the rocks take the colour of the ground they come out of
            _rockMpb ??= new MaterialPropertyBlock();
            Color rock = FX.RockTint(world, pip.transform.position - pip.Up * 0.5f, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            _rockMpb.SetColor(BaseColorId, rock);
            for (int i = 0; i < _floaters.Count; i++)
            {
                var f = _floaters[i];
                f.ground = _hicSpots[i];
                f.up = (f.ground - world.Center).normalized;
                f.size = f.gem ? 1f : Random.Range(0.55f, 1.35f);
                // gems hang low enough to grab from the ground; rocks anywhere up to head-and-a-half height
                f.hang = f.gem ? Random.Range(0.9f, 1.7f) : Random.Range(1.6f, 4.2f);
                f.phase = Random.value * 6.28f;
                f.spinAxis = Random.onUnitSphere;
                f.popped = f.taken = f.dropping = f.down = false;
                f.bump = 0f;
                if (!f.gem) foreach (var r in f.rends) r.SetPropertyBlock(_rockMpb);
            }
        }

        bool InFrame(Vector3 p)
        {
            var vp = _cam.WorldToViewportPoint(p);
            return vp.z > 0f && vp.x > 0.06f && vp.x < 0.94f && vp.y > 0.1f && vp.y < 0.84f;
        }

        bool TooClose(Vector3 p, float d)
        {
            foreach (var s in _hicSpots) if ((s - p).sqrMagnitude < d * d) return true;
            return false;
        }

        void TickHiccup(float dt, PipController pip)
        {
            var up = pip.Up;
            if (Phase == Stage.Warning)
            {
                SetSub(UpSub, Mathf.CeilToInt(StageLeft));
                // the ground trembles harder and harder, and spits dust where the rocks will come up
                float wl = Mathf.Max(0.1f, HiccupWarn * WarningScale);
                float wk = Mathf.Clamp01(1f - StageLeft / wl);
                if (Time.time >= _hicDustAt)
                {
                    _hicDustAt = Time.time + 0.35f;
                    shift.CamRig?.Shake(Mathf.Lerp(0.08f, 0.22f, wk));
                    for (int i = 0; i < 3; i++)
                    {
                        var s = _hicSpots[Random.Range(0, _hicSpots.Count)];
                        var n = (s - world.Center).normalized;
                        var ground = FX.RockTint(world, s, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
                        FX.PuffBalls(s + n * 0.2f, n, FX.DustOf(ground), 1, 0.5f, 1.6f, 0.7f, 0.5f);
                    }
                }
                if (StageLeft <= 0f)
                {
                    Phase = Stage.Active; StageLeft = HiccupLength;
                    Title = "HIC!"; Sub = GrabSub;
                    Hic(pip, 1f);
                    // the camera has moved since the warning began: anything that would come up out of the frame comes
                    // up in it instead (the first bot run saw 1 of 18)
                    if (!_cam) _cam = shift.CamRig ? shift.CamRig.GetComponent<Camera>() : null;
                    int moved = 0;
                    for (int i = 0; i < _floaters.Count; i++)
                    {
                        var f = _floaters[i];
                        if (_cam && !InFrame(f.ground + f.up * f.hang * 0.7f))
                        {
                            for (int tries = 0; tries < 4; tries++)
                            {
                                if (!FrameGround(pip, 2.4f, 11f, out var at) || TooClose(at, 1.4f)) continue;
                                f.ground = at; f.up = (at - world.Center).normalized; _hicSpots[i] = at; moved++;
                                break;
                            }
                        }
                        f.popAt = Time.time + i * 0.035f;
                    }
                    Debug.Log($"[SHATTERDAY] events: HIC! {moved} of {_floaters.Count} spots moved into the frame");
                }
                return;
            }
            float t = HiccupLength - StageLeft;
            if (t > 1.4f && Title == "HIC!") Title = "HICCUPS!";
            SetSub(_hicRings ? RocksSub : _gemsCaught > 0 ? _gemsSub : GrabSub, Mathf.CeilToInt(StageLeft));
            // a second, smaller hic halfway: everything jumps again
            if (!_hicSecond && t >= HiccupSecond)
            {
                _hicSecond = true;
                Title = "HIC!";
                Hic(pip, 0.6f);
                foreach (var f in _floaters) if (f.popped && !f.down) f.bump = 0.8f;
            }
            if (!_hicSeen && t >= 1.3f)
            {
                _hicSeen = true;
                Cue("hiccup");
                if (!_cam) _cam = shift.CamRig ? shift.CamRig.GetComponent<Camera>() : null;
                int seen = 0;
                if (_cam)
                    foreach (var f in _floaters)
                    {
                        if (!f.popped) continue;
                        var vp = _cam.WorldToViewportPoint(f.t.position);
                        if (vp.z > 0f && vp.x > 0f && vp.x < 1f && vp.y > 0f && vp.y < 1f) seen++;
                    }
                Telemetry.Count("floatInView", seen);
                Debug.Log($"[SHATTERDAY] events: hiccup, {seen} of {_floaters.Count} floating rocks in the frame");
            }
            // near the end red rings say where each rock will come down
            if (!_hicRings && t >= HiccupRings)
            {
                _hicRings = true;
                foreach (var f in _floaters)
                    if (f.popped && !f.taken && !f.gem) FX.Marker(f.ground, f.up, 1.2f + f.size * 0.6f, new Color(1f, 0.3f, 0.25f, 0.9f), HiccupLength - HiccupRings);
            }
            if (StageLeft <= 0f)
            {
                Hic(pip, 0.8f);
                Title = "HIC!";
                for (int i = 0; i < _floaters.Count; i++) { var f = _floaters[i]; if (f.popped && !f.taken && !f.down) { f.dropping = true; f.dropAt = Time.time + i * 0.02f; } }
                Finish("HICCUPS OVER", _gemsCaught > 0 ? $"Grabbed {_gemsCaught} floating gem{(_gemsCaught > 1 ? "s" : "")}. The Grumble looks embarrassed." : "Not one gem grabbed. They shattered on the way down!");
                Debug.Log($"[SHATTERDAY] events: hiccups over, gems {_gemsCaught}");
            }
        }

        const string GrabSub = "Grab the floating gems!", RocksSub = "Rocks coming down! Get out of the red rings";
        string _gemsSub = "";

        /// <summary>One hiccup: a jolt you feel, Pip bounced off their feet.</summary>
        void Hic(PipController pip, float k)
        {
            shift.CamRig?.Shake(0.5f * k);
            Sfx.Play("land_thud", 0.9f * k, 0.7f);
            Sfx.Play("grumble_rumble", 0.5f * k, 1.6f);
            if (pip) pip.AddImpulse(pip.Up * 5.5f * k);
            var pp = pip ? pip.transform.position : world.Center;
            var ground = FX.RockTint(world, pp, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            if (pip) FX.PuffRing(pp + pip.Up * 0.1f, pip.Up, FX.DustOf(ground), 10, 0.7f, 4f, 0.8f);
        }

        void TickFloaters(PipController pip)
        {
            if (_floaters.Count == 0 || !pip) return;
            var chest = pip.transform.position + pip.Up * 0.8f;
            for (int i = 0; i < _floaters.Count; i++)
            {
                var f = _floaters[i];
                if (!f.popped)
                {
                    if (f.popAt <= 0f || Time.time < f.popAt || Phase != Stage.Active) continue;
                    PopFloater(f);
                }
                if (f.taken) continue;
                if (f.down)
                {
                    // rocks lie where they fell for a few seconds, then sink away
                    float age = Time.time - f.downAt;
                    if (age > 4f)
                    {
                        float m = Mathf.Clamp01((age - 4f) / 1.5f);
                        f.t.localScale = Vector3.one * f.size * (1f - m);
                        if (m >= 1f) { f.t.gameObject.SetActive(false); f.popAt = 0f; f.popped = false; }
                    }
                    continue;
                }
                if (f.dropping)
                {
                    float k = Time.time - f.dropAt;
                    if (k < 0f) continue;
                    float y = f.hang - 9.8f * 0.5f * k * k * 2.2f;
                    if (y <= f.size * 0.3f) { Land(f, pip); continue; }
                    f.t.position = f.ground + f.up * y;
                    continue;
                }
                // up out of the ground with a little overshoot, then bob in the air, turning slowly
                float a = Mathf.Clamp01((Time.time - f.popAt) / 0.8f);
                float rise = 1f - (1f - a) * (1f - a);
                rise += Mathf.Sin(a * Mathf.PI) * 0.12f;
                f.bump = Mathf.MoveTowards(f.bump, 0f, Time.deltaTime * 1.4f);
                float h = f.hang * rise + Mathf.Sin(Time.time * 1.7f + f.phase) * 0.14f * a + Mathf.Sin(f.bump * Mathf.PI) * 0.7f;
                f.t.position = f.ground + f.up * h;
                f.t.rotation = Quaternion.AngleAxis((f.gem ? 70f : 25f) * Time.deltaTime, f.spinAxis) * f.t.rotation;
                if (f.gem)
                {
                    if (Random.value < Time.deltaTime * 1.6f) FX.Star(f.t.position + Random.insideUnitSphere * 0.3f, new Color(1f, 0.95f, 0.7f, 0.9f), 0.5f, 0.12f);
                    if (Phase == Stage.Active && (f.t.position - chest).sqrMagnitude < 1.9f * 1.9f) GrabGem(f, pip);
                }
            }
        }

        void PopFloater(Floater f)
        {
            f.popped = true;
            f.t.gameObject.SetActive(true);
            f.t.SetPositionAndRotation(f.ground, Random.rotationUniform);
            f.t.localScale = Vector3.one * f.size;
            var n = f.up;
            var ground = FX.RockTint(world, f.ground, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            // the rock leaves a divot where it jumped out (rocks only: a gem pops out of a crack)
            if (!f.gem)
            {
                var r = new DigResult();
                world.DigSphere(f.ground - n * 0.15f, 0.6f, 255f, 2, r, false);
            }
            FX.PuffBalls(f.ground + n * 0.25f, n, FX.DustOf(ground), 2, 0.6f, 2.4f, 0.9f, 0.6f);
            FX.Debris(f.ground + n * 0.2f, n, ground, 4, 3f, 0.14f);
            if (f.gem) FX.Star(f.ground + n * 0.5f, new Color(1f, 0.92f, 0.6f, 1f), 1f, 0.14f);
        }

        void Land(Floater f, PipController pip)
        {
            f.dropping = false;
            var n = f.up;
            var ground = FX.RockTint(world, f.ground, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            if (f.gem)
            {
                // a gem nobody grabbed shatters on the rock
                FX.Shards(f.ground + n * 0.3f, n, VoxelMaterials.DisplayColor(session.MaterialOfOre(f.ore)), 10, 4f, 0.14f);
                FX.Star(f.ground + n * 0.4f, new Color(1f, 0.9f, 0.7f, 0.9f), 0.9f, 0.12f);
                f.t.gameObject.SetActive(false);
                f.down = true; f.downAt = Time.time - 10f;
                return;
            }
            f.down = true; f.downAt = Time.time;
            f.t.position = f.ground + n * f.size * 0.3f;
            FX.PuffBalls(f.ground + n * 0.3f, n, FX.DustOf(ground), 3, 0.8f, 2.6f, 1f, 0.8f);
            FX.Rubble(f.ground + n * 0.3f, n, n, ground, 3, 0.2f, 3f, 2.2f);
            if (Time.time >= _hicThumpAt && Vector3.Distance(pip.transform.position, f.ground) < 16f)
            {
                _hicThumpAt = Time.time + 0.12f;
                Sfx.Play("land_thud", 0.5f, Random.Range(0.8f, 1.1f), 0.05f);
            }
            // a rock on Pip: BONK (the red ring said where it would land)
            var pc = pip.transform.position + pip.Up * 0.6f;
            if (Vector3.Distance(pc, f.ground) < 1.3f + f.size * 0.5f && Time.time > _hitCooldown && !ComputeSheltered(pip)) Bonk(pip, f.ground);
        }

        void GrabGem(Floater f, PipController pip)
        {
            f.taken = true;
            var pos = f.t.position;
            f.t.gameObject.SetActive(false);
            _gemsCaught++;
            _gemsSub = $"{_gemsCaught} gem{(_gemsCaught > 1 ? "s" : "")} grabbed! More up there";
            var sh = session.Shift;
            float kept = session.CollectOre(f.ore, GemUnits, false);
            if (sh != null) sh.hiccupGems++;
            session.UpdateRequestProgress();
            Color32 oc = VoxelMaterials.DisplayColor(session.MaterialOfOre(f.ore));
            FX.Gems(pos, pip.transform.position + pip.Up * 0.9f, pip.Up, oc, 6);
            FX.Star(pos, new Color(1f, 0.95f, 0.75f, 1f), 1.2f, 0.14f);
            Sfx.Play("ore_pickup_rare", 0.8f, 1.1f);
            shift.RaisePopup(pos + f.up * 0.6f, kept > 0.01f ? $"+{kept:0} {session.Data.ores[f.ore].name}  HICCUP GEM" : "Pouch full!", (Color)oc);
            Telemetry.Count("hiccupGems");
        }
    }
}
