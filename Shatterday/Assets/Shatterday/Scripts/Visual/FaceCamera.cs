using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>Keeps a flat billboard (a glow, a halo) turned toward the main camera.</summary>
    public class FaceCamera : MonoBehaviour
    {
        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("FaceCamera.LateUpdate");
            var cam = Camera.main;
            if (!cam) return;
            var d = transform.position - cam.transform.position;
            if (d.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(d, cam.transform.up);
        }
    }
}
