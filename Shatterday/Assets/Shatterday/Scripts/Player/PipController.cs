using Shatterday.Voxel;
using UnityEngine;

namespace Shatterday.Player
{
    /// <summary>
    /// Rigidbody character for walking on a small, shrinking world with radial gravity.
    /// Low gravity, floaty jumps, jetpack, and a ghosting bungee back to the Teacup.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public class PipController : MonoBehaviour
    {
        public float gravity = 7f;
        public float runSpeed = 5.2f;
        public float groundAccel = 40f;
        public float airAccel = 9f;
        public float jumpSpeed = 6.2f;
        public float jetAccel = 15f;
        public float maxJetSpeed = 7.5f;
        public LayerMask groundMask = ~0;

        public Vector3 Up { get; private set; } = Vector3.up;
        public bool Grounded { get; private set; }
        public Vector3 GroundNormal { get; private set; } = Vector3.up;
        public float Fuel { get; set; }
        public float FuelMax { get; set; } = 2f;
        public bool Jetting { get; private set; }
        public bool Bungeeing { get; private set; }
        public float MoveMul { get; set; } = 1f;
        public Vector3 Velocity => _rb.linearVelocity;
        public float AirborneTime { get; private set; }
        public float DistanceTravelled { get; set; }
        public Vector3 PlanarMoveDir { get; private set; }

        public Transform cameraTransform;
        public VoxelWorld world;
        public PlayerInput input;
        public bool controlsEnabled = true;
        public bool faceAim;
        ThirdPersonCamera _rig;
        bool _rigLooked;

        Rigidbody _rb;
        CapsuleCollider _col;
        Vector3 _lastPos;
        float _jumpGrace;
        float _jetDelay;
        Vector3 _bungeeTarget;
        System.Action _bungeeArrived;

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.useGravity = false;
            _rb.freezeRotation = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _rb.mass = 1f;
            _rb.linearDamping = 0f;
            _col = GetComponent<CapsuleCollider>();
            _col.radius = 0.36f;
            _col.height = 1.05f;
            _col.center = new Vector3(0, 0.53f, 0);
            var pm = new PhysicsMaterial("PipNoFriction") { dynamicFriction = 0, staticFriction = 0, frictionCombine = PhysicsMaterialCombine.Minimum, bounciness = 0 };
            _col.sharedMaterial = pm;
            _lastPos = transform.position;
        }

        public Vector3 GravityDir()
        {
            if (world == null) return Vector3.down;
            var d = world.Center - transform.position;
            return d.sqrMagnitude < 0.01f ? Vector3.down : d.normalized;
        }

        public float GravityStrength()
        {
            if (world == null) return gravity;
            float r = (transform.position - world.Center).magnitude;
            return gravity * Mathf.Clamp01(r / 6f); // fades out near the very centre
        }

        public void Teleport(Vector3 pos, Vector3 up)
        {
            _rb.position = pos;
            transform.position = pos;
            Up = up.normalized;
            var fwd = Vector3.ProjectOnPlane(transform.forward, Up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(Vector3.forward, Up);
            _rb.rotation = Quaternion.LookRotation(fwd.normalized, Up);
            _rb.linearVelocity = Vector3.zero;
            _lastPos = pos;
        }

        public void StartBungee(Vector3 target, System.Action arrived)
        {
            Bungeeing = true;
            _bungeeTarget = target;
            _bungeeArrived = arrived;
            _rb.isKinematic = true;
            _col.enabled = false;
        }

        public void StopBungee()
        {
            if (!Bungeeing) return;
            Bungeeing = false;
            _rb.isKinematic = false;
            _col.enabled = true;
            _rb.linearVelocity = Vector3.zero;
        }

        public void TickBungee(float speed, float dt)
        {
            if (!Bungeeing) return;
            var p = transform.position;
            var to = _bungeeTarget - p;
            float step = speed * dt;
            if (to.magnitude <= step)
            {
                transform.position = _bungeeTarget;
                _rb.position = _bungeeTarget;
                StopBungee();
                _bungeeArrived?.Invoke();
                return;
            }
            var np = p + to.normalized * step;
            DistanceTravelled += step;
            _rb.MovePosition(np);
            transform.position = np;
            Up = -GravityDir();
            var fwd = Vector3.ProjectOnPlane(to, Up);
            if (fwd.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(fwd.normalized, Up);
        }

        void FixedUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("PipController.FixedUpdate");
            if (Bungeeing || _rb.isKinematic) return;
            float dt = Time.fixedDeltaTime;
            var gDir = GravityDir();
            float g = GravityStrength();
            Up = Vector3.Slerp(Up, -gDir, 1f - Mathf.Exp(-10f * dt)).normalized;

            // ground probe
            var origin = _rb.position + Up * (_col.radius + 0.05f);
            Grounded = Physics.SphereCast(origin, _col.radius * 0.9f, -Up, out var hit, 0.22f, groundMask, QueryTriggerInteraction.Ignore);
            GroundNormal = Grounded ? hit.normal : Up;
            if (Grounded) { _jumpGrace = 0.12f; AirborneTime = 0; }
            else { _jumpGrace -= dt; AirborneTime += dt; }

            var v = _rb.linearVelocity;
            float vUp = Vector3.Dot(v, Up);
            var vPlanar = v - Up * vUp;

            // desired planar velocity from input, relative to camera yaw
            Vector3 wish = Vector3.zero;
            if (controlsEnabled && input != null && cameraTransform != null)
            {
                var camF = Vector3.ProjectOnPlane(cameraTransform.forward, Up).normalized;
                if (camF.sqrMagnitude < 0.001f) camF = Vector3.ProjectOnPlane(cameraTransform.up, Up).normalized;
                var camR = Vector3.Cross(Up, camF);
                wish = (camF * input.move.y + camR * input.move.x);
                if (wish.sqrMagnitude > 1) wish.Normalize();
            }
            PlanarMoveDir = wish;
            var target = wish * runSpeed * MoveMul;
            float accel = Grounded ? groundAccel : airAccel;
            vPlanar = Vector3.MoveTowards(vPlanar, target, accel * dt);
            if (Grounded && wish.sqrMagnitude < 0.01f) vPlanar *= Mathf.Exp(-12f * dt);

            // gravity
            vUp -= g * dt;
            if (Grounded && vUp < 0) vUp = Mathf.Max(vUp, -1f);

            // jump / jetpack
            Jetting = false;
            if (controlsEnabled && input != null)
            {
                if (input.jumpPressed && _jumpGrace > 0)
                {
                    vUp = jumpSpeed * Mathf.Sqrt(MoveMul);
                    _jumpGrace = 0;
                    _jetDelay = 0.25f;
                }
                _jetDelay -= dt;
                if (input.jump && !Grounded && _jetDelay <= 0 && Fuel > 0)
                {
                    Jetting = true;
                    vUp = Mathf.Min(vUp + (jetAccel + g) * dt, maxJetSpeed);
                    Fuel = Mathf.Max(0, Fuel - dt);
                }
            }
            if (Grounded && !Jetting) Fuel = Mathf.Min(FuelMax, Fuel + dt * FuelMax * 0.8f);

            _rb.linearVelocity = vPlanar + Up * vUp;

            // orientation: stand on the surface; face movement or aim
            Vector3 face;
            if (faceAim && cameraTransform != null)
            {
                face = Vector3.ProjectOnPlane(cameraTransform.forward, Up);
                // turn to the spot the tool is working (under the crosshair, ahead and to the right of Pip), not just
                // along the lens: from over the shoulder Pip then works three-quarters on, not a white back (eval18)
                if (!_rigLooked) { _rig = cameraTransform.GetComponent<ThirdPersonCamera>(); _rigLooked = true; }
                if (_rig && _rig.HasAimPoint)
                {
                    var to = Vector3.ProjectOnPlane(_rig.AimPoint - _rb.position, Up);
                    if (to.sqrMagnitude > 0.36f && face.sqrMagnitude > 1e-4f)
                        face = Vector3.RotateTowards(face.normalized, to.normalized, 40f * Mathf.Deg2Rad, 0f);
                }
            }
            else if (vPlanar.sqrMagnitude > 0.25f) face = vPlanar;
            else face = Vector3.ProjectOnPlane(transform.forward, Up);
            if (face.sqrMagnitude < 0.0001f) face = Vector3.ProjectOnPlane(transform.up, Up);
            var targetRot = Quaternion.LookRotation(face.normalized, Up);
            _rb.MoveRotation(Quaternion.Slerp(_rb.rotation, targetRot, 1f - Mathf.Exp(-14f * dt)));

            DistanceTravelled += (_rb.position - _lastPos).magnitude;
            _lastPos = _rb.position;
        }

        public void AddImpulse(Vector3 v) { if (!_rb.isKinematic) _rb.linearVelocity += v; }
    }
}
