// Opens the browser version in a real browser and waits for its title screen.
import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path';
import * as pw from 'playwright';

const types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.webp': 'image/webp', '.gz': 'application/gzip', '.mp3': 'audio/mpeg', '.woff2': 'font/woff2' };
/** Serves a folder the way GitHub Pages does: no Content-Encoding on .gz files, no cross-origin isolation. */
export const serve = (root, port) => new Promise(done => {
  const s = http.createServer((q, r) => {
    let f = path.join(root, path.normalize(decodeURIComponent(q.url.split('?')[0])));
    if (fs.existsSync(f) && fs.statSync(f).isDirectory()) f = path.join(f, 'index.html');
    if (!fs.existsSync(f)) { r.writeHead(404); return r.end(); }
    r.writeHead(200, { 'Content-Type': types[path.extname(f)] || 'application/octet-stream', 'Content-Length': fs.statSync(f).size });
    fs.createReadStream(f).pipe(r);
  });
  s.listen(port, () => done(s));
});

/** where: a build folder (builds/web, builds/web-dev) or a URL. Firefox needs a screen for WebGL (headed, any DISPLAY). */
export async function open({ where, browser = 'chrome', port = 8123, w = 1280, h = 720, dsf = 1, touch = false, headed = browser === 'firefox', args = [], chromeArgs = [], init, profile, quiet = true }) {
  const web = /^https?:/.test(where);
  if (!web) await serve(where, port);
  const url = web ? where : `http://localhost:${port}/`;
  const how = { headless: !headed };
  if (browser === 'chrome') Object.assign(how, { channel: 'chrome', args: ['--use-angle=gl-egl', '--ignore-gpu-blocklist', ...chromeArgs] });
  if (browser === 'firefox') how.firefoxUserPrefs = { 'webgl.force-enabled': true };
  const page = { viewport: { width: w, height: h }, deviceScaleFactor: dsf, hasTouch: touch, ...(touch && browser !== 'firefox' ? { isMobile: true } : {}) };
  const type = pw[browser === 'chrome' ? 'chromium' : browser];
  const b = profile ? null : await type.launch(how);
  const ctx = profile ? await type.launchPersistentContext(profile, { ...how, ...page }) : await b.newContext(page);
  const t0 = Date.now(), T = () => ((Date.now() - t0) / 1000).toFixed(1) + 's', log = [];
  if (args.length) await ctx.addInitScript(a => { window.SHATTERDAY_ARGS = a; }, args);
  if (init) await ctx.addInitScript(init);
  const p = ctx.pages()[0] || await ctx.newPage();
  p.on('console', m => { log.push({ type: m.type(), t: m.text() }); if (!quiet || m.type() === 'error') console.log(T(), m.type(), m.text().slice(0, 500)); });
  p.on('pageerror', e => { log.push({ type: 'error', t: String(e) }); console.log(T(), 'page error', String(e).slice(0, 500)); });
  const ready = async (ms = 120000) => {
    await p.waitForFunction(() => window.Shatterday?.isReady || document.querySelector('#stop.on'), null, { timeout: ms, polling: 100 });
    const stop = await p.evaluate(() => document.querySelector('#stop.on')?.innerText);
    if (stop) throw new Error('the page stopped: ' + stop);
    console.log(T(), 'ready');
  };
  return { p, ctx, url, log, T, ready, errors: () => log.filter(l => l.type === 'error'), close: () => (b || ctx).close() };
}

/** key=value arguments after the fixed ones */
export const options = list => Object.fromEntries(list.map(a => { const k = a.indexOf('='); return k < 0 ? [a, '1'] : [a.slice(0, k), a.slice(k + 1)]; }));
