using System;
using System.Collections.Generic;
using Shatterday.Core;
using UnityEngine;

namespace Shatterday.Audio
{
    [Serializable] public class MusicEntry { public string id, file, mood; public bool loop = true; public float bpm; }
    [Serializable] public class SfxEntry { public string id, file; public float volume = 1f; public string[] variants; }
    [Serializable] public class VoEntry { public string id, speaker, file, text, trigger; public float duration; }
    [Serializable] public class AudioManifest { public MusicEntry[] music; public SfxEntry[] sfx; public VoEntry[] vo; }

    /// <summary>Music crossfades, pooled SFX with variants, and voice lines with subtitles. In a browser the music and
    /// the voices stream from the page's audio folder instead (they aren't in the web build: 27 MB of download).</summary>
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager Instance { get; private set; }
        public static event Action<string, string> Subtitle; // speaker, text

        AudioManifest _manifest;
        readonly Dictionary<string, SfxEntry> _sfx = new Dictionary<string, SfxEntry>();
        readonly Dictionary<string, MusicEntry> _music = new Dictionary<string, MusicEntry>();
        readonly Dictionary<string, List<VoEntry>> _voByTrigger = new Dictionary<string, List<VoEntry>>();
        readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        readonly Dictionary<string, float> _lastPlayed = new Dictionary<string, float>();
        readonly Dictionary<string, int> _voCursor = new Dictionary<string, int>();
        AudioSource[] _musicSrc;
        AudioLowPassFilter _musicLp;
        Coroutine _xfade;
        float _duck = 1f, _muffle;
        static float _muffleWant, _muffleStamp = -10f;
        /// <summary>0..1: how far underground the listener is. Call every frame while it applies; it lapses by itself.</summary>
        public static void SetMuffle(float m) { _muffleWant = Mathf.Clamp01(m); _muffleStamp = Time.unscaledTime; }
        float MusicTarget => MusicVol * 0.8f * _duck;
        int _musicActive;
        string _currentMusic;
        AudioSource _voice;
        readonly List<AudioSource> _pool = new List<AudioSource>();
        readonly Dictionary<string, AudioSource> _loops = new Dictionary<string, AudioSource>();
        float _voiceBusyUntil;

        // ─── the page plays music and voices in a browser ───
        readonly float[] _webVol = { -1f, -1f };
        float _webMuffle = -1f;
        /// <summary>"Audio/VO/clover_intro_1" is audio/VO/clover_intro_1.mp3 beside the page.</summary>
        static string OnPage(string file) => file.Substring("Audio/".Length);
        void SetMusic(int i, float v)
        {
            if (!Web.On) { _musicSrc[i].volume = v; return; }
            if (v == _webVol[i] || v > 0f && v < 1f && Mathf.Abs(v - _webVol[i]) < 0.004f && Time.frameCount % 8 != 0) return;
            _webVol[i] = v; Web.MusicVolume(i, v);
        }
        float GetMusic(int i) => Web.On ? Mathf.Max(0f, _webVol[i]) : _musicSrc[i].volume;
        bool VoiceOn => Web.On ? Web.VoicePlaying : _voice != null && _voice.isPlaying;

        void Awake()
        {
            Instance = this;
            var ta = Resources.Load<TextAsset>("Audio/audio_manifest");
            if (ta != null)
            {
                try { _manifest = JsonUtility.FromJson<AudioManifest>(ta.text); } catch (Exception e) { Debug.LogWarning("audio manifest: " + e.Message); }
            }
            if (_manifest != null)
            {
                if (_manifest.sfx != null) foreach (var s in _manifest.sfx) _sfx[s.id] = s;
                if (_manifest.music != null) foreach (var m in _manifest.music) _music[m.id] = m;
                if (_manifest.vo != null)
                    foreach (var v in _manifest.vo)
                    {
                        if (string.IsNullOrEmpty(v.trigger)) continue;
                        if (!_voByTrigger.TryGetValue(v.trigger, out var list)) _voByTrigger[v.trigger] = list = new List<VoEntry>();
                        list.Add(v);
                    }
            }
            _musicSrc = new AudioSource[2];
            // music lives on its own child so it can be muffled underground without dulling the effects
            var musicGo = new GameObject("Music");
            musicGo.transform.SetParent(transform, false);
            for (int i = 0; i < 2; i++)
            {
                _musicSrc[i] = musicGo.AddComponent<AudioSource>();
                _musicSrc[i].loop = true;
                _musicSrc[i].playOnAwake = false;
                _musicSrc[i].volume = 0;
                _musicSrc[i].priority = 0;
            }
            // a filter needs an AudioSource on its object first, so it comes after the two music sources
            if (!Web.On) _musicLp = musicGo.AddComponent<AudioLowPassFilter>();
            if (_musicLp) _musicLp.cutoffFrequency = 22000f;
            _voice = gameObject.AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.priority = 1;
            for (int i = 0; i < 16; i++) _pool.Add(NewSource());
            StartCoroutine(WarmSfx());
        }

        /// <summary>Load every sound effect (and its variants) a few per frame after boot, so the first
        /// thump of a new tool never stalls a frame on a disk read and decode.</summary>
        static readonly string[] Priority = { "toast_pop", "achievement_fanfare", "ui_click", "ui_hover", "ui_back", "upgrade_buy", "sell_coins_cascade" };

        bool _warmDone;

        /// <summary>
        /// Loads at once whatever the warm-up below hasn't reached yet. GameRoot calls it as the hub opens, a loading
        /// moment, so no hub frame later waits on a clip's decode or a portrait's read: a player who clicks straight
        /// through the title reached the hub while the warm-up was still loading a few things a frame (pass 103:
        /// eval20's one hitch was a 221 ms hub frame in the first seconds of the run).
        /// </summary>
        public void FinishWarm()
        {
            if (_warmDone || _manifest == null) return;
            _warmDone = true;
            float t0 = Time.realtimeSinceStartup;
            int before = _clips.Count;
            if (_manifest.sfx != null)
                foreach (var e in _manifest.sfx) { Clip(e.file); if (e.variants != null) foreach (var v in e.variants) Clip(v); }
            if (_manifest.vo != null)
            {
                foreach (var v in _manifest.vo) if (!string.IsNullOrEmpty(v.speaker)) Portrait(v.speaker);
                if (!Web.On) foreach (var v in _manifest.vo) Clip(v.file);
            }
            Debug.Log($"[SHATTERDAY] audio warm-up finished at the hub: {_clips.Count - before} clips in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
        }

        readonly HashSet<string> _portraits = new HashSet<string>();
        void Portrait(string speaker)
        {
            if (_portraits.Add(speaker)) Resources.Load<Texture2D>("UI/portrait_" + speaker);
        }

        System.Collections.IEnumerator WarmSfx()
        {
            if (_manifest?.sfx == null) yield break;
            // what the first hub visit plays (toasts, fanfares, Mossby's hello): load these before the first
            // frame, under the boot screen, so even a player who clicks straight through never waits on a disk read
            foreach (var e in _manifest.sfx)
                if (System.Array.IndexOf(Priority, e.id) >= 0)
                {
                    Clip(e.file);
                    if (e.variants != null) foreach (var v in e.variants) Clip(v);
                }
            if (_manifest.vo != null)
                foreach (var v in _manifest.vo)
                    if (v.id != null && (v.id.Contains("greet") || Web.On && v.trigger == "clover.intro")) { if (Web.On) Web.VoiceFetch(OnPage(v.file)); else Clip(v.file); }
            yield return null;
            int n = 0;
            foreach (var e in _manifest.sfx)
            {
                if (_warmDone) yield break;
                Clip(e.file);
                if (e.variants != null) foreach (var v in e.variants) Clip(v);
                if (++n % 4 == 0) yield return null;
            }
            // speaker portraits (subtitles, hub bubble): decoding a portrait on first use cost ~40 ms in the hub
            if (_manifest.vo != null)
            {
                foreach (var v in _manifest.vo)
                    if (!string.IsNullOrEmpty(v.speaker) && !_portraits.Contains(v.speaker))
                    {
                        if (_warmDone) yield break;
                        Portrait(v.speaker);
                        yield return null;
                    }
            }
            // voice lines are compressed in memory: load them too, one a frame, so the first greeting never stalls
            if (_manifest.vo != null && !Web.On)
                foreach (var v in _manifest.vo) { if (_warmDone) yield break; Clip(v.file); yield return null; }
            _warmDone = true;
        }

        AudioSource NewSource()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            return s;
        }

        AudioClip Clip(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (_clips.TryGetValue(file, out var c)) return c;
            Shatterday.Core.Telemetry.Mark("load", file);
            c = Resources.Load<AudioClip>(file);
            _clips[file] = c;
            return c;
        }

        readonly Dictionary<string, SfxEntry> _sfxAlias = new Dictionary<string, SfxEntry>();
        static float SfxVol => Settings.Current.sfxVolume;
        static float MusicVol => Settings.Current.musicVolume;
        static float VoiceVol => Settings.Current.voiceVolume;

        // ─── SFX ───
        public void PlaySfx(string id, float volume = 1f, float pitch = 1f, float minInterval = 0.03f)
        {
            if (!_sfx.TryGetValue(id, out var e))
            {
                // allow ids with implicit numbered variants e.g. "rock_crumble" → rock_crumble_1..3 (remembered)
                if (!_sfxAlias.TryGetValue(id, out e))
                {
                    _sfx.TryGetValue(id + "_1", out e);
                    _sfxAlias[id] = e;
                }
                if (e == null) return;
            }
            if (_lastPlayed.TryGetValue(id, out var t) && Time.unscaledTime - t < minInterval) return;
            _lastPlayed[id] = Time.unscaledTime;
            string file = e.file;
            if (e.variants != null && e.variants.Length > 0)
            {
                int k = UnityEngine.Random.Range(0, e.variants.Length + 1);
                if (k < e.variants.Length) file = e.variants[k];
            }
            var clip = Clip(file);
            if (clip == null) return;
            AudioSource src = null;
            foreach (var s in _pool) if (!s.isPlaying) { src = s; break; }
            if (src == null) { src = NewSource(); _pool.Add(src); }
            src.clip = clip;
            src.volume = Mathf.Clamp01(e.volume * volume * SfxVol);
            src.pitch = pitch * UnityEngine.Random.Range(0.95f, 1.05f);
            src.loop = false;
            src.Play();
            Telemetry.Count("sfx");
        }

        public void SetLoop(string id, bool on, float volume = 1f, float pitch = 1f)
        {
            _loops.TryGetValue(id, out var src);
            if (!on)
            {
                if (src && src.isPlaying) src.Stop();
                return;
            }
            if (src == null)
            {
                if (!_sfx.TryGetValue(id, out var e)) return;
                var clip = Clip(e.file);
                if (clip == null) return;
                src = NewSource();
                src.clip = clip;
                src.loop = true;
                _loops[id] = src;
            }
            src.volume = Mathf.Clamp01(volume * SfxVol * (_sfx.TryGetValue(id, out var ee) ? ee.volume : 1f));
            src.pitch = pitch;
            if (!src.isPlaying) src.Play();
            Telemetry.Count("sfx_loop");
        }

        public void StopAllLoops() { foreach (var kv in _loops) if (kv.Value) kv.Value.Stop(); }

        // ─── music ───
        public void PlayMusic(string id, float fade = 1.5f)
        {
            Shatterday.Core.Telemetry.Mark("music", id);
            if (_currentMusic == id) return;
            if (!_music.TryGetValue(id, out var m)) return;
            var clip = Web.On ? null : Clip(m.file);
            if (clip == null && !Web.On) return;
            _currentMusic = id;
            int next = 1 - _musicActive;
            SetMusic(next, 0f);
            if (Web.On) Web.MusicPlay(next, OnPage(m.file), m.loop);
            else
            {
                var src = _musicSrc[next];
                src.clip = clip;
                src.loop = m.loop;
                src.Play();
            }
            // only the previous crossfade: StopAllCoroutines here used to kill the SFX warm-up mid-way at boot
            if (_xfade != null) StopCoroutine(_xfade);
            _xfade = StartCoroutine(Crossfade(_musicActive, next, fade));
            _musicActive = next;
        }

        System.Collections.IEnumerator Crossfade(int from, int to, float dur)
        {
            float t = 0, startFrom = GetMusic(from);
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / dur);
                SetMusic(from, Mathf.Lerp(startFrom, 0, k));
                SetMusic(to, Mathf.Lerp(0, MusicTarget, k));
                yield return null;
            }
            if (Web.On) Web.MusicStop(from); else _musicSrc[from].Stop();
            _xfade = null;
        }

        void Update()
        {
            using var __probe = Shatterday.Core.Telemetry.Watch("AudioManager.Update");
            float dt = Time.unscaledDeltaTime;
            // duck the music under voice lines so every word lands
            bool speaking = VoiceOn;
            _duck = Mathf.MoveTowards(_duck, speaking ? 0.45f : 1f, dt * (speaking ? 3f : 0.8f));
            if (_musicSrc != null && _xfade == null && (Web.On ? _currentMusic != null : _musicSrc[_musicActive].isPlaying)) SetMusic(_musicActive, Mathf.MoveTowards(GetMusic(_musicActive), MusicTarget, dt));
            // underground the score goes soft and far away, as if heard through the rock
            float want = Time.unscaledTime - _muffleStamp < 0.3f ? _muffleWant : 0f;
            _muffle = Mathf.MoveTowards(_muffle, want, dt * 1.5f);
            if (_musicLp) _musicLp.cutoffFrequency = Mathf.Lerp(22000f, 1400f, Mathf.Pow(_muffle, 0.6f));
            if (Web.On && _muffle != _webMuffle) { _webMuffle = _muffle; Web.MusicMuffle(Mathf.Lerp(22000f, 1400f, Mathf.Pow(_muffle, 0.6f))); }
        }

        // ─── voice ───
        public bool Say(string trigger, bool interrupt = false)
        {
            Shatterday.Core.Telemetry.Mark("vo", trigger);
            if (!_voByTrigger.TryGetValue(trigger, out var list) || list.Count == 0) return false;
            if (!interrupt && Time.unscaledTime < _voiceBusyUntil) return false;
            _voCursor.TryGetValue(trigger, out int cur);
            var v = list[cur % list.Count];
            _voCursor[trigger] = cur + 1;
            var clip = Web.On ? null : Clip(v.file);
            if (Web.On)
            {
                Web.Voice(OnPage(v.file), VoiceVol);
                _voiceBusyUntil = Time.unscaledTime + (v.duration > 0f ? v.duration : 3f) + 0.4f;
            }
            else if (clip != null)
            {
                _voice.clip = clip;
                _voice.volume = VoiceVol;
                _voice.Play();
                _voiceBusyUntil = Time.unscaledTime + clip.length + 0.4f;
            }
            else _voiceBusyUntil = Time.unscaledTime + 3f;
            if (Settings.Current.subtitles) Subtitle?.Invoke(v.speaker, v.text);
            return true;
        }

        public bool HasTrigger(string trigger) => _voByTrigger.ContainsKey(trigger);
    }

    /// <summary>Static shorthand so gameplay code never null-checks the manager.</summary>
    public static class Sfx
    {
        public static void Play(string id, float volume = 1f, float pitch = 1f, float minInterval = 0.03f) => AudioManager.Instance?.PlaySfx(id, volume, pitch, minInterval);
        public static void Loop(string id, bool on, float volume = 1f, float pitch = 1f) => AudioManager.Instance?.SetLoop(id, on, volume, pitch);
        public static void Music(string id) => AudioManager.Instance?.PlayMusic(id);
        public static bool Say(string trigger, bool interrupt = false) => AudioManager.Instance != null && AudioManager.Instance.Say(trigger, interrupt);
    }
}
