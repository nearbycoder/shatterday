using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>Primitive stand-ins used until (or if) the Sculta/BoneDry models are available.</summary>
    public static class Placeholders
    {
        public static readonly Color Cream = new Color32(246, 241, 227, 255);
        public static readonly Color Tangerine = new Color32(255, 122, 47, 255);
        public static readonly Color Teal = new Color32(36, 198, 183, 255);
        public static readonly Color Fur = new Color32(214, 186, 150, 255);
        public static readonly Color Plum = new Color32(141, 110, 168, 255);
        public static readonly Color Leaf = new Color32(56, 184, 137, 255);

        public static GameObject Prim(PrimitiveType t, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default)
        {
            var g = GameObject.CreatePrimitive(t);
            Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            g.transform.localEulerAngles = euler;
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        public static GameObject Pip(Transform parent)
        {
            var root = new GameObject("PipPlaceholder");
            root.transform.SetParent(parent, false);
            var suit = Mats.Toon(Cream);
            var orange = Mats.Toon(Tangerine);
            var teal = Mats.Toon(Teal);
            var fur = Mats.Toon(Fur);
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 0.42f, 0), new Vector3(0.72f, 0.66f, 0.66f), suit);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.66f, 0), new Vector3(0.5f, 0.04f, 0.5f), teal);
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 0.88f, 0.02f), new Vector3(0.5f, 0.46f, 0.46f), fur);
            var helmet = Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 0.88f, 0.02f), new Vector3(0.62f, 0.6f, 0.6f), Mats.Toon(new Color(0.8f, 0.95f, 1f), null, 0.28f));
            helmet.name = "Helmet";
            var eyeM = Mats.Toon(new Color(0.12f, 0.1f, 0.14f));
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(-0.09f, 0.92f, 0.22f), Vector3.one * 0.08f, eyeM);
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(0.09f, 0.92f, 0.22f), Vector3.one * 0.08f, eyeM);
            for (int s = -1; s <= 1; s += 2)
            {
                var ear = new GameObject(s < 0 ? "Ear_L" : "Ear_R").transform;
                ear.SetParent(root.transform, false);
                ear.localPosition = new Vector3(0.13f * s, 1.1f, -0.02f);
                ear.localEulerAngles = new Vector3(-8, 0, -12 * s);
                Prim(PrimitiveType.Capsule, ear, new Vector3(0, 0.26f, 0), new Vector3(0.12f, 0.28f, 0.1f), suit);
                Prim(PrimitiveType.Sphere, ear, new Vector3(0, 0.52f, 0), new Vector3(0.14f, 0.12f, 0.12f), orange);
                ear.gameObject.AddComponent<EarWobble>();
                // arms & legs
                Prim(PrimitiveType.Capsule, root.transform, new Vector3(0.38f * s, 0.45f, 0.05f), new Vector3(0.16f, 0.16f, 0.16f), suit, new Vector3(0, 0, 60 * s));
                Prim(PrimitiveType.Sphere, root.transform, new Vector3(0.5f * s, 0.38f, 0.1f), Vector3.one * 0.14f, orange);
                Prim(PrimitiveType.Capsule, root.transform, new Vector3(0.16f * s, 0.1f, 0), new Vector3(0.2f, 0.12f, 0.2f), orange);
            }
            Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.5f, -0.33f), new Vector3(0.38f, 0.42f, 0.18f), orange);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.55f, -0.44f), new Vector3(0.18f, 0.18f, 0.18f), teal, new Vector3(0, 0, 0));
            return root;
        }

        public static GameObject Tool(string id, Transform parent, out Transform muzzle)
        {
            var root = new GameObject("Tool_" + id);
            root.transform.SetParent(parent, false);
            var body = Mats.Toon(Cream);
            var orange = Mats.Toon(Tangerine);
            var glow = Mats.Toon(Teal, Teal * 2f);
            Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0, 0.15f), new Vector3(0.12f, 0.14f, 0.36f), body);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0, 0.38f), new Vector3(0.1f, 0.08f, 0.1f), orange, new Vector3(90, 0, 0));
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 0, 0.47f), Vector3.one * 0.08f, glow);
            muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(root.transform, false);
            muzzle.localPosition = new Vector3(0, 0, 0.5f);
            return root;
        }

        public static GameObject Teacup(Transform parent)
        {
            var root = new GameObject("TeacupPlaceholder");
            root.transform.SetParent(parent, false);
            var cream = Mats.Toon(Cream);
            var orange = Mats.Toon(Tangerine);
            var teal = Mats.Toon(Teal, Teal * 0.6f);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.25f, 0), new Vector3(4.2f, 0.12f, 4.2f), cream);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 1.4f, 0), new Vector3(2.8f, 1.05f, 2.8f), cream);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 2.45f, 0), new Vector3(2.9f, 0.08f, 2.9f), orange);
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 2.5f, 0), new Vector3(2.4f, 1.0f, 2.4f), teal);
            var handle = Prim(PrimitiveType.Capsule, root.transform, new Vector3(1.7f, 1.5f, 0), new Vector3(0.35f, 0.6f, 0.35f), orange);
            handle.name = "Handle";
            Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 1.0f, 1.42f), new Vector3(0.9f, 1.4f, 0.1f), orange);
            for (int i = 0; i < 3; i++)
            {
                float a = i * 120f * Mathf.Deg2Rad;
                Prim(PrimitiveType.Cylinder, root.transform, new Vector3(Mathf.Sin(a) * 1.9f, 0.1f, Mathf.Cos(a) * 1.9f), new Vector3(0.16f, 0.3f, 0.16f), orange);
            }
            return root;
        }

        public static GameObject Beacon(Transform parent)
        {
            var root = new GameObject("BeaconPlaceholder");
            root.transform.SetParent(parent, false);
            Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 3f, 0), new Vector3(0.12f, 3f, 0.12f), Mats.Toon(Cream));
            Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 6.2f, 0), Vector3.one * 0.6f, Mats.Toon(Teal, Teal * 3f));
            return root;
        }

        public static GameObject OreChunk(Color c, Transform parent)
        {
            var g = Prim(PrimitiveType.Cube, parent, Vector3.zero, Vector3.one * 0.18f, Mats.Toon(c, c * 1.2f), new Vector3(30, 45, 10));
            return g;
        }
    }

    /// <summary>Simple secondary-motion wobble for placeholder ears.</summary>
    public class EarWobble : MonoBehaviour
    {
        Quaternion _rest;
        Vector3 _lastPos;
        Vector3 _vel;
        Vector3 _offset;
        void Start() { _rest = transform.localRotation; _lastPos = transform.position; }
        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("Placeholders.LateUpdate");
            var p = transform.position;
            var move = (p - _lastPos) / Mathf.Max(Time.deltaTime, 0.0001f);
            _lastPos = p;
            var local = transform.parent ? transform.parent.InverseTransformDirection(move) : move;
            _vel += (-_offset * 60f - _vel * 7f) * Time.deltaTime;
            _vel += new Vector3(local.z, 0, -local.x) * 0.9f * Time.deltaTime * 60f;
            _offset += _vel * Time.deltaTime;
            _offset = Vector3.ClampMagnitude(_offset, 35f);
            transform.localRotation = _rest * Quaternion.Euler(_offset.x, 0, _offset.z);
        }
    }
}
