using UnityEngine;

namespace Shatterday.Player
{
    /// <summary>
    /// Over-the-shoulder orbit camera that keeps its yaw frame glued to the player's
    /// local "up" (radial gravity) and pulls in when terrain is in the way.
    /// Rock and the Teacup (<see cref="Blockers"/>) block it; smaller props (flags, satellites) dissolve via <see cref="fader"/>.
    /// Also hosts scripted shots (<see cref="SetCinematic"/>) that blend back into gameplay.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        public PipController target;
        public PlayerInput input;
        public float distance = 4.0f;
        public float minDistance = 0.6f;
        public float shoulder = 1.0f;
        public float pivotHeight = 1.15f;
        /// <summary>
        /// The view stops tilting down here and follows the aim only partly beyond it, so the horizon stays in
        /// frame while you dig at your feet. The aim itself (and the crosshair) keeps going down.
        /// </summary>
        public float viewMaxDown = 22f, viewSoft = 0.35f;   // 0.5 let a dig aimed at your feet tip the view to 42° (eval12: "top of the helmet")
        public float minPitch = -60f, maxPitch = 62f;
        public float collisionRadius = 0.25f;
        public LayerMask collisionMask = ~0;
        public bool controlsEnabled = true;
        [Tooltip("In tunnels, keep the camera at least this far back and dissolve the rock in between (Toon _Cutaway).")]
        public float cutawayDistance = 2.7f;
        public bool allowCutaway = true;
        public bool CutawayActive => _cutBlend > 0.05f;
        bool _capsOn;
        static readonly int CullId = Shader.PropertyToID("_Cull");
        /// <summary>Lens-in-rock catches by cause (scripted shot, the rig's own spot, shake/kick) and how many were cleared.</summary>
        public int GuardCine, GuardLens, GuardOffset, GuardFixed;
        /// <summary>How far (degrees) the boom may swing up to see over a hill behind Pip.</summary>
        const float MaxBoomLift = 24f;
        /// <summary>The steepest the lens looks down, lift included. A pit wall behind Pip used to crane the boom
        /// to 62°, straight down on the helmet (eval12 d2_s027, d4_s053); past this the boom pulls in instead.</summary>
        const float ViewCap = 48f;
        const float PropPullMin = 1.6f;
        float _boomLift;
        /// <summary>The voxel world, for a last-word density check: colliders can lag a fresh dig by a frame or two.</summary>
        public Shatterday.Voxel.VoxelWorld world;
        // (a 22% ghost of the Teacup over Pip still read as a giant striped wall: in play it all but goes)
        public Shatterday.Visual.OccluderFade fader = new Shatterday.Visual.OccluderFade { minFade = 0.1f };
        [Tooltip("Never dissolve this one (the subject of a scripted shot).")]
        public Transform fadeKeep;
        float _cutBlend;
        static readonly int CutCamId = Shader.PropertyToID("_CutCam"), CutPipId = Shader.PropertyToID("_CutPip");

        public const float DefaultPitch = 10f;
        public float Pitch { get; private set; } = DefaultPitch;
        /// <summary>The tilt the lens actually shows (Pitch, softened past viewMaxDown).</summary>
        public float ViewPitch { get; private set; } = DefaultPitch;
        /// <summary>Where digging aims from and toward: the lens for level aims, sliding to Pip's shoulder as you aim down.</summary>
        public Vector3 AimOrigin { get; private set; }
        public Vector3 AimDir { get; private set; } = Vector3.forward;
        Vector3 _forward = Vector3.forward;  // tangent-plane forward, parallel-transported with Up
        Vector3 _prevUp = Vector3.up;
        float _currentDist;
        Vector3 _shakeOffset;
        float _shake;
        Vector3 _pivot, _pivotVel;
        Vector3 _kick, _kickVel;
        bool _pivotInit;
        Camera _cam;
        float _baseFov = -1f, _fovKick;

        // scripted shot: weight 1 = fully cinematic; released shots ease back into the follow camera
        Vector3 _cinePos, _cineLook, _cineUp = Vector3.up;
        float _cineWeight, _cineRelease;
        bool _cineHeld;

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        public void SnapBehind()
        {
            if (!target) return;
            var up = target.Up;
            _forward = Vector3.ProjectOnPlane(target.transform.forward, up).normalized;
            if (_forward.sqrMagnitude < 0.01f) _forward = Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
            _prevUp = up;
            Pitch = DefaultPitch;
            _currentDist = distance;
            _pivotInit = false;
            LateUpdate();
        }

        /// <summary>Hold a scripted shot this frame (call every frame while it should own the screen).</summary>
        public void SetCinematic(Vector3 pos, Vector3 lookAt, Vector3 up)
        {
            _cinePos = pos; _cineLook = lookAt; _cineUp = up;
            _cineHeld = true;
            _cineWeight = 1f;
        }

        /// <summary>Let go of the scripted shot and glide back behind Pip over <paramref name="seconds"/>.</summary>
        public void ReleaseCinematic(float seconds)
        {
            _cineHeld = false;
            _cineRelease = Mathf.Max(0.01f, seconds);
        }

        public bool InCinematic => _cineWeight > 0.001f;

        // event beats: for a couple of seconds the view swings toward something worth seeing (the sun, a falling
        // satellite, a sky full of pebbles) with Pip still in the foreground; the mouse only nudges it meanwhile
        System.Func<Vector3> _beatTarget;
        float _beatStart, _beatEnd, _beatMaxUp, _beatFollow, _beatPitch;
        public bool InBeat => _beatTarget != null;
        /// <summary>In a beat the boom stays about level with Pip's head and the view tilts up from there: dropping
        /// the boom to look up met the ground and pulled the lens onto Pip's helmet (eval14 12b: the ears filled
        /// the frame and the sky the event was in got a sliver).</summary>
        const float BeatBoomFloor = -6f;

        /// <summary>Swing the follow camera toward <paramref name="target"/> (re-read every frame) for
        /// <paramref name="seconds"/>, looking up at most <paramref name="maxUp"/> degrees, through
        /// <paramref name="follow"/> of the target's elevation (less keeps Pip in the frame, more centres the target).</summary>
        public void Beat(System.Func<Vector3> target, float seconds, float maxUp = 48f, float follow = 0.75f)
        {
            if (_beatTarget == null) _beatPitch = Pitch;
            _beatTarget = target; _beatStart = Time.time; _beatEnd = Time.time + seconds; _beatMaxUp = maxUp; _beatFollow = follow;
        }

        float BeatWeight()
        {
            if (_beatTarget == null) return 0f;
            if (Time.time >= _beatEnd) { _beatTarget = null; return 0f; }
            return Mathf.Clamp01((Time.time - _beatStart) / 0.45f) * Mathf.Clamp01((_beatEnd - Time.time) / 0.7f);
        }

        /// <summary>A directional nudge (spring) — hits push the view, they don't rattle it.</summary>
        public void Kick(Vector3 worldDir, float amount)
        {
            if (!Shatterday.Core.Settings.Current.cameraShake) return;
            _kickVel += worldDir.normalized * amount * 9f;
        }

        public void Shake(float amount)
        {
            Shatterday.Core.Telemetry.Count("shake");
            if (!Shatterday.Core.Settings.Current.cameraShake) return;
            _shake = Mathf.Max(_shake, amount);
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("ThirdPersonCamera.LateUpdate");
            if (!target) return;
            float dt = Time.unscaledDeltaTime;
            var up = target.Up;
            if (!_cam) _cam = GetComponent<Camera>();
            if (_cam && _baseFov < 0) _baseFov = _cam.fieldOfView;

            // parallel transport forward when up changes
            var rot = Quaternion.FromToRotation(_prevUp, up);
            _forward = Vector3.ProjectOnPlane(rot * _forward, up).normalized;
            if (_forward.sqrMagnitude < 0.01f) _forward = Vector3.ProjectOnPlane(target.transform.forward, up).normalized;
            _prevUp = up;

            float beat = BeatWeight();
            if (controlsEnabled && input != null)
            {
                float lk = 1f - beat * 0.8f;
                _forward = Quaternion.AngleAxis(input.look.x * lk, up) * _forward;
                Pitch = Mathf.Clamp(Pitch - input.look.y * lk, minPitch, maxPitch);
            }
            if (beat > 0f)
            {
                var to = _beatTarget() - (target.transform.position + up * pivotHeight);
                var flat = Vector3.ProjectOnPlane(to, up);
                if (flat.sqrMagnitude > 0.04f)
                {
                    // from behind Pip, looking up at it: Pip stays in the lower third, the event fills the rest
                    float elev = Mathf.Atan2(Vector3.Dot(to, up), flat.magnitude) * Mathf.Rad2Deg;
                    float wantPitch = Mathf.Clamp(-elev * _beatFollow, -_beatMaxUp, 18f);
                    float k = (1f - Mathf.Exp(-5f * dt)) * beat;
                    _forward = Vector3.ProjectOnPlane(Vector3.Slerp(_forward, flat.normalized, k), up).normalized;
                    _beatPitch = Mathf.Lerp(_beatPitch, wantPitch, 1f - Mathf.Exp(-5f * dt));
                }
            }
            // the beat's pitch is laid over the player's, never written into it: when the beat ends the view settles
            // back where the player had it (it used to stay pointing at the sky)
            float basePitch = Pitch, beatView = Pitch;
            if (beat > 0f)
            {
                beatView = Mathf.Lerp(Pitch, _beatPitch, beat);
                basePitch = Mathf.Max(beatView, Mathf.Min(Pitch, BeatBoomFloor));
            }

            var right = Vector3.Cross(up, _forward);
            float vp = basePitch > viewMaxDown ? viewMaxDown + (basePitch - viewMaxDown) * viewSoft : basePitch;
            ViewPitch = vp;
            var look = Quaternion.AngleAxis(vp, right) * _forward;
            var aimDir = Quaternion.AngleAxis(Pitch, right) * _forward;

            // the pivot sits over Pip's head, but in a tunnel lower than that it drops under the ceiling: from inside
            // rock every cast below starts overlapping and sees nothing, so the rig never knew it was in a tunnel
            // (eval10: 1,877 frames of the lens parked in rock, all of them in tight tunnels)
            float ph = pivotHeight;
            if (world != null && world.IsReady)
            {
                var feet = target.transform.position;
                while (ph > 0.45f && world.SampleDensity(feet + up * ph) > Shatterday.Voxel.VoxelWorld.Iso - 6) ph -= 0.15f;
            }
            // the pivot trails Pip by a few frames so hops and jetpack bursts read as motion, not a locked frame
            var pivotGoal = target.transform.position + up * ph;
            if (!_pivotInit || (pivotGoal - _pivot).sqrMagnitude > 9f) { _pivot = pivotGoal; _pivotVel = Vector3.zero; _pivotInit = true; }
            else _pivot = Vector3.SmoothDamp(_pivot, pivotGoal, ref _pivotVel, 0.055f, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
            var pivot = _pivot;

            // looking down pulls the camera in over the shoulder (the dig face stays big and the horizon stays up);
            // looking up backs it off a touch to show more sky
            float down = Mathf.InverseLerp(10f, maxPitch, basePitch);
            float upLook = Mathf.InverseLerp(0f, minPitch, basePitch);
            float wantDist = distance * Mathf.Lerp(1f, 0.74f, down * down) * Mathf.Lerp(1f, 1.12f, upLook);
            var shoulderOffset = right * shoulder * Mathf.Lerp(1f, 1.25f, down);

            // Out in the open, a hill behind Pip swings the boom up over it (looking down a little more) instead
            // of parking the lens inside the hill: a cut-away there shows the asteroid's hollow underside. Only
            // with rock overhead (a tunnel or cave) does the camera stay back and cut a window.
            // (rock only: the Teacup's rim over Pip is not a tunnel, and can't be cut away)
            bool covered = TerrainHit(pivotGoal, up, 14f, out _, out _, false) || RockOverhead(pivotGoal, up);
            float wantLift = 0f;
            if (!covered)
            {
                for (float lift = 0f; lift <= MaxBoomLift; lift += 8f)
                {
                    wantLift = lift;
                    var tryLook = Quaternion.AngleAxis(Mathf.Min(vp + lift, Mathf.Max(vp, ViewCap)), right) * _forward;
                    var v = pivot + shoulderOffset - tryLook * wantDist - pivot;
                    // (the voxels too: colliders bake a frame or two behind a dig, and a pit dug this second
                    // has no collider yet, so the boom stayed down and parked the lens in the pit wall)
                    if (!TerrainHit(pivot, v / Mathf.Max(v.magnitude, 1e-4f), v.magnitude, out _) && VoxelClear(pivot, pivot + v)) break;
                }
            }
            _boomLift = Mathf.Lerp(_boomLift, wantLift, 1f - Mathf.Exp((wantLift > _boomLift ? -10f : -2.5f) * dt));
            if (_boomLift > 0.05f)
            {
                vp = Mathf.Min(vp + _boomLift, Mathf.Max(vp, ViewCap));
                ViewPitch = vp;
                look = Quaternion.AngleAxis(vp, right) * _forward;
            }
            var desired = pivot + shoulderOffset - look * wantDist;

            // collision pull-in (sphere cast from pivot toward desired camera spot) — rock only
            var castStart = pivot;
            var dir = desired - castStart;
            float want = dir.magnitude;
            float dist = want;
            bool cut = false;
            if (TerrainHit(castStart, dir / Mathf.Max(want, 1e-4f), want, out var hitDist, out bool hitProp, true)
                && !(hitProp && hitDist < PropPullMin && !TerrainHit(castStart, dir / Mathf.Max(want, 1e-4f), want, out _, out _, false)))
            {
                // (a prop that would pull the lens right onto Pip's back is passed through instead: the Teacup fades,
                // and the frame keeps Pip rather than going empty)
                dist = Mathf.Max(minDistance, hitDist - 0.05f);
                // rock in the way in a tunnel: stay back and cut a window through it instead (a prop, never: the lens
                // always comes in front of the Teacup)
                if (allowCutaway && covered && !hitProp)
                {
                    float cd = Mathf.Min(want, cutawayDistance);
                    if (cd > dist) { dist = cd; cut = true; }
                }
            }
            _currentDist = dist < _currentDist ? dist : Mathf.Lerp(_currentDist, dist, 1f - Mathf.Exp(-6f * dt));
            var pos = castStart + dir.normalized * _currentDist;
            // the aim ray: from the lens while the view follows the aim, from over Pip's shoulder once the view
            // has stopped tilting (a lens-origin ray would then land behind Pip)
            float fromShoulder = Mathf.InverseLerp(viewMaxDown - 6f, viewMaxDown + 12f, Pitch);
            // last word: the lens itself must never sit in rock. Colliders bake a frame or two behind a dig and the
            // sphere cast can't see rock it starts inside, so probe the voxels. In rock: cut a window instantly if we
            // may, otherwise slide in toward Pip until clear.
            if (world != null && world.IsReady && world.SampleDensity(pos) > Shatterday.Voxel.VoxelWorld.Iso)
            {
                if (allowCutaway && covered) { cut = true; _cutBlend = Mathf.Max(_cutBlend, 0.5f); }
                else
                {
                    // out in the open (a pit, a hill behind Pip): swing up over the rock first, then slide in toward
                    // Pip. A cut window here fills the frame with the hill's hollow inside (eval11 d5_s059), so it is
                    // the last resort, not the second.
                    bool found = false;
                    for (float lift = 8f; lift <= MaxBoomLift + 0.1f && !found; lift += 8f)
                    {
                        float lp = Mathf.Min(vp + lift, Mathf.Max(vp, ViewCap));
                        var lk = Quaternion.AngleAxis(lp, right) * _forward;
                        var p = pivot + shoulderOffset - lk * _currentDist;
                        if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso - 4 && VoxelClear(pivot, p))
                        {
                            // keep the lift, so the next frame starts up here instead of back in the wall
                            _boomLift = Mathf.Min(MaxBoomLift, _boomLift + (lp - vp));
                            pos = p; look = lk; vp = lp; ViewPitch = vp;
                            found = true;
                        }
                    }
                    var d = dir.normalized;
                    for (float k = _currentDist; !found && k > minDistance; k -= 0.25f)
                    {
                        var p = castStart + d * k;
                        if (world.SampleDensity(p) <= Shatterday.Voxel.VoxelWorld.Iso) { pos = p; _currentDist = k; found = true; }
                    }
                    if (!found && allowCutaway) { cut = true; _cutBlend = Mathf.Max(_cutBlend, 0.5f); }
                }
            }
            // Pip behind a ridge: the boom is clear from the pivot over Pip's head, yet the line from the lens down
            // to Pip's chest crosses rock (eval13 d3_s041: a hill filled the frame and Pip was nowhere). Slide in
            // until Pip is in sight. (Not while cutting a window: the cut-away clears that line itself.)
            if (!cut && world != null && world.IsReady)
            {
                var chest = target.transform.position + up * 0.75f;
                if (!VoxelClear(chest, pos))
                {
                    var bd = pos - castStart;
                    float bl = bd.magnitude;
                    if (bl > 1e-3f)
                    {
                        bd /= bl;
                        for (float k = bl - 0.3f; k > minDistance; k -= 0.3f)
                        {
                            var p = castStart + bd * k;
                            if (VoxelClear(chest, p)) { pos = p; _currentDist = k; break; }
                        }
                    }
                }
            }
            _cutBlend = Mathf.MoveTowards(_cutBlend, cut ? 1f : 0f, dt * (cut ? 5f : 2.5f));
            AimOrigin = Vector3.Lerp(pos, pivot + right * shoulder * 0.35f, fromShoulder);
            AimDir = aimDir;

            // shake
            if (_shake > 0.001f)
            {
                _shakeOffset = Random.insideUnitSphere * _shake * 0.25f;
                _shake = Mathf.MoveTowards(_shake, 0, dt * 2.5f);
            }
            else _shakeOffset = Vector3.zero;

            // kick spring (stiff, well damped)
            _kickVel += (-_kick * 260f - _kickVel * 24f) * Mathf.Min(dt, 0.05f);
            _kick += _kickVel * Mathf.Min(dt, 0.05f);
            // pulled in close, Pip's legs dropped under the air bar (eval13 d3_s043, d4_s064): tip the view down a
            // little as the boom shortens, so Pip rides higher in the frame
            float closeK = Mathf.InverseLerp(2.4f, minDistance, _currentDist);
            if (closeK > 0f) look = Quaternion.AngleAxis(closeK * 14f, right) * look;
            // a beat looks up from a level boom: Pip rides low in the frame, the sky fills the rest. The beat owns
            // the view direction outright (a boom lifted over a pit rim, or the close-up tip, pitched it back down
            // and the sun ended up off the top edge: eval15 tour)
            if (beat > 0.001f) look = Vector3.Slerp(look, Quaternion.AngleAxis(beatView, right) * _forward, beat).normalized;
            var gpPos = pos + _shakeOffset + _kick;
            var gpRot = Quaternion.LookRotation(look, up);

            // blend toward a scripted shot
            if (!_cineHeld && _cineWeight > 0f) _cineWeight = Mathf.MoveTowards(_cineWeight, 0f, dt / _cineRelease);
            if (_cineWeight > 0.001f)
            {
                float w = _cineWeight * _cineWeight * (3f - 2f * _cineWeight);
                var cRot = Quaternion.LookRotation(_cineLook - _cinePos, _cineUp);
                gpPos = Vector3.Lerp(gpPos, _cinePos + _shakeOffset, w);
                gpRot = Quaternion.Slerp(gpRot, cRot, w);
            }
            // the very last word: shake, the kick spring and a scripted shot all move the lens after the rock checks
            // above, and any of them can tip it into a wall. If the final spot is in rock with no cut-away showing,
            // slide it toward what it looks at until it's clear (and count why, for the play bot).
            if (world != null && world.IsReady && _cutBlend * (1f - _cineWeight) < 0.05f
                && world.SampleDensity(gpPos) > Shatterday.Voxel.VoxelWorld.Iso)
            {
                if (_cineWeight > 0.01f) GuardCine++;
                else if (world.SampleDensity(pos) > Shatterday.Voxel.VoxelWorld.Iso) GuardLens++;
                else GuardOffset++;
                var aim = _cineWeight > 0.5f ? _cineLook : pivot;
                var step = aim - gpPos;
                float sl = step.magnitude;
                if (sl > 1e-3f)
                {
                    step /= sl;
                    for (float k = 0.2f; k < sl - 0.3f; k += 0.2f)
                        if (world.SampleDensity(gpPos + step * k) <= Shatterday.Voxel.VoxelWorld.Iso - 4) { gpPos += step * (k + 0.1f); GuardFixed++; break; }
                }
            }
            transform.SetPositionAndRotation(gpPos, gpRot);

            // in a tunnel or cutting a window, the terrain draws its inside faces as a solid rock section
            // (out in the open, culling stays on: no extra cost)
            bool caps = covered || _cutBlend > 0.01f;
            if (caps != _capsOn)
            {
                _capsOn = caps;
                Shatterday.Visual.Mats.Terrain.SetFloat(CullId, caps ? 0f : 2f);
            }

            // speed widens the lens a little (jetpack bursts, falls)
            if (_cam && _baseFov > 0)
            {
                float speed = target.Velocity.magnitude;
                float kick = Mathf.Clamp01((speed - 6f) / 10f) * 7f + (target.Jetting ? 2f : 0f);
                _fovKick = Mathf.Lerp(_fovKick, kick, 1f - Mathf.Exp(-3f * dt));
                _cam.fieldOfView = _baseFov + _fovKick;
            }

            Shader.SetGlobalVector(CutCamId, new Vector4(transform.position.x, transform.position.y, transform.position.z, _cutBlend * (1f - _cineWeight)));
            Shader.SetGlobalVector(CutPipId, new Vector4(pivot.x, pivot.y, pivot.z, 1.35f));

            fader.Tick(transform.position, _cineWeight > 0.5f ? _cineLook : pivot, 0.2f, dt, fadeKeep);
        }

        /// <summary>Solid props the lens must push in front of rather than clip through (the Teacup).</summary>
        public static readonly System.Collections.Generic.HashSet<Collider> Blockers = new System.Collections.Generic.HashSet<Collider>();

        bool TerrainHit(Vector3 from, Vector3 dir, float len, out float hitDist) => TerrainHit(from, dir, len, out hitDist, out _, true);

        static readonly float[] OverheadProbe = { 0.35f, 1f, 2f, 3.5f, 6f };

        /// <summary>No rock along a to b by the voxels (0.4 m steps; a sits in air by construction).</summary>
        bool VoxelClear(Vector3 a, Vector3 b)
        {
            if (world == null || !world.IsReady) return true;
            var ab = b - a;
            float len = ab.magnitude;
            if (len < 1e-3f) return true;
            ab /= len;
            for (float k = 0.4f; k < len; k += 0.4f)
                if (world.SampleDensity(a + ab * k) > Shatterday.Voxel.VoxelWorld.Iso) return false;
            return world.SampleDensity(b) <= Shatterday.Voxel.VoxelWorld.Iso;
        }

        /// <summary>Rock straight above <paramref name="p"/> by the voxels (a sphere cast misses rock it starts in,
        /// and colliders lag a fresh dig).</summary>
        bool RockOverhead(Vector3 p, Vector3 up)
        {
            if (world == null || !world.IsReady) return false;
            foreach (var h in OverheadProbe)
                if (world.SampleDensity(p + up * h) > Shatterday.Voxel.VoxelWorld.Iso) return true;
            return false;
        }

        /// <summary>Nearest rock (and, with <paramref name="props"/>, blocker prop) along a sphere cast;
        /// <paramref name="prop"/> says whether the nearest hit was a prop.</summary>
        bool TerrainHit(Vector3 from, Vector3 dir, float len, out float hitDist, out bool prop, bool props)
        {
            hitDist = len; prop = false;
            int n = Physics.SphereCastNonAlloc(from, collisionRadius, dir, Hits, len, collisionMask, QueryTriggerInteraction.Ignore);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.distance <= 0f && h.point == Vector3.zero) continue;   // started overlapping
                if (h.distance >= hitDist) continue;
                bool isProp = Blockers.Contains(h.collider);
                if (isProp ? !props : h.collider.GetComponentInParent<Shatterday.Voxel.VoxelWorld>() == null) continue;
                hitDist = h.distance; any = true; prop = isProp;
            }
            return any;
        }

        void OnDisable()
        {
            _cutBlend = 0f;
            if (_capsOn) { _capsOn = false; Shatterday.Visual.Mats.Terrain.SetFloat(CullId, 2f); }
            Shader.SetGlobalVector(CutCamId, Vector4.zero);
            Shader.SetGlobalVector(CutPipId, Vector4.zero);
            fader.Clear();
            if (_cam && _baseFov > 0) _cam.fieldOfView = _baseFov;
        }

        /// <summary>True when the camera is so close that Pip should fade out.</summary>
        public bool TooClose => _currentDist < 0.8f && _cineWeight < 0.5f;
    }
}
