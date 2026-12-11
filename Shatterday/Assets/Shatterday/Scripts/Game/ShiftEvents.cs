using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// The Grumble's mid-shift surprises (at most one per shift, from day 2; days 2-4 introduce one each and day 5
    /// always brings one, so every day of the first week has its own headline). GameSession.PlannedEvent settles the
    /// day's trouble in the morning, so Clover's requests can name it, and makes it likelier as Shatterday nears.
    ///  • Pebble Shower — a rain of glowing pebbles around Pip, each with a target ring. Get under an overhang or dig
    ///    in. Out in the open, one pebble in every few is aimed at Pip: its ring closes on Pip's feet, and a hit
    ///    (BONK) costs 4 s of air and spills ore from the pouch. The craters it leaves are seeded with Pebblite.
    ///  • Sun Sneeze — a 15 s warning, then a solar flare. Hide in shadow (behind a hill) or 4 m underground,
    ///    or your air drains four times as fast.
    ///  • Falling Satellite — Sprout-1 (later, more salvage) tumbles out of orbit and craters nearby. Its salvage
    ///    bounty cools from the crash on, and hot shrapnel rains round the crater for a few seconds: rush it and risk
    ///    a BONK, or wait and watch the bounty drop.
    /// </summary>
    public class ShiftEvents : MonoBehaviour
    {
        public enum Kind { None, PebbleShower, SunSneeze, Satellite }
        public enum Stage { Idle, Warning, Active, Done }

        public GameSession session;
        public VoxelWorld world;
        public ShiftController shift;
        public CurioField curios;

        // ── smoke-test / debug overrides ──
        public static Kind Force = Kind.None;
        public static float ForceStartAfter = -1f;
        public static float WarningScale = 1f;

        public Kind Current { get; private set; }
        /// <summary>Today's trouble (None on a quiet day), known from the start of the shift.</summary>
        public Kind Planned => _planned;
        public Stage Phase { get; private set; }
        public float StageLeft { get; private set; }
        /// <summary>Extra air drain (multiplier on top of 1×) to pass into TickAir.</summary>
        public float AirDrain { get; private set; }
        public bool ShowShelter => (Current == Kind.PebbleShower || Current == Kind.SunSneeze) && (Phase == Stage.Warning || Phase == Stage.Active);
        public bool Sheltered { get; private set; }
        /// <summary>0..1 white-hot screen flash while the sun sneezes on an exposed Pip.</summary>
        public float Flare { get; private set; }
        public string Title { get; private set; } = "";
        public string Sub { get; private set; } = "";
        public Vector3? Marker { get; private set; }

        Kind _planned;
        float _startAt, _pebbleTimer, _shelterTimer, _hitCooldown, _aimTimer, _shakeAt;
        int _hits;
        bool _exposedDuringActive;
        Light _sun; float _sunIntensity; Color _sunColor;
        static readonly CurioDef Sprout = Curios.Find("sprout_1");

        const float PebbleWarn = 6f, PebbleLength = 12f;
        /// <summary>Out in the open during a shower, a pebble this often comes down on Pip's own spot (dodge it).</summary>
        const float AimEvery = 2.8f;
        const float BonkAir = 4f, BonkOre = 3f, BonkReach = 2.4f;
        const float SneezeWarn = 15f, SneezeLength = 7f;
        const float SatWarn = 4f;

        public void Begin()
        {
            Current = Kind.None; Phase = Stage.Idle; AirDrain = 0f; Flare = 0f; Marker = null;
            _hits = 0; _exposedDuringActive = false; _aimTimer = 1.5f; _slant = Vector3.zero; _satPickup = null; _satDir = Vector3.zero; _shrapnelLeft = 0f;
            _planned = Plan();
            float air = session.Shift != null ? session.Shift.airMax : 60f;
            // the first week's events come early enough that a short shift still meets them: eval16's day-4 sneeze
            // was planned for 55 s and the shift ended at 42 s, so the week never showed it
            bool firstWeek = session.S.day <= 5 && session.S.ngPlus <= 0;
            _startAt = Force != Kind.None && ForceStartAfter >= 0f ? ForceStartAfter
                : firstWeek ? Mathf.Max(18f, Mathf.Min(40f, air * Random.Range(0.24f, 0.34f)))
                : Mathf.Max(18f, air * Random.Range(0.28f, 0.5f));
            if (_planned != Kind.None) Debug.Log($"[SHATTERDAY] events: {_planned} planned at {_startAt:0}s");
        }

        /// <summary>The morning's plan (GameSession.PlannedEvent: the first week's schedule, then odds that climb as
        /// the deadline nears), so a request that names today's trouble is never wrong about it.</summary>
        Kind Plan()
        {
            if (Force != Kind.None) return Force;
            switch (session.PlannedEvent())
            {
                case "PebbleShower": return Kind.PebbleShower;
                case "SunSneeze": return Kind.SunSneeze;
                case "Satellite": return Kind.Satellite;
            }
            return Kind.None;
        }

        Kind Mark(Kind k)
        {
            session.S.lastEvent = k.ToString();
            session.S.SetFlag(k == Kind.PebbleShower ? "evt_met_pebble" : k == Kind.Satellite ? "evt_met_satellite" : "evt_met_sneeze");
            if (session.Shift != null) session.Shift.eventName = k == Kind.PebbleShower ? "Pebble shower" : k == Kind.Satellite ? "Falling satellite" : "Sun sneeze";
            return k;
        }

        public void End()
        {
            RestoreSun();
            if (_beacon) Destroy(_beacon.gameObject);
            AirDrain = 0f; Flare = 0f;
            Phase = Stage.Idle; Current = Kind.None;
        }

        void OnDisable() => RestoreSun();

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("ShiftEvents.Update");
            if (shift == null || shift.State != ShiftController.Phase.Playing || !shift.Pip) return;
            float dt = Time.deltaTime;
            if (Phase == Stage.Idle)
            {
                if (_planned != Kind.None && shift.PhaseTime >= _startAt) { Mark(_planned); StartWarning(_planned); }
                return;
            }
            if (Phase == Stage.Done) return;

            StageLeft -= dt;
            var pip = shift.Pip;
            _shelterTimer -= dt;
            if (ShowShelter && _shelterTimer <= 0f) { _shelterTimer = 0.15f; Sheltered = ComputeSheltered(pip); }

            switch (Current)
            {
                case Kind.PebbleShower: TickPebbles(dt, pip); break;
                case Kind.SunSneeze: TickSneeze(dt, pip); break;
                case Kind.Satellite: TickSatellite(pip); break;
            }
        }

        // ─────────────────────────── shared ───────────────────────────
        void StartWarning(Kind k)
        {
            Current = k; Phase = Stage.Warning;
            switch (k)
            {
                case Kind.PebbleShower:
                    StageLeft = PebbleWarn * WarningScale;
                    Title = "PEBBLE SHOWER!"; Sub = "Get under an overhang — or dig in!";
                    Sfx.Play("pebble_shower_warning");
                    Sfx.Say("grumble.event.pebble_shower", true);
                    LookAtSky(2.4f);
                    for (int i = 0; i < 4; i++) DropPebble(shift.Pip, 22f, false, true);
                    break;
                case Kind.SunSneeze:
                    StageLeft = SneezeWarn * WarningScale;
                    Title = "SUN SNEEZE COMING"; Sub = "Hide in shadow or dig 4 m down!";
                    Sfx.Play("sun_sneeze_warning");
                    Sfx.Say("grumble.event.sun_sneeze", true);
                    LookAtSun(2.6f);
                    break;
                case Kind.Satellite:
                    StageLeft = SatWarn * WarningScale;
                    Title = "SOMETHING'S FALLING!"; Sub = "Keep your eyes on the sky…";
                    Sfx.Play("rocket_tunnel", 0.7f);
                    // pick the landing now, so the warning can point the view at the glint it will fall from
                    // (eval14 d3_s043: "keep your eyes on the sky" while the camera looked at the ground)
                    PlanSatellite(shift.Pip);
                    if (shift.CamRig) shift.CamRig.Beat(() => _satSky, Mathf.Max(2.4f, StageLeft + 0.4f), 44f);
                    break;
            }
            Debug.Log($"[SHATTERDAY] events: {k} warning");
        }

        // ── camera beats: a two-shot of Pip (lower third) and the trouble (up in the frame) ──
        // (ThirdPersonCamera.TwoShotTheta does the framing: each beat names what to show and how far up it may look)
        void LookAtSky(float seconds)
        {
            var cam = shift.CamRig; var pip = shift.Pip;
            if (!cam || !pip) return;
            var up = pip.Up;
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, up).normalized;
            // the patch of sky the spotter pebbles fall through, about 40° up ahead of the camera (at 53° the
            // two-shot had to choose between the sky and Pip)
            var at = pip.transform.position + up * 30f + fwd * 36f;
            cam.Beat(() => at, seconds, 40f);
        }

        void LookAtSun(float seconds)
        {
            var cam = shift.CamRig; var pip = shift.Pip;
            if (!cam || !pip) return;
            // only when the sun is actually up over Pip's horizon; on the night side the sneeze can't reach you anyway
            if (Vector3.Dot(-SceneDressing.SunDir, pip.Up) < 0.08f) return;
            // the sun itself is the threat: the two-shot puts it high in the frame, under the crack panel, with Pip
            // low and left (the old beat aimed past the sun and followed it all the way up, and Pip dropped out of
            // the bottom of the frame: eval16/17 13_sneeze_warning, 14_sneeze_active). A sun too high to share the
            // frame goes off the top and Pip stays; its glare still spills in.
            cam.Beat(() => pip ? pip.transform.position - SceneDressing.SunDir * 400f : Vector3.zero, seconds, 72f);
        }

        static void Heat(float w)
        {
            var v = SceneDressing.Heat;
            if (v) v.weight = Mathf.Clamp01(w);
        }

        void Finish(string title, string body, bool clean = false)
        {
            Phase = Stage.Done;
            if (clean && session.Shift != null) { session.Shift.eventClean = true; session.UpdateRequestProgress(); }
            AirDrain = 0f; Flare = 0f;
            RestoreSun();
            Title = ""; Sub = "";
            if (!string.IsNullOrEmpty(title)) session.Notify(title, body);
            if (session.S.flags.Contains("survived_pebble_shower") && session.S.flags.Contains("survived_sun_sneeze"))
                session.Unlock("survivor");
        }

        void Flag(string f) { if (!session.S.flags.Contains(f)) session.S.flags.Add(f); }

        bool ComputeSheltered(PipController pip)
        {
            var head = pip.transform.position + pip.Up * 1.0f;
            if (Current == Kind.SunSneeze)
            {
                if (shift.Depth >= 4f) return true;
                // in shadow: rock between Pip and the sun
                return world.RaycastVoxels(head, -SceneDressing.SunDir, 90f, out _, out _);
            }
            // pebbles fall "down" (toward the centre): rock overhead is a roof
            return world.RaycastVoxels(head, pip.Up, 40f, out _, out _);
        }

        // ─────────────────────────── pebble shower ───────────────────────────
        void TickPebbles(float dt, PipController pip)
        {
            if (Phase == Stage.Warning)
            {
                SetSub("Get under an overhang — or dig in!", Mathf.CeilToInt(StageLeft));
                // a few early "spotter" pebbles so the sky visibly fills up
                _pebbleTimer -= dt;
                // the spotters come down around Pip, not 30 m off: the rings on the ground say where the trouble is
                if (_pebbleTimer <= 0f) { _pebbleTimer = 0.4f; if (!DropPebbleInFrame(pip)) DropPebble(pip, 16f, false, true); }
                if (StageLeft <= 0f)
                {
                    Phase = Stage.Active; StageLeft = PebbleLength; Title = "PEBBLE SHOWER!"; Sfx.Play("grumble_rumble", 0.6f);
                    LookAtSky(1.8f);
                    for (int i = 0; i < 8; i++) DropPebble(pip, 18f, false, true);
                    shift.CamRig?.Shake(0.25f);
                    _aimTimer = 1.5f;
                }
                return;
            }
            SetSub(Sheltered ? "Safe under the rock" : _hits > 0 ? "BONK! Take cover!" : "Take cover!", Mathf.CeilToInt(StageLeft));
            _pebbleTimer -= dt;
            while (_pebbleTimer <= 0f)
            {
                _pebbleTimer += 1f / 7f;
                // the shower falls around Pip wherever Pip is: most land 2.5–10 m away in front of the camera, the
                // rest wider (eval18: Pip stood EXPOSED in the open "with almost no visible pebbles", d5_s071)
                // (and half of them on ground the camera actually sees: from the dig camera, looking down into a pit,
                // "2.5–10 m from Pip" was all outside the frame, and bot_r1's d2_s033 showed two streaks and no rings)
                float roll = Random.value;
                if (roll < 0.5f) { if (!DropPebbleInFrame(pip)) DropPebbleNear(pip, 2.5f, 10f); }
                else if (roll < 0.75f) DropPebbleNear(pip, 2.5f, 10f);
                else DropPebble(pip, 22f, false, roll < 0.9f);
            }
            // out in the open, a pebble comes down on Pip's own spot every few seconds: its ring closes on Pip's
            // feet for a second, so moving dodges it and standing still to dig gets a BONK
            if (!Sheltered)
            {
                _aimTimer -= dt;
                if (_aimTimer <= 0f) { _aimTimer = AimEvery; DropPebble(pip, 0f, true); }
            }
            else _aimTimer = Mathf.Max(_aimTimer, 1f);
            if (StageLeft <= 0f)
            {
                if (_hits == 0) Flag("survived_pebble_shower");
                var sh = session.Shift;
                Finish("SHOWER'S OVER", _hits == 0 ? "Not a scratch! The craters are full of Pebblite."
                    : sh != null ? $"{_hits} BONK{(_hits > 1 ? "S" : "")}: −{sh.bonkAir:0} s air, −{sh.bonkOre:0} ore. The craters are full of Pebblite."
                    : "Ouch. At least the craters are full of Pebblite.", _hits == 0);
                Debug.Log($"[SHATTERDAY] events: pebble shower over, hits {_hits}");
            }
        }

        Camera _cam;

        /// <summary>
        /// A pebble onto ground inside the camera's frame: a ray through a random point of the middle of the screen
        /// finds the ground it sees, and the pebble comes straight down onto it (into a pit, onto the slope ahead,
        /// wherever the lens looks). Not within 2.6 m of Pip (that's the aimed pebble's job) and not under rock.
        /// </summary>
        bool DropPebbleInFrame(PipController pip)
        {
            if (!_cam) _cam = shift.CamRig ? shift.CamRig.GetComponent<Camera>() : null;
            if (!_cam) return false;
            var pipPos = pip.transform.position;
            for (int tries = 0; tries < 3; tries++)
            {
                var ray = _cam.ViewportPointToRay(new Vector3(Random.Range(0.12f, 0.88f), Random.Range(0.2f, 0.78f), 0f));
                if (!world.RaycastVoxels(ray.origin, ray.direction, 70f, out var hit, out _)) continue;
                float d = Vector3.Distance(hit, pipPos);
                if (d < 2.6f || d > 32f) continue;
                var dir = (hit - world.Center).normalized;
                // open sky above it, or the pebble would land on the roof instead, out of sight
                if (world.RaycastVoxels(hit + dir * 0.8f, dir, 30f, out _, out _)) continue;
                Fall(pipPos, dir, Random.Range(0.9f, 1.3f), Random.Range(1.2f, 1.8f), 1.7f, false);
                return true;
            }
            return false;
        }

        /// <summary>A pebble 2.5–10 m from Pip, on ground the camera can see when there is any.</summary>
        void DropPebbleNear(PipController pip, float near, float far)
        {
            var pipPos = pip.transform.position;
            var up = (pipPos - world.Center).normalized;
            var t = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
            if (shift.CamRig) t = Vector3.ProjectOnPlane(t * 0.8f + shift.CamRig.transform.forward, up).normalized;
            float arc = Mathf.Lerp(near, far, Random.value);
            float rad = Mathf.Max(10f, (pipPos - world.Center).magnitude);
            var dir = Quaternion.AngleAxis(arc / rad * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up;
            Fall(pipPos, dir, Random.Range(0.9f, 1.3f), Random.Range(1.2f, 1.8f), 1.9f, false);
        }

        void DropPebble(PipController pip, float spread, bool aimAtPip, bool inView = false)
        {
            if (!pip) return;
            var pipPos = pip.transform.position;
            var up = (pipPos - world.Center).normalized;
            Vector3 dir;
            if (aimAtPip) dir = (pipPos + Vector3.ProjectOnPlane(Random.insideUnitSphere, up) * 0.6f - world.Center).normalized;
            else
            {
                var t = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
                // "in view": land in front of the camera so the shower is seen, not just heard
                if (inView && shift.CamRig)
                    t = Vector3.ProjectOnPlane(t * 0.6f + shift.CamRig.transform.forward * 1.4f, up).normalized;
                float arc = (inView ? Mathf.Lerp(0.3f, 1f, Random.value) : Mathf.Sqrt(Random.value)) * spread;
                dir = Quaternion.AngleAxis(arc / Mathf.Max(10f, (pipPos - world.Center).magnitude) * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up;
            }
            // the one meant for Pip is bigger, slower and its ring is wider and redder: readable, and dodgeable
            if (aimAtPip) Fall(pipPos, dir, 1.25f, 2f, 2.6f, true);
            else Fall(pipPos, dir, Random.Range(0.9f, 1.3f), Random.Range(1.2f, 1.8f), 1.6f, false);
        }

        Vector3 _slant;

        void Fall(Vector3 pipPos, Vector3 dir, float dur, float size, float ring, bool aimed)
        {
            var top = world.Center + dir * ((pipPos - world.Center).magnitude + 60f);
            if (!world.RaycastVoxels(top, -dir, 200f, out var hit, out _)) return;
            // the whole shower comes in at a slant, from across the camera's view: a pebble falling straight at a
            // lens that looks down foreshortens to a dot, and a slanted one crosses the frame as a streak
            if (_slant.sqrMagnitude < 0.5f)
            {
                var r = shift.CamRig ? shift.CamRig.transform.right : Vector3.right;
                _slant = Vector3.ProjectOnPlane(r, dir).normalized;
            }
            var sky = hit + dir * 52f + Vector3.ProjectOnPlane(_slant, dir).normalized * 24f + Random.insideUnitSphere * (aimed ? 1f : 4f);
            var col = new Color(1f, 0.78f, 0.45f, 1f);
            // pebbles big enough to see coming (under a metre they were thin lines in the sky)
            FX.Meteor(sky, hit, col, dur, size, () => PebbleImpact(hit));
            // a target ring on the ground that tightens onto where it will land: read the danger before it arrives
            FX.Marker(hit, (hit - world.Center).normalized, ring, aimed ? new Color(1f, 0.25f, 0.22f, 1f) : new Color(1f, 0.42f, 0.3f, 0.9f), dur);
        }

        void PebbleImpact(Vector3 at)
        {
            if (Phase != Stage.Active && Phase != Stage.Warning) return;
            var n = (at - world.Center).normalized;
            var r = new DigResult();
            world.DigSphere(at, 1.1f, 255f, 2, r, false);
            // every other crater keeps a little Pebblite (never on the pad's doorstep)
            if (Random.value < 0.5f && Vector3.Distance(at, shift.PadPos) > 7f)
                world.PaintSphere(at - n * 0.8f, 0.85f, VoxelMaterials.Pebblite, 0.4f);
            FX.Debris(at, n, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color, 6, 3.5f, 0.18f);
            FX.Flash(at, new Color(1f, 0.82f, 0.5f, 1f), 2.2f, 0.2f);
            FX.Ring(at, n, 1.6f, new Color(0.95f, 0.85f, 0.78f, 0.6f), 10);
            var pip = shift.Pip;
            if (!pip) return;
            var pc = pip.transform.position + pip.Up * 0.6f;
            float d = Vector3.Distance(pc, at);
            // each fresh crater smokes for a couple of seconds: the shower leaves marks you can still see in a still
            if (d < 16f) { FX.Smoke(at + n * 0.4f, n, new Color(0.86f, 0.78f, 0.74f, 0.55f), 1.3f, 2.2f, 1.6f); FX.Smoke(at + n * 0.2f, n, new Color(1f, 0.6f, 0.3f, 0.5f), 0.6f, 0.7f, 1.2f); }
            if (d < 12f) Sfx.Play("swarm_impact", Mathf.Lerp(0.7f, 0.15f, d / 12f), Random.Range(0.85f, 1.15f), 0.05f);
            // the ground shakes under the near ones (throttled: seven a second would be a constant wobble)
            if (d < 8f && Time.time > _shakeAt) { _shakeAt = Time.time + 0.3f; shift.CamRig?.Shake(Mathf.Lerp(0.28f, 0.08f, d / 8f)); }
            bool sheltered = ComputeSheltered(pip);
            // under the roof, the thumps shake dust out of the ceiling over Pip's head
            if (sheltered && d < 9f) FX.Debris(pc + pip.Up * 1.6f, -pip.Up, VoxelMaterials.Get(VoxelMaterials.Grumblestone).color, 4, 1.2f, 0.12f);
            if (Phase == Stage.Active && d < BonkReach && Time.time > _hitCooldown && !sheltered) Bonk(pip, at);
        }

        /// <summary>
        /// A rock lands on Pip out in the open: 4 s of air and a few of the pouch's best ore, and you see both go (the
        /// ore spills out of the pouch onto the ground). Eval18: "the telemetry records no cost from it". Never lethal
        /// on its own: the air floor is half a second, and the bungee home takes about one.
        /// </summary>
        void Bonk(PipController pip, Vector3 at)
        {
            var sh = session.Shift;
            if (sh == null) return;
            var pc = pip.transform.position + pip.Up * 0.6f;
            _hits++;
            _hitCooldown = Time.time + 2f;
            float before = sh.air;
            sh.air = Mathf.Max(0.5f, sh.air - BonkAir);
            sh.bonks++; sh.bonkAir += before - sh.air;
            pip.AddImpulse((pc - at).normalized * 4f + pip.Up * 3f);
            shift.CamRig?.Shake(0.55f);
            Sfx.Play("land_thud", 0.9f);
            FX.Flash(pc + pip.Up * 0.6f, new Color(1f, 0.4f, 0.35f, 1f), 2.6f, 0.25f);
            int best = -1; float bv = 0f;
            for (int i = 0; i < session.OreCount; i++)
                if (sh.cargo[i] >= 1f) { float v = sh.cargo[i] * session.Price(i); if (v > bv) { bv = v; best = i; } }
            string spill = "";
            if (best >= 0)
            {
                float knocked = Mathf.Min(BonkOre, Mathf.Floor(sh.cargo[best]));
                sh.cargo[best] -= knocked;
                sh.bonkOre += knocked;
                Color32 oc = VoxelMaterials.DisplayColor(session.MaterialOfOre(best));
                // the gems tumble out of the pouch and land round Pip's feet, where they're lost in the dust
                var side = Vector3.ProjectOnPlane(pc - at, pip.Up);
                side = side.sqrMagnitude > 0.01f ? side.normalized : Vector3.ProjectOnPlane(pip.transform.forward, pip.Up).normalized;
                for (int g = 0; g < 3; g++)
                {
                    var land = pip.transform.position + (Quaternion.AngleAxis(-50f + 50f * g, pip.Up) * side) * Random.Range(1.6f, 2.8f);
                    FX.Gems(pc + pip.Up * 0.3f, land, pip.Up, oc, 4);
                }
                FX.Debris(pc + pip.Up * 0.4f, pip.Up, oc, 12, 4.5f, 0.2f);
                spill = $" · −{knocked:0} {session.Data.ores[best].name}";
            }
            shift.RaisePopup(pc + pip.Up * 1.2f, $"BONK! −{BonkAir:0} s air{spill}", new Color(1f, 0.42f, 0.48f));
            Debug.Log($"[SHATTERDAY] events: bonk {_hits} ({Current}), air {sh.air:0}{spill}");
        }

        // ─────────────────────────── sun sneeze ───────────────────────────
        void TickSneeze(float dt, PipController pip)
        {
            if (Phase == Stage.Warning)
            {
                Title = "SUN SNEEZE COMING";
                SetSub("Hide in shadow or dig 4 m down!", Mathf.CeilToInt(StageLeft));
                // the sun "inhales": it dims a touch and flickers as the sneeze builds
                float inhale = Mathf.Clamp01(1f - StageLeft / (SneezeWarn * WarningScale));
                SunPulse(Mathf.Lerp(0.85f, 0.7f, inhale) + Mathf.Sin(Time.time * 9f) * 0.05f, 0f);
                if (SunBillboard.Instance) { SunBillboard.Instance.Inhale = inhale; SunBillboard.Instance.Burst = 0f; }
                Heat(inhale * inhale * 0.22f);
                if (StageLeft <= 0f)
                {
                    Phase = Stage.Active; StageLeft = SneezeLength;
                    Title = "AAA-CHOO!";
                    Sfx.Play("grumble_rumble", 0.4f, 1.3f);
                    shift.CamRig?.Shake(0.4f);
                    LookAtSun(1.8f);
                    // the sneeze is a thing in the world, not just a tint: a front of heat rolls over the asteroid
                    // from the side facing the sun, and you see it sweep across the ground toward you
                    var sunSide = (-SceneDressing.SunDir).normalized;
                    float rad = (pip.transform.position - world.Center).magnitude;
                    FX.Wave(world.SurfacePoint(sunSide), sunSide, rad * Mathf.PI, new Color(1f, 0.52f, 0.2f, 0.85f), 2.8f, 5f);
                    FX.Wave(world.SurfacePoint(sunSide), sunSide, rad * Mathf.PI, new Color(1f, 0.85f, 0.5f, 0.5f), 3.6f, 2.5f);
                }
                return;
            }
            float k = 1f - StageLeft / SneezeLength;
            float burst = Mathf.Clamp01(k * 6f) * Mathf.Clamp01((1f - k) * 3f);
            SunPulse(1f + burst * 0.1f, burst);   // hot and orange, but you can still see where you're going
            if (SunBillboard.Instance) { SunBillboard.Instance.Inhale = 0f; SunBillboard.Instance.Burst = Mathf.Max(burst, 0.35f); }
            AirDrain = Sheltered ? 0f : 3f;
            if (session.Shift != null) session.Shift.sunAir += AirDrain * Time.deltaTime;
            Heat(Mathf.Max(burst, 0.3f) * (Sheltered ? 0.5f : 1f));
            if (!Sheltered) _exposedDuringActive = true;
            Flare = Sheltered ? burst * 0.03f : burst * 0.1f;
            SetSub(Sheltered ? "Safe in the shade" : "You're in the sun! Air draining fast!", Mathf.CeilToInt(StageLeft));
            if (StageLeft <= 0f)
            {
                if (!_exposedDuringActive) Flag("survived_sun_sneeze");
                Finish("BLESS YOU, SUN", _exposedDuringActive ? $"That stung: −{(session.Shift != null ? session.Shift.sunAir : 0f):0} s of air in the sun. Shade next time!" : "Not a single freckle. Nicely hidden!", !_exposedDuringActive);
                Debug.Log($"[SHATTERDAY] events: sun sneeze over, exposed {_exposedDuringActive}");
            }
        }

        void SunPulse(float mul, float heat)
        {
            if (_sun == null)
            {
                _sun = RenderSettings.sun;
                if (_sun == null) return;
                _sunIntensity = _sun.intensity; _sunColor = _sun.color;
            }
            _sun.intensity = _sunIntensity * mul;
            _sun.color = Color.Lerp(_sunColor, new Color(1f, 0.66f, 0.4f), heat * 0.5f);
        }

        void RestoreSun()
        {
            Heat(0f);
            if (_sun == null) return;
            _sun.intensity = _sunIntensity; _sun.color = _sunColor;
            _sun = null;
            if (SunBillboard.Instance) { SunBillboard.Instance.Inhale = 0f; SunBillboard.Instance.Burst = 0f; }
        }

        // countdown subtitles change once a second: only build the string when the text actually changes
        string _subPrefix; int _subN = int.MinValue;
        const string SatPrefix = "Sprout-1 landed ", SalvagePrefix = "Salvage landed ";
        void SetSub(string prefix, int n)
        {
            if (ReferenceEquals(prefix, _subPrefix) && n == _subN) return;
            _subPrefix = prefix; _subN = n;
            Sub = prefix + "  ·  " + n + " s";
        }

        // ─────────────────────────── falling satellite ───────────────────────────
        CurioField.Pickup _satPickup;
        Beacon _beacon;
        Vector3 _satTarget, _satSky;
        float _satLaunch = -99f, _satSmokeAt, _satLanded, _shrapnelLeft, _shrapnelAt, _shrapnelAimAt;
        long _satBase;
        bool _satSalvage;
        int _subCash = -1;
        /// <summary>Later satellites, once Sprout-1 is home: scrap with a bounty, not a cabinet curio.</summary>
        static readonly CurioDef Salvage = new CurioDef { id = "satellite_salvage", name = "Satellite Salvage", cash = 0, source = "event", flavor = "", hint = "" };
        const float SalvageCools = 30f, ShrapnelSeconds = 5f;

        /// <summary>The salvage bounty right now: full at the crash, cooling to a third by 30 s.</summary>
        long SalvageNow()
        {
            float k = Mathf.Clamp01((Time.time - _satLanded) / SalvageCools);
            return (long)(Mathf.Round(_satBase * Mathf.Lerp(1f, 0.35f, k) / 5f) * 5f);
        }

        Vector3 _satDir, _satT;
        float _satGlint;

        /// <summary>Where Sprout-1 will come down: 12-18 m off, out in front of the camera so the fall is seen, on
        /// ground the camera can see, and the point in the sky it falls from (low enough to frame under the HUD's
        /// top panel).</summary>
        void PlanSatellite(PipController pip)
        {
            if (!pip) return;
            var pipPos = pip.transform.position;
            var up = (pipPos - world.Center).normalized;
            float rad = Mathf.Max(10f, (pipPos - world.Center).magnitude);
            var t0 = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
            if (shift.CamRig) t0 = Vector3.ProjectOnPlane(t0 * 0.35f + shift.CamRig.transform.forward * 1.3f, up).normalized;
            float arc0 = Random.Range(12f, 18f);
            // a 56 m rock curves away fast: 25 m off, the crater sat under Pip's horizon behind the ridges and the
            // landing beat framed Pip and a hill with the crash only a label (eval15/16/17 16_satellite_landed). Try
            // bearings out from the camera's, all the way round (the beat turns the camera to the glint anyway), then
            // nearer, and take the first whose crater the raised beat lens can see, well clear of the Teacup's pad.
            Vector3 t = t0, dir = up;
            for (int i = 0; i < 26; i++)
            {
                int j = i % 13;
                float yaw = j == 0 ? 0f : ((j + 1) / 2) * 27f * (j % 2 == 1 ? 1f : -1f);
                var ti = Quaternion.AngleAxis(yaw, up) * t0;
                float arc = i < 13 ? arc0 : arc0 * 0.72f;
                var di = Quaternion.AngleAxis(arc / rad * Mathf.Rad2Deg, Vector3.Cross(up, ti)) * up;
                if (i == 0) { t = ti; dir = di; }
                var c = world.SurfacePoint(di);
                if ((c - shift.PadPos).magnitude < 10f) continue;
                var eye = pipPos + up * 2.8f - ti * 4.1f;    // about where the beat's raised lens will be
                var see = c + di * 0.8f - eye;
                float sl = see.magnitude;
                if (sl < 1f || world.RaycastVoxels(eye, see / sl, sl - 0.5f, out _, out _)) continue;
                t = ti; dir = di;
                break;
            }
            _satDir = dir;
            _satT = t;
            _satTarget = world.SurfacePoint(_satDir);
            // the glint hangs about 50° up over Pip's own horizon (measured from the landing spot, the curve of a
            // 56 m rock tipped it down behind the ridges: eval15 tour, no glint in sight)
            _satSky = pipPos + up * 42f + t * 50f;
            _satGlint = 0f;
        }

        void TickSatellite(PipController pip)
        {
            if (Phase == Stage.Warning)
            {
                // a glint high up where it will come from: something to look at while the countdown runs
                _satGlint -= Time.deltaTime;
                if (_satGlint <= 0f)
                {
                    _satGlint = 0.22f;
                    float pulse = 0.6f + 0.4f * Mathf.Sin(Time.time * 11f);
                    FX.Flash(_satSky, new Color(1f, 0.82f, 0.5f, 1f), 6f + 4f * pulse, 0.3f);
                    FX.Flash(_satSky, new Color(1f, 0.95f, 0.85f, 1f), 2.2f, 0.3f);    // a hard white core: a star, not a smudge
                }
                if (StageLeft > 0f) return;
                Phase = Stage.Active;
                var up = (pip.transform.position - world.Center).normalized;
                if (_satDir == Vector3.zero) PlanSatellite(pip);
                var dir = _satDir;
                _satTarget = world.SurfacePoint(dir);     // (the ground may have moved since the warning)
                var sky = _satSky;
                Title = "INCOMING!"; Sub = "Look up!";
                // a burning lump with a short fiery tail you can follow down (a bare streak read as a laser)
                FX.Meteor(sky, _satTarget, new Color(1f, 0.55f, 0.2f, 1f), 2.2f, 2.4f, SatelliteImpact);
                _satSky = sky; _satLaunch = Time.time;
                var cam = shift.CamRig;
                // (held three seconds past the impact: the beat used to let go 1.4 s after it, and the landing
                // frame showed Pip at the pad with only a label for the crash, eval15 16_satellite_landed)
                // (down to the smoke over the crater, not its floor: the floor sinks behind the near rim, and aimed at
                // it the two-shot looked down at a hillside)
                var smokeAt = _satTarget + (_satTarget - world.Center).normalized * 5f;
                if (cam) cam.Beat(() => Vector3.Lerp(_satSky, smokeAt, Mathf.Clamp01((Time.time - _satLaunch) / 2.2f)), 5.2f, 55f);
                FX.Flash(_satTarget + up * 0.3f, new Color(1f, 0.4f, 0.2f, 0.6f), 5f, 2.2f);
                Sfx.Play("cannon_rocket_salvo", 0.6f, 0.7f);
                return;
            }
            // smoke trail behind the falling satellite
            float fk = (Time.time - _satLaunch) / 2.2f;
            if (_satPickup == null && fk < 1f && Random.value < 0.7f)
                FX.Puff(Vector3.Lerp(_satSky, _satTarget, Mathf.Max(0f, fk - 0.05f)), new Color(0.55f, 0.5f, 0.55f, 0.7f), 1, 0.4f, 0.4f, 1.4f, 1.6f);
            if (_satPickup != null)
            {
                bool gone = _satPickup.t == null;
                if (gone)
                {
                    Marker = null;
                    if (_beacon) Destroy(_beacon.gameObject);
                    Finish("", "");
                    return;
                }
                Marker = _satPickup.t.position;
                TickShrapnel(pip);
                // the wreck smokes until it's picked up: a dark column you can spot from across the rock
                if (Time.time >= _satSmokeAt)
                {
                    _satSmokeAt = Time.time + 0.12f;
                    var sn = (_satPickup.t.position - world.Center).normalized;
                    FX.Smoke(_satPickup.t.position + sn * 0.8f, sn, new Color(0.78f, 0.72f, 0.76f, 0.55f), 2.4f, 4.2f, 4.2f);   // light: dark smoke vanished against space
                    if (Random.value < 0.25f) FX.Smoke(_satPickup.t.position + sn * 0.5f, sn, new Color(1f, 0.55f, 0.25f, 0.55f), 0.7f, 0.6f, 1.6f);
                }
                float d = Vector3.Distance(pip.transform.position, _satPickup.t.position);
                int dm = Mathf.RoundToInt(d);
                int cash = (int)SalvageNow();
                // the bounty on the card cools as you watch: a race, not an errand (eval18: "raise the satellite's payout
                // so racing to it feels like a choice with risk")
                var pre = _satSalvage ? SalvagePrefix : SatPrefix;
                if (dm != _subN || cash != _subCash || !ReferenceEquals(_subPrefix, pre))
                {
                    _subPrefix = pre; _subN = dm; _subCash = cash;
                    Sub = Time.time - _satLanded < ShrapnelSeconds
                        ? pre + dm + " m away · $" + cash + " hot salvage · shrapnel!"
                        : pre + dm + " m away · $" + cash + " and cooling";
                }
            }
        }

        /// <summary>
        /// For a few seconds after the crash, burning bits rain round the crater: rush in for the full bounty and
        /// risk a BONK, or hang back while it cools.
        /// </summary>
        void TickShrapnel(PipController pip)
        {
            if (_shrapnelLeft <= 0f || _satPickup == null || !_satPickup.t) return;
            _shrapnelLeft -= Time.deltaTime;
            var c = _satPickup.t.position;
            var up = (c - world.Center).normalized;
            float rad = Mathf.Max(10f, (c - world.Center).magnitude);
            if (Time.time >= _shrapnelAt)
            {
                _shrapnelAt = Time.time + 0.28f;
                var t = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
                var dir = Quaternion.AngleAxis(Random.Range(1.5f, 7f) / rad * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up;
                Shrapnel(c, dir, false);
            }
            // a hot bit comes down on Pip whenever Pip is in the danger zone
            var pp = pip.transform.position;
            if (Time.time >= _shrapnelAimAt && Vector3.Distance(pp, c) < 8f && !ComputeSheltered(pip))
            {
                _shrapnelAimAt = Time.time + 1.4f;
                Shrapnel(c, (pp + Vector3.ProjectOnPlane(Random.insideUnitSphere, up) * 0.5f - world.Center).normalized, true);
            }
        }

        void Shrapnel(Vector3 crater, Vector3 dir, bool aimed)
        {
            var from = world.Center + dir * ((crater - world.Center).magnitude + 14f) + Random.insideUnitSphere * 2f;
            if (!world.RaycastVoxels(from, (world.Center - from).normalized, 60f, out var hit, out _)) return;
            float dur = aimed ? 0.9f : Random.Range(0.45f, 0.7f);
            FX.Meteor(from, hit, new Color(1f, 0.5f, 0.2f, 1f), dur, aimed ? 0.9f : 0.6f, () => ShrapnelImpact(hit));
            FX.Marker(hit, (hit - world.Center).normalized, aimed ? 2.2f : 1.1f, new Color(1f, 0.3f, 0.2f, 1f), dur);
        }

        void ShrapnelImpact(Vector3 at)
        {
            var n = (at - world.Center).normalized;
            FX.Flash(at, new Color(1f, 0.6f, 0.3f, 1f), 1.6f, 0.2f);
            FX.HotStreaks(at + n * 0.2f, n, 6, 6f, 0.08f);
            FX.Smoke(at + n * 0.3f, n, new Color(0.8f, 0.72f, 0.7f, 0.5f), 0.9f, 1.6f, 1.4f);
            var pip = shift.Pip;
            if (!pip || Phase == Stage.Done) return;
            var pc = pip.transform.position + pip.Up * 0.6f;
            if (Vector3.Distance(pc, at) < BonkReach && Time.time > _hitCooldown && !ComputeSheltered(pip)) Bonk(pip, at);
        }

        /// <summary>The wreck is grabbed: the hot-salvage bounty pays on the spot (and Clover's race counts if it's quick).</summary>
        void OnSalvageGrab(CurioField.Pickup p)
        {
            var sh = session.Shift;
            if (sh == null) return;
            float secs = Time.time - _satLanded;
            long cash = SalvageNow();
            session.Earn(cash);
            sh.salvage += cash;
            if (secs <= GameSession.SatRaceSeconds) sh.satRaced = true;
            session.UpdateRequestProgress();
            session.Notify(secs <= 8f ? "HOT SALVAGE!" : "SALVAGE!", $"+${cash:N0} · grabbed {secs:0} s after the crash");
            if (_satSalvage && p.t && shift.Pip) shift.RaisePopup(p.t.position + p.up * 1.2f, $"SALVAGE!  +${cash:N0}", new Color(1f, 0.85f, 0.4f));
            Debug.Log($"[SHATTERDAY] events: satellite grabbed after {secs:0.0}s for ${cash}");
        }

        void SatelliteImpact()
        {
            var n = (_satTarget - world.Center).normalized;
            var r = new DigResult();
            // a crash, not a pop: a crater you can stand in, a fireball, a ring of dust and molten shards
            world.DigSphere(_satTarget, 3.6f, 255f * 2f, 3, r, false);
            FX.Blast(_satTarget, n, 5f, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            FX.Ring(_satTarget, n, 7f, new Color(1f, 0.8f, 0.6f, 0.7f), 28);
            FX.Ring(_satTarget + n * 0.2f, n, 11f, new Color(1f, 0.6f, 0.35f, 0.55f), 36);
            FX.Flash(_satTarget + n * 1.2f, new Color(1f, 0.62f, 0.3f, 1f), 16f, 0.45f);
            FX.HotStreaks(_satTarget + n * 0.4f, n, 30, 16f, 0.16f);
            FX.Puff(_satTarget + n * 0.8f, new Color(0.95f, 0.86f, 0.8f, 0.8f), 12, 2.5f, 4.5f, 2.2f, 2.2f);
            Sfx.Play("popper_blast", 0.9f, 0.8f);
            if (shift.Pip && Vector3.Distance(shift.Pip.transform.position, _satTarget) < 40f) shift.CamRig?.Shake(0.45f);
            var rest = world.SurfacePoint(n) + n * 0.6f;
            // a crashed satellite is a big thing: 2.6 m, half sunk in its crater, smoking (see TickSatellite). The
            // first is Sprout-1 for the Curio Cabinet; once it's home, later ones are salvage (same wreck) for cash
            _satSalvage = Sprout == null || session.S.finds.Contains(Sprout.id);
            if (curios) _satPickup = _satSalvage
                ? curios.Drop(Salvage, rest, n, 2.6f, CurioField.ModelName("sprout_1"), OnSalvageGrab)
                : curios.Drop(Sprout, rest, n, 2.6f, null, OnSalvageGrab);
            if (_satPickup != null) _beacon = Beacon.Make(rest - n * 0.3f, n, new Color(1f, 0.72f, 0.35f), 50f);
            // a bounty worth a detour: about a third of a good day's takings at the crash, cooling from there
            _satBase = (long)Mathf.Max(150f, Mathf.Round(session.RecentDailyIncome() * 0.35f / 10f) * 10f);
            _satLanded = Time.time;
            _shrapnelLeft = ShrapnelSeconds; _shrapnelAt = 0f; _shrapnelAimAt = Time.time + 0.8f;
            _subCash = -1;
            Title = _satSalvage ? "SALVAGE HAS LANDED" : "SPROUT-1 HAS LANDED";
            if (_satPickup == null) Finish("", "");
            Debug.Log($"[SHATTERDAY] events: satellite landed at {rest}");
        }
    }
}
