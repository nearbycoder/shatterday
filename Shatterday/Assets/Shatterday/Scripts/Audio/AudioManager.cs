using System;
using System.Collections.Generic;
using Shatterday.Core;
using UnityEngine;

namespace Shatterday.Audio
{
    [Serializable] public class MusicEntry { public string id, file, mood; public bool loop = true; public float bpm; }
    [Serializable] public class SfxEntry { public string id, file; public float volume = 1f; public string[] variants; }
    [Serializable] public class VoEntry { public string id, speaker, file, text, trigger; }
    [Serializable] public class AudioManifest { public MusicEntry[] music; public SfxEntry[] sfx; public VoEntry[] vo; }

    /// <summary>Music crossfades, pooled SFX with variants, and voice lines with subtitles.</summary>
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
        int _musicActive;
        string _currentMusic;
        AudioSource _voice;
        readonly List<AudioSource> _pool = new List<AudioSource>();
        readonly Dictionary<string, AudioSource> _loops = new Dictionary<string, AudioSource>();
        float _voiceBusyUntil;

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
            for (int i = 0; i < 2; i++)
            {
                _musicSrc[i] = gameObject.AddComponent<AudioSource>();
                _musicSrc[i].loop = true;
                _musicSrc[i].playOnAwake = false;
                _musicSrc[i].volume = 0;
                _musicSrc[i].priority = 0;
            }
            _voice = gameObject.AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.priority = 1;
            for (int i = 0; i < 16; i++) _pool.Add(NewSource());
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
            c = Resources.Load<AudioClip>(file);
            _clips[file] = c;
            return c;
        }

        static float SfxVol => Settings.Current.sfxVolume;
        static float MusicVol => Settings.Current.musicVolume;
        static float VoiceVol => Settings.Current.voiceVolume;

        // ─── SFX ───
        public void PlaySfx(string id, float volume = 1f, float pitch = 1f, float minInterval = 0.03f)
        {
            if (!_sfx.TryGetValue(id, out var e))
            {
                // allow ids with implicit numbered variants e.g. "rock_crumble" → rock_crumble_1..3
                if (!_sfx.TryGetValue(id + "_1", out e)) return;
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
        }

        public void StopAllLoops() { foreach (var kv in _loops) if (kv.Value) kv.Value.Stop(); }

        // ─── music ───
        public void PlayMusic(string id, float fade = 1.5f)
        {
            if (_currentMusic == id) return;
            if (!_music.TryGetValue(id, out var m)) return;
            var clip = Clip(m.file);
            if (clip == null) return;
            _currentMusic = id;
            int next = 1 - _musicActive;
            var src = _musicSrc[next];
            src.clip = clip;
            src.loop = m.loop;
            src.volume = 0;
            src.Play();
            StopAllCoroutines();
            StartCoroutine(Crossfade(_musicSrc[_musicActive], src, fade));
            _musicActive = next;
        }

        System.Collections.IEnumerator Crossfade(AudioSource from, AudioSource to, float dur)
        {
            float t = 0, startFrom = from.volume;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / dur);
                from.volume = Mathf.Lerp(startFrom, 0, k);
                to.volume = Mathf.Lerp(0, MusicVol * 0.8f, k);
                yield return null;
            }
            from.Stop();
        }

        void Update()
        {
            if (_musicSrc != null && _musicSrc[_musicActive].isPlaying) _musicSrc[_musicActive].volume = Mathf.MoveTowards(_musicSrc[_musicActive].volume, MusicVol * 0.8f, Time.unscaledDeltaTime);
        }

        // ─── voice ───
        public bool Say(string trigger, bool interrupt = false)
        {
            if (!_voByTrigger.TryGetValue(trigger, out var list) || list.Count == 0) return false;
            if (!interrupt && Time.unscaledTime < _voiceBusyUntil) return false;
            _voCursor.TryGetValue(trigger, out int cur);
            var v = list[cur % list.Count];
            _voCursor[trigger] = cur + 1;
            var clip = Clip(v.file);
            if (clip != null)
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
