using System;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Shatterday.Core
{
    /// <summary>
    /// The browser under the web build: its loading screen, saves, streamed sound, mouse lock and full screen
    /// (WebGLTemplates/Shatterday/shell/shell.js does the work, Plugins/WebGL/Shatterday.jslib is the bridge).
    /// Off the web <see cref="On"/> is false and every call does nothing.
    /// </summary>
    public static class Web
    {
        [Flags] enum Flag { TouchDevice = 1, Touching = 2, PointerLocked = 4, PointerNever = 8, VoicePlaying = 16, SaveTrouble = 32, Fullscreen = 64, CanFullscreen = 128 }
        static int _flags, _flagsFrame = -1;

#if UNITY_WEBGL && !UNITY_EDITOR
        public static readonly bool On = true;
        [DllImport("__Internal")] static extern void ShatWebBoot();
        [DllImport("__Internal")] static extern void ShatWebProgress(float p, string text);
        [DllImport("__Internal")] static extern void ShatWebReady();
        [DllImport("__Internal")] static extern void ShatWebBusy(string text);
        [DllImport("__Internal")] static extern void ShatWebIdle();
        [DllImport("__Internal")] static extern void ShatWebGuard(int on);
        [DllImport("__Internal")] static extern int ShatWebFlags();
        [DllImport("__Internal")] static extern void ShatWebPointer(int on);
        [DllImport("__Internal")] static extern void ShatWebFullscreen();
        [DllImport("__Internal")] static extern void ShatWebSharpness(float v);
        [DllImport("__Internal")] static extern int ShatWebFileSize(string key);
        [DllImport("__Internal")] static extern void ShatWebFileRead(string key, byte[] into, int length);
        [DllImport("__Internal")] static extern void ShatWebFilePut(string key, byte[] from, int length);
        [DllImport("__Internal")] static extern void ShatWebFileDelete(string key);
        [DllImport("__Internal")] static extern void ShatWebCommit();
        [DllImport("__Internal")] static extern string ShatWebLocalGet(string key);
        [DllImport("__Internal")] static extern void ShatWebLocalSet(string key, string value);
        [DllImport("__Internal")] static extern void ShatWebMusicPlay(int slot, string id, int loop);
        [DllImport("__Internal")] static extern void ShatWebMusicStop(int slot);
        [DllImport("__Internal")] static extern void ShatWebMusicVolume(int slot, float v);
        [DllImport("__Internal")] static extern void ShatWebMusicMuffle(float hz);
        [DllImport("__Internal")] static extern void ShatWebVoice(string id, float volume);
        [DllImport("__Internal")] static extern void ShatWebVoiceFetch(string id);
        [DllImport("__Internal")] static extern void ShatWebVoiceStop();
#else
        public static readonly bool On = false;
        static void ShatWebBoot() { }
        static void ShatWebProgress(float p, string text) { }
        static void ShatWebReady() { }
        static void ShatWebBusy(string text) { }
        static void ShatWebIdle() { }
        static void ShatWebGuard(int on) { }
        static int ShatWebFlags() => 0;
        static void ShatWebPointer(int on) { }
        static void ShatWebFullscreen() { }
        static void ShatWebSharpness(float v) { }
        static int ShatWebFileSize(string key) => -1;
        static void ShatWebFileRead(string key, byte[] into, int length) { }
        static void ShatWebFilePut(string key, byte[] from, int length) { }
        static void ShatWebFileDelete(string key) { }
        static void ShatWebCommit() { }
        static string ShatWebLocalGet(string key) => "";
        static void ShatWebLocalSet(string key, string value) { }
        static void ShatWebMusicPlay(int slot, string id, int loop) { }
        static void ShatWebMusicStop(int slot) { }
        static void ShatWebMusicVolume(int slot, float v) { }
        static void ShatWebMusicMuffle(float hz) { }
        static void ShatWebVoice(string id, float volume) { }
        static void ShatWebVoiceFetch(string id) { }
        static void ShatWebVoiceStop() { }
#endif

        static bool Has(Flag f)
        {
            if (!On) return false;
            if (_flagsFrame != Time.frameCount) { _flagsFrame = Time.frameCount; _flags = ShatWebFlags(); }
            return (_flags & (int)f) != 0;
        }

        // ─── the page ───
        public static void Boot() => ShatWebBoot();
        /// <summary>The loading bar's last stretch (0..1), which belongs to the game.</summary>
        public static void Progress(float p, string text = null) => ShatWebProgress(p, text ?? "");
        /// <summary>The first picture is drawn: the loading screen goes.</summary>
        public static void Ready() => ShatWebReady();
        /// <summary>The loading screen again, for a long step (a new asteroid). Give it two frames to show.</summary>
        public static void Busy(string text) => ShatWebBusy(text);
        public static void Idle() => ShatWebIdle();
        /// <summary>Ask before the tab closes (a shift isn't saved until it ends).</summary>
        public static void Guard(bool on) => ShatWebGuard(on ? 1 : 0);
        public static bool CanFullscreen => Has(Flag.CanFullscreen);
        public static bool Fullscreen => Has(Flag.Fullscreen);
        public static void ToggleFullscreen() => ShatWebFullscreen();
        /// <summary>1 = full resolution, down to 0.5 for a slow machine.</summary>
        public static void Sharpness(float v) => ShatWebSharpness(v);

        // ─── input ───
        /// <summary>A phone or a tablet (no mouse), decided when the page loads.</summary>
        public static bool TouchDevice => Has(Flag.TouchDevice);
        /// <summary>The last thing used was a finger, not a mouse.</summary>
        public static bool Touching => Has(Flag.Touching);
        public static bool PointerLocked => Has(Flag.PointerLocked);
        /// <summary>This page may never lock the mouse (a strict iframe): the look works unlocked.</summary>
        public static bool PointerNever => Has(Flag.PointerNever);
        /// <summary>How often the browser took the mouse back by itself (Escape, another window).</summary>
        public static int PointerLost { get { Has(0); return On ? (_flags >> 8) & 0xffff : 0; } }
        public static void WantPointer(bool on) => ShatWebPointer(on ? 1 : 0);

        // ─── saves ───
        /// <summary>The browser refuses to store the save (a private window, a full disk).</summary>
        public static bool SaveTrouble => Has(Flag.SaveTrouble);
        public static bool FileExists(string key) => ShatWebFileSize(key) >= 0;
        public static byte[] FileRead(string key)
        {
            int n = ShatWebFileSize(key);
            if (n < 0) return null;
            var b = new byte[n];
            if (n > 0) ShatWebFileRead(key, b, n);
            return b;
        }
        /// <summary>Puts a file in the next <see cref="Commit"/>; every file of one commit is stored, or none.</summary>
        public static void FilePut(string key, byte[] bytes, int length) => ShatWebFilePut(key, bytes, length);
        public static void FileDelete(string key) => ShatWebFileDelete(key);
        public static void Commit() => ShatWebCommit();
        public static string LocalGet(string key) => ShatWebLocalGet(key);
        public static void LocalSet(string key, string value) => ShatWebLocalSet(key, value);

        // ─── sound streamed from the page's audio folder ───
        public static void MusicPlay(int slot, string file, bool loop) => ShatWebMusicPlay(slot, file, loop ? 1 : 0);
        public static void MusicStop(int slot) => ShatWebMusicStop(slot);
        public static void MusicVolume(int slot, float v) => ShatWebMusicVolume(slot, v);
        public static void MusicMuffle(float hz) => ShatWebMusicMuffle(hz);
        public static void Voice(string file, float volume) => ShatWebVoice(file, volume);
        public static void VoiceFetch(string file) => ShatWebVoiceFetch(file);
        public static void VoiceStop() => ShatWebVoiceStop();
        public static bool VoicePlaying => Has(Flag.VoicePlaying);
    }

    /// <summary>What the player is holding.</summary>
    public static class Device
    {
        /// <summary>A phone or a tablet, in the app or in the browser.</summary>
        public static bool Mobile => Application.isMobilePlatform || Web.TouchDevice;
    }
}
