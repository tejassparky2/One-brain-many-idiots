// End-to-end: two people on one screen (+2 bots), a spectator joining mid-match, and a page refresh that resumes the seat.
const { chromium } = require('playwright');
const assert = require('assert');
const path = require('path');

const BASE = process.env.BASE_URL || 'http://localhost:5080/';
const OUT = process.env.OUT_DIR || path.join(__dirname, 'out');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  require('fs').mkdirSync(OUT, { recursive: true });
  const browser = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-unsafe-swiftshader'] });
  const errors = [];
  const mk = async (name) => {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
    const p = await ctx.newPage();
    p.on('pageerror', (e) => errors.push(name + ': ' + e.message));
    p.on('dialog', (d) => d.accept('Pat'));
    await p.goto(BASE);
    await p.fill('#home-name', name);
    return p;
  };
  const A = await mk('Host');
  await A.click('#btn-create');
  await A.waitForSelector('#lobby-code:not(:empty)');
  const code = await A.textContent('#lobby-code');
  await A.click('#btn-add-local');
  await sleep(600);
  await A.click('#btn-addbot'); await sleep(200); await A.click('#btn-addbot');
  await sleep(800);
  assert.strictEqual(await A.$$eval('#lobby-seats li', (l) => l.length), 4);
  await A.click('#btn-start');
  const S = () => A.evaluate(() => { const a = window.__onebrain.app; return { ph: a.last && a.last.ph, seats: a.seats.map((s) => ({ you: s.you, role: s.role, my: s.my, dev: s.input.describe() })) }; });
  for (let i = 0; i < 150; i++) { if ((await S()).ph === 'Gameplay') break; await sleep(200); }
  await A.keyboard.press('Escape');
  const st = await S();
  console.log('local seats:', JSON.stringify(st.seats));
  assert.strictEqual(st.seats.length, 2);
  assert.ok(st.seats.every((s) => s.role && s.my.length === 1), 'both local players got a role and a limb');

  const before = await A.evaluate(() => JSON.stringify(window.__onebrain.app.last.b));
  await A.keyboard.down('KeyL'); await sleep(1200); await A.keyboard.up('KeyL');
  await sleep(300);
  const after = await A.evaluate(() => JSON.stringify(window.__onebrain.app.last.b));
  assert.notStrictEqual(before, after, 'player 2 (IJKL) moved their limb');
  await A.screenshot({ path: path.join(OUT, 'local-two-players.png') });

  const W = await mk('Watcher');
  await W.fill('#home-code', code); await W.click('#btn-join');
  await sleep(2500);
  const w = await W.evaluate(() => { const a = window.__onebrain.app; return { spectator: a.seats[0].spectator, snaps: !!a.last, banner: !document.getElementById('hud-spectator').classList.contains('hidden'), my: a.seats[0].my, role: a.seats[0].role }; });
  console.log('spectator:', JSON.stringify(w));
  assert.ok(w.spectator && w.snaps && w.banner && w.my.length === 0 && !w.role, 'spectator watches without a role or a limb');
  await W.screenshot({ path: path.join(OUT, 'spectator.png') });

  const youBefore = st.seats[0].you;
  await A.reload();
  await sleep(3000);
  const r = await A.evaluate(() => { const a = window.__onebrain.app; return { you: a.seats[0].you, inGame: a.inGame, role: a.seats[0].role }; });
  console.log('after refresh:', JSON.stringify(r));
  assert.strictEqual(r.you, youBefore, 'same seat after refresh');
  assert.ok(r.inGame && r.role, 'back in the match with the briefing restored');
  assert.deepStrictEqual(errors, [], 'no page errors');
  console.log('PASS local-spectator-resume');
  await browser.close();
})().catch((e) => { console.error('FAIL', e); process.exit(1); });
