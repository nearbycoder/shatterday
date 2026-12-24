using System.Collections;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// A browser compiles a shader the first time something is drawn with it, up to a third of a second each. The title
    /// screen draws with nearly all of them, but its asteroid is too far off for shadows, so the lit shaders came again,
    /// in their near-shadow forms, on the first frame of the hub. This draws them once behind the loading screen:
    /// four small cubes, close enough to the camera to cast and catch shadows. (A bot's day compiles nothing after that.)
    /// </summary>
    public static class ShaderWarmth
    {
        static readonly (string shader, string keyword)[] Lit =
        {
            ("Shatterday/Toon", null), ("Shatterday/Toon", "_VERTEX_COLOR"), ("Shatterday/HubArt", null), ("Shatterday/HubArt", "_SDF"),
        };

        public static IEnumerator Run()
        {
            var cam = Camera.main;
            if (!cam) yield break;
            float t0 = Time.realtimeSinceStartup;
            var shown = new GameObject("Shader warmth").transform;
            shown.SetParent(cam.transform, false);
            for (int i = 0; i < Lit.Length; i++)
            {
                var shader = Shader.Find(Lit[i].shader);
                if (!shader) continue;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(cube.GetComponent<Collider>());
                cube.transform.SetParent(shown, false);
                cube.transform.localPosition = new Vector3((i - 1.5f) * 0.3f, 0f, 4f);
                cube.transform.localScale = Vector3.one * 0.2f;
                var m = new Material(shader);
                if (Lit[i].keyword != null) m.EnableKeyword(Lit[i].keyword);
                cube.GetComponent<Renderer>().sharedMaterial = m;
            }
            yield return null; yield return null;
            foreach (var r in shown.GetComponentsInChildren<Renderer>()) Object.Destroy(r.sharedMaterial);
            Object.Destroy(shown.gameObject);
            Debug.Log($"[SHATTERDAY] shaders warmed in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
        }
    }
}
