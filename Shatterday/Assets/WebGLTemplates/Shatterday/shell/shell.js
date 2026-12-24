// The browser side of SHATTERDAY: loads the game, and does for it what a web page does better than the engine:
// saves (IndexedDB), streamed music and voices (Web Audio), the mouse lock, full screen, and the loading screen.
// The game calls these through Assets/Plugins/WebGL/Shatterday.jslib; Scripts/Core/Web.cs is the C# end.
(() => {
  "use strict";
  const B = window.SHATTERDAY_BUILD;
  const $ = id => document.getElementById(id);
  const canvas = $("game");
  const S = window.Shatterday = { unity: null, module: null };
  const now = () => performance.now();

  // ─────────────────────────── loading screen ───────────────────────────
  const loader = $("loader"), label = $("label"), fill = $("fill"), track = $("track");
  let shown = 0;
  function progress(p, text) {
    shown = Math.max(shown, Math.min(1, p));
    fill.style.setProperty("--p", (shown * 100).toFixed(1) + "%");
    track.setAttribute("aria-valuenow", Math.round(shown * 100));
    if (text) label.textContent = text;
  }
  /** The game reports its own last stretch (0..1): warming shaders, shaping the asteroid. */
  S.progress = (p, text) => progress(0.8 + 0.2 * p, text);
  /** The first picture is on the canvas. */
  S.ready = () => { progress(1); loader.classList.remove("on"); S.isReady = true; canvas.focus({ preventScroll: true }); };
  /** The veil for a long step inside the game (a new asteroid): no numbers, the bar fills by itself. */
  S.busy = text => { label.textContent = text; track.classList.remove("busy"); void track.offsetWidth; track.classList.add("busy"); loader.classList.add("on"); };
  S.idle = () => loader.classList.remove("on");

  function stop(head, text, retry = true) {
    $("stopHead").textContent = head; $("stopText").textContent = text;
    $("stopRetry").style.display = retry ? "" : "none";
    $("stop").classList.add("on");
    if (document.pointerLockElement) document.exitPointerLock();
  }
  $("stopRetry").onclick = () => location.reload();

  // ─────────────────────────── saves ───────────────────────────
  // Every file is read into memory before the game starts, so the game can load at once and in order. A write goes
  // to memory and to IndexedDB in one transaction (the state and its asteroid never split), committed right away so
  // a tab closed a moment later still has it.
  const files = new Map(), pending = new Map();
  let db = null;
  S.saveTrouble = false;
  const openDb = () => new Promise(done => {
    let r;
    try { r = indexedDB.open("shatterday", 1); } catch { return done(null); }
    r.onupgradeneeded = () => r.result.createObjectStore("files");
    r.onsuccess = () => { const d = r.result; d.onversionchange = () => { d.close(); if (db === d) db = null; }; d.onclose = () => { if (db === d) db = null; }; done(d); };
    r.onerror = r.onblocked = () => done(null);
  });
  async function loadSaves() {
    db = await Promise.race([openDb(), new Promise(r => setTimeout(r, 5000, null))]);
    if (!db) { S.saveTrouble = true; return; }
    await new Promise(done => {
      try {
        const q = db.transaction("files").objectStore("files").openCursor();
        q.onsuccess = () => { const c = q.result; if (!c) return done(); files.set(c.key, new Uint8Array(c.value)); c.continue(); };
        q.onerror = () => done();
      } catch { done(); }
    });
    // ask the browser not to throw the save away when it runs low on space (Firefox would ask the player, so not there)
    if (files.size && navigator.storage?.persist && !/Firefox/.test(navigator.userAgent)) navigator.storage.persist().catch(() => {});
  }
  S.fileSize = key => files.has(key) ? files.get(key).length : -1;
  S.fileRead = (key, into) => { const f = files.get(key); if (f) into.set(f.subarray(0, into.length)); };
  S.filePut = (key, bytes) => { const copy = bytes.slice(); files.set(key, copy); pending.set(key, copy); };
  S.fileDelete = key => { files.delete(key); pending.set(key, null); };
  S.commit = () => { if (pending.size) write(new Map(pending), true); pending.clear(); };
  S.writes = { begun: 0, done: 0 };
  function write(batch, again) {
    S.writes.begun++;
    const failed = why => {
      // Safari drops the connection of a page that slept: open it again and write once more
      if (again) { S.writes.begun--; openDb().then(d => { db = d; d ? write(batch, false) : (S.saveTrouble = true); }); }
      else { S.saveTrouble = true; console.warn("SHATTERDAY: the browser refused the save:", why); }
    };
    if (!db) return failed("no database");
    try {
      const tx = db.transaction("files", "readwrite", { durability: "strict" });
      const store = tx.objectStore("files");
      for (const [k, v] of batch) v ? store.put(v, k) : store.delete(k);
      tx.oncomplete = () => { S.writes.done++; S.saveTrouble = false; };
      tx.onabort = () => failed(tx.error);
      tx.commit?.();
    } catch (e) { failed(e); }
  }
  // settings: small and synchronous
  const memo = {};
  S.localGet = k => { try { return localStorage.getItem(k) ?? memo[k] ?? ""; } catch { return memo[k] ?? ""; } };
  S.localSet = (k, v) => { memo[k] = v; try { localStorage.setItem(k, v); } catch { /* private window: this visit only */ } };

  // ─────────────────────────── pointer, keys, touch ───────────────────────────
  const coarse = matchMedia("(hover: none) and (pointer: coarse)");
  S.touchDevice = coarse.matches || (navigator.maxTouchPoints > 1 && /iPad|iPhone|Android/.test(navigator.userAgent));
  S.touching = S.touchDevice;          // what the player used last
  let want = false, locked = false, own = false, leftAt = -1e9, retry = 0, refusals = 0;
  S.pointerLocked = false;
  S.pointerLost = 0;                   // times the browser took the mouse back (Escape, another window)
  S.pointerNever = !("requestPointerLock" in canvas);
  function lock() {
    clearTimeout(retry);
    if (!want || S.pointerNever || S.touching || document.pointerLockElement === canvas) return;
    // Chrome refuses a new lock for a second and a bit after Escape: wait it out, the click still counts
    const wait = leftAt + 1350 - now();
    if (wait > 0) { retry = setTimeout(lock, wait); return; }
    if (navigator.userActivation && !navigator.userActivation.isActive) return;   // the next click or key asks again
    try {
      const p = canvas.requestPointerLock();
      if (p?.catch) p.catch(() => { if (++refusals >= 4 && !locked) S.pointerNever = true; });
    } catch { S.pointerNever = true; }
  }
  S.pointer = on => {
    want = on;
    if (on) lock();
    else { clearTimeout(retry); if (document.pointerLockElement) { own = true; document.exitPointerLock(); } }
  };
  document.addEventListener("pointerlockchange", () => {
    const is = document.pointerLockElement === canvas;
    if (is) refusals = 0;
    if (locked && !is) { if (!own) { leftAt = now(); if (want) { want = false; S.pointerLost++; } } own = false; }
    locked = S.pointerLocked = is;
  });
  addEventListener("pointerdown", e => {
    S.touching = e.pointerType === "touch";
    if (e.target === canvas) canvas.focus({ preventScroll: true });
    wake(); lock();
  }, true);
  addEventListener("pointermove", e => { if (e.pointerType === "mouse" && (e.movementX || e.movementY)) S.touching = false; }, true);
  addEventListener("keydown", e => { if (e.key !== "Escape") { wake(); lock(); } }, true);
  addEventListener("pointerup", () => { wake(); lock(); }, true);       // Safari counts the release, not the press
  addEventListener("touchend", () => wake(), true);
  addEventListener("contextmenu", e => e.preventDefault());
  // pinch and double-tap zoom would tear the canvas away from the fingers
  for (const t of ["gesturestart", "dblclick"]) addEventListener(t, e => e.preventDefault());
  canvas.addEventListener("touchmove", e => e.preventDefault(), { passive: false });

  S.canFullscreen = !!(document.fullscreenEnabled || document.webkitFullscreenEnabled);
  S.fullscreen = () => {
    const d = document, el = d.documentElement;
    if (d.fullscreenElement || d.webkitFullscreenElement) { (d.exitFullscreen || d.webkitExitFullscreen).call(d); return; }
    const p = (el.requestFullscreen || el.webkitRequestFullscreen).call(el, { navigationUI: "hide" });
    p?.then?.(() => screen.orientation?.lock?.("landscape").catch(() => {})).catch(() => {});
  };
  S.isFullscreen = () => !!(document.fullscreenElement || document.webkitFullscreenElement);

  /** A shift in progress isn't saved until it ends: ask before the tab closes on one. */
  S.guard = false;
  addEventListener("beforeunload", e => { if (S.guard) { e.preventDefault(); e.returnValue = ""; } });

  // ─────────────────────────── sound ───────────────────────────
  // Music and voices stream from audio/ as they are needed, so none of their 27 MB is in the first download.
  let ctx = null, filter = null, music = [], voiceGain = null, voiceNode = null, voiceTurn = 0;
  const lines = new Map();
  const SILENCE = "data:audio/wav;base64,UklGRiQAAABXQVZFZm10IBAAAAABAAEAQB8AAIA+AAACABAAZGF0YQAAAAA=";
  S.voicePlaying = false;
  /** Browsers keep a page silent until the first click or key. */
  function wake() {
    if (document.hidden) return;
    const other = S.engineAudio?.();
    if (other && other.state !== "running") other.resume().catch(() => {});
    if (!ctx) {
      const AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return;
      ctx = new AC();
      filter = ctx.createBiquadFilter(); filter.type = "lowpass"; filter.frequency.value = 22000; filter.Q.value = 0.5; filter.connect(ctx.destination);
      voiceGain = ctx.createGain(); voiceGain.connect(ctx.destination);
      for (const w of wanted) {
        const el = new Audio(); el.preload = "auto"; el.src = w.url || SILENCE; el.loop = w.loop;
        const gain = ctx.createGain(); gain.gain.value = w.volume;
        ctx.createMediaElementSource(el).connect(gain); gain.connect(filter);
        music.push({ el, gain, on: !!w.url, unlocked: false });
      }
    }
    if (ctx.state !== "running") ctx.resume().catch(() => {});
    // a play inside a click unlocks an element for good, whether it has music yet or not (iOS asks for each one)
    for (const m of music) if (!m.unlocked || (m.on && m.el.paused && !m.el.ended)) m.el.play().then(() => { m.unlocked = true; if (!m.on) m.el.pause(); }).catch(() => {});
  }
  const wanted = [{ url: "", loop: true, volume: 0 }, { url: "", loop: true, volume: 0 }];
  S.musicPlay = (i, id, loop) => {
    const url = B.audio + id + ".mp3";
    Object.assign(wanted[i], { url, loop });
    const m = music[i]; if (!m) return;
    m.on = true; m.el.loop = loop; m.el.src = url;
    if (!document.hidden) m.el.play().catch(() => {});
  };
  S.musicStop = i => { wanted[i].url = ""; const m = music[i]; if (m) { m.on = false; m.el.pause(); } };
  S.musicVolume = (i, v) => { wanted[i].volume = v; const m = music[i]; if (m) m.gain.gain.setTargetAtTime(v, ctx.currentTime, 0.015); };
  S.musicMuffle = hz => { if (filter) filter.frequency.setTargetAtTime(Math.min(hz, ctx.sampleRate / 2 - 100), ctx.currentTime, 0.05); };

  const line = id => {
    if (!lines.has(id)) {
      lines.set(id, fetch(B.audio + id + ".mp3").then(r => { if (!r.ok) throw new Error(r.status); return r.arrayBuffer(); }));
      lines.get(id).catch(() => lines.delete(id));
    }
    return lines.get(id);
  };
  /** Fetches a line ahead of its cue. */
  S.voiceFetch = id => { line(id).catch(() => {}); };
  S.voice = async (id, volume) => {
    S.voiceStop();
    const turn = voiceTurn;
    if (!ctx || ctx.state !== "running") return;     // no click yet: the subtitle says it
    S.voicePlaying = true;
    try {
      const buffer = await ctx.decodeAudioData((await line(id)).slice(0));
      if (turn !== voiceTurn) return;
      voiceGain.gain.value = volume;
      voiceNode = ctx.createBufferSource(); voiceNode.buffer = buffer; voiceNode.connect(voiceGain);
      voiceNode.onended = () => { if (turn === voiceTurn) S.voicePlaying = false; };
      voiceNode.start();
    } catch { if (turn === voiceTurn) S.voicePlaying = false; }
  };
  S.voiceStop = () => { voiceTurn++; S.voicePlaying = false; try { voiceNode?.stop(); } catch { /* not started */ } voiceNode = null; };

  // ─────────────────────────── in and out of view ───────────────────────────
  // The game saves (hub) or pauses (shift) the moment it is hidden, and is quiet until it is back.
  let hiddenSent = false;
  function hide() {
    if (!hiddenSent && S.isReady) { hiddenSent = true; try { S.unity?.SendMessage("GameRoot", "OnWebHidden"); } catch (e) { console.warn(e); } }
    for (const m of music) m.el.pause();
    ctx?.suspend().catch(() => {}); S.engineAudio?.()?.suspend?.().catch(() => {});
  }
  function show() {
    hiddenSent = false;
    if (!ctx) return;
    ctx.resume().catch(() => {}); S.engineAudio?.()?.resume?.().catch(() => {});
    for (const m of music) if (m.on && !m.el.ended) m.el.play().catch(() => {});
  }
  document.addEventListener("visibilitychange", () => document.hidden ? hide() : show());
  addEventListener("pagehide", hide);
  addEventListener("pageshow", e => { if (e.persisted) show(); });

  // ─────────────────────────── picture size ───────────────────────────
  // Sharp on a normal screen, but a 4K or phone panel at full density is four times the work for little to see.
  let sharp = 1;
  function density() {
    const w = canvas.clientWidth || innerWidth, h = canvas.clientHeight || innerHeight;
    const most = (S.touchDevice ? 1.5e6 : 2.6e6) * sharp;
    return Math.max(0.6, Math.min(devicePixelRatio || 1, Math.sqrt(most / Math.max(1, w * h))));
  }
  const fit = () => { if (S.module) S.module.devicePixelRatio = density(); };
  /** The game lowers this (1 → 0.5) when frames run long. */
  S.sharpness = v => { sharp = v; fit(); };
  addEventListener("resize", fit);

  // ─────────────────────────── start ───────────────────────────
  const total = () => B.framework.size + B.code.size + B.data.size;
  let got = 0;
  const words = [[0, "Packing the Teacup"], [0.3, "Pouring the tea"], [0.55, "Counting the coins"], [0.75, "Waking the Grumble"]];
  /** Fetches a gzipped file, unpacks it as it arrives and hands it to Unity as a blob. */
  async function fetchPacked(f, type) {
    const r = await fetch(f.url);
    if (!r.ok) throw Object.assign(new Error(f.url + ": " + r.status), { missing: r.status === 404 });
    const counted = r.body.pipeThrough(new TransformStream({
      transform(chunk, c) {
        got += chunk.length;
        const p = got / total();
        let text; for (const [at, t] of words) if (p >= at) text = t;
        progress(0.68 * p, text);
        c.enqueue(chunk);
      }
    }));
    const blob = await new Response(counted.pipeThrough(new DecompressionStream("gzip")), { headers: { "Content-Type": type } }).blob();
    return URL.createObjectURL(blob);
  }
  const script = url => new Promise((ok, no) => {
    const s = document.createElement("script"); s.src = url; s.onload = ok; s.onerror = () => no(Object.assign(new Error(url), { missing: true })); document.body.append(s);
  });

  async function start() {
    const simd = WebAssembly?.validate?.(new Uint8Array([0,97,115,109,1,0,0,0,1,5,1,96,0,1,123,3,2,1,0,10,10,1,8,0,65,0,253,15,253,98,11]));
    const gl = document.createElement("canvas").getContext("webgl2");
    if (!simd || !window.DecompressionStream || !gl) {
      stop("This browser can't run it", !gl
        ? "SHATTERDAY needs WebGL 2, and this browser has it switched off or doesn't have it. Turn on hardware acceleration in the browser's settings, try another browser, or get the free download."
        : "SHATTERDAY needs a newer browser: Chrome, Edge or Firefox from the last couple of years, or Safari 16.4 and up. There's a free download too.", !gl);
      return;
    }
    gl.getExtension("WEBGL_lose_context")?.loseContext();
    const saves = loadSaves();
    const packed = !!B.data.size;
    let [data, code, framework] = [B.data.url, B.code.url, B.framework.url];
    if (packed) [data, code, framework] = await Promise.all([
      fetchPacked(B.data, "application/octet-stream"), fetchPacked(B.code, "application/wasm"), fetchPacked(B.framework, "text/javascript"), ]);
    await Promise.all([saves, window.createUnityInstance ? 0 : script(B.loader)]);
    const config = {
      dataUrl: data, codeUrl: code, frameworkUrl: framework, streamingAssetsUrl: "StreamingAssets",
      arguments: window.SHATTERDAY_ARGS || [], companyName: "Shatterday Team", productName: "SHATTERDAY", productVersion: B.version,
      devicePixelRatio: density(), autoSyncPersistentDataPath: true,
      showBanner: (msg, type) => console[type === "error" ? "error" : "warn"]("SHATTERDAY: " + msg),
      // the engine hands over every error on the page, a browser extension's too: only its own crashes stop the game
      errorHandler: err => {
        if (typeof err !== "string" || /RuntimeError|abort|memory|unreachable|out of bounds|signature mismatch|null function/i.test(err)) crashed(err);
        else console.error(err);
        return true;
      },
    };
    S.unity = await createUnityInstance(canvas, config, p => progress(0.68 + 0.12 * p, p > 0.2 ? "Waking the Grumble" : undefined));
    S.module = S.unity.Module; fit();
    if (packed) for (const u of [data, code, framework]) URL.revokeObjectURL(u);
  }
  function crashed(err) {
    console.error(err);
    stop("The game stopped", /memory|allocat/i.test(String(err))
      ? "The browser ran out of memory. Your last save is safe. Closing other tabs helps."
      : "Something broke. Your last save is safe: reload to pick up from it.");
  }
  canvas.addEventListener("webglcontextlost", () => { if (S.isReady) stop("The picture was lost", "The graphics driver reset. Your last save is safe: reload to pick up from it."); });

  start().catch(err => {
    // a page kept from before an update asks for files that are gone: fetch the page again, once
    if (err.missing && !/[?&]fresh/.test(location.search)) { location.replace(location.pathname + "?fresh=" + Date.now()); return; }
    console.error(err);
    stop("It didn't load", navigator.onLine === false ? "You seem to be offline. Try again when you're back." : "The download was cut short. Try again, or get the free download instead.");
  });
})();
