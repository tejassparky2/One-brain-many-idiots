// End-to-end: four separate browser clients play one match through the real UI.
// Needs a server started with ONEBRAIN_TURBO=1 (60-second matches). See e2e/README.md.
const { chromium } = require('playwright');
const assert = require('assert');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5080/';
const OUT = process.env.OUT_DIR || path.join(__dirname, 'out');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const shot = (p, name) => p.screenshot({ path: path.join(OUT, name) });

(async () => {
  require('fs').mkdirSync(OUT, { recursive: true });
  const browser = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-unsafe-swiftshader'] });
  const names = ['Ana', 'Ben', 'Cy', 'Dee'];
  const pages = [];
  const errors = [];
  for (const n of names) {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
    const p = await ctx.newPage();
    p.on('pageerror', (e) => errors.push(n + ' pageerror: ' + e.message));
    p.on('console', (m) => { if (m.type() === 'error') errors.push(n + ' console: ' + m.text()); });
    await p.goto(BASE);
    await p.fill('#home-name', n);
    pages.push(p);
  }
  const [A, ...rest] = pages;
  await A.click('#btn-create');
  await A.waitForSelector('#lobby-code:not(:empty)');
  const code = await A.textContent('#lobby-code');
  for (const p of rest) { await p.fill('#home-code', code); await p.click('#btn-join'); }
  await sleep(800);
  for (const p of rest) await p.click('#btn-ready');
  await sleep(500);
  await shot(A, 'lobby.png');
  await A.click('#btn-start');

  const S = (p) => p.evaluate(() => {
    const a = window.__onebrain.app, s = a.seats[0];
    return { phase: a.last ? a.last.ph : a.phase, you: s.you, role: s.role, my: s.my, body: a.last && a.last.b ? a.last.b.p : null, objs: a.last && a.last.o, over: [...s.overridden], at: a.last && a.last.at };
  });
  const waitPhase = async (ph, ms = 40000) => { const t0 = Date.now(); while (Date.now() - t0 < ms) { if ((await S(A)).phase === ph) return; await sleep(150); } throw new Error('timeout waiting for ' + ph); };
  await waitPhase('Gameplay');
  for (const p of pages) await p.keyboard.press('Escape');
  const st = await Promise.all(pages.map(S));
  st.forEach((s, i) => console.log(names[i], s.role, 'drives', JSON.stringify(s.my)));
  assert.strictEqual(st.filter((s) => s.role === 'Saboteur').length, 1, 'exactly one client was told it is the Saboteur');
  const owner = (c) => pages[st.findIndex((s) => s.my.includes(c))];
  const sabIdx = st.findIndex((s) => s.role === 'Saboteur');

  // Both leg players walk the body to the pantry with WASD (tap near the goal: four software-rendered pages are slow).
  const legs = [owner(2), owner(3)];
  const target = { x: 1.25, y: 1.1 };
  for (let i = 0; i < 120; i++) {
    const b = (await S(A)).body;
    const dx = target.x - b[0], dy = target.y - b[1];
    if (Math.abs(dx) < 0.25 && Math.abs(dy) < 0.25) break;
    const keys = [];
    if (dx < -0.25) keys.push('KeyA'); if (dx > 0.25) keys.push('KeyD');
    if (dy < -0.25) keys.push('KeyW'); if (dy > 0.25) keys.push('KeyS');
    const hold = Math.hypot(dx, dy) > 1 ? 350 : 90;
    await Promise.all(legs.map(async (p) => { for (const k of keys) await p.keyboard.down(k); }));
    await sleep(hold);
    await Promise.all(legs.map(async (p) => { for (const k of keys) await p.keyboard.up(k); }));
    await sleep(120);
  }
  const atPantry = (await S(A)).body;
  console.log('body near the pantry:', JSON.stringify(atPantry));

  // The left-arm player points at the carrot and holds the left mouse button.
  const arm = owner(0);
  const carrot = (await S(A)).objs.find((o) => o[1] === 0);
  const pt = await arm.evaluate(([x, y]) => window.__onebrain.scene.toScreen(x, y, 0.95), [carrot[2], carrot[3]]);
  await arm.mouse.move(pt.x, pt.y);
  await sleep(800);
  await arm.mouse.down();
  await sleep(600);
  const carrotHeld = !!((await S(A)).objs.find((o) => o[1] === 0)[5] & 2);
  console.log('carrot held through mouse input:', carrotHeld);
  assert.ok(carrotHeld, 'the left arm grabbed the carrot via the mouse');
  await shot(A, 'grab.png');

  // The Saboteur hijacks someone else's limb with a number key; only the victim is warned.
  await sleep(1500);
  const sab = pages[sabIdx];
  const victimCh = [0, 1, 2, 3].find((c) => !st[sabIdx].my.includes(c));
  await sab.keyboard.press('Digit' + (victimCh + 1));
  await sleep(600);
  const victim = owner(victimCh);
  const vs = await S(victim);
  const sabNow = await S(sab);
  console.log('hijacked channel', victimCh, '| victim warned:', vs.over.includes(victimCh), '| saboteur now drives', JSON.stringify(sabNow.my));
  assert.ok(vs.over.includes(victimCh), 'victim sees the override warning');
  assert.ok(sabNow.my.includes(victimCh), 'the saboteur drives the stolen channel');
  for (const [i, p] of pages.entries()) {
    if (p === victim) continue;
    assert.ok(!(await S(p)).over.length, names[i] + ' must not be warned about someone else being hijacked');
  }
  const panels = await Promise.all(pages.map((p) => p.evaluate(() => !document.getElementById('hud-sab').classList.contains('hidden'))));
  panels.forEach((v, i) => assert.strictEqual(v, i === sabIdx, 'saboteur panel only on the saboteur client'));
  await shot(sab, 'saboteur.png');
  await shot(victim, 'victim.png');
  await arm.mouse.up();

  // Meeting: the crew votes out the Saboteur (who votes skip).
  await waitPhase('Discussion');
  await sleep(800);
  await shot(A, 'meeting.png');
  await waitPhase('Voting');
  await sleep(300);
  await Promise.all(pages.map((p, i) => p.click(i === sabIdx ? '[data-vote="-1"]' : '[data-vote="' + st[sabIdx].you + '"]', { force: true, timeout: 6000 })));
  await sleep(300);
  await shot(pages[(sabIdx + 1) % 4], 'voting.png');
  await A.waitForSelector('#screen-results:not(.hidden)', { timeout: 120000 });
  await sleep(500);
  for (const [i, p] of pages.entries()) {
    const banner = await p.textContent('#results-card .result-banner');
    const reveal = await p.textContent('#results-card');
    console.log(names[i], 'results:', banner);
    assert.ok(reveal.includes('The Saboteur was ' + names[sabIdx]), 'results reveal the saboteur to ' + names[i]);
  }
  await shot(A, 'results.png');
  await A.click('#btn-results-close');
  await sleep(500);
  assert.ok(await A.isVisible('#screen-lobby'), 'back to the lobby');
  assert.deepStrictEqual(errors, [], 'no page errors');
  console.log('PASS four-clients');
  await browser.close();
})().catch((e) => { console.error('FAIL', e); process.exit(1); });
