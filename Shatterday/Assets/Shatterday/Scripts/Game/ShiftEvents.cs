using Shatterday.Audio;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// The Grumble's mid-shift surprises (at most one per shift, from day 3):
    ///  • Pebble Shower — a rain of glowing pebbles. Get under an overhang or dig in; a direct hit costs air
    ///    and knocks Pip about. The craters it leaves are seeded with Pebblite.
    ///  • Sun Sneeze — a 15 s warning, then a solar flare. Hide in shadow (behind a hill) or 4 m underground,
    ///    or your air drains four times as fast.
    ///  • Falling Satellite — Sprout-1 tumbles out of orbit and craters nearby. Go grab it!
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
        float _startAt, _pebbleTimer, _shelterTimer, _hitCooldown;
        int _hits;
        bool _exposedDuringActive;
        Light _sun; float _sunIntensity; Color _sunColor;
        static readonly CurioDef Sprout = Curios.Find("sprout_1");

        const float PebbleWarn = 6f, PebbleLength = 12f;
        const float SneezeWarn = 15f, SneezeLength = 7f;
        const float SatWarn = 4f;

        public void Begin()
        {
            Current = Kind.None; Phase = Stage.Idle; AirDrain = 0f; Flare = 0f; Marker = null;
            _hits = 0; _exposedDuringActive = false;
            _planned = Plan();
            float air = session.Shift != null ? session.Shift.airMax : 60f;
            _startAt = Force != Kind.None && ForceStartAfter >= 0f ? ForceStartAfter : Mathf.Max(18f, air * Random.Range(0.28f, 0.5f));
            if (_planned != Kind.None) Debug.Log($"[SHATTERDAY] events: {_planned} planned at {_startAt:0}s");
        }

        Kind Plan()
        {
            if (Force != Kind.None) return Force;
            int day = session.S.day;
            float chance = session.S.ngPlus <= 0 ? 0.5f : session.S.ngPlus == 1 ? 0.7f : 0.85f;   // NG+: a grumpier Grumble
            if (day < 3 || Random.value > chance) return Kind.None;
            bool satOk = day >= 4 && Sprout != null && !session.S.finds.Contains(Sprout.id);
            float roll = Random.value;
            if (satOk && roll < 0.22f) return Kind.Satellite;
            if (day >= 5 && roll < 0.6f) return Kind.SunSneeze;
            return Kind.PebbleShower;
        }

        public void End()
        {
            RestoreSun();
            AirDrain = 0f; Flare = 0f;
            Phase = Stage.Idle; Current = Kind.None;
        }

        void OnDisable() => RestoreSun();

        void Update()
        {
            if (shift == null || shift.State != ShiftController.Phase.Playing || !shift.Pip) return;
            float dt = Time.deltaTime;
            if (Phase == Stage.Idle)
            {
                if (_planned != Kind.None && shift.PhaseTime >= _startAt) StartWarning(_planned);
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
                    break;
                case Kind.SunSneeze:
                    StageLeft = SneezeWarn * WarningScale;
                    Title = "SUN SNEEZE COMING"; Sub = "Hide in shadow or dig 4 m down!";
                    Sfx.Play("sun_sneeze_warning");
                    Sfx.Say("grumble.event.sun_sneeze", true);
                    break;
                case Kind.Satellite:
                    StageLeft = SatWarn * WarningScale;
                    Title = "SOMETHING'S FALLING!"; Sub = "Keep your eyes on the sky…";
                    Sfx.Play("rocket_tunnel", 0.7f);
                    break;
            }
            Debug.Log($"[SHATTERDAY] events: {k} warning");
        }

        void Finish(string title, string body)
        {
            Phase = Stage.Done;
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
                Sub = $"Get under an overhang — or dig in!  {Mathf.CeilToInt(StageLeft)}";
                // a few early "spotter" pebbles so the sky visibly fills up
                _pebbleTimer -= dt;
                if (_pebbleTimer <= 0f) { _pebbleTimer = 0.9f; DropPebble(pip, 30f, false); }
                if (StageLeft <= 0f) { Phase = Stage.Active; StageLeft = PebbleLength; Title = "PEBBLE SHOWER!"; Sfx.Play("grumble_rumble", 0.6f); }
                return;
            }
            Sub = Sheltered ? $"Safe under the rock — {Mathf.CeilToInt(StageLeft)}" : $"Take cover!  {Mathf.CeilToInt(StageLeft)}";
            _pebbleTimer -= dt;
            while (_pebbleTimer <= 0f)
            {
                _pebbleTimer += 1f / 7f;
                DropPebble(pip, 24f, Random.value < 0.1f);
            }
            if (StageLeft <= 0f)
            {
                if (_hits == 0) Flag("survived_pebble_shower");
                Finish("SHOWER'S OVER", _hits == 0 ? "Not a scratch! The craters are full of Pebblite." : "Ouch. At least the craters are full of Pebblite.");
                Debug.Log($"[SHATTERDAY] events: pebble shower over, hits {_hits}");
            }
        }

        void DropPebble(PipController pip, float spread, bool aimAtPip)
        {
            var pipPos = pip.transform.position;
            var up = (pipPos - world.Center).normalized;
            Vector3 dir;
            if (aimAtPip) dir = (pipPos + Random.insideUnitSphere * 2.5f - world.Center).normalized;
            else
            {
                var t = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
                float arc = Mathf.Sqrt(Random.value) * spread;
                dir = Quaternion.AngleAxis(arc / Mathf.Max(10f, (pipPos - world.Center).magnitude) * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up;
            }
            var sky = world.Center + dir * ((pipPos - world.Center).magnitude + 60f) + Random.insideUnitSphere * 4f;
            if (!world.RaycastVoxels(sky, (world.Center - sky).normalized, 200f, out var hit, out _)) return;
            float dur = Random.Range(0.9f, 1.3f);
            var col = new Color(1f, 0.78f, 0.45f, 1f);
            FX.Shot(sky, hit, col, dur, 0.3f, () => PebbleImpact(hit));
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
            FX.Debris(at, n, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color, 5, 3.5f, 0.16f);
            FX.Flash(at, new Color(1f, 0.82f, 0.5f, 1f), 1.6f, 0.18f);
            var pip = shift.Pip;
            if (!pip) return;
            var pc = pip.transform.position + pip.Up * 0.6f;
            float d = Vector3.Distance(pc, at);
            if (d < 12f) Sfx.Play("swarm_impact", Mathf.Lerp(0.7f, 0.15f, d / 12f), Random.Range(0.85f, 1.15f), 0.05f);
            if (Phase == Stage.Active && d < 2.4f && Time.time > _hitCooldown && !ComputeSheltered(pip))
            {
                _hits++;
                _hitCooldown = Time.time + 2f;
                session.Shift.air = Mathf.Max(0.5f, session.Shift.air - 3f);
                pip.AddImpulse((pc - at).normalized * 4f + pip.Up * 3f);
                shift.CamRig?.Shake(0.5f);
                Sfx.Play("land_thud", 0.9f);
                shift.RaisePopup(pc + pip.Up * 1.2f, "BONK! −3 s air", new Color(1f, 0.42f, 0.48f));
            }
        }

        // ─────────────────────────── sun sneeze ───────────────────────────
        void TickSneeze(float dt, PipController pip)
        {
            if (Phase == Stage.Warning)
            {
                Title = "SUN SNEEZE COMING";
                Sub = $"Hide in shadow or dig 4 m down!  {Mathf.CeilToInt(StageLeft)}";
                // the sun "inhales": it dims a touch and flickers as the sneeze builds
                SunPulse(Mathf.Lerp(0.85f, 0.7f, 1f - StageLeft / (SneezeWarn * WarningScale)) + Mathf.Sin(Time.time * 9f) * 0.05f);
                if (StageLeft <= 0f)
                {
                    Phase = Stage.Active; StageLeft = SneezeLength;
                    Title = "AAA-CHOO!";
                    Sfx.Play("grumble_rumble", 0.4f, 1.3f);
                    shift.CamRig?.Shake(0.4f);
                }
                return;
            }
            float k = 1f - StageLeft / SneezeLength;
            float burst = Mathf.Clamp01(k * 6f) * Mathf.Clamp01((1f - k) * 3f);
            SunPulse(1f + burst * 0.4f);   // bright and hot, but you can still see where you're going
            AirDrain = Sheltered ? 0f : 3f;
            if (!Sheltered) _exposedDuringActive = true;
            Flare = Sheltered ? burst * 0.05f : burst * 0.17f;
            Sub = Sheltered ? $"Safe in the shade — {Mathf.CeilToInt(StageLeft)}" : $"You're in the sun! Air draining fast!  {Mathf.CeilToInt(StageLeft)}";
            if (StageLeft <= 0f)
            {
                if (!_exposedDuringActive) Flag("survived_sun_sneeze");
                Finish("BLESS YOU, SUN", _exposedDuringActive ? "That stung. Shade next time!" : "Not a single freckle. Nicely hidden!");
                Debug.Log($"[SHATTERDAY] events: sun sneeze over, exposed {_exposedDuringActive}");
            }
        }

        void SunPulse(float mul)
        {
            if (_sun == null)
            {
                _sun = RenderSettings.sun;
                if (_sun == null) return;
                _sunIntensity = _sun.intensity; _sunColor = _sun.color;
            }
            _sun.intensity = _sunIntensity * mul;
            _sun.color = Color.Lerp(_sunColor, new Color(1f, 0.98f, 0.92f), Mathf.Clamp01(mul - 1f));
        }

        void RestoreSun()
        {
            if (_sun == null) return;
            _sun.intensity = _sunIntensity; _sun.color = _sunColor;
            _sun = null;
        }

        // ─────────────────────────── falling satellite ───────────────────────────
        CurioField.Pickup _satPickup;
        Vector3 _satTarget;

        void TickSatellite(PipController pip)
        {
            if (Phase == Stage.Warning)
            {
                if (StageLeft > 0f) return;
                Phase = Stage.Active;
                var pipPos = pip.transform.position;
                var up = (pipPos - world.Center).normalized;
                var t = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
                float arc = Random.Range(18f, 32f);
                var dir = Quaternion.AngleAxis(arc / Mathf.Max(10f, (pipPos - world.Center).magnitude) * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up;
                _satTarget = world.SurfacePoint(dir);
                var sky = _satTarget + dir * 90f + t * 40f;
                Title = "INCOMING!"; Sub = "Look up!";
                FX.Shot(sky, _satTarget, new Color(1f, 0.55f, 0.2f, 1f), 2.2f, 1.6f, SatelliteImpact);
                Sfx.Play("cannon_rocket_salvo", 0.6f, 0.7f);
                return;
            }
            if (_satPickup != null)
            {
                bool gone = _satPickup.t == null;
                if (gone)
                {
                    Marker = null;
                    Finish("", "");
                    return;
                }
                Marker = _satPickup.t.position;
                float d = Vector3.Distance(pip.transform.position, _satPickup.t.position);
                Sub = $"Sprout-1 landed {d:0} m away — go grab it!";
            }
        }

        void SatelliteImpact()
        {
            var n = (_satTarget - world.Center).normalized;
            var r = new DigResult();
            world.DigSphere(_satTarget, 2.6f, 255f * 2f, 3, r, false);
            FX.Blast(_satTarget, n, 3.5f, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            Sfx.Play("popper_blast", 0.9f, 0.8f);
            if (shift.Pip && Vector3.Distance(shift.Pip.transform.position, _satTarget) < 40f) shift.CamRig?.Shake(0.45f);
            var rest = world.SurfacePoint(n) + n * 0.6f;
            if (Sprout != null && curios) _satPickup = curios.Drop(Sprout, rest, n);
            Title = "SPROUT-1 HAS LANDED";
            if (_satPickup == null) Finish("", "");
            Debug.Log($"[SHATTERDAY] events: satellite landed at {rest}");
        }
    }
}
