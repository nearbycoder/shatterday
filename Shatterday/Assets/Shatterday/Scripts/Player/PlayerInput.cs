using Shatterday.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shatterday.Player
{
    /// <summary>
    /// Device-agnostic input snapshot. Filled each frame by the keyboard/mouse/gamepad reader,
    /// the on-screen touch controls, or the bot pilot.
    /// </summary>
    public class PlayerInput
    {
        public Vector2 move;
        public Vector2 look;          // degrees this frame
        public bool mine;
        public bool jump;             // held
        public bool jumpPressed;      // this frame
        public bool scanPressed;
        public bool popperPressed;
        public bool cyclePopperPressed;
        public bool bungee;           // held
        public bool interactPressed;
        public bool pausePressed;
        public bool altFirePressed;

        public void ClearFrame()
        {
            jumpPressed = scanPressed = popperPressed = interactPressed = pausePressed = cyclePopperPressed = altFirePressed = false;
            look = Vector2.zero;
        }
    }

    public enum InputSource { Human, Bot }

    public class InputReader : MonoBehaviour
    {
        public static InputReader Instance { get; private set; }
        public PlayerInput State { get; } = new PlayerInput();
        public InputSource source = InputSource.Human;
        public float mouseSensitivity = 0.12f;
        public float stickSensitivity = 160f;
        public bool invertY;
        public bool cursorLocked;

        // touch controls write here
        public Vector2 touchMove, touchLook;
        public bool touchMine, touchJump, touchBungee;
        bool _touchJumpPrev;
        public bool touchScanPressed, touchPopperPressed, touchInteractPressed, touchPausePressed;

        public bool UsingTouch { get; private set; }
        public bool UsingGamepad { get; private set; }

        void Awake()
        {
            Instance = this;
            UsingTouch = _pageTouching = Device.Mobile;
            var settings = Shatterday.Core.Settings.Current;
            mouseSensitivity = 0.12f * settings.lookSensitivity;
            stickSensitivity = 160f * settings.lookSensitivity;
            invertY = settings.invertY;
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("PlayerInput.Update");
            if (source != InputSource.Human) return;
            var s = State;
            s.ClearFrame();
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            var pad = Gamepad.current;

            Vector2 move = Vector2.zero;
            bool mine = false, jump = false, bungee = false;

            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1;
                jump |= kb.spaceKey.isPressed;
                s.jumpPressed |= kb.spaceKey.wasPressedThisFrame;
                s.scanPressed |= kb.cKey.wasPressedThisFrame;
                s.popperPressed |= kb.gKey.wasPressedThisFrame;
                s.cyclePopperPressed |= kb.vKey.wasPressedThisFrame;
                bungee |= kb.rKey.isPressed;
                s.interactPressed |= kb.eKey.wasPressedThisFrame;
                s.pausePressed |= kb.escapeKey.wasPressedThisFrame;
                if (kb.anyKey.wasPressedThisFrame) { UsingGamepad = false; UsingTouch = false; }
            }
            if (Web.On)
            {
                // a laptop with a touch screen, a tablet with a mouse: follow whichever was used last
                if (_pageTouching != Web.Touching) { _pageTouching = Web.Touching; UsingTouch = _pageTouching; if (_pageTouching) UsingGamepad = false; }
            }
            if (mouse != null && LookReady)
            {
                var d = mouse.delta.ReadValue();
                // browsers now and then report a jump of hundreds of pixels in a locked mouse's movement
                if (Web.On) d = Vector2.ClampMagnitude(d, 220f);
                s.look += new Vector2(d.x, invertY ? -d.y : d.y) * mouseSensitivity;
                mine |= mouse.leftButton.isPressed;
                s.altFirePressed |= mouse.rightButton.wasPressedThisFrame;
                if (d.sqrMagnitude > 0.5f) { UsingGamepad = false; UsingTouch = false; }
            }
            if (pad != null)
            {
                var ls = pad.leftStick.ReadValue();
                var rs = pad.rightStick.ReadValue();
                if (ls.sqrMagnitude > 0.02f || rs.sqrMagnitude > 0.02f || pad.buttonSouth.wasPressedThisFrame) { UsingGamepad = true; UsingTouch = false; }
                if (ls.sqrMagnitude > 0.02f) move += ls;
                if (rs.sqrMagnitude > 0.02f) s.look += new Vector2(rs.x, invertY ? -rs.y : rs.y) * stickSensitivity * Time.unscaledDeltaTime;
                mine |= pad.rightTrigger.ReadValue() > 0.3f;
                jump |= pad.buttonSouth.isPressed;
                s.jumpPressed |= pad.buttonSouth.wasPressedThisFrame;
                s.scanPressed |= pad.buttonNorth.wasPressedThisFrame;
                s.popperPressed |= pad.rightShoulder.wasPressedThisFrame;
                s.cyclePopperPressed |= pad.dpad.right.wasPressedThisFrame;
                bungee |= pad.leftShoulder.isPressed;
                s.interactPressed |= pad.buttonWest.wasPressedThisFrame;
                s.pausePressed |= pad.startButton.wasPressedThisFrame;
                s.altFirePressed |= pad.leftTrigger.wasPressedThisFrame;
            }

            // touch
            if (touchMove.sqrMagnitude > 0.0001f || touchLook.sqrMagnitude > 0.0001f || touchMine || touchJump) UsingTouch = true;
            move += touchMove;
            s.look += touchLook;
            touchLook = Vector2.zero;
            mine |= touchMine;
            jump |= touchJump;
            if (touchJump && !_touchJumpPrev) s.jumpPressed = true;
            _touchJumpPrev = touchJump;
            bungee |= touchBungee;
            s.scanPressed |= touchScanPressed; touchScanPressed = false;
            s.popperPressed |= touchPopperPressed; touchPopperPressed = false;
            s.interactPressed |= touchInteractPressed; touchInteractPressed = false;
            s.pausePressed |= touchPausePressed; touchPausePressed = false;

            s.move = Vector2.ClampMagnitude(move, 1f);
            s.mine = mine;
            s.jump = jump;
            s.bungee = bungee;
        }

        bool _pageTouching;

        /// <summary>The mouse turns the camera: the game asked for it and, in a browser, the page has it too.</summary>
        public bool LookReady => cursorLocked && (!Web.On || Web.PointerLocked || Web.PointerNever);

        public void SetCursorLocked(bool locked)
        {
            if (Web.On)
            {
                // the page does the locking: a browser only gives the mouse to a click, and takes it back on Escape
                cursorLocked = locked && !UsingTouch && source == InputSource.Human;
                Web.WantPointer(cursorLocked);
                return;
            }
            cursorLocked = locked && !Application.isMobilePlatform;
            Cursor.lockState = cursorLocked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !cursorLocked;
        }
    }
}
