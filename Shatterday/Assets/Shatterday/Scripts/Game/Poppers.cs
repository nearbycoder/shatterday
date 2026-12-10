using System.Collections.Generic;
using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>Throwable/placeable digging gadgets: Popper, Burrow Rocket, Mole Machine, Gulp Seed, Breadcrumb Flag.</summary>
    public class Poppers : MonoBehaviour
    {
        public GameSession session;
        public VoxelWorld world;
        public PipController pip;
        public MiningTool tool;
        public Transform cam;

        public string Selected { get; private set; }
        public event System.Action<Vector3> FlagPlanted;

        readonly List<Projectile> _live = new List<Projectile>();
        readonly DigResult _r = new DigResult();

        class Projectile
        {
            public PopperDef def;
            public GameObject go;
            public Vector3 pos, vel, dir;
            public float fuse, travelled;
            public int state; // 0 flying, 1 stuck/fusing, 2 tunnelling, 3 boring
            public float digAcc;
        }

        public void Begin()
        {
            if (string.IsNullOrEmpty(Selected) || session.PopperCount(Selected) <= 0) CycleSelection();
        }

        public void CycleSelection()
        {
            var list = session.Data.poppers;
            int start = 0;
            for (int i = 0; i < list.Length; i++) if (list[i].id == Selected) start = i + 1;
            for (int k = 0; k < list.Length; k++)
            {
                var p = list[(start + k) % list.Length];
                if (session.PopperCount(p.id) > 0) { Selected = p.id; return; }
            }
            Selected = null;
        }

        public bool Use()
        {
            if (string.IsNullOrEmpty(Selected) || session.PopperCount(Selected) <= 0) { CycleSelection(); if (Selected == null) return false; }
            var def = session.Data.Popper(Selected);
            if (def == null || !session.UsePopper(def.id)) return false;
            var up = pip.Up;
            var start = pip.transform.position + up * 1.0f + pip.transform.forward * 0.4f;
            var aim = cam.forward;
            var p = new Projectile { def = def, pos = start, dir = aim };
            p.go = SpawnModel(def.id);
            p.go.transform.position = start;
            switch (def.kind)
            {
                case "tunnel":
                    // burrow rocket flies straight where you aim and burns a tunnel
                    p.state = 2; p.vel = aim * 16f;
                    Sfx.Play("rocket_tunnel");
                    break;
                case "beacon":
                    if (tool.HasTarget) PlantFlag(p, tool.TargetPoint);
                    else { p.vel = aim * 8f + up * 2f; p.state = 0; }
                    break;
                default:
                    p.vel = aim * 9f + up * 3.5f + pip.Velocity * 0.5f;
                    p.state = 0;
                    Sfx.Play("popper_fuse", 0.6f);
                    break;
            }
            if (p.go != null) _live.Add(p);
            if (session.PopperCount(def.id) <= 0) CycleSelection();
            return true;
        }

        GameObject SpawnModel(string id)
        {
            string name = id == "popper" ? "Popper" : id == "burrow_rocket" ? "BurrowRocket" : id == "mole_machine" ? "MoleMachine" : id == "gulp_seed" ? "GulpSeed" : "BreadcrumbFlag";
            var go = Mats.Spawn(name);
            if (go == null)
            {
                go = new GameObject(name);
                Placeholders.Prim(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.one * 0.35f, Mats.Toon(Placeholders.Tangerine, Placeholders.Tangerine * 0.5f));
            }
            PipVisual.FitLongest(go.transform, id == "breadcrumb" ? 1.6f : id == "gulp_seed" ? 0.6f : 0.55f);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            PipVisual.SetLayerRecursive(go, Layers.Player);
            var anim = go.GetComponentInChildren<Animation>();
            if (anim != null && anim.clip != null) { anim.wrapMode = WrapMode.Loop; anim.Play(); }
            return go;
        }

        void PlantFlag(Projectile p, Vector3 at)
        {
            var up = (at - world.Center).normalized;
            p.go.transform.position = at;
            p.go.transform.rotation = Quaternion.FromToRotation(Vector3.up, up);
            p.state = 9;
            session.S.flags3d.Add(at);
            FlagPlanted?.Invoke(at);
            Sfx.Play("toast_pop");
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Poppers.Update");
            float dt = Time.deltaTime;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var p = _live[i];
                if (p.go == null) { _live.RemoveAt(i); continue; }
                switch (p.state)
                {
                    case 0: Fly(p, dt); break;
                    case 1:
                        p.fuse -= dt;
                        p.go.transform.localScale = p.go.transform.localScale * (1f + Mathf.Sin(Time.time * 30f) * 0.01f);
                        if (p.fuse <= 0) { Detonate(p); _live.RemoveAt(i); }
                        break;
                    case 2: Tunnel(p, dt, i); break;
                    case 3: Bore(p, dt, i); break;
                }
            }
        }

        void Fly(Projectile p, float dt)
        {
            var g = (world.Center - p.pos).normalized * 7f;
            p.vel += g * dt;
            var next = p.pos + p.vel * dt;
            var d = next - p.pos;
            if (Physics.SphereCast(p.pos, 0.18f, d.normalized, out var hit, d.magnitude + 0.05f, ~(1 << Layers.Player), QueryTriggerInteraction.Ignore))
            {
                p.pos = hit.point + hit.normal * 0.15f;
                p.go.transform.position = p.pos;
                p.go.transform.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal);
                if (p.def.kind == "beacon") { PlantFlag(p, hit.point); return; }
                if (p.def.kind == "bore") { p.state = 3; p.dir = (world.Center - p.pos).normalized; p.travelled = 0; Sfx.Play("rocket_tunnel", 0.7f, 0.7f); return; }
                p.state = 1;
                p.fuse = p.def.id == "gulp_seed" ? 1.6f : 1.0f;
                return;
            }
            p.pos = next;
            p.go.transform.position = next;
            p.go.transform.Rotate(220f * dt, 90f * dt, 0, Space.Self);
            if ((p.pos - world.Center).magnitude > world.Size * world.voxelSize) Destroy(p.go);
        }

        public const float BlastStrength = 255f * 1.4f;
        float BlastMul => 1f + session.Lv("popper_blast") * session.Per("popper_blast");

        void Detonate(Projectile p)
        {
            var pos = p.pos;
            float rad = p.def.radius * BlastMul;
            int tier = p.def.id == "gulp_seed" ? 4 : 3;
            _r.Clear();
            world.DigSphere(pos, rad, p.def.id == "gulp_seed" ? 255f * 3f : BlastStrength, tier, _r, false);
            if (_r.totalRemoved > 0) session.ApplyDig(_r, true);
            var up = (pos - world.Center).normalized;
            byte m = world.DominantMaterialNear(pos, rad + 1f);
            FX.Blast(pos, up, rad, VoxelMaterials.Get(m == 0 ? VoxelMaterials.Grumblestone : m).color);
            Sfx.Play(p.def.id == "gulp_seed" ? "gulp_seed" : "popper_blast");
            float dist = Vector3.Distance(pip.transform.position, pos);
            if (dist < rad + 4f)
            {
                var push = (pip.transform.position - pos).normalized * Mathf.Lerp(7f, 2f, dist / (rad + 4f));
                pip.AddImpulse(push + pip.Up * 2f);
            }
            var camRig = cam.GetComponent<ThirdPersonCamera>();
            if (camRig) camRig.Shake(Mathf.Clamp01(1.2f - dist / (rad * 4f)) * (p.def.id == "gulp_seed" ? 1.2f : 0.7f));
            Destroy(p.go);
        }

        void Tunnel(Projectile p, float dt, int index)
        {
            float speed = p.vel.magnitude;
            float step = speed * dt;
            p.pos += p.dir * step;
            p.travelled += step;
            p.digAcc += step;
            p.go.transform.position = p.pos;
            p.go.transform.rotation = Quaternion.LookRotation(p.dir);
            if (p.digAcc >= 0.6f)
            {
                p.digAcc = 0;
                _r.Clear();
                world.DigSphere(p.pos, p.def.radius * BlastMul, 255f * 2f, 3, _r, false);
                if (_r.totalRemoved > 0)
                {
                    session.ApplyDig(_r, true);
                    byte m = world.DominantMaterialNear(p.pos, 2f);
                    if (m != 0) FX.Debris(p.pos, -p.dir, VoxelMaterials.Get(m).color, 4, 3f, 0.14f);
                }
                FX.Puff(p.pos - p.dir * 0.4f, new Color(1f, 0.7f, 0.35f, 0.8f), 1, 0.1f, 0.5f, 0.45f, 0.5f);
            }
            if (p.travelled >= p.def.length)
            {
                FX.Blast(p.pos, -p.dir, 2.5f, VoxelMaterials.Get(VoxelMaterials.Grumblestone).color);
                Sfx.Play("popper_blast", 0.6f);
                Destroy(p.go);
                _live.RemoveAt(index);
            }
        }

        void Bore(Projectile p, float dt, int index)
        {
            float step = 4f * dt;
            p.pos += p.dir * step;
            p.travelled += step;
            p.digAcc += step;
            p.go.transform.position = p.pos;
            p.go.transform.rotation = Quaternion.LookRotation(p.dir, Vector3.Cross(p.dir, Vector3.right));
            if (p.digAcc >= 0.5f)
            {
                p.digAcc = 0;
                _r.Clear();
                world.DigSphere(p.pos, p.def.radius * BlastMul, 255f * 2f, 4, _r, false);
                if (_r.totalRemoved > 0) session.ApplyDig(_r, true);
            }
            if (p.travelled >= p.def.length)
            {
                FX.Puff(p.pos, new Color(1, 0.9f, 0.8f, 0.8f), 8, 1f, 2f, 0.6f);
                Destroy(p.go);
                _live.RemoveAt(index);
            }
        }

        /// <summary>Re-creates flags planted on earlier days.</summary>
        public GameObject SpawnFlag(Vector3 at)
        {
            var go = SpawnModel("breadcrumb");
            go.transform.position = at;
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, (at - world.Center).normalized);
            _live.Add(new Projectile { def = session.Data.Popper("breadcrumb"), go = go, pos = at, state = 9 });
            return go;
        }

        public void ClearAll()
        {
            foreach (var p in _live) if (p.go) Destroy(p.go);
            _live.Clear();
        }
    }
}
