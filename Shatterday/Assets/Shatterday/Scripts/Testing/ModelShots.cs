using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shatterday.Game;
using Shatterday.Visual;
using UnityEngine;

namespace Shatterday.Testing
{
    /// <summary>
    /// In-engine model check: spawns every registered model the way the game does (Mats.Spawn, so the toon materials
    /// are the real ones), lights it with the real sun and renders front, three-quarter and side views on one strip.
    ///   Shatterday.x86_64 -batchmode -shatterday-models &lt;outDir&gt;
    /// Writes &lt;name&gt;.png per model and models.json with the facts a picture can't show: renderers with missing
    /// or non-toon materials, sub-meshes without a material, empty meshes, the pivot's height above the model's
    /// base, the size, and whether a rigged model brought its animation.
    /// </summary>
    public class ModelShots : MonoBehaviour
    {
        const int W = 384, H = 384;
        string _out;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-shatterday-models");
            if (i < 0) return;
            var go = new GameObject("ModelShots");
            DontDestroyOnLoad(go);
            go.AddComponent<ModelShots>()._out = i + 1 < args.Length ? args[i + 1] : "models";
        }

        static void Log(string m) => Debug.Log("[SHATTERDAY] models: " + m);

        IEnumerator Start()
        {
            Directory.CreateDirectory(_out);
            while (GameRoot.I == null || GameRoot.I.World == null || !GameRoot.I.World.IsReady) yield return null;
            float end = Time.realtimeSinceStartup + 2f;
            while (Time.realtimeSinceStartup < end) yield return null;

            var sun = RenderSettings.sun ? RenderSettings.sun.transform.forward : new Vector3(-0.4f, -0.6f, 0.7f);
            var lit = Vector3.ProjectOnPlane(-sun, Vector3.up).normalized;
            var basePos = -lit * 4000f + Vector3.up * 300f;
            var json = new StringBuilder("[\n");
            var reg = AssetRegistry.Instance;
            int n = 0, bad = 0;
            foreach (var e in reg.models)
            {
                var go = Mats.Spawn(e.name);
                if (go == null) { Log("missing " + e.name); continue; }
                // face the model's +Z toward the lit side so "front" is the side the sun shows
                go.transform.SetPositionAndRotation(basePos, Quaternion.LookRotation(lit, Vector3.up));
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.Update(0f);
                yield return null;

                var issues = new List<string>();
                var b = new Bounds(basePos, Vector3.zero); bool any = false;
                int renderers = 0, tris = 0;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    renderers++;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                    var mats = r.sharedMaterials;
                    Mesh mesh = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null) { issues.Add($"{r.name}: no mesh"); continue; }
                    if (mesh.vertexCount == 0) issues.Add($"{r.name}: empty mesh");
                    for (int s = 0; s < mesh.subMeshCount; s++) tris += (int)mesh.GetIndexCount(s) / 3;
                    if (mats.Length < mesh.subMeshCount) issues.Add($"{r.name}: {mesh.subMeshCount} sub-meshes, {mats.Length} materials");
                    foreach (var m in mats)
                    {
                        if (m == null) issues.Add($"{r.name}: null material");
                        else if (m.shader == null || m.shader.name != "Shatterday/Toon") issues.Add($"{r.name}: shader {(m.shader ? m.shader.name : "none")}");
                    }
                }
                if (renderers == 0) issues.Add("no renderers");
                var anim = go.GetComponentInChildren<Animation>(true);
                var animator = go.GetComponentInChildren<Animator>(true);
                bool rigged = go.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
                int clips = anim != null ? anim.GetClipCount() : 0;
                if (rigged && clips == 0 && (animator == null || animator.runtimeAnimatorController == null)) issues.Add("rigged but no animation");
                float pivotAboveBase = basePos.y - b.min.y;
                var size = b.size;

                // three views: front (+Z, sun side), three-quarter, side; fit the largest dimension
                float fov = 26f;
                float radius = Mathf.Max(0.05f, b.extents.magnitude);
                float dist = radius / Mathf.Sin(fov * 0.5f * Mathf.Deg2Rad) * 1.05f;
                var fwd = go.transform.forward;
                var dirs = new[]
                {
                    fwd,
                    Quaternion.AngleAxis(-40f, Vector3.up) * fwd,
                    Quaternion.AngleAxis(-90f, Vector3.up) * fwd,
                };
                var strip = new Texture2D(W * dirs.Length, H, TextureFormat.RGB24, false);
                for (int v = 0; v < dirs.Length; v++)
                {
                    var d = (dirs[v] + Vector3.up * 0.32f).normalized;
                    var shot = Shoot(GameRoot.I.Cam, b.center + d * dist, b.center, fov);
                    strip.SetPixels(v * W, 0, W, H, shot.GetPixels());
                    Destroy(shot);
                }
                strip.Apply();
                File.WriteAllBytes(Path.Combine(_out, e.name + ".png"), strip.EncodeToPNG());
                Destroy(strip);
                Destroy(go);
                yield return null;

                if (issues.Count > 0) bad++;
                n++;
                json.Append(n > 1 ? ",\n" : "").Append("{\"name\":\"").Append(e.name).Append("\",\"renderers\":").Append(renderers)
                    .Append(",\"tris\":").Append(tris)
                    .Append(",\"size\":[").Append(F(size.x)).Append(',').Append(F(size.y)).Append(',').Append(F(size.z)).Append(']')
                    .Append(",\"pivotAboveBase\":").Append(F(pivotAboveBase))
                    .Append(",\"rigged\":").Append(rigged ? "true" : "false").Append(",\"clips\":").Append(clips)
                    .Append(",\"issues\":[");
                for (int k = 0; k < issues.Count; k++) json.Append(k > 0 ? "," : "").Append('"').Append(issues[k].Replace("\"", "'")).Append('"');
                json.Append("]}");
            }
            json.Append("\n]\n");
            File.WriteAllText(Path.Combine(_out, "models.json"), json.ToString());
            Log($"done: {n} models, {bad} with issues");
            Application.Quit(0);
        }

        static string F(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        static Texture2D Shoot(Camera cam, Vector3 pos, Vector3 look, float fov)
        {
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var p0 = cam.transform.position; var r0 = cam.transform.rotation; float f0 = cam.fieldOfView;
            var cf = cam.clearFlags; var bc = cam.backgroundColor; var tt = cam.targetTexture;
            float near = cam.nearClipPlane, far = cam.farClipPlane;
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.02f; cam.farClipPlane = Mathf.Max(far, 6000f);
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.2f, 0.22f, 0.28f);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = tt;
            cam.transform.SetPositionAndRotation(p0, r0); cam.fieldOfView = f0; cam.clearFlags = cf; cam.backgroundColor = bc;
            cam.nearClipPlane = near; cam.farClipPlane = far;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            rt.Release(); Destroy(rt);
            return tex;
        }
    }
}
