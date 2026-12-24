// The play bot in a real browser: whole days on screen, then the frame times and what went wrong.
//   node bot.mjs <builds/web | URL> [chrome|firefox] [days] [w= h= dsf= touch=1 seed= quality=0..2 cpu=<Chrome slow-down> port= limit=<s>]
import { open, options } from './lib.mjs';
const [, , where, browser = 'chrome', days = '1', ...rest] = process.argv, o = options(rest);
const g = await open({
  where, browser, port: +(o.port || 8123), w: +(o.w || 1920), h: +(o.h || 1080), dsf: +(o.dsf || 1), touch: !!o.touch,
  args: ['-shatterday-playbot', 'out', '-playbot-live', '-playbot-days', days, '-playbot-seed', o.seed || '4242'],
  init: o.quality ? `localStorage.setItem('shatterday.settings', '{"quality":${+o.quality}}')` : undefined,
});
if (o.cpu) await (await g.ctx.newCDPSession(g.p)).send('Emulation.setCPUThrottlingRate', { rate: +o.cpu });
let tele = null;
g.p.on('console', m => {
  const t = m.text();
  if (t.includes('playbot: telemetry ')) tele = JSON.parse(t.slice(t.indexOf('telemetry ') + 10));
  else if (/world:|web:|shaders|playbot: day/.test(t)) console.log(g.T(), t.trim().slice(0, 200));
});
await g.p.goto(g.url); await g.ready();
const end = Date.now() + 1000 * +(o.limit || 420 * +days);
while (!tele && Date.now() < end) await g.p.waitForTimeout(500);
if (tele) for (const k of ['frame', 'digFrame', 'uiIssues', 'errors']) if (k in tele) console.log(k, JSON.stringify(tele[k]));
if (tele) console.log('all', JSON.stringify(Object.fromEntries(Object.entries(tele).filter(([, v]) => typeof v !== 'object'))));
console.log(tele ? 'finished' : 'NOT FINISHED', '| page errors', g.errors().length, '| memory', JSON.stringify(await g.p.evaluate(() => Shatterday.unity.GetMetricsInfo?.())));
await g.close(); process.exit(tele && !g.errors().length ? 0 : 1);
