using Shatterday.Core;
using Shatterday.Gameplay;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Player
{
    /// <summary>
    /// Pip's Pulverizer. Raycasts from the camera through the crosshair, and while the
    /// mine button is held applies dig hits at the tool's rate.
    /// </summary>
    public class MiningTool : MonoBehaviour
    {
        public const float DamageToDensity = DigMath.DamageToDensity;

        public PipController pip;
        public ThirdPersonCamera cam;
        public VoxelWorld world;
        public GameSession session;
        public PlayerInput input;
        public LayerMask terrainMask = ~0;
        public bool controlsEnabled = true;

        public bool HasTarget { get; private set; }
        public Vector3 TargetPoint { get; private set; }
        /// <summary>The rock face's normal at the target (hit effects lie on the face, not toward the muzzle).</summary>
        public Vector3 TargetNormal { get; private set; }
        public byte TargetMaterial { get; private set; }
        public bool TargetTooHard { get; private set; }
        public bool Firing { get; private set; }
        public bool FocusMode { get; set; }
        public float LastHitTime { get; private set; } = -10f;
        public Vector3 MuzzlePosition => muzzle ? muzzle.position : pip.transform.position + pip.Up * 0.7f + pip.transform.forward * 0.5f;
        public Transform muzzle;

        public event System.Action<Vector3, DigResult, bool> Hit;          // point, result, crit
        public event System.Action<byte> BlockedByHardness;
        public event System.Action<Vector3> MoonmilkPopped;

        readonly DigResult _result = new DigResult();
        float _cooldown;
        float _blockedMsgTimer;
        bool _toggleMining;

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("MiningTool.Update");
            if (session?.Shift == null || pip == null) return;
            UpdateTarget();
            bool wantMine = controlsEnabled && input != null && input.mine;
            if (Settings.Current.holdToMineToggle && controlsEnabled && input != null)
            {
                // accessibility: press once to start, again to stop
                if (input.mine && !_prevMineHeld) _toggleMining = !_toggleMining;
                wantMine = _toggleMining;
            }
            _prevMineHeld = input != null && input.mine;
            if (input != null && input.altFirePressed && session.CurrentTool.kind == "swarm") FocusMode = !FocusMode;

            Firing = wantMine && !pip.Bungeeing;
            pip.faceAim = Firing;
            session.UpdateGroove(Firing && HasTarget && !TargetTooHard, Time.deltaTime);
            _blockedMsgTimer -= Time.deltaTime;

            if (!Firing) { _cooldown = Mathf.Max(0, _cooldown - Time.deltaTime); return; }
            _cooldown -= Time.deltaTime;
            float interval = 1f / Mathf.Max(0.1f, session.ToolRateNow);   // a spinning saw speeds up as it winds
            int guard = 0;
            while (_cooldown <= 0 && guard++ < 8)
            {
                _cooldown += interval;
                if (HasTarget) DoHit(TargetPoint);
            }
        }
        bool _prevMineHeld;
        float _lastPop = -10f;
        public const float MoonmilkPopCooldown = 1.5f;
        public const float MoonmilkPopRadius = 2.4f;

        // ── "too hard" says what will break it (pass 104). Eval20 d1_s018: "Starjam: too hard!" on day 1, with nothing
        // to say what would cut it. The crosshair tag and the blocked-hit alert name the tool, and its price until
        // it's owned. ──
        static string[] _tagCache; static int _tagTier = -1, _tagOwned = -1;

        /// <summary>The crosshair's short tag on rock the tool in hand can't cut: "Starjam · needs the Twirly Drill ($800)".
        /// Cached per material and tool, so the HUD's per-frame read allocates nothing.</summary>
        public static string TooHardTag(GameSession s, byte mat)
        {
            int owned = s.S.toolsOwned.Count;
            if (_tagCache == null || _tagTier != s.ToolTier || _tagOwned != owned)
            {
                _tagCache = new string[VoxelMaterials.MaxMaterials]; _tagTier = s.ToolTier; _tagOwned = owned;
            }
            if (mat >= _tagCache.Length) return "too hard!";
            return _tagCache[mat] ??= Needs(s, mat, false);
        }

        /// <summary>The longer alert for a swing that bounced off: "Starjam is too hard for the Pebble Pick: the Twirly Drill ($800 at the Workbench) cuts it."</summary>
        public static string TooHardLine(GameSession s, byte mat) => Needs(s, mat, true);

        static string Needs(GameSession s, byte mat, bool line)
        {
            var info = VoxelMaterials.Get(mat);
            ToolDef need = null;
            foreach (var t in s.Data.tools) if (t.tier >= info.hardness) { need = t; break; }
            string name = info.displayName;
            if (need == null) return line ? $"{name} is too hard for any tool!" : $"{name} · too hard!";
            bool own = s.Owns(need.id);
            if (line)
                return own ? $"{name} is too hard for the {s.CurrentTool.name}: switch to the {need.name} at the Workbench."
                           : $"{name} is too hard for the {s.CurrentTool.name}: the {need.name} ({GameSession.PriceText(need.price)} at the Workbench) cuts it.";
            return own ? $"{name} · needs the {need.name}" : $"{name} · needs the {need.name} ({GameSession.PriceText(need.price)})";
        }

        /// <summary>True while the reticle rests on the landing pad (nothing to dig there).</summary>
        public bool OnPad { get; private set; }

        void UpdateTarget()
        {
            HasTarget = false; OnPad = false;
            TargetTooHard = false;
            if (cam == null) return;
            var ct = cam.transform;
            float reach = session.ToolReach + 0.8f;
            // start the ray level with Pip so terrain behind Pip never counts
            var pipPos = pip.transform.position + pip.Up * 0.8f;
            // the camera rig's aim ray: from the lens for level aims, from over Pip's shoulder when aiming down
            var ro = cam.AimOrigin;
            var rd = cam.AimDir;
            if (rd.sqrMagnitude < 0.5f) { ro = ct.position; rd = ct.forward; }
            float along = Vector3.Dot(pipPos - ro, rd);
            var start = ro + rd * Mathf.Max(0, along - 0.5f);
            float maxDist = reach + 1.0f;
            if (Physics.Raycast(start, rd, out var hit, maxDist, terrainMask, QueryTriggerInteraction.Ignore))
            {
                float fromPip = Vector3.Distance(hit.point, pipPos);
                if (fromPip <= reach)
                {
                    HasTarget = true;
                    TargetPoint = hit.point - hit.normal * 0.15f;
                    TargetNormal = hit.normal;
                }
            }
            if (!HasTarget && Settings.Current.aimAssist)
            {
                // aim assist: look slightly toward where the camera points and grab the nearest surface
                var dir = Vector3.Lerp(rd, -pip.Up, 0.25f).normalized;
                if (Physics.Raycast(pipPos, dir, out var hit2, reach, terrainMask, QueryTriggerInteraction.Ignore))
                {
                    HasTarget = true;
                    TargetPoint = hit2.point - hit2.normal * 0.15f;
                    TargetNormal = hit2.normal;
                }
            }
            if (HasTarget)
            {
                TargetMaterial = world.DominantMaterialNear(TargetPoint, 1.2f);
                // the landing pad isn't a target at all: no swing, no "it doesn't budge" scolding
                if (TargetMaterial == VoxelMaterials.Padstone) { HasTarget = false; OnPad = true; return; }
                TargetTooHard = VoxelMaterials.Get(TargetMaterial).hardness > session.ToolTier;
            }
        }

        /// <summary>
        /// One hit of a tool, carved in its own shape (pass 94: every tier changes how you dig, not just a number; eval19
        /// read the saw as "1.3× the drill for 4× the price"). The economy sim calls this too, so the balance numbers are
        /// the game's. DigMath.ShapeVolumePerHit is its closed form for the Workbench cards.
        ///  · bite   (Pebble Pick, lasers): one sphere.
        ///  · crater (Thumper Hammer): a big slow thump, six more round the middle on the rock face: a pit 4 m wide.
        ///  · bore   (Twirly Drill): three smaller ones along the aim: a round tunnel 2.5 m deep, the diving tool.
        ///  · slot   (Buzzy Saw): three across the aim, level with the ground: a cut 3 m wide (and it spins up).
        ///  · swarm  (Bumblebee Swarm): three rockets round the aim point, or a tight line in focus mode.
        /// </summary>
        public static void DigShape(VoxelWorld world, ToolDef tool, Vector3 point, Vector3 aim, Vector3 normal, Vector3 up,
                                    float radius, float dmg, int tier, DigResult result, bool focus)
        {
            switch (tool.shape)
            {
                case "crater":
                {
                    world.DigSphere(point, radius, dmg, tier, result, false);
                    var n = normal.sqrMagnitude > 0.01f ? normal.normalized : -aim;
                    var a = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    var b = Vector3.Cross(n, a);
                    for (int k = 0; k < 6; k++)
                    {
                        float t = k * Mathf.PI / 3f;
                        var at = point + (a * Mathf.Cos(t) + b * Mathf.Sin(t)) * (DigMath.CraterRing * radius) + n * 0.15f;
                        world.DigSphere(at, radius * DigMath.CraterRingR, dmg, tier, result, false);
                    }
                    break;
                }
                case "bore":
                    for (int k = 0; k < DigMath.BoreN; k++) world.DigSphere(point + aim * (k * DigMath.BoreStep), radius * DigMath.BoreR, dmg, tier, result, false);
                    break;
                case "slot":
                {
                    var side = Vector3.Cross(aim, up);
                    if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(aim, normal.sqrMagnitude > 0.01f ? normal : Vector3.up);
                    if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(aim, Vector3.right);
                    side.Normalize();
                    for (int k = -1; k <= 1; k++) world.DigSphere(point + side * (k * DigMath.SlotStep), radius * DigMath.SlotR, dmg, tier, result, false);
                    break;
                }
                case "swarm":
                    // several mini-rockets around the aim point (focus mode = tight line)
                    for (int b = 0; b < 3; b++)
                    {
                        var off = focus ? Vector3.zero : Random.insideUnitSphere * radius * 1.6f;
                        world.DigSphere(point + off, radius, dmg, tier, result, false);
                    }
                    break;
                default:
                    if (tool.kind == "swarm") goto case "swarm";
                    world.DigSphere(point, radius, dmg, tier, result, false);
                    break;
            }
        }

        void DoHit(Vector3 point)
        {
            _result.Clear();
            bool crit = Random.value < session.CritChance;
            float dmg = session.ToolDamage * DamageToDensity * (crit ? 3f : 1f);
            float radius = session.ToolRadius;
            var tool = session.CurrentTool;
            var aim = (point - MuzzlePosition).normalized;
            DigShape(world, tool, point, aim, HasTarget ? TargetNormal : -aim, pip.Up, radius, dmg, session.ToolTier, _result, FocusMode);

            LastHitTime = Time.time;
            if (_result.totalRemoved <= 0 && _result.blockedByHardness > 0)
            {
                // grazing the landing pad's edge isn't a mistake worth a red message: just nothing happens
                if (_result.hardestBlockedMaterial == VoxelMaterials.Padstone) return;
                if (_blockedMsgTimer <= 0)
                {
                    BlockedByHardness?.Invoke(_result.hardestBlockedMaterial);
                    _blockedMsgTimer = 2.5f;
                }
                return;
            }

            float yield = session.Shift.groove * session.DeepMul; // crits already dig 3x the rock; deep veins are richer
            if (crit) session.Shift.crits++;
            // From the Deep curios drop while mining their ore
            CurioDrops.Roll(session, _result);
            session.ApplyDig(_result, true, yield);
            Hit?.Invoke(point, _result, crit);

            if (_result.removedByMaterial[VoxelMaterials.Moonmilk] > 0.05f && Time.time - _lastPop > MoonmilkPopCooldown)
            {
                _lastPop = Time.time;
                // Moonmilk pops: bonus blast + a little shove
                var pop = new DigResult();
                world.DigSphere(point, MoonmilkPopRadius, 255f, Mathf.Max(3, session.ToolTier), pop, false);
                session.ApplyDig(pop, true, 1.5f);
                MoonmilkPopped?.Invoke(point);
                pip.AddImpulse((pip.transform.position - point).normalized * 3f + pip.Up * 2f);
                session.Unlock("moonmilk_pop");
            }
        }
    }
}
