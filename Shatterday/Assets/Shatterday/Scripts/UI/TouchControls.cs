using Shatterday.Core;
using Shatterday.Game;
using Shatterday.Player;
using UnityEngine;
using UnityEngine.UIElements;
using static Shatterday.UI.UIKit;

namespace Shatterday.UI
{
    /// <summary>On-screen controls for phones/tablets: floating move stick, drag-to-look, big MINE button.</summary>
    public class TouchControls : UIScreen
    {
        VisualElement _stickZone, _lookZone, _base, _knob;
        int _stickPointer = -1, _lookPointer = -1;
        Vector2 _stickOrigin, _lastLook;
        Label _board;

        public TouchControls(GameRoot g, VisualElement parent) : base(g, parent, "touch")
        {
            Build();
        }

        public override void Show(bool show)
        {
            bool touch = !Web.On && Application.isMobilePlatform || (InputReader.Instance && InputReader.Instance.UsingTouch);
            base.Show(show && touch);
            if (!show || !touch) Release();
            _shown = show && touch;
        }

        bool _shown;
        /// <summary>In a browser the player can go from finger to mouse and back mid-shift: the buttons follow.</summary>
        public void Follow()
        {
            if (InputReader.Instance && _shown != InputReader.Instance.UsingTouch) Show(true);
        }

        void Release()
        {
            var ir = InputReader.Instance;
            if (!ir) return;
            ir.touchMove = Vector2.zero; ir.touchMine = ir.touchJump = ir.touchBungee = false;
            _stickPointer = _lookPointer = -1;
            if (_base != null) UIKit.Show(_base, false);
        }

        void Build()
        {
            _lookZone = El("touch-look-zone", root);
            _lookZone.pickingMode = PickingMode.Position;
            _lookZone.RegisterCallback<PointerDownEvent>(e => { if (_lookPointer < 0) { _lookPointer = e.pointerId; _lastLook = e.position; } });
            _lookZone.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != _lookPointer) return;
                var d = (Vector2)e.position - _lastLook;
                _lastLook = e.position;
                var st = Settings.Current;
                InputReader.Instance.touchLook += new Vector2(d.x, st.invertY ? d.y : -d.y) * 0.22f * st.lookSensitivity;
            });
            _lookZone.RegisterCallback<PointerUpEvent>(e => { if (e.pointerId == _lookPointer) _lookPointer = -1; });
            _lookZone.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == _lookPointer) _lookPointer = -1; });

            _stickZone = El("touch-stick-zone", root);
            _stickZone.pickingMode = PickingMode.Position;
            _base = El("touch-stick-base", _stickZone);
            _knob = El("touch-stick-knob", _base);
            UIKit.Show(_base, false);
            _stickZone.RegisterCallback<PointerDownEvent>(e =>
            {
                if (_stickPointer >= 0) return;
                _stickPointer = e.pointerId;
                _stickOrigin = _stickZone.WorldToLocal(e.position);
                _base.style.left = _stickOrigin.x - 75; _base.style.top = _stickOrigin.y - 75;
                UIKit.Show(_base, true);
                _stickZone.CapturePointer(e.pointerId);
            });
            _stickZone.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != _stickPointer) return;
                var p = (Vector2)_stickZone.WorldToLocal(e.position) - _stickOrigin;
                var v = Vector2.ClampMagnitude(p / 60f, 1f);
                _knob.style.left = 40 + v.x * 50; _knob.style.top = 40 + v.y * 50;
                InputReader.Instance.touchMove = new Vector2(v.x, -v.y);
            });
            EventCallback<PointerUpEvent> up = e =>
            {
                if (e.pointerId != _stickPointer) return;
                _stickPointer = -1;
                InputReader.Instance.touchMove = Vector2.zero;
                _knob.style.left = 40; _knob.style.top = 40;
                UIKit.Show(_base, false);
                _stickZone.ReleasePointer(e.pointerId);
            };
            _stickZone.RegisterCallback(up);

            float s = Settings.Current.touchButtonScale;
            HoldButton("MINE", "touch-btn mine", 30, 150, v => InputReader.Instance.touchMine = v, s);
            HoldButton("JUMP", "touch-btn", 170, 40, v => InputReader.Instance.touchJump = v, s);
            HoldButton("HOME", "touch-btn", 290, 40, v => InputReader.Instance.touchBungee = v, s);
            TapButton("SCAN", 290, 160, () => InputReader.Instance.touchScanPressed = true, s);
            TapButton("POP", 170, 280, () => InputReader.Instance.touchPopperPressed = true, s);
            // top left: event warnings come down on the right
            var pause = TapButton("II", 0, -1, () => InputReader.Instance.touchPausePressed = true, s * 0.7f);
            pause.style.top = 0; pause.style.bottom = StyleKeyword.Auto;
            pause.style.left = 0; pause.style.right = StyleKeyword.Auto;
            _board = TapButton("BOARD", 30, 300, () => InputReader.Instance.touchInteractPressed = true, s);
        }

        Label HoldButton(string label, string cls, float right, float bottom, System.Action<bool> set, float scale)
        {
            var b = Text(label, cls, root, true);
            b.pickingMode = PickingMode.Position;
            b.style.right = right; b.style.bottom = bottom;
            b.style.scale = new Scale(Vector3.one * scale);
            b.RegisterCallback<PointerDownEvent>(e => { set(true); b.AddToClassList("pressed"); b.CapturePointer(e.pointerId); });
            b.RegisterCallback<PointerUpEvent>(e => { set(false); b.RemoveFromClassList("pressed"); b.ReleasePointer(e.pointerId); });
            b.RegisterCallback<PointerCancelEvent>(e => { set(false); b.RemoveFromClassList("pressed"); });
            return b;
        }

        Label TapButton(string label, float right, float bottom, System.Action tap, float scale)
        {
            var b = Text(label, "touch-btn", root, true);
            b.pickingMode = PickingMode.Position;
            b.style.right = right;
            if (bottom >= 0) b.style.bottom = bottom;
            b.style.scale = new Scale(Vector3.one * scale);
            b.RegisterCallback<PointerDownEvent>(e => { tap(); b.AddToClassList("pressed"); });
            b.RegisterCallback<PointerUpEvent>(e => b.RemoveFromClassList("pressed"));
            return b;
        }
    }
}
