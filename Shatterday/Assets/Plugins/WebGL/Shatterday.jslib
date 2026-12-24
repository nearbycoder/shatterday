// The thin bridge between Scripts/Core/Web.cs and the page (WebGLTemplates/Shatterday/shell/shell.js), which does the work.
mergeInto(LibraryManager.library, {
  $ShatterdayText: function (s) { var n = lengthBytesUTF8(s) + 1, p = _malloc(n); stringToUTF8(s, p, n); return p; },
  $ShatterdayText__deps: ['$lengthBytesUTF8', '$stringToUTF8', 'malloc'],

  ShatWebBoot__deps: ['$WEBAudio'],
  ShatWebBoot: function () { window.Shatterday.engineAudio = function () { return WEBAudio.audioContext; }; },
  ShatWebProgress: function (p, text) { window.Shatterday.progress(p, text ? UTF8ToString(text) : ""); },
  ShatWebReady: function () { window.Shatterday.ready(); },
  ShatWebBusy: function (text) { window.Shatterday.busy(UTF8ToString(text)); },
  ShatWebIdle: function () { window.Shatterday.idle(); },
  ShatWebGuard: function (on) { window.Shatterday.guard = !!on; },

  // one int with everything the game polls each frame:
  // 1 touch device, 2 last used touch, 4 mouse locked, 8 mouse can't be locked, 16 voice playing, 32 saves failing,
  // 64 full screen, 128 can go full screen, then the count of times the browser took the mouse back
  ShatWebFlags: function () {
    var s = window.Shatterday;
    return (s.touchDevice ? 1 : 0) | (s.touching ? 2 : 0) | (s.pointerLocked ? 4 : 0) | (s.pointerNever ? 8 : 0) | (s.voicePlaying ? 16 : 0)
      | (s.saveTrouble ? 32 : 0) | (s.isFullscreen() ? 64 : 0) | (s.canFullscreen ? 128 : 0) | ((s.pointerLost & 0xffff) << 8);
  },
  ShatWebPointer: function (on) { window.Shatterday.pointer(!!on); },
  ShatWebFullscreen: function () { window.Shatterday.fullscreen(); },
  ShatWebSharpness: function (v) { window.Shatterday.sharpness(v); },

  ShatWebFileSize: function (key) { return window.Shatterday.fileSize(UTF8ToString(key)); },
  ShatWebFileRead: function (key, into, length) { window.Shatterday.fileRead(UTF8ToString(key), HEAPU8.subarray(into >>> 0, (into >>> 0) + length)); },
  ShatWebFilePut: function (key, from, length) { window.Shatterday.filePut(UTF8ToString(key), HEAPU8.subarray(from >>> 0, (from >>> 0) + length)); },
  ShatWebFileDelete: function (key) { window.Shatterday.fileDelete(UTF8ToString(key)); },
  ShatWebCommit: function () { window.Shatterday.commit(); },
  ShatWebLocalGet__deps: ['$ShatterdayText'],
  ShatWebLocalGet: function (key) { return ShatterdayText(window.Shatterday.localGet(UTF8ToString(key))); },
  ShatWebLocalSet: function (key, value) { window.Shatterday.localSet(UTF8ToString(key), UTF8ToString(value)); },

  ShatWebMusicPlay: function (slot, id, loop) { window.Shatterday.musicPlay(slot, UTF8ToString(id), !!loop); },
  ShatWebMusicStop: function (slot) { window.Shatterday.musicStop(slot); },
  ShatWebMusicVolume: function (slot, v) { window.Shatterday.musicVolume(slot, v); },
  ShatWebMusicMuffle: function (hz) { window.Shatterday.musicMuffle(hz); },
  ShatWebVoice: function (id, v) { window.Shatterday.voice(UTF8ToString(id), v); },
  ShatWebVoiceFetch: function (id) { window.Shatterday.voiceFetch(UTF8ToString(id)); },
  ShatWebVoiceStop: function () { window.Shatterday.voiceStop(); },
});
