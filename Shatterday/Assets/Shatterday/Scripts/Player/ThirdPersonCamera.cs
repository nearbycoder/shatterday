using UnityEngine;

namespace Shatterday.Player
{
    /// <summary>
    /// Over-the-shoulder orbit camera that keeps its yaw frame glued to the player's
    /// local "up" (radial gravity) and pulls in when terrain is in the way.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        public PipController target;
        public PlayerInput input;
        public float distance = 4.2f;
        public float minDistance = 0.6f;
        public float shoulder = 0.55f;
        public float pivotHeight = 1.25f;
        public float minPitch = -70f, maxPitch = 72f;
        public float collisionRadius = 0.25f;
        public LayerMask collisionMask = ~0;
        public bool controlsEnabled = true;
        [Tooltip("In tunnels, keep the camera at least this far back and dissolve the rock in between (Toon _Cutaway).")]
        public float cutawayDistance = 2.7f;
        public bool allowCutaway = true;
        public bool CutawayActive => _cutBlend > 0.05f;
        float _cutBlend;
        static readonly int CutCamId = Shader.PropertyToID("_CutCam"), CutPipId = Shader.PropertyToID("_CutPip");

        public const float DefaultPitch = 15f;
        public float Pitch { get; private set; } = DefaultPitch;
        Vector3 _forward = Vector3.forward;  // tangent-plane forward, parallel-transported with Up
        Vector3 _prevUp = Vector3.up;
        float _currentDist;
        Vector3 _shakeOffset;
        float _shake;

        public void SnapBehind()
        {
            if (!target) return;
            var up = target.Up;
            _forward = Vector3.ProjectOnPlane(target.transform.forward, up).normalized;
            if (_forward.sqrMagnitude < 0.01f) _forward = Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
            _prevUp = up;
            Pitch = DefaultPitch;
            _currentDist = distance;
            LateUpdate();
        }

        public void Shake(float amount)
        {
            if (!Shatterday.Core.Settings.Current.cameraShake) return;
            _shake = Mathf.Max(_shake, amount);
        }

        void LateUpdate()
        {
            if (!target) return;
            float dt = Time.unscaledDeltaTime;
            var up = target.Up;

            // parallel transport forward when up changes
            var rot = Quaternion.FromToRotation(_prevUp, up);
            _forward = Vector3.ProjectOnPlane(rot * _forward, up).normalized;
            if (_forward.sqrMagnitude < 0.01f) _forward = Vector3.ProjectOnPlane(target.transform.forward, up).normalized;
            _prevUp = up;

            if (controlsEnabled && input != null)
            {
                _forward = Quaternion.AngleAxis(input.look.x, up) * _forward;
                Pitch = Mathf.Clamp(Pitch - input.look.y, minPitch, maxPitch);
            }

            var right = Vector3.Cross(up, _forward);
            var look = Quaternion.AngleAxis(Pitch, right) * _forward;
            var pivot = target.transform.position + up * pivotHeight;
            var shoulderOffset = right * shoulder;
            var desired = pivot + shoulderOffset - look * distance;

            // collision pull-in (sphere cast from pivot toward desired camera spot)
            var castStart = pivot;
            var dir = desired - castStart;
            float want = dir.magnitude;
            float dist = want;
            bool cut = false;
            if (Physics.SphereCast(castStart, collisionRadius, dir.normalized, out var hit, want, collisionMask, QueryTriggerInteraction.Ignore))
            {
                dist = Mathf.Max(minDistance, hit.distance - 0.05f);
                // rock in the way (not the Teacup or a prop): stay back and cut a window through it instead
                if (allowCutaway && hit.collider.GetComponentInParent<Shatterday.Voxel.VoxelWorld>() != null)
                {
                    float cd = Mathf.Min(want, cutawayDistance);
                    if (cd > dist) { dist = cd; cut = true; }
                }
            }
            _cutBlend = Mathf.MoveTowards(_cutBlend, cut ? 1f : 0f, dt * (cut ? 5f : 2.5f));
            _currentDist = dist < _currentDist ? dist : Mathf.Lerp(_currentDist, dist, 1f - Mathf.Exp(-6f * dt));
            var pos = castStart + dir.normalized * _currentDist;

            // shake
            if (_shake > 0.001f)
            {
                _shakeOffset = Random.insideUnitSphere * _shake * 0.25f;
                _shake = Mathf.MoveTowards(_shake, 0, dt * 2.5f);
            }
            else _shakeOffset = Vector3.zero;

            transform.position = pos + _shakeOffset;
            transform.rotation = Quaternion.LookRotation(look, up);

            Shader.SetGlobalVector(CutCamId, new Vector4(transform.position.x, transform.position.y, transform.position.z, _cutBlend));
            Shader.SetGlobalVector(CutPipId, new Vector4(pivot.x, pivot.y, pivot.z, 1.35f));
        }

        void OnDisable()
        {
            _cutBlend = 0f;
            Shader.SetGlobalVector(CutCamId, Vector4.zero);
        }

        /// <summary>True when the camera is so close that Pip should fade out.</summary>
        public bool TooClose => _currentDist < 1.4f;
    }
}
