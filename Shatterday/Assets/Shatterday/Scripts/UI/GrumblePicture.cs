using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.Visual;
using Shatterday.Voxel;
using UnityEngine;
using UnityEngine.UIElements;
using static Shatterday.UI.UIKit;

namespace Shatterday.UI
{
    /// <summary>
    /// The shift report's before/after picture of the Big Grumble (pass 85): its outline as the hub sees it on day 1,
    /// and tonight, with the chunks knocked off so far missing, the chunk today's crack breaks off at dawn glowing as it
    /// comes loose, and the craters the digging made. "The 14-crack meter is the only proxy for the game's headline
    /// goal… Add a before/after silhouette to the shift report" (eval18).
    /// Self-contained and in the panel's flow (no absolute positioning), one fixed-height row.
    /// </summary>
    public sealed class GrumblePicture : VisualElement
    {
        const float H = 150f;
        static readonly Color Rock = new Color(0.93f, 0.73f, 0.6f), RockEdge = new Color(0.55f, 0.36f, 0.36f);
        static readonly Color Ghost = new Color(0.96f, 0.94f, 0.89f, 0.75f), Amber = new Color(1f, 0.62f, 0.2f), AmberHot = new Color(1f, 0.86f, 0.45f);
        static readonly Color Ink = new Color(0.2f, 0.1f, 0.15f), Iris = new Color(0.15f, 0.82f, 0.82f);
        static readonly Color Gone = new Color(0.42f, 0.33f, 0.58f, 0.75f);

        readonly GrumbleBites.ViewData _v;
        float[] _after;
        readonly List<List<Vector2>> _chunks = new List<List<Vector2>>();

        /// <summary>Adds the picture to <paramref name="parent"/>, or nothing if the rock isn't ready.</summary>
        public static GrumblePicture Add(VisualElement parent, VoxelWorld world, GameSession s)
        {
            var v = GrumbleBites.View(world, s);
            if (v == null) return null;
            var p = new GrumblePicture(v, s);
            parent.Add(p);
            return p;
        }

        GrumblePicture(GrumbleBites.ViewData v, GameSession s)
        {
            _v = v;
            name = "GrumblePicture";
            pickingMode = PickingMode.Ignore;
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.flexShrink = 0;
            style.height = H;
            style.marginTop = 2; style.marginBottom = 6;
            style.paddingLeft = 14; style.paddingRight = 18;
            style.backgroundColor = new Color(0.25f, 0.2f, 0.38f, 0.95f);
            Round(this, 14);
            Cut();

            Panel("DAY 1", false);
            var arrow = Text("→", null, this, true);
            arrow.style.fontSize = 34; arrow.style.color = Ghost; arrow.style.marginLeft = 2; arrow.style.marginRight = 2;
            Panel("TONIGHT", true);

            var col = El(null, this);
            col.style.flexGrow = 1; col.style.flexShrink = 1; col.style.marginLeft = 18; col.style.justifyContent = Justify.Center;
            // one story, in cracks (pass 96): every crack knocks a chunk off the rim the next morning. The heading said
            // "A chunk breaks off at dawn!" over "No chunks knocked off it so far", and "5 of 14 cracks" sat beside
            // "4 chunks knocked off" (eval19)
            string head, body;
            int taken = v.bitesTaken, pending = v.bitesPending, cracks = taken + pending;
            int total = GrumbleCracks.Thresholds.Length;
            if (pending > 0)
            {
                head = pending == 1 ? $"Crack {cracks}! A chunk breaks off at dawn" : $"Cracks {taken + 1}-{cracks}! {pending} chunks break off at dawn";
                body = $"Every crack knocks a chunk off the Grumble's rim. Look up through the Turnip's dome in the morning. ({cracks} of {total} cracks)";
            }
            else if (v.next.Count > 0)
            {
                // the whole goal first, the next crack under it ("Crack 4: 70% of the way" read as 70% of the Grumble, pass 103)
                head = $"{cracks} of {total} cracks · the next is {v.nextProgress * 100f:0}% dug";
                body = cracks == 0 ? "Dig, and the Grumble cracks: every crack knocks a chunk off its rim."
                    : $"{cracks} of {total} cracks so far, each a chunk off the rim. The next one breaks off the dotted ring.";
            }
            else
            {
                head = "Every crack is open!";
                body = $"All {total} chunks are off. Keep digging the Grumble down to a pebble.";
            }
            var h = Text(head, null, col, true);
            h.style.fontSize = 24; h.style.color = new Color(1f, 0.79f, 0.24f); h.style.whiteSpace = WhiteSpace.Normal;
            var b = Text(body, null, col);
            b.style.fontSize = 17; b.style.color = new Color(0.96f, 0.94f, 0.89f, 0.85f); b.style.whiteSpace = WhiteSpace.Normal; b.style.marginTop = 4;
        }

        static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        void Panel(string label, bool tonight)
        {
            var box = El(null, this);
            box.style.width = 176; box.style.height = H - 8; box.style.flexShrink = 0;
            box.style.backgroundColor = new Color(0.1f, 0.08f, 0.2f, 0.9f);
            box.style.overflow = Overflow.Hidden;
            Round(box, 10);
            var canvas = El(null, box);
            canvas.style.flexGrow = 1;
            canvas.generateVisualContent += ctx => Draw(ctx, canvas.contentRect, tonight);
            var l = Text(label, null, box, true);
            l.style.position = Position.Absolute; l.style.left = 8; l.style.top = 4;
            l.style.fontSize = 14; l.style.color = tonight ? new Color(1f, 0.79f, 0.24f) : Ghost;
            l.style.letterSpacing = 1.5f;
        }

        /// <summary>The outline after the pending bites, and the pieces they break off (in the picture's tan units).</summary>
        void Cut()
        {
            int n = _v.now.Length;
            _after = (float[])_v.now.Clone();
            var circles = _v.pending.Count > 0 ? _v.pending : null;
            if (circles == null) return;
            var inner = new float[n];
            for (int k = 0; k < n; k++)
            {
                float a = k * Mathf.PI * 2f / n;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                float rho = _v.now[k], cut = rho;
                foreach (var c in circles)
                {
                    var cc = new Vector2(c.x, c.y);
                    float dc = Vector2.Dot(dir, cc), disc = dc * dc - cc.sqrMagnitude + c.z * c.z;
                    if (disc < 0f) continue;
                    float sq = Mathf.Sqrt(disc), t0 = dc - sq, t1 = dc + sq;
                    // the sphere covers the rim here: the outline falls back to where the sphere begins
                    if (t0 < rho && t1 > rho * 0.97f) cut = Mathf.Min(cut, Mathf.Max(t0, rho * 0.45f));
                }
                inner[k] = cut;
                _after[k] = cut;
            }
            // contiguous runs where the rim was cut away are the chunks
            int start = -1;
            for (int k = 0; k <= n; k++)
            {
                bool cutHere = k < n && inner[k] < _v.now[k] - 1e-4f;
                if (cutHere && start < 0) start = k;
                if (!cutHere && start >= 0)
                {
                    int a0 = Mathf.Max(0, start - 1), a1 = Mathf.Min(n - 1, k);
                    var poly = new List<Vector2>();
                    for (int j = a0; j <= a1; j++) poly.Add(Polar(j, _v.now[j]));
                    for (int j = a1; j >= a0; j--) poly.Add(Polar(j, inner[j]));
                    _chunks.Add(poly);
                    start = -1;
                }
            }
        }

        Vector2 Polar(int k, float rho)
        {
            float a = k * Mathf.PI * 2f / _v.now.Length;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rho;
        }

        void Draw(MeshGenerationContext ctx, Rect r, bool tonight)
        {
            if (r.width < 4f || r.height < 4f) return;
            var p = ctx.painter2D;
            float maxR = 0f;
            foreach (var x in _v.day1) maxR = Mathf.Max(maxR, x);
            if (maxR <= 0f) return;
            // a little low in the box: the label sits top left, and the crown points up
            // (room round the rim for the chunk pushed out of its notch: at full size it ran over the label)
            var c = new Vector2(r.x + r.width * 0.5f, r.y + r.height * 0.58f);
            float s = (Mathf.Min(r.width, r.height) * 0.5f - 8f) / (maxR * 1.16f);
            Vector2 Px(Vector2 q) => new Vector2(c.x + q.x * s, c.y - q.y * s);

            float[] shape = tonight ? _after : _v.day1;
            p.lineJoin = LineJoin.Round;
            if (tonight)
            {
                // the rock gone since day 1, as a shadow behind tonight's: every chunk knocked off shows as a bite
                p.fillColor = Gone;
                p.BeginPath();
                for (int k = 0; k < _v.day1.Length; k++)
                {
                    var q = Px(Polar(k, _v.day1[k]));
                    if (k == 0) p.MoveTo(q); else p.LineTo(q);
                }
                p.ClosePath();
                p.Fill();
            }
            // the rock
            p.fillColor = Rock;
            p.strokeColor = RockEdge;
            p.lineWidth = 2f;
            p.BeginPath();
            for (int k = 0; k < shape.Length; k++)
            {
                var q = Px(Polar(k, shape[k]));
                if (k == 0) p.MoveTo(q); else p.LineTo(q);
            }
            p.ClosePath();
            p.Fill();
            p.Stroke();

            if (tonight)
            {
                // the dig craters, drawn big
                foreach (var sc in _v.scars)
                {
                    var q = Px(new Vector2(sc.x, sc.y));
                    float rad = Mathf.Clamp(sc.z * s, 2.5f, 12f);
                    p.fillColor = new Color(0.98f, 0.86f, 0.76f);
                    p.BeginPath(); p.Arc(q, rad * 1.25f, 0f, 360f); p.Fill();
                    p.fillColor = new Color(0.5f, 0.38f, 0.54f);
                    p.BeginPath(); p.Arc(q, rad, 0f, 360f); p.Fill();
                }
                // day 1's rim, dashed, so every chunk gone shows as a gap
                p.strokeColor = Ghost;
                p.lineWidth = 1.6f;
                int n = _v.day1.Length;
                for (int k = 0; k < n; k += 2)
                {
                    var a = Px(Polar(k, _v.day1[k]));
                    var b = Px(Polar((k + 1) % n, _v.day1[(k + 1) % n]));
                    p.BeginPath(); p.MoveTo(a); p.LineTo(b); p.Stroke();
                }
            }
            Eyes(p, Px, s);

            if (tonight)
            {
                // the chunk breaking off: pushed out of its notch, glowing where it broke
                foreach (var poly in _chunks)
                {
                    var mid = Vector2.zero;
                    foreach (var q in poly) mid += q;
                    mid /= poly.Count;
                    var push = mid.normalized * (5f / s) + mid.normalized * mid.magnitude * 0.08f;
                    p.fillColor = Amber;
                    p.strokeColor = AmberHot;
                    p.lineWidth = 2.5f;
                    p.BeginPath();
                    for (int j = 0; j < poly.Count; j++)
                    {
                        var q = Px(poly[j] + push);
                        if (j == 0) p.MoveTo(q); else p.LineTo(q);
                    }
                    p.ClosePath();
                    p.Fill();
                    p.Stroke();
                }
                // no chunk tonight: the next one's crack line, dotted, so you can see where it will come from
                if (_chunks.Count == 0 && _v.next.Count > 0)
                {
                    var nc = _v.next[0];
                    var q = Px(new Vector2(nc.x, nc.y));
                    float rad = nc.z * s;
                    p.strokeColor = new Color(Amber.r, Amber.g, Amber.b, 0.9f);
                    p.lineWidth = 2f;
                    int segs = 16;
                    int lit = Mathf.Clamp(Mathf.RoundToInt(segs * Mathf.Max(0.12f, _v.nextProgress)), 1, segs);
                    for (int i = 0; i < segs; i += 1)
                    {
                        if (i % 2 == 1 && i >= lit) continue;   // dotted ahead, solid as far as the crack has run
                        float a0 = i * 360f / segs, a1 = a0 + 360f / segs * (i < lit ? 1f : 0.5f);
                        p.BeginPath(); p.Arc(q, rad, a0, a1); p.Stroke();
                    }
                }
            }
        }

        void Eyes(Painter2D p, System.Func<Vector2, Vector2> px, float s)
        {
            foreach (var e in _v.eyes)
            {
                var q = px(e);
                float rad = Mathf.Clamp(5.5f / 140f * s, 3f, 7f);
                p.fillColor = new Color(0.97f, 0.94f, 0.86f);
                p.BeginPath(); p.Arc(q, rad, 0f, 360f); p.Fill();
                p.fillColor = Iris;
                p.BeginPath(); p.Arc(q, rad * 0.62f, 0f, 360f); p.Fill();
                p.fillColor = Ink;
                p.BeginPath(); p.Arc(q, rad * 0.3f, 0f, 360f); p.Fill();
            }
        }
    }
}
