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
    /// The comet fly-by (pass 105). A comet with a long glowing tail crosses the sky over Pip, out in front of the
    /// camera, low enough to cross the dig camera's strip of sky. As it passes it sheds ice crystals: each streaks down
    /// out of the comet's quarter of the sky onto ground the camera can see, sticks in it at a tilt, glowing, and
    /// waits about 25 s before it melts. Walk into one to grab it (cash on the spot). Out in the open, a big chunk of
    /// its ice comes down on Pip's own spot every few seconds, with the shower's red ring: a BONK if you stand there.
    /// Eval20: "eventsSeen holds only three types… add 2-3 more event types or modifiers by day 10".
    /// </summary>
    public partial class ShiftEvents
    {
        const float CometWarn = 5f, CometLength = 12f, CometShedEvery = 0.72f, CometAimEvery = 2.6f, CrystalMelt = 26f;
        const float CometRange = 120f;
        static readonly Color IceCore = new Color(0.78f, 0.97f, 1f), IceGlow = new Color(0.45f, 0.82f, 1f);

        class Crystal
        {
            public Transform t;
            public Vector3 from, to, up;
            public Quaternion rest;
            public float t0, dur, landedAt, glintAt, ringAt;
            public bool falling, landed, taken;
        }

        Transform _cometRoot, _cometHead, _cometHalo;
        SkyTrail _cometTail;
        readonly List<Crystal> _crystals = new List<Crystal>();
        Vector3 _cometE, _cometC, _cometX, _cometFar, _cometNow;
        float _cometShedAt, _cometAimAt, _cometBeatMid;
        long _crystalCash;
        int _crystalsCaught;
        bool _cometMidSeen;
        static Mesh _haloMesh;
        const string CometSub0 = "Grab the crystals before they melt";
        string _cometSub = CometSub0;   // (rebuilt only when a crystal is caught: the card's countdown makes no garbage)

        /// <summary>The nearest crystal lying on the ground, not yet grabbed or melted (the play bot walks to it).</summary>
        public bool NearestCrystal(Vector3 from, float range, out Vector3 at)
        {
            at = default; float best = range * range;
            foreach (var c in _crystals)
            {
                if (!c.landed || c.taken || !c.t || !c.t.gameObject.activeSelf) continue;
                float d = (c.t.position - from).sqrMagnitude;
                if (d < best) { best = d; at = c.t.position; }
            }
            return best < range * range;
        }

        void BuildComet()
        {
            if (_cometRoot) return;
            _cometRoot = new GameObject("Comet").transform;
            _cometRoot.SetParent(transform, false);
            // the head: an icy core inside a soft halo (a vertex-coloured disc, not a texture: runtime textures on
            // additive quads drew as solid squares in the GL player)
            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(head.GetComponent<Collider>());
            head.name = "CometHead";
            head.transform.SetParent(_cometRoot, false);
            head.GetComponent<MeshRenderer>().sharedMaterial = Mats.Toon(IceCore, IceCore * 1.6f);
            head.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            _cometHead = head.transform;
            if (_haloMesh == null)
                _haloMesh = SunBillboard.RadialMesh("CometHalo", new[] { 0.1f, 0.2f, 0.35f, 0.55f, 0.75f, 1f }, 32, r =>
                {
                    float a = Mathf.Exp(-r * r * 6f) * 0.9f + Mathf.Exp(-r * 3f) * 0.25f;
                    return new Color(Mathf.Lerp(1f, IceGlow.r, r), Mathf.Lerp(1f, IceGlow.g, r), 1f, Mathf.Clamp01(a * (1f - r)));
                });
            var halo = new GameObject("CometHalo");
            halo.transform.SetParent(_cometRoot, false);
            halo.AddComponent<MeshFilter>().sharedMesh = _haloMesh;
            var hr = halo.AddComponent<MeshRenderer>();
            hr.sharedMaterial = SunBillboard.Additive(null);
            hr.shadowCastingMode = ShadowCastingMode.Off; hr.receiveShadows = false;
            _cometHalo = halo.transform;
            _cometTail = SkyTrail.Make(_cometRoot, "CometTail", 44, 0.075f, new Color(0.85f, 0.98f, 1f, 0.95f), new Color(0.55f, 0.6f, 1f, 0.45f), 5f, 13f);
            _cometRoot.gameObject.SetActive(false);
            // the crystals it sheds: pooled, all built now (a Spawn per crystal mid-event would hitch)
            var ice = Mats.Toon(new Color(0.66f, 0.95f, 1f), new Color(0.32f, 0.78f, 1f) * 1.25f);
            for (int i = 0; i < 18; i++)
            {
                var root = new GameObject("CometCrystal").transform;
                root.SetParent(transform, false);
                var model = Mats.Spawn("Ore_Frostcandy", root);
                if (model == null)
                {
                    model = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(model.GetComponent<Collider>());
                    model.transform.SetParent(root, false);
                    model.transform.localRotation = Quaternion.Euler(35f, 45f, 0f);
                }
                foreach (var col in model.GetComponentsInChildren<Collider>(true)) Destroy(col);
                PipVisual.FitLongest(model.transform, 1.05f);
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int k = 0; k < mats.Length; k++) mats[k] = ice;
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = ShadowCastingMode.On;
                }
                root.gameObject.SetActive(false);
                _crystals.Add(new Crystal { t = root });
            }
        }

        void EndComet()
        {
            if (_cometRoot) _cometRoot.gameObject.SetActive(false);
            _cometTail?.Hide();
            foreach (var c in _crystals) if (c.t) c.t.gameObject.SetActive(false);
            foreach (var c in _crystals) { c.falling = c.landed = c.taken = false; }
        }

        Vector3 CometDir(Vector3 fwd, Vector3 up, float az, float el)
        {
            var h = Quaternion.AngleAxis(az, up) * fwd;
            return (h * Mathf.Cos(el * Mathf.Deg2Rad) + up * Mathf.Sin(el * Mathf.Deg2Rad)).normalized;
        }

        void StartComet()
        {
            StageLeft = CometWarn * WarningScale;
            Title = "COMET FLY-BY!"; Sub = "It sheds ice crystals: grab them!";
            Sfx.Play("rocket_tunnel", 0.55f, 1.35f);
            Sfx.Say("grumble.event.pebble_shower", true);
            _crystalsCaught = 0; _cometMidSeen = false; _cometBeatMid = -1f; _cometSub = CometSub0;
            _crystalCash = (long)Mathf.Max(10f, Mathf.Round(session.RecentDailyIncome() * 0.035f / 5f) * 5f);
            BuildComet();
            var pip = shift.Pip;
            var pipPos = pip.transform.position;
            var up = (pipPos - world.Center).normalized;
            var camT = shift.CamRig ? shift.CamRig.transform : pip.transform;
            var fwd = Vector3.ProjectOnPlane(camT.forward, up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(pip.transform.forward, up);
            fwd.Normalize();
            // across the view from one side to the other, low: the dig camera's strip of sky is only 10-25° deep
            bool lr = Random.value < 0.5f;
            float s = lr ? 1f : -1f;
            _cometE = pipPos + CometDir(fwd, up, -72f * s, 7f) * CometRange * 1.15f;
            var apex = pipPos + CometDir(fwd, up, 0f, 17f) * CometRange;
            _cometX = pipPos + CometDir(fwd, up, 72f * s, 6f) * CometRange * 1.15f;
            _cometC = 2f * apex - 0.5f * (_cometE + _cometX);
            _cometFar = _cometE + (_cometE - pipPos).normalized * 90f + up * 25f;
            _cometNow = _cometFar;
            _cometRoot.gameObject.SetActive(true);
            _cometTail.Reset();
            PlaceComet(_cometNow, 0.5f);
            if (shift.CamRig) shift.CamRig.Beat(() => _cometNow, 2.8f, 40f);
        }

        Vector3 CometAt(float k) { float a = 1f - k; return a * a * _cometE + 2f * a * k * _cometC + k * k * _cometX; }

        void PlaceComet(Vector3 at, float scale)
        {
            _cometNow = at;
            Focus = at;
            _cometHead.position = at;
            _cometHead.localScale = Vector3.one * 4.2f * scale;
            _cometHalo.position = at;
            _cometHalo.localScale = Vector3.one * 22f * scale;
            var cam = shift.CamRig ? shift.CamRig.transform : null;
            if (cam) _cometHalo.rotation = Quaternion.LookRotation(at - cam.position, cam.up);
            _cometTail.SetWidth(5f * scale, 13f * scale);
            _cometTail.Push(at);
        }

        void TickComet(float dt, PipController pip)
        {
            if (Phase == Stage.Warning)
            {
                float wl = Mathf.Max(0.1f, CometWarn * WarningScale);
                float wk = Mathf.Clamp01(1f - StageLeft / wl);
                // it swims in from far out, growing, to where it starts across the sky
                PlaceComet(Vector3.Lerp(_cometFar, _cometE, wk * wk), Mathf.Lerp(0.5f, 1f, wk));
                SetSub("It sheds ice crystals: grab them!", Mathf.CeilToInt(StageLeft));
                if (StageLeft <= 0f)
                {
                    Phase = Stage.Active; StageLeft = CometLength;
                    Title = "COMET OVERHEAD!";
                    Sfx.Play("grumble_rumble", 0.4f, 1.4f);
                    if (shift.CamRig) shift.CamRig.Beat(() => _cometNow, 2.4f, 40f);
                    _cometShedAt = 0f; _cometAimAt = Time.time + 2f;
                }
                return;
            }
            float k = Mathf.Clamp01(1f - StageLeft / CometLength);
            PlaceComet(CometAt(k), 1f);
            SetSub(_cometSub, Mathf.CeilToInt(StageLeft));
            // halfway over: look up at it again, and is it in the frame? (telemetry cometInView)
            if (!_cometMidSeen && k >= 0.45f)
            {
                _cometMidSeen = true;
                if (shift.CamRig) shift.CamRig.Beat(() => _cometNow, 2.2f, 40f);
                _cometBeatMid = Time.time + 0.9f;
            }
            if (_cometBeatMid > 0f && Time.time >= _cometBeatMid)
            {
                _cometBeatMid = -1f;
                Cue("comet");
                if (!_cam) _cam = shift.CamRig ? shift.CamRig.GetComponent<Camera>() : null;
                if (_cam)
                {
                    var vp = _cam.WorldToViewportPoint(_cometNow);
                    bool inFrame = vp.z > 0f && vp.x > 0f && vp.x < 1f && vp.y > 0f && vp.y < 1f;
                    if (inFrame) Telemetry.Count("cometInView");
                    Debug.Log($"[SHATTERDAY] events: comet in the sky at ({vp.x:0.00}, {vp.y:0.00}){(inFrame ? "" : ", out of frame")}");
                }
            }
            // it sheds a crystal every ~0.7 s, onto ground the camera can see
            if (Time.time >= _cometShedAt)
            {
                _cometShedAt = Time.time + CometShedEvery * Random.Range(0.8f, 1.2f);
                ShedCrystal(pip);
            }
            // and out in the open, a big chunk of its ice comes down on Pip's own spot now and then
            if (Time.time >= _cometAimAt)
            {
                _cometAimAt = Time.time + CometAimEvery;
                if (!ComputeSheltered(pip))
                {
                    var pp = pip.transform.position;
                    var up = (pp - world.Center).normalized;
                    Fall(pp, (pp + Vector3.ProjectOnPlane(Random.insideUnitSphere, up) * 0.6f - world.Center).normalized, 1.35f, 1.9f, 2.6f, true, IceGlow);
                }
            }
            if (StageLeft <= 0f)
            {
                _cometRoot.gameObject.SetActive(false);
                _cometTail.Hide();
                Focus = null;
                var sh = session.Shift;
                Finish("COMET'S GONE", _crystalsCaught > 0
                    ? $"Caught {_crystalsCaught} crystal{(_crystalsCaught > 1 ? "s" : "")}: +${_crystalsCaught * _crystalCash:N0}. The rest melt in a few seconds!"
                    : "The crystals are still out there, melting. Quick!");
                Debug.Log($"[SHATTERDAY] events: comet over, caught {_crystalsCaught}, bonks {(sh != null ? sh.bonks : 0)}");
            }
        }

        void ShedCrystal(PipController pip)
        {
            Crystal c = null;
            foreach (var x in _crystals) if (!x.falling && !x.landed) { c = x; break; }
            if (c == null) return;
            if (!FrameGround(pip, 3.5f, 18f, out var land))
            {
                // nothing in frame: a spot near Pip, out in front of the camera
                var pp = pip.transform.position;
                var up = (pp - world.Center).normalized;
                var t = Vector3.ProjectOnPlane(Random.onUnitSphere * 0.7f + (shift.CamRig ? shift.CamRig.transform.forward : pip.transform.forward), up).normalized;
                float arc = Random.Range(4f, 12f), rad = Mathf.Max(10f, (pp - world.Center).magnitude);
                land = world.SurfacePoint(Quaternion.AngleAxis(arc / rad * Mathf.Rad2Deg, Vector3.Cross(up, t)) * up);
            }
            var n = (land - world.Center).normalized;
            c.to = land; c.up = n;
            // out of the comet's quarter of the sky: the streak points back at it
            var toComet = (_cometNow - land).normalized;
            if (Vector3.Dot(toComet, n) < 0.35f) toComet = (toComet + n * 0.6f).normalized;
            c.from = land + toComet * 38f;
            c.t0 = Time.time; c.dur = Random.Range(1.2f, 1.6f);
            c.falling = true; c.landed = false; c.taken = false;
            c.rest = Quaternion.FromToRotation(Vector3.up, (n + Random.insideUnitSphere * 0.45f).normalized) * Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up);
            c.t.SetPositionAndRotation(c.from, Random.rotationUniform);
            c.t.localScale = Vector3.one;
            c.t.gameObject.SetActive(true);
            FX.Shadow(land, n, 0.9f, c.dur);
            FX.Marker(land, n, 1.4f, new Color(0.55f, 0.9f, 1f, 0.7f), c.dur);
        }

        /// <summary>Ground the camera can see, between near and far metres from Pip, with open sky over it.</summary>
        bool FrameGround(PipController pip, float near, float far, out Vector3 at)
        {
            at = default;
            if (!_cam) _cam = shift.CamRig ? shift.CamRig.GetComponent<Camera>() : null;
            if (!_cam) return false;
            var pipPos = pip.transform.position;
            for (int tries = 0; tries < 5; tries++)
            {
                var ray = _cam.ViewportPointToRay(new Vector3(Random.Range(0.14f, 0.86f), Random.Range(0.18f, 0.7f), 0f));
                if (!world.RaycastVoxels(ray.origin, ray.direction, 60f, out var hit, out _)) continue;
                float d = Vector3.Distance(hit, pipPos);
                if (d < near || d > far || (hit - ray.origin).sqrMagnitude < 16f) continue;
                if ((hit - shift.PadPos).sqrMagnitude < 9f) continue;
                var dir = (hit - world.Center).normalized;
                if (world.RaycastVoxels(hit + dir * 0.8f, dir, 30f, out _, out _)) continue;
                at = hit;
                return true;
            }
            return false;
        }

        void TickCrystals(PipController pip)
        {
            if (_crystals.Count == 0 || !pip) return;
            var chest = pip.transform.position + pip.Up * 0.8f;
            for (int i = 0; i < _crystals.Count; i++)
            {
                var c = _crystals[i];
                if (c.falling)
                {
                    float k = (Time.time - c.t0) / c.dur;
                    if (k < 1f)
                    {
                        float e = k * (0.35f + 0.65f * k);
                        var p = Vector3.Lerp(c.from, c.to, e);
                        c.t.position = p;
                        c.t.rotation = Quaternion.AngleAxis(540f * Time.deltaTime, c.up) * c.t.rotation;
                        // a string of icy sparkles behind it
                        FX.Flash(p, new Color(0.6f, 0.92f, 1f, 0.8f), 1.3f, 0.35f);
                        continue;
                    }
                    c.falling = false; c.landed = true; c.landedAt = Time.time; c.glintAt = 0f; c.ringAt = Time.time + 0.6f;
                    CrystalLands(c, pip);
                }
                if (!c.landed || c.taken) continue;
                float age = Time.time - c.landedAt;
                // it melts away after a while: grab it first
                if (age > CrystalMelt)
                {
                    float m = Mathf.Clamp01((age - CrystalMelt) / 2f);
                    c.t.localScale = Vector3.one * (1f - m);
                    if (m >= 1f) { c.landed = false; c.t.gameObject.SetActive(false); }
                    continue;
                }
                // it glows and bobs a little in its divot, a cyan ring closing on it every couple of seconds
                c.t.position = c.to + c.up * (0.35f + Mathf.Sin(Time.time * 2.4f + i) * 0.08f);
                if (Time.time >= c.glintAt)
                {
                    c.glintAt = Time.time + Random.Range(0.6f, 1.2f);
                    FX.Star(c.t.position + Random.insideUnitSphere * 0.35f, new Color(0.75f, 0.97f, 1f, 0.9f), Random.Range(0.4f, 0.7f), 0.13f);
                }
                if (Time.time >= c.ringAt) { c.ringAt = Time.time + 2.2f; FX.Marker(c.to, c.up, 1.3f, new Color(0.5f, 0.9f, 1f, 0.55f), 1.2f); }
                if ((c.t.position - chest).sqrMagnitude < 2.1f * 2.1f) GrabCrystal(c, pip);
            }
        }

        void CrystalLands(Crystal c, PipController pip)
        {
            var n = c.up;
            var ground = FX.RockTint(world, c.to, VoxelMaterials.Get(VoxelMaterials.Fluffstone).color);
            var r = new DigResult();
            world.DigSphere(c.to + n * 0.1f, 0.55f, 255f, 2, r, false);
            c.t.SetPositionAndRotation(c.to + n * 0.35f, c.rest);
            FX.Star(c.to + n * 0.6f, new Color(0.75f, 0.97f, 1f, 1f), 1.6f, 0.15f);
            FX.Flash(c.to + n * 0.5f, new Color(0.55f, 0.9f, 1f, 0.85f), 2.6f, 0.25f);
            FX.Shards(c.to + n * 0.3f, n, new Color32(170, 235, 255, 255), 6, 4f, 0.12f);
            FX.PuffBalls(c.to + n * 0.3f, n, FX.DustOf(ground), 3, 0.55f, 2f, 0.8f, 0.7f);
            if (pip && Vector3.Distance(pip.transform.position, c.to) < 14f) Sfx.Play("ore_pickup_rare", 0.35f, Random.Range(1.3f, 1.6f), 0.05f);
        }

        void GrabCrystal(Crystal c, PipController pip)
        {
            c.taken = true; c.landed = false;
            var sh = session.Shift;
            var pos = c.t.position;
            c.t.gameObject.SetActive(false);
            _crystalsCaught++;
            _cometSub = $"Caught {_crystalsCaught}! Grab the rest before they melt";
            if (sh != null)
            {
                sh.cometCaught++;
                sh.eventCash += _crystalCash;
            }
            session.Earn(_crystalCash);
            session.UpdateRequestProgress();
            FX.Gems(pos, pip.transform.position + pip.Up * 0.9f, pip.Up, new Color32(170, 235, 255, 255), 5);
            FX.Star(pos, new Color(0.8f, 0.98f, 1f, 1f), 1.2f, 0.14f);
            Sfx.Play("ore_pickup_rare", 0.8f, 1.25f);
            shift.RaisePopup(pos + c.up * 0.8f, $"+${_crystalCash:N0} COMET CRYSTAL", new Color(0.6f, 0.93f, 1f));
            Telemetry.Count("cometCaught");
        }
    }
}
