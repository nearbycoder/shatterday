using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shatterday.Testing
{
    /// <summary>
    /// Finds layout problems a player would notice: two pieces of visible text drawn on top of each other,
    /// text pushed off the screen, and single-line text wider than its box. Used by the play bot.
    /// </summary>
    public static class UIAudit
    {
        public struct Issue { public string kind, a, b; }

        struct Item { public TextElement el; public Rect r, full; public bool scrolled; public int order; }
        struct Occluder { public VisualElement el; public Rect r; public int order; }

        static readonly List<Item> _items = new List<Item>();
        static readonly List<Occluder> _occluders = new List<Occluder>();
        static int _order;
        static Rect _screen;

        public static void Run(VisualElement root, List<Issue> issues)
        {
            _items.Clear();
            _occluders.Clear();
            _order = 0;
            if (root == null || root.panel == null) return;
            var screen = root.worldBound;
            _screen = screen;
            Collect(root, 1f, true, screen);
            // text covered by an opaque panel drawn later isn't visible: drop it
            _items.RemoveAll(it =>
            {
                foreach (var o in _occluders)
                {
                    if (o.order <= it.order || IsAncestor(o.el, it.el)) continue;
                    var c = Intersect(o.r, it.r);
                    if (c.width * c.height >= 0.8f * it.r.width * it.r.height) return true;
                }
                return false;
            });
            // off-screen and overflowing text
            foreach (var it in _items)
            {
                // the full text box, not the part left after clipping to the screen (which never stuck out, so a
                // world label cut in half by the edge, "URIO 7m", went unreported); text in a scroll view is exempt
                var fr = it.full;
                if (!it.scrolled && (fr.xMin < screen.xMin - 2 || fr.yMin < screen.yMin - 2 || fr.xMax > screen.xMax + 2 || fr.yMax > screen.yMax + 2))
                    issues.Add(new Issue { kind = "offscreen", a = Describe(it.el) });
                var ws = it.el.resolvedStyle.whiteSpace;
                if (ws == WhiteSpace.NoWrap)
                {
                    var size = it.el.MeasureTextSize(it.el.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                    if (size.x > it.el.contentRect.width + 3f && it.el.resolvedStyle.textOverflow != TextOverflow.Ellipsis)
                        issues.Add(new Issue { kind = "overflow", a = Describe(it.el) });
                }
                else if (it.el.resolvedStyle.textOverflow != TextOverflow.Ellipsis)
                {
                    // wrapping text still can't break inside a word: a box narrower than its widest word spills
                    // (a squeezed button: the Workbench tabs collapsed into one smear in eval13). Measuring the
                    // wrapped height instead flagged every toast and dock label, so test words only.
                    float cw = it.el.contentRect.width;
                    if (cw > 1f)
                    {
                        float widest = 0f;
                        string plain = it.el.enableRichText ? System.Text.RegularExpressions.Regex.Replace(it.el.text, "<[^>]+>", "") : it.el.text;
                        foreach (var word in plain.Split(' ', '\n'))
                        {
                            if (word.Length == 0) continue;
                            widest = Mathf.Max(widest, it.el.MeasureTextSize(word, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x);
                        }
                        if (widest > cw + 3f) issues.Add(new Issue { kind = "overflow", a = Describe(it.el) });
                    }
                }
            }
            // text on text
            for (int i = 0; i < _items.Count; i++)
                for (int j = i + 1; j < _items.Count; j++)
                {
                    var a = _items[i]; var b = _items[j];
                    var ga = Glyphs(a.r); var gb = Glyphs(b.r);
                    if (!ga.Overlaps(gb)) continue;
                    if (IsAncestor(a.el, b.el) || IsAncestor(b.el, a.el)) continue;
                    float ix = Mathf.Min(ga.xMax, gb.xMax) - Mathf.Max(ga.xMin, gb.xMin);
                    float iy = Mathf.Min(ga.yMax, gb.yMax) - Mathf.Max(ga.yMin, gb.yMin);
                    if (ix < 3f || iy < 3f) continue;
                    float small = Mathf.Min(a.r.width * a.r.height, b.r.width * b.r.height);
                    if (ix * iy < small * 0.15f) continue;
                    issues.Add(new Issue { kind = "overlap", a = Describe(a.el), b = Describe(b.el) });
                }
        }

        static void Collect(VisualElement e, float opacity, bool visible, Rect clip)
        {
            var rs = e.resolvedStyle;
            if (rs.display == DisplayStyle.None) return;
            if (rs.visibility == Visibility.Hidden) visible = false;
            opacity *= rs.opacity;
            if (opacity < 0.2f) return;
            int order = _order++;
            // scroll views clip their content on purpose: anything scrolled out of view isn't "off-screen"
            if (e.ClassListContains("unity-scroll-view__content-viewport")) clip = Intersect(clip, e.worldBound);
            if (visible && opacity > 0.85f && rs.backgroundColor.a > 0.85f)
            {
                var wb = Intersect(e.worldBound, clip);
                if (wb.width * wb.height > 1500f) _occluders.Add(new Occluder { el = e, r = wb, order = order });
            }
            if (visible && e is TextElement te && !string.IsNullOrWhiteSpace(te.text))
            {
                var r = TextRect(te);
                var vis = Intersect(r, clip);
                if (vis.width > 1 && vis.height > 1) _items.Add(new Item { el = te, r = vis, full = r, scrolled = clip != _screen, order = order });
            }
            int n = e.hierarchy.childCount;
            for (int i = 0; i < n; i++) Collect(e.hierarchy[i], opacity, visible, clip);
        }

        static Rect Intersect(Rect a, Rect b)
        {
            float x0 = Mathf.Max(a.xMin, b.xMin), y0 = Mathf.Max(a.yMin, b.yMin);
            float x1 = Mathf.Min(a.xMax, b.xMax), y1 = Mathf.Min(a.yMax, b.yMax);
            return x1 > x0 && y1 > y0 ? Rect.MinMaxRect(x0, y0, x1, y1) : new Rect(x0, y0, 0, 0);
        }

        /// <summary>The line box is taller than the ink: keep the middle 70% (cap height) for overlap tests.</summary>
        static Rect Glyphs(Rect r) => new Rect(r.x, r.y + r.height * 0.15f, r.width, r.height * 0.7f);

        /// <summary>The box the glyphs actually occupy (content box, shrunk to the measured text).</summary>
        static Rect TextRect(TextElement te)
        {
            var wb = te.worldBound;
            var cr = te.contentRect;
            var pad = new Vector2(te.resolvedStyle.paddingLeft + te.resolvedStyle.borderLeftWidth, te.resolvedStyle.paddingTop + te.resolvedStyle.borderTopWidth);
            var size = te.MeasureTextSize(te.text, cr.width, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined);
            float w = Mathf.Min(size.x, cr.width), h = Mathf.Min(size.y, Mathf.Max(cr.height, size.y));
            float x = wb.x + pad.x;
            var align = te.resolvedStyle.unityTextAlign;
            if (align == TextAnchor.UpperCenter || align == TextAnchor.MiddleCenter || align == TextAnchor.LowerCenter) x += (cr.width - w) * 0.5f;
            else if (align == TextAnchor.UpperRight || align == TextAnchor.MiddleRight || align == TextAnchor.LowerRight) x += cr.width - w;
            float y = wb.y + pad.y;
            if (align == TextAnchor.MiddleLeft || align == TextAnchor.MiddleCenter || align == TextAnchor.MiddleRight) y += (cr.height - h) * 0.5f;
            else if (align == TextAnchor.LowerLeft || align == TextAnchor.LowerCenter || align == TextAnchor.LowerRight) y += cr.height - h;
            return new Rect(x, y, w, h);
        }

        static bool IsAncestor(VisualElement a, VisualElement b)
        {
            for (var p = b.hierarchy.parent; p != null; p = p.hierarchy.parent) if (p == a) return true;
            return false;
        }

        static string Describe(TextElement te)
        {
            string t = te.text.Replace("\n", " ");
            if (t.Length > 32) t = t.Substring(0, 32) + "…";
            string cls = "";
            foreach (var c in te.GetClasses()) { cls = c; break; }
            var parent = te.hierarchy.parent;
            string pc = "";
            if (parent != null) foreach (var c in parent.GetClasses()) { pc = c; break; }
            return $"{pc}>{cls}:\"{t}\"";
        }
    }
}
