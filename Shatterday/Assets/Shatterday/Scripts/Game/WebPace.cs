using System.Collections.Generic;
using Shatterday.Core;
using Shatterday.UI;
using UnityEngine;

namespace Shatterday.Game
{
    /// <summary>
    /// Keeps the browser version smooth on computers it knows nothing about. With Graphics on Auto it watches a few
    /// seconds of frames at a time while the player digs or walks the hub; when most are slow it steps the picture down
    /// (fewer pixels, then the Medium and Low tiers). The step is kept for the next visit, which tries one better first.
    /// A graphics choice in Settings switches it off.
    /// </summary>
    public class WebPace
    {
        const float Slow = 1f / 40f, Window = 3f;
        const string Key = "shatterday.pace";
        // tier, share of the pixels
        static readonly (int tier, float sharp)[] Steps = { (2, 1f), (2, 0.7f), (1, 0.85f), (1, 0.6f), (0, 0.7f) };

        readonly List<float> _frames = new List<float>(512);
        float _time, _settle = 4f, _before;
        int _step, _least;

        public WebPace()
        {
            _least = Device.Mobile ? 2 : 0;
            int kept = int.TryParse(Web.LocalGet(Key), out int k) ? k : 0;
            _step = Mathf.Clamp(kept - 1, _least, Steps.Length - 1);
            Use();
        }

        void Use()
        {
            GraphicsTier.WebAuto = Steps[_step].tier;
            Web.Sharpness(Steps[_step].sharp);
        }

        /// <summary>Settings changed: back to full sharpness when the player chose a tier, to our step on Auto.</summary>
        public void Chosen()
        {
            Web.Sharpness(Settings.Current.quality >= 0 ? 1f : Steps[_step].sharp);
            Rest(2f);
        }

        /// <summary>Frames right after a change of scene say nothing: start the window again a little later.</summary>
        public void Rest(float seconds) { _settle = Mathf.Max(_settle, seconds); _frames.Clear(); _time = 0f; }

        public void Tick(bool watching)
        {
            if (Settings.Current.quality >= 0) return;
            float dt = Time.unscaledDeltaTime;
            if (!watching || dt > 0.5f) { Rest(1f); return; }
            if (_settle > 0f) { _settle -= dt; return; }
            _frames.Add(dt); _time += dt;
            if (_time < Window) return;
            _frames.Sort();
            float middle = _frames[_frames.Count / 2];
            _frames.Clear(); _time = 0f;
            if (middle <= Slow || _step >= Steps.Length - 1) return;
            // fewer pixels didn't help: the picture isn't what is slow, so go on to the lighter tier
            _step++;
            if (_before > 0f && middle > _before * 0.92f && Steps[_step].tier == Steps[_step - 1].tier && _step < Steps.Length - 1) _step++;
            _before = middle;
            Use();
            GraphicsTier.Apply();
            Web.LocalSet(Key, _step.ToString());
            _settle = 3f;
            Debug.Log($"[SHATTERDAY] web: frames took {middle * 1000f:0} ms, picture step {_step}");
        }
    }
}
