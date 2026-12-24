using System;
using System.Collections;
using Shatterday.Core;
using Shatterday.Player;
using Shatterday.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shatterday.Game
{
    /// <summary>What the game does differently in a browser: how it starts, when it saves, and what happens when the
    /// browser takes the mouse or hides the page. Off the web none of this runs.</summary>
    public partial class GameRoot
    {
        float _webSaveAt = -1f, _webSavedAt = -99f, _webEscUntil, _webLooseSince = -1f, _webAskedAt = -99f;
        int _webLost;
        long _webMoney;
        bool _webSaveWarned;
        WebPace _pace;
        Mode _paceMode;

        static bool Tested => Testing.PlayBot.Active || Testing.SmokeRunner.Active;

        void WebStart()
        {
            if (!Tested && !Debug.isDebugBuild) Debug.unityLogger.filterLogType = LogType.Warning;   // the console is the player's, not ours
            _pace = new WebPace();
            GraphicsTier.Apply();
            Settings.Changed += _pace.Chosen;
            Web.Progress(0.05f, "Shaping the Grumble");
            StartCoroutine(WebBoot());
        }

        IEnumerator WebBoot()
        {
            yield return null; yield return null;      // the page draws the new words before the long step
            float t0 = Time.realtimeSinceStartup;
            ShowTitle();
            Debug.Log($"[SHATTERDAY] web: title built in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
            Web.Progress(0.6f, "Lighting the lamps");
            yield return null; yield return null;
            yield return Visual.ShaderWarmth.Run();
            UIRoot.Instance.Root.RegisterCallback<NavigationSubmitEvent>(_ => WebSaveSoon(), TrickleDown.TrickleDown);
            Web.Ready();
            Debug.Log($"[SHATTERDAY] web: ready {Time.realtimeSinceStartup:0.0} s after the engine started");
        }

        void WebSaveSoon() { if (Current == Mode.Hub || Current == Mode.Summary) _webSaveAt = Time.unscaledTime + 0.1f; }

        /// <summary>There is no quit button to save on, and a closing page may be cut off mid-save. So money that moved is
        /// written on the next frame, and anything else chosen in a menu a moment after the button or finger comes up.
        /// (Not on ClickEvent: a purchase rebuilds its panel, and the click of a button that is gone never arrives.)</summary>
        void WebSaveTick()
        {
            if (Current != Mode.Hub && Current != Mode.Summary) { _webSaveAt = -1f; return; }
            var pointer = UnityEngine.InputSystem.Pointer.current;
            if (pointer != null && pointer.press.wasReleasedThisFrame) WebSaveSoon();
            if (Session.S != null && Session.S.money != _webMoney) { _webMoney = Session.S.money; _webSaveAt = Mathf.Max(Time.unscaledTime, _webSavedAt + 0.15f); }
            if (_webSaveAt <= 0f || Time.unscaledTime < _webSaveAt) return;
            _webSaveAt = -1f; _webSavedAt = Time.unscaledTime;
            SaveNow();
        }

        /// <summary>A long step behind the loading screen (an asteroid shaped or read back). Elsewhere it simply runs.</summary>
        public void Behind(string words, Action work)
        {
            if (!Web.On || Tested) { work(); return; }
            UIRoot.Instance.StartCoroutine(BehindRun(words, work));
        }

        static IEnumerator BehindRun(string words, Action work)
        {
            Web.Busy(words);
            yield return new WaitForSecondsRealtime(0.2f);
            try { work(); }
            finally { Web.Idle(); }
        }

        /// <summary>New Game from the title: at once on the asteroid it is showing, behind the loading screen otherwise.</summary>
        public void StartNewGame(string difficulty)
        {
            if (_titlePreviewOnly) NewGame(difficulty);
            else Behind("Shaping a new Grumble", () => NewGame(difficulty));
        }

        void WebShift(bool begins)
        {
            if (!Web.On) return;
            Web.Guard(begins && !Tested);
            if (!begins) return;
            World.SettleColliders(Shift.PadPos, 34f);
            // ask for the mouse now, on the back of the click on LAUNCH: by touchdown the browser has forgotten it
            InputReader.Instance.SetCursorLocked(true);
        }

        void WebTick()
        {
            bool digging = Current == Mode.Shift && !Paused && Shift.State == ShiftController.Phase.Playing;
            if (Current != _paceMode) { _paceMode = Current; _pace.Rest(3f); }
            _pace.Tick((digging || Current == Mode.Hub) && Application.isFocused);
            if (Tested) return;
            WebSaveTick();
            if (Web.SaveTrouble && !_webSaveWarned && Current == Mode.Hub)
            {
                _webSaveWarned = true;
                Toasts.Push("This browser won't save", "It refused the save file. A private window or a full disk can do that.", "warn");
            }
            var inp = InputReader.Instance;
            if (!inp || Current != Mode.Shift) return;
            Touch.Follow();
            bool live = Shift.State == ShiftController.Phase.Playing;
            int lost = Web.PointerLost;
            if (lost != _webLost)
            {
                // Escape gives the mouse back before the game hears of the key: that is the pause
                _webLost = lost;
                _webEscUntil = Time.unscaledTime + 0.35f;
                if (!Paused && (live || Shift.State == ShiftController.Phase.Landing)) SetPaused(true);
            }
            if (!live || Paused || inp.UsingTouch || inp.UsingGamepad || inp.source != InputSource.Human) { _webLooseSince = -1f; return; }
            if (!inp.cursorLocked) inp.SetCursorLocked(true);      // back from touch to the mouse
            if (inp.LookReady) { _webLooseSince = -1f; return; }
            if (_webLooseSince < 0f) _webLooseSince = Time.unscaledTime;
            if (Time.unscaledTime - _webLooseSince > 0.8f && Time.unscaledTime - _webAskedAt > 9f)
            {
                _webAskedAt = Time.unscaledTime;
                Toasts.Push("Click to look around", "The browser gives the mouse back after a click.");
            }
        }

        /// <summary>The page is hidden or closing (sent by shell.js, which runs this before the browser moves on).</summary>
        public void OnWebHidden()
        {
            if (Tested) return;
            if (Current == Mode.Hub || Current == Mode.Summary) SaveNow();
            else if (Current == Mode.Shift && !Paused && Shift.State != ShiftController.Phase.Idle) SetPaused(true);
        }
    }
}
