// Real clicks, keys, fingers or a pretend controller on the browser version, with screenshots.
//   node act.mjs <builds/web | URL> [browser=firefox] [w= h= dsf= touch=1 pad=1 profile=<folder, kept between runs> shots=<folder>] -- <steps>
// steps: click:x,y  tap:x,y  key:Escape  down:w  up:w  move:dx,dy  mdown  mup  pad:A  hold:RT  let:RT  axes:lx,ly,rx,ry
//        wait:ms  size:w,h  shot:name  state  reload  close (the tab, at once)  reopen
import fs from 'node:fs'; import path from 'node:path'; import { open, options } from './lib.mjs';
const cut = process.argv.indexOf('--'), where = process.argv[2], o = options(process.argv.slice(3, cut)), steps = process.argv.slice(cut + 1);
const shots = o.shots || 'shots'; fs.mkdirSync(shots, { recursive: true });
const pretendPad = () => {
  const pad = { id: 'Xbox 360 Controller (STANDARD GAMEPAD Vendor: 045e Product: 028e)', index: 0, connected: true, mapping: 'standard', timestamp: 1, axes: [0, 0, 0, 0], buttons: Array.from({ length: 17 }, () => ({ pressed: false, touched: false, value: 0 })) };
  let on = false; window.__pad = pad;
  window.__padOn = () => { on = true; const e = new Event('gamepadconnected'); e.gamepad = pad; window.dispatchEvent(e); };
  navigator.getGamepads = () => on ? [pad, null, null, null] : [null, null, null, null];
};
const buttons = { A: 0, B: 1, X: 2, Y: 3, LB: 4, RB: 5, LT: 6, RT: 7, BACK: 8, START: 9, UP: 12, DOWN: 13, LEFT: 14, RIGHT: 15 };
let g, p, opened = false, x = 640, y = 360;
const start = async () => {
  g = await open({ where: opened && !/^https?:/.test(where) ? `http://localhost:${o.port || 8140}/` : where, browser: o.browser, port: +(o.port || 8140), w: +(o.w || 1280), h: +(o.h || 720), dsf: +(o.dsf || 1), touch: !!o.touch, profile: o.profile && path.resolve(o.profile), init: o.pad ? pretendPad : undefined });
  opened = true; p = g.p; await p.goto(g.url); await g.ready(); await p.waitForTimeout(500);
  if (o.pad) { await p.evaluate(() => __padOn()); await p.waitForTimeout(300); }
};
const press = (b, v) => p.evaluate(([b, v]) => { __pad.buttons[b] = { pressed: !!v, touched: !!v, value: v }; __pad.timestamp = performance.now(); }, [buttons[b], v]);
const does = {
  click: async (a, b) => { x = a; y = b; await p.mouse.move(x, y); await p.waitForTimeout(60); await p.mouse.down(); await p.waitForTimeout(60); await p.mouse.up(); },
  tap: (a, b) => p.touchscreen.tap(a, b),
  move: async (a, b) => { for (let i = 0; i < 10; i++) { await p.mouse.move(x += a / 10, y += b / 10); await p.waitForTimeout(16); } },
  mdown: () => p.mouse.down(), mup: () => p.mouse.up(),
  axes: (...a) => p.evaluate(a => { __pad.axes = a; __pad.timestamp = performance.now(); }, a),
  size: (w, h) => p.setViewportSize({ width: w, height: h }),
  wait: ms => p.waitForTimeout(ms),
};
const named = {
  key: k => p.keyboard.press(k, { delay: 60 }), down: k => p.keyboard.down(k), up: k => p.keyboard.up(k),
  pad: async b => { await press(b, 1); await p.waitForTimeout(90); await press(b, 0); await p.waitForTimeout(250); }, hold: b => press(b, 1), let: b => press(b, 0),
  shot: n => p.screenshot({ path: path.join(shots, n + '.png') }),
  state: async () => console.log(g.T(), JSON.stringify(await p.evaluate(() => ({ sound: Shatterday.engineAudio?.()?.state, saves: Shatterday.writes, saveTrouble: Shatterday.saveTrouble, mouseLocked: Shatterday.pointerLocked, touching: Shatterday.touching, asksBeforeClosing: Shatterday.guard, canvas: [game.width, game.height] })))),
  reload: async () => { await p.reload(); await g.ready(); await p.waitForTimeout(500); },
  close: async () => { if (o.profile) await g.ctx.newPage(); await p.close({ runBeforeUnload: false }); await g.close(); }, reopen: start,
};
await start();
for (const step of steps) {
  const [name, arg = ''] = step.split(/:(.*)/s);
  if (does[name]) await does[name](...arg.split(',').filter(Boolean).map(Number)); else if (named[name]) await named[name](arg); else throw new Error('no step ' + step);
}
console.log('page errors:', g.errors().map(e => e.t.slice(0, 200)));
await g.close().catch(() => {}); process.exit(0);
