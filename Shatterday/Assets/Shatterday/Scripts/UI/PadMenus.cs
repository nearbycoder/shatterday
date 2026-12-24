using System;
using System.Collections.Generic;
using Shatterday.Game;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Shatterday.UI
{
    /// <summary>
    /// Menus by controller. UI Toolkit moves its focus with the stick and the d-pad and clicks with A, but nothing
    /// showed where the focus was, it started nowhere, and it could wander under an open panel. This keeps it on
    /// something the player could click, draws a ring around it, scrolls it into view, and gives B the way back.
    /// Asleep until a controller button or stick is used; any key or mouse movement puts it back to sleep.
    /// </summary>
    public class PadMenus : MonoBehaviour
    {
        static readonly HashSet<string> BackWords = new HashSet<string> { "Done", "Back", "Close", "Cancel", "Keep digging", "Back to the Turnip" };

        readonly List<VisualElement> _recent = new List<VisualElement>();
        readonly List<VisualElement> _found = new List<VisualElement>();
        VisualElement _ring, _on, _heard, _side;
        Vector2 _spot;
        bool _awake, _hasSpot;
        int _lost, _entering;

        void Update()
        {
            var pad = Gamepad.current;
            var root = UIRoot.Instance ? UIRoot.Instance.Root : null;
            if (pad == null || root?.panel == null) { Sleep(); return; }
            if (!_awake) { if (!Used(pad)) return; _awake = true; }
            else if (OthersUsed()) { Sleep(); return; }

            if (_heard != root) { _heard = root; root.RegisterCallback<NavigationMoveEvent>(Slide, TrickleDown.TrickleDown); }

            var g = GameRoot.I;
            var focus = root.panel.focusController;
            if (g == null || g.Current == GameRoot.Mode.Shift && !g.Paused)
            {
                // digging: A must not press a button that a menu left behind
                if (focus.focusedElement is VisualElement left) left.Blur();
                _on = null; _hasSpot = false; Ring(root, null);
                return;
            }

            // a station's panel opens beside the dock, which stays in reach: step into it, or A again only closed it
            var side = g.Current == GameRoot.Mode.Hub ? g.Hub.StationPanel : null;
            if (side != _side) { _side = side; _entering = side != null ? 30 : 0; }
            if (_entering > 0 && (--_entering == 0 || Enter(root))) _entering = 0;

            var now = focus.focusedElement as VisualElement;
            if (now != null && Clickable(root, now)) { _lost = 0; if (now != _on) Took(now); }
            else if (now == null || ++_lost > 2 || now.panel == null)
            {
                _lost = 0;
                now = Pick(root);
                if (now != null) { now.Focus(); Took(now); } else _on = null;
            }
            Ring(root, _on);

            if (pad.buttonEast.wasPressedThisFrame) Back(root);
            float scroll = pad.rightStick.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.2f) Scroll(root, -scroll * 1100f * Time.unscaledDeltaTime);
        }

        /// <summary>Focuses the first thing to press in the open station panel (its list, else its tabs).</summary>
        bool Enter(VisualElement root)
        {
            if (_side?.panel == null) return false;
            VisualElement first = null, tab = null;
            _side.Query<Button>().ForEach(b =>
            {
                if (BackWords.Contains(b.text) || !Clickable(root, b)) return;
                if (b.ClassListContains("tab")) tab ??= b; else first ??= b;
            });
            first ??= tab;
            if (first == null) return false;
            first.Focus(); Took(first);
            return true;
        }

        /// <summary>Left and right on a volume slider turn it, a twentieth at a time, and don't leave it. Up from the
        /// dock goes into the open station panel, wherever along the dock it is pressed.</summary>
        void Slide(NavigationMoveEvent e)
        {
            if (!_awake || !(e.target is VisualElement t)) return;
            if (e.direction == NavigationMoveEvent.Direction.Up && t.ClassListContains("station-btn") && Enter(t.panel.visualTree))
            {
                e.StopImmediatePropagation();
                t.focusController?.IgnoreEvent(e);
                return;
            }
            if (e.direction != NavigationMoveEvent.Direction.Left && e.direction != NavigationMoveEvent.Direction.Right) return;
            var s = t as Slider ?? t.GetFirstAncestorOfType<Slider>();
            if (s == null) return;
            float step = (s.highValue - s.lowValue) / 20f;
            s.value = Mathf.Clamp(s.value + (e.direction == NavigationMoveEvent.Direction.Right ? step : -step), s.lowValue, s.highValue);
            e.StopImmediatePropagation();
            t.focusController?.IgnoreEvent(e);
        }

        void Sleep()
        {
            if (!_awake) return;
            _awake = false; _on = null; _hasSpot = false; _recent.Clear();
            if (_ring != null) UIKit.Show(_ring, false);
        }

        static bool Used(Gamepad p) =>
            p.leftStick.ReadValue().sqrMagnitude > 0.2f || p.dpad.ReadValue().sqrMagnitude > 0.2f || p.buttonSouth.wasPressedThisFrame
            || p.buttonEast.wasPressedThisFrame || p.startButton.wasPressedThisFrame || p.rightStick.ReadValue().sqrMagnitude > 0.2f;

        static bool OthersUsed()
        {
            if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame) return true;
            var m = Mouse.current;
            if (m != null && (m.leftButton.wasPressedThisFrame || m.delta.ReadValue().sqrMagnitude > 9f)) return true;
            return Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame;
        }

        void Took(VisualElement e)
        {
            _on = e;
            _recent.Remove(e); _recent.Add(e);
            if (_recent.Count > 12) _recent.RemoveAt(0);
            var sv = e.GetFirstAncestorOfType<ScrollView>();
            if (sv == null) return;
            sv.verticalScroller.slider.focusable = false;       // the right stick scrolls; the bar is no stop on the way
            if (sv.contentContainer.Contains(e)) sv.ScrollTo(e);
        }

        /// <summary>Where the focus goes when it has nowhere to be: what replaced the button just pressed (a shop card
        /// drawn again after buying), else the last place still open (the hub, once its panel closes), else the first
        /// button of the menu, passing over the ones that only close it.</summary>
        VisualElement Pick(VisualElement root)
        {
            _found.Clear();
            root.Query<VisualElement>().Where(e => e.focusable && e.canGrabFocus && !(e is ScrollView) && Clickable(root, e)).ToList(_found);
            if (_hasSpot && _on != null && _on.panel == null)
            {
                VisualElement near = null; float best = 60f * 60f;
                foreach (var e in _found) { float d = (e.worldBound.center - _spot).sqrMagnitude; if (d < best) { best = d; near = e; } }
                if (near != null) return near;
            }
            for (int i = _recent.Count - 1; i >= 0; i--) if (_found.Contains(_recent[i])) return _recent[i];
            foreach (var e in _found) if (!(e is Button b) || b.ClassListContains("big") || !BackWords.Contains(b.text) && b.text != "Menu") return e;
            return _found.Count > 0 ? _found[0] : null;
        }

        /// <summary>A mouse could press it: it is shown, switched on and nothing lies over it.</summary>
        static bool Clickable(VisualElement root, VisualElement e)
        {
            if (e.panel == null || !e.enabledInHierarchy || e.resolvedStyle.visibility != Visibility.Visible) return false;
            var r = e.worldBound;
            if (float.IsNaN(r.width) || r.width < 2f || r.height < 2f) return false;
            if (Over(root, e, r.center)) return true;
            // part way out of a scrolling list: still fine, it is about to be scrolled into view
            var sv = e.GetFirstAncestorOfType<ScrollView>();
            return sv != null && !sv.contentViewport.worldBound.Contains(r.center) && Over(root, sv, sv.contentViewport.worldBound.center);
        }

        static bool Over(VisualElement root, VisualElement e, Vector2 at)
        {
            var hit = root.panel.Pick(at);
            return hit != null && (hit == e || e.Contains(hit));
        }

        void Back(VisualElement root)
        {
            Button way = null;
            root.Query<Button>().ForEach(b => { if (BackWords.Contains(b.text) && Clickable(root, b)) way = b; });
            if (way == null) return;
            using var press = NavigationSubmitEvent.GetPooled();
            press.target = way;
            way.SendEvent(press);
        }

        void Scroll(VisualElement root, float by)
        {
            var sv = _on?.GetFirstAncestorOfType<ScrollView>();
            if (sv == null) root.Query<ScrollView>().ForEach(v => { if (sv == null && Over(root, v, v.contentViewport.worldBound.center)) sv = v; });
            if (sv != null) sv.scrollOffset += new Vector2(0f, by);
        }

        void Ring(VisualElement root, VisualElement around)
        {
            if (_ring == null)
            {
                _ring = UIKit.El("pad-ring", root);
                _ring.pickingMode = PickingMode.Ignore;
            }
            bool show = around != null && around.panel != null;
            UIKit.Show(_ring, show);
            if (!show) return;
            if (_ring.parent != root || root.IndexOf(_ring) != root.childCount - 1) _ring.BringToFront();
            var r = root.WorldToLocal(around.worldBound);
            _spot = around.worldBound.center; _hasSpot = true;
            const float gap = 5f;
            _ring.style.left = r.xMin - gap; _ring.style.top = r.yMin - gap;
            _ring.style.width = r.width + gap * 2f; _ring.style.height = r.height + gap * 2f;
        }
    }
}
