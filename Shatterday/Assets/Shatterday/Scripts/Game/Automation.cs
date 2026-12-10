using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// Garden Deck cannons (fire from the Turnip in orbit) and Pip's buddies.
    /// Runs only during a shift, so air upgrades also stretch automation time.
    /// </summary>
    public class Automation : MonoBehaviour
    {
        public GameSession session;
        public VoxelWorld world;
        public PipController pip;
        public MiningTool tool;
        public Vector3 padPos;
        public Vector3 turnipPos;
        /// <summary>Visual hook: (slot, target) → muzzle position. The Turnip's deck guns swing and kick.</summary>
        public System.Func<int, Vector3, Color, Vector3> muzzleFor;
        int _firingSlot;
        public bool running;
        /// <summary>Simulation mode: no visuals, sounds or buddy models; impacts happen instantly.</summary>
        public bool headless;
        public Vector3 simPipPos, simPipUp = Vector3.up, simPipFwd = Vector3.forward;
        public bool simPipMining; public Vector3 simPipTarget;

        Vector3 PipPos => pip ? pip.transform.position : simPipPos;
        Vector3 PipUp => pip ? pip.Up : simPipUp;
        Vector3 PipFwd => pip ? pip.transform.forward : simPipFwd;
        bool PipMining => tool ? (tool.Firing && tool.HasTarget) : simPipMining;
        Vector3 PipTarget => tool ? tool.TargetPoint : simPipTarget;

        readonly DigResult _r = new DigResult();
        readonly Dictionary<int, float> _cannonTimers = new Dictionary<int, float>();
        readonly List<Buddy> _buddies = new List<Buddy>();
        float _sweepAngle;
        Vector3 _sweepAxis = Vector3.up, _sweepDir = Vector3.forward;
        float _boomerTimer;
        System.Random _rng;

        public const float BoomerStrength = 255f * 1.2f;
        const float SafeFromPad = 13f;
        const float SafeFromPip = 9f;

        public void Begin()
        {
            _rng = new System.Random(session.S.seed * 31 + session.S.day);
            _sweepAxis = Random.onUnitSphere;
            _sweepDir = Vector3.Cross(_sweepAxis, Random.onUnitSphere).normalized;
            SpawnBuddies();
            _solidTimer = 0;
            running = true;
        }

        public void End()
        {
            running = false;
            foreach (var b in _buddies)
                if (b != null && b.go) { if (Application.isPlaying) Destroy(b.go); else DestroyImmediate(b.go); }
            _buddies.Clear();
        }

        // ─────────────── cannons ───────────────
        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Automation.Update");
            if (!headless) Tick(Time.deltaTime);
        }

        public void Tick(float dt)
        {
            if (!running || session.Shift == null) return;
            _solidTimer -= dt;
            if (_solidTimer <= 0) { _solidTimer = 20f; RefreshSolidSamples(); }
            int slot = 0;
            foreach (var id in session.S.slots)
            {
                int si = slot++;
                if (string.IsNullOrEmpty(id)) continue;
                var c = session.Data.Cannon(id);
                if (c == null) continue;
                _cannonTimers.TryGetValue(si, out float t);
                t += dt;
                float interval = c.interval / (1f + session.Lv("cannon_rate") * session.Per("cannon_rate"));
                int guard = 0;
                _firingSlot = si;
                while (t >= interval && guard++ < 4) { t -= interval; Fire(c); }
                _cannonTimers[si] = t;
            }
            UpdateBuddies(dt);
        }

        float CannonDamage(CannonDef c) => c.damage * MiningTool.DamageToDensity * (1f + session.Lv("cannon_power") * session.Per("cannon_power"));
        float CannonRadius(CannonDef c) => c.radius * (1f + session.Lv("cannon_radius") * session.Per("cannon_radius"));

        // coarse list of solid voxels so cannons can find the last scattered chunks of the Grumble
        readonly List<Vector3> _solid = new List<Vector3>();
        float _solidTimer;

        void RefreshSolidSamples()
        {
            _solid.Clear();
            int n = world.Size, step = 4;
            for (int z = step / 2; z < n; z += step)
            for (int y = step / 2; y < n; y += step)
            for (int x = step / 2; x < n; x += step)
            {
                int i = world.Index(x, y, z);
                if (world.Density[i] >= VoxelWorld.Iso && world.Material[i] != VoxelMaterials.Padstone)
                    _solid.Add(world.VoxelToWorld(new Vector3(x, y, z)));
            }
        }

        bool PickTarget(out Vector3 point, out Vector3 normal, Vector3? aroundDir = null, float spreadDeg = 180f)
        {
            for (int tries = 0; tries < 8; tries++)
            {
                Vector3 dir;
                if (tries >= 4 && _solid.Count > 0)
                {
                    // random rays keep missing: aim along a ray through a known chunk of rock
                    var sp = _solid[Random.Range(0, _solid.Count)];
                    dir = (sp - world.Center).sqrMagnitude > 0.01f ? (sp - world.Center).normalized : Random.onUnitSphere;
                }
                else dir = aroundDir.HasValue
                    ? Quaternion.AngleAxis(Random.Range(-spreadDeg, spreadDeg), Random.onUnitSphere) * aroundDir.Value
                    : Random.onUnitSphere;
                var p = world.SurfacePoint(dir);
                if ((p - world.Center).sqrMagnitude < 1f) continue; // nothing left along that ray
                if ((p - padPos).sqrMagnitude < SafeFromPad * SafeFromPad) continue;
                if ((p - PipPos).sqrMagnitude < SafeFromPip * SafeFromPip) continue;
                point = p; normal = (p - world.Center).normalized;
                return true;
            }
            point = normal = Vector3.zero;
            return false;
        }

        void Fire(CannonDef c)
        {
            float dmg = CannonDamage(c), rad = CannonRadius(c);
            Vector3 p, n;
            switch (c.pattern)
            {
                case "burst":
                    if (!PickTarget(out p, out n)) return;
                    for (int k = 0; k < 3; k++)
                    {
                        var q = p + Vector3.ProjectOnPlane(Random.insideUnitSphere, n) * rad * 1.5f;
                        Shoot(c, q, n, dmg, rad, 0.3f + k * 0.06f);
                    }
                    break;
                case "burrow":
                    if (!PickTarget(out p, out n)) return;
                    Shoot(c, p - n * rad * 0.9f, n, dmg, rad, 0.45f);
                    break;
                case "shaft":
                    if (!PickTarget(out p, out n)) return;
                    for (int k = 0; k < 8; k++) Shoot(c, p - n * (k * rad * 0.9f), n, dmg, rad, 0.25f + k * 0.03f, k == 0);
                    break;
                case "salvo":
                    if (!PickTarget(out p, out n)) return;
                    for (int k = 0; k < 5; k++)
                    {
                        var q = p + Vector3.ProjectOnPlane(Random.insideUnitSphere, n) * 5f;
                        Shoot(c, q, n, dmg, rad, 0.35f + k * 0.08f, k == 0);
                    }
                    break;
                case "sweep":
                    _sweepAngle += 2.2f;
                    var d = Quaternion.AngleAxis(_sweepAngle, _sweepAxis) * _sweepDir;
                    p = world.SurfacePoint(d);
                    if ((p - world.Center).sqrMagnitude < 1f || (p - padPos).sqrMagnitude < SafeFromPad * SafeFromPad) return;
                    if ((p - PipPos).sqrMagnitude < SafeFromPip * SafeFromPip) return;
                    Shoot(c, p, (p - world.Center).normalized, dmg, rad, 0.08f, Random.value < 0.15f);
                    break;
                case "carpet":
                    if (!PickTarget(out p, out n)) return;
                    var along = Vector3.Cross(n, Random.onUnitSphere).normalized;
                    for (int k = 0; k < 4; k++)
                    {
                        var dir = (p + along * (k * rad * 1.6f) - world.Center).normalized;
                        var q = world.SurfacePoint(dir);
                        if ((q - world.Center).sqrMagnitude < 1f) continue;
                        Shoot(c, q, dir, dmg, rad, 0.3f + k * 0.07f, k == 0);
                    }
                    break;
                case "gulp":
                    if (!PickTarget(out p, out n)) return;
                    Shoot(c, p - n * rad * 0.4f, n, dmg * 2f, rad, 0.8f);
                    break;
                default: // random
                    if (!PickTarget(out p, out n)) return;
                    Shoot(c, p, n, dmg, rad, 0.35f);
                    break;
            }
        }

        void Shoot(CannonDef c, Vector3 target, Vector3 normal, float dmg, float rad, float flight, bool sound = true)
        {
            if (headless) { Impact(c, target, dmg, rad); return; }
            var col = CannonColor(c.id);
            var from = muzzleFor != null ? muzzleFor(_firingSlot, target, col) : turnipPos + Random.insideUnitSphere * 4f;
            bool nearCam = Camera.main && (target - Camera.main.transform.position).sqrMagnitude < 70f * 70f;
            System.Action impact = () =>
            {
                if (!running || session.Shift == null) return;
                _r.Clear();
                world.DigSphere(target, rad, dmg, 4, _r, false);
                if (_r.totalRemoved <= 0) return;
                session.ApplyDig(_r, false);
                session.Shift.autoCannon += _r.totalRemoved;
                if (nearCam)
                {
                    byte m = world.DominantMaterialNear(target, rad);
                    FX.Debris(target, normal, VoxelMaterials.Get(m == 0 ? VoxelMaterials.Grumblestone : m).color, Mathf.Clamp((int)(rad * 6), 6, 40), rad * 2f, 0.2f + rad * 0.03f);
                    if (rad > 3f) FX.Puff(target, new Color(1, 0.92f, 0.8f, 0.7f), 6, rad, rad, rad * 0.4f);
                }
                if (sound && pip)
                {
                    float dist = Vector3.Distance(target, pip.transform.position);
                    if (dist < 60f) Sfx.Play(CannonSfx(c.id), Mathf.Clamp01(1.2f - dist / 60f));
                    if (dist < 25f && rad > 3f) CameraShake(Mathf.Lerp(0.6f, 0.1f, dist / 25f));
                }
            };
            if (nearCam) FX.Shot(from, target, col, flight, c.pattern == "sweep" ? 0.5f : 0.22f, impact);
            else impact();
        }

        void Impact(CannonDef c, Vector3 target, float dmg, float rad)
        {
            _r.Clear();
            world.DigSphere(target, rad, dmg, 4, _r, false);
            if (_r.totalRemoved <= 0) return;
            session.ApplyDig(_r, false);
            session.Shift.autoCannon += _r.totalRemoved;
        }

        static void CameraShake(float a)
        {
            var cam = Camera.main ? Camera.main.GetComponent<ThirdPersonCamera>() : null;
            if (cam) cam.Shake(a);
        }

        public static Color CannonColor(string id)
        {
            switch (id)
            {
                case "pea_shooter": return new Color(0.55f, 1f, 0.45f);
                case "acorn_autocannon": return new Color(1f, 0.75f, 0.35f);
                case "root_driller": return new Color(0.9f, 0.6f, 1f);
                case "rhubarb_railgun": return new Color(1f, 0.35f, 0.55f);
                case "pumpkin_mortar": return new Color(1f, 0.55f, 0.15f);
                case "carrot_rockets": return new Color(1f, 0.5f, 0.1f);
                case "sunflower_beam": return new Color(1f, 0.95f, 0.3f);
                case "sky_rake": return new Color(0.5f, 0.9f, 1f);
                case "seed_of_night": return new Color(0.55f, 0.3f, 1f);
            }
            return Color.white;
        }

        static string CannonSfx(string id)
        {
            switch (id)
            {
                case "pea_shooter": return "cannon_pea_pop";
                case "acorn_autocannon": return "cannon_acorn_rapid";
                case "root_driller": return "cannon_root_rumble";
                case "rhubarb_railgun": return "cannon_rail_zap";
                case "pumpkin_mortar": return "cannon_mortar_boom";
                case "carrot_rockets": return "cannon_rocket_salvo";
                case "sunflower_beam": return "cannon_sunflower_beam";
                case "sky_rake": return "cannon_sky_rake";
                case "seed_of_night": return "cannon_seed_of_night";
            }
            return "cannon_pea_pop";
        }

        // ─────────────── buddies ───────────────
        class Buddy
        {
            public string kind;
            public GameObject go;
            public Vector3 offset;
            public float timer;
            public Vector3 target;
            public bool hasTarget;
            public float phase;
        }

        void SpawnBuddies()
        {
            if (session.Lv("digger_buddy") > 0)
            {
                int n = 1 + session.Lv("digger_swarm");
                for (int i = 0; i < n; i++) AddBuddy("digger", "DiggerBuddy", i, n);
            }
            if (session.Lv("prospector_buddy") > 0) AddBuddy("prospector", "ProspectorBuddy", 0, 1);
            if (session.Lv("boomer_buddy") > 0) AddBuddy("boomer", "BoomerBuddy", 0, 1);
            if (session.Lv("puff_buddy") > 0) AddBuddy("puff", "PuffBuddy", 0, 1);
            _boomerTimer = 0;
        }

        void AddBuddy(string kind, string model, int i, int n)
        {
            if (headless)
            {
                _buddies.Add(new Buddy { kind = kind, go = new GameObject(model), phase = i });
                return;
            }
            var go = Mats.Spawn(model);
            if (go == null)
            {
                go = new GameObject(model);
                var c = kind == "digger" ? Placeholders.Tangerine : kind == "prospector" ? Placeholders.Teal : kind == "boomer" ? Placeholders.Plum : Placeholders.Cream;
                Placeholders.Prim(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.one * 0.5f, Mats.Toon(c));
                Placeholders.Prim(PrimitiveType.Sphere, go.transform, new Vector3(0, 0.05f, 0.2f), Vector3.one * 0.18f, Mats.Toon(Color.white, Color.white * 0.6f));
            }
            PipVisual.FitLongest(go.transform, kind == "puff" ? 0.55f : 0.65f);
            foreach (var col in go.GetComponentsInChildren<Collider>(true)) Destroy(col);
            PipVisual.SetLayerRecursive(go, Layers.Player);
            var anim = go.GetComponentInChildren<Animation>();
            if (anim != null && anim.clip != null) { anim.wrapMode = WrapMode.Loop; anim.Play(); }
            float a = (i / (float)Mathf.Max(1, n)) * Mathf.PI * 2f + (kind == "prospector" ? 1.3f : kind == "boomer" ? 2.6f : kind == "puff" ? 4f : 0f);
            var b = new Buddy { kind = kind, go = go, offset = new Vector3(Mathf.Cos(a) * 1.3f, 1.6f + i * 0.2f, Mathf.Sin(a) * 1.3f - 0.6f), phase = a };
            go.transform.position = PipPos + PipUp * 2f;
            _buddies.Add(b);
        }

        void UpdateBuddies(float dt)
        {
            var up = PipUp;
            var f = Vector3.ProjectOnPlane(PipFwd, up);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(Vector3.forward, up);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(Vector3.right, up);
            var basis = Quaternion.LookRotation(f.normalized, up);
            var dataB = session.Data.buddies;
            foreach (var b in _buddies)
            {
                if (b.go == null) continue;
                b.phase += dt;
                Vector3 home = PipPos + basis * b.offset + up * Mathf.Sin(b.phase * 2.1f) * 0.15f;
                Vector3 want = home;
                switch (b.kind)
                {
                    case "digger": DiggerTick(b, dataB.digger, dt, ref want); break;
                    case "prospector": ProspectorTick(b, dataB.prospector, dt, ref want); break;
                    case "boomer": BoomerTick(b, dataB.boomer, dt); break;
                }
                var t = b.go.transform;
                t.position = headless ? want : Vector3.Lerp(t.position, want, 1f - Mathf.Exp(-5f * dt));
                var look = b.hasTarget ? (b.target - t.position) : f;
                if (look.sqrMagnitude > 0.001f) t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(look.normalized, up), 1f - Mathf.Exp(-8f * dt));
            }
        }

        void DiggerTick(Buddy b, BuddyStats st, float dt, ref Vector3 want)
        {
            // help where Pip is digging, otherwise nibble the ground near Pip
            if (PipMining)
            {
                b.target = PipTarget + Vector3.ProjectOnPlane(Random.insideUnitSphere, PipUp) * 1.2f;
                b.hasTarget = true;
            }
            else if (!b.hasTarget || Random.value < dt * 0.5f)
            {
                var dir = (Vector3.ProjectOnPlane(Random.onUnitSphere, PipUp).normalized * 2.5f - PipUp * 1.5f).normalized;
                if (world.RaycastVoxels(PipPos + PipUp * 0.5f, dir, 6f, out var hit, out var m) && VoxelMaterials.Get(m).hardness <= st.tier)
                { b.target = hit; b.hasTarget = true; }
                else b.hasTarget = false;
            }
            if (!b.hasTarget) return;
            want = b.target + (b.go.transform.position - b.target).normalized * 1.2f;
            b.timer += dt;
            float interval = 1f / Mathf.Max(0.1f, st.rate * (1f + session.Lv("digger_speed") * session.Per("digger_speed")));
            if (b.timer < interval) return;
            b.timer = 0;
            _r.Clear();
            float dmg = st.damage * MiningTool.DamageToDensity * (1f + session.Lv("digger_power") * session.Per("digger_power"));
            world.DigSphere(b.target, st.radius, dmg, st.tier, _r, false);
            if (_r.totalRemoved <= 0) { b.hasTarget = false; return; }
            session.ApplyDig(_r, false, 1f, true);
            session.Shift.autoBuddies += _r.totalRemoved;
            if (headless) return;
            byte mm = world.DominantMaterialNear(b.target, 1f);
            FX.Debris(b.target, (b.go.transform.position - b.target).normalized, VoxelMaterials.Get(mm == 0 ? VoxelMaterials.Grumblestone : mm).color, 3, 2f, 0.1f);
            if (Random.value < 0.3f) Sfx.Play("pick_tap", 0.35f, 1.35f);
        }

        float _scanTimer;
        readonly List<Vector3> _oreSpots = new List<Vector3>();

        void ProspectorTick(Buddy b, BuddyStats st, float dt, ref Vector3 want)
        {
            float range = st.range + session.Lv("prospector_range") * session.Per("prospector_range");
            _scanTimer -= dt;
            if (_scanTimer <= 0)
            {
                _scanTimer = 1.5f;
                Scanner.FindOre(world, PipPos, range, 2, ProspectorTier(st), _oreSpots, 24);
            }
            if (!b.hasTarget || (b.target - PipPos).sqrMagnitude > range * range * 1.3f)
            {
                b.hasTarget = false;
                float best = float.MaxValue;
                foreach (var s in _oreSpots)
                {
                    float d = (s - PipPos).sqrMagnitude;
                    if (d < best) { best = d; b.target = s; b.hasTarget = true; }
                }
            }
            if (!b.hasTarget) return;
            var outward = (b.target - world.Center).normalized;
            want = b.target + outward * 1.3f;
            if (!headless && (b.go.transform.position - want).sqrMagnitude > 4f) return; // still flying there
            b.timer += dt;
            float interval = 1f / Mathf.Max(0.1f, st.rate);
            if (b.timer < interval) return;
            b.timer = 0;
            _r.Clear();
            float dmg = st.damage * MiningTool.DamageToDensity * (1f + session.Lv("prospector_power") * session.Per("prospector_power"));
            world.DigSphere(b.target, st.radius, dmg, ProspectorTier(st), _r, false);
            if (_r.totalRemoved <= 0)
            {
                _oreSpots.Remove(b.target);
                b.hasTarget = false;
                return;
            }
            session.ApplyDig(_r, false, 1f, true);
            session.Shift.autoBuddies += _r.totalRemoved;
            byte m = world.DominantMaterialNear(b.target, 1.2f);
            if (VoxelMaterials.IsOre(m)) { if (!headless) FX.OreSparks(b.target, PipPos + PipUp * 0.7f, VoxelMaterials.Get(m).color, 3); }
            else { _oreSpots.Remove(b.target); b.hasTarget = false; }
        }

        int ProspectorTier(BuddyStats st) => Mathf.Min(4, st.tier + session.Lv("prospector_power") / 3);

        void BoomerTick(Buddy b, BuddyStats st, float dt)
        {
            _boomerTimer += dt;
            float interval = st.interval / (1f + session.Lv("boomer_reload") * session.Per("boomer_reload"));
            if (_boomerTimer < interval) return;
            _boomerTimer = 0;
            // lob a blast 10–16 m away from Pip, on the rock
            var up = PipUp;
            for (int tries = 0; tries < 5; tries++)
            {
                var dir = (Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized * Random.Range(10f, 16f) - up * 4f);
                if (!world.RaycastVoxels(PipPos + up * 1f, dir.normalized, 22f, out var hit, out _)) continue;
                if ((hit - padPos).sqrMagnitude < SafeFromPad * SafeFromPad) continue;
                float rad = st.radius * (1f + session.Lv("boomer_blast") * session.Per("boomer_blast"));
                if (headless)
                {
                    _r.Clear();
                    world.DigSphere(hit, rad, BoomerStrength, 3, _r, false);
                    if (_r.totalRemoved > 0) { session.ApplyDig(_r, false, 1f, true); session.Shift.autoBuddies += _r.totalRemoved; }
                    return;
                }
                var from = b.go.transform.position;
                FX.Shot(from, hit, new Color(0.8f, 0.6f, 1f), 0.6f, 0.15f, () =>
                {
                    if (!running || session.Shift == null) return;
                    _r.Clear();
                    world.DigSphere(hit, rad, BoomerStrength, 3, _r, false);
                    if (_r.totalRemoved <= 0) return;
                    session.ApplyDig(_r, false, 1f, true);
                    session.Shift.autoBuddies += _r.totalRemoved;
                    FX.Blast(hit, (hit - world.Center).normalized, rad, VoxelMaterials.Get(VoxelMaterials.Grumblestone).color);
                    Sfx.Play("popper_blast", 0.8f);
                    CameraShake(0.35f);
                });
                return;
            }
        }
    }
}
