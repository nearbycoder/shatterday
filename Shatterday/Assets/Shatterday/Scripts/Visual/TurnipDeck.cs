using System.Collections.Generic;
using Shatterday.Core;
using UnityEngine;

namespace Shatterday.Visual
{
    /// <summary>
    /// Installed Garden Deck cannons, mounted on the Turnip's DeckMount_* locators and scaled up so
    /// they read from the asteroid. Automation asks for a muzzle when a slot fires: the gun swings
    /// onto the target, kicks back and flashes.
    /// </summary>
    public class TurnipDeck : MonoBehaviour
    {
        const float GunSize = 7f;   // longest side in metres (the real models are ~2 m)

        class Gun
        {
            public string id;
            public Transform root, turret, barrel, muzzle;
            public Vector3 barrelRest;
            public float kick;
            public Vector3 aim;
            public float aimHold;
            public float phase;
        }

        public GameSession session;
        public Vector3 asteroidCenter;
        readonly List<Transform> _mounts = new List<Transform>();
        readonly List<Gun> _guns = new List<Gun>();

        public static TurnipDeck Create(Transform turnip, GameSession session, Vector3 asteroidCenter)
        {
            var d = turnip.gameObject.AddComponent<TurnipDeck>();
            d.session = session;
            d.asteroidCenter = asteroidCenter;
            d.FindMounts();
            return d;
        }

        void FindMounts()
        {
            for (int i = 0; i < 4; i++)
            {
                var m = PipVisual.FindDeep(transform, "DeckMount_" + i);
                if (m) _mounts.Add(m);
            }
            if (_mounts.Count == 0)
            {
                // placeholder station: ring of mounts around the equator
                for (int i = 0; i < 4; i++)
                {
                    var t = new GameObject("DeckMount_" + i).transform;
                    t.SetParent(transform, false);
                    float a = i * 90f + 45f;
                    t.localPosition = Quaternion.Euler(0, a, 0) * new Vector3(0, 2f, 11f);
                    t.localRotation = Quaternion.identity;
                    _mounts.Add(t);
                }
            }
            // slots 5 and 6 sit between the authored mounts
            int authored = _mounts.Count;
            for (int i = 0; i < 2 && authored > 1; i++)
            {
                var a = _mounts[i * 2 % authored];
                var b = _mounts[(i * 2 + 1) % authored];
                var t = new GameObject("DeckMount_extra" + i).transform;
                t.SetParent(transform, false);
                var mid = (a.position + b.position) * 0.5f;
                var outward = Vector3.ProjectOnPlane(mid - transform.position, transform.up);
                t.position = transform.position + Vector3.Project(mid - transform.position, transform.up) + outward.normalized * Mathf.Max(outward.magnitude, (a.position - transform.position).magnitude * 0.9f);
                t.rotation = Quaternion.Slerp(a.rotation, b.rotation, 0.5f);
                _mounts.Add(t);
            }
        }

        /// <summary>Spawn/remove gun models to match the installed slots.</summary>
        public void Sync()
        {
            if (session?.S == null) return;
            var slots = session.S.slots;
            for (int i = 0; i < Mathf.Max(slots.Count, _guns.Count); i++)
            {
                string id = i < slots.Count ? slots[i] : "";
                while (_guns.Count <= i) _guns.Add(null);
                var g = _guns[i];
                if (g != null && g.id == id) continue;
                if (g != null && g.root) Destroy(g.root.gameObject);
                _guns[i] = null;
                if (string.IsNullOrEmpty(id) || i >= _mounts.Count) continue;
                _guns[i] = SpawnGun(id, _mounts[i]);
            }
        }

        static string ModelName(string id)
        {
            var parts = id.Split('_');
            for (int i = 0; i < parts.Length; i++) if (parts[i].Length > 0) parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
            return string.Concat(parts);
        }

        Gun SpawnGun(string id, Transform mount)
        {
            var go = Mats.Spawn(ModelName(id), mount);
            if (go == null) return null;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            PipVisual.FitLongest(go.transform, GunSize / Mathf.Max(0.001f, mount.lossyScale.x));
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            var anim = go.GetComponentInChildren<Animation>();
            if (anim) anim.Stop();
            var g = new Gun
            {
                id = id,
                root = go.transform,
                turret = PipVisual.FindDeep(go.transform, "Turret"),
                barrel = PipVisual.FindDeep(go.transform, "Barrel"),
                muzzle = PipVisual.FindDeep(go.transform, "Muzzle"),
            };
            if (g.barrel) g.barrelRest = g.barrel.localPosition;
            var b = PipVisual.LocalBounds(go.transform);
            Debug.Log($"[SHATTERDAY] deck: {id} on {mount.name} at {mount.position} (station {transform.position}), size {b.size * go.transform.lossyScale.x}");
            g.aim = (asteroidCenter - go.transform.position).normalized;
            g.phase = Random.Range(0f, 10f);
            return g;
        }

        /// <summary>Swing slot's gun to the target, kick it, and return where the shot leaves from.</summary>
        public Vector3 FireFrom(int slot, Vector3 target, Color flash)
        {
            var g = slot < _guns.Count ? _guns[slot] : null;
            if (g == null || !g.root) return transform.position + Random.insideUnitSphere * 4f;
            g.aim = (target - g.root.position).normalized;
            g.aimHold = 1.2f;
            Aim(g, 1f);
            g.kick = 1f;
            var from = g.muzzle ? g.muzzle.position : g.root.position;
            FX.Flash(from, flash, 2.6f, 0.18f);
            return from;
        }

        void Aim(Gun g, float t)
        {
            var up = g.root.parent ? g.root.parent.up : Vector3.up;
            var flat = Vector3.ProjectOnPlane(g.aim, up);
            if (flat.sqrMagnitude < 1e-4f) flat = g.root.forward;
            if (g.turret) g.turret.rotation = Quaternion.Slerp(g.turret.rotation, Quaternion.LookRotation(flat.normalized, up), t);
            if (g.barrel)
            {
                var bu = g.turret ? g.turret.up : up;
                g.barrel.rotation = Quaternion.Slerp(g.barrel.rotation, Quaternion.LookRotation(g.aim, bu), t);
            }
        }

        void LateUpdate()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("TurnipDeck.LateUpdate");
            float dt = Time.deltaTime;
            foreach (var g in _guns)
            {
                if (g == null || !g.root) continue;
                if (g.aimHold > 0) g.aimHold -= dt;
                else
                {
                    // idle: lazily scan across the Grumble
                    var c = asteroidCenter + new Vector3(Mathf.Sin(Time.time * 0.31f + g.phase), Mathf.Sin(Time.time * 0.23f), Mathf.Cos(Time.time * 0.27f)) * 30f;
                    g.aim = Vector3.Slerp(g.aim, (c - g.root.position).normalized, dt * 0.5f);
                }
                Aim(g, 1f - Mathf.Exp(-10f * dt));
                if (g.barrel)
                {
                    g.kick = Mathf.MoveTowards(g.kick, 0f, dt * 4f);
                    g.barrel.localPosition = g.barrelRest - Vector3.forward * (g.kick * g.kick * 0.35f);
                }
            }
        }
    }
}
