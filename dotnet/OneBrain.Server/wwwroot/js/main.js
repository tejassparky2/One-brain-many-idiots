import { Conn } from './net.js';
import { KitchenScene, PLAYER_COLORS } from './scene.js';
import { initInput, SeatInput, CH_NAMES, isArm, isLeg, mousePos, keyDown, connectedPads } from './input.js';
import * as sfx from './audio.js';

// ======================================================================= helpers
const $ = (id) => document.getElementById(id);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const clock = (sec) => { sec = Math.max(0, Math.ceil(sec)); return Math.floor(sec / 60) + ':' + String(sec % 60).padStart(2, '0'); };
const show = (id, on = true) => $(id).classList.toggle('hidden', !on);
/** Replaces an element's HTML only when it changed, so buttons are not swapped out under the pointer mid-click. */
const setHtml = (id, html) => { const el = $(id); if (el._html !== html) { el._html = html; el.innerHTML = html; } };

const PHASE_NAMES = { Loading: 'Loading', RoleAssignment: 'Roles', Warmup: 'Warm-up (practice)', Gameplay: 'Cooking', Discussion: 'Meeting: discuss', Voting: 'Meeting: vote', Resolution: 'Meeting: result', Results: 'Results' };
const HIJACK_TEXT = {
  Started: 'Hijack started!', NotSaboteur: 'Only the Saboteur can do that.', WrongPhase: 'Not now.', AbilitiesDisabled: 'Your powers are disabled.',
  InitialProtection: 'Too early: everyone is protected for the opening seconds.', OnCooldown: 'Still on cooldown.', NoCharges: 'No charges left.',
  AlreadyActive: 'A hijack is already running.', TargetIsOwnChannel: "That's your own limb.", TargetNotHumanControlled: 'Nobody is driving that channel.',
  TargetProtected: 'That player was hijacked recently and is protected.',
};
const PILOT_TEXT = { Accepted: 'You are now piloting it.', WrongPhase: 'Not now.', NotActive: "You can't pilot right now.", ChannelNotVacant: 'Someone already owns that channel.', ChannelTaken: 'Someone else is piloting it.', AlreadyPiloting: 'You already pilot a channel.' };
const VOTE_TEXT = { Accepted: 'Vote recorded.', NotVotingStage: 'Voting is not open.', NotEligible: "You can't vote this meeting.", InvalidTarget: "You can't vote for that player.", TooManyChanges: 'Too many vote changes.' };
const OUTCOME_TEXT = { CrewVictory: 'THE CREW WINS', SaboteurVictory: 'THE SABOTEUR WINS', NoContest: 'NO CONTEST', Aborted: 'MATCH ABORTED' };
const REASON_TEXT = { AllTasksCompleted: 'The soup was served!', MissionTimerExpired: 'Time ran out before the soup was served.', SaboteurDeparted: 'The Saboteur left the match.', HostLeft: 'The host left.', NotEnoughPlayers: 'Not enough players left.' };
const CONTROL_HINTS = {
  arm: 'Mouse reaches · hold Left click to grab · Right click to use (chop / tip / ladle / dial / throw) · F relax',
  leg: 'WASD step (move with the other leg!) · Space kick · or hold Left click to step toward the pointer',
  head: 'Mouse to look (you read the recipe card and the customers) · Click to ping',
  torso: 'WASD or mouse to turn · Space crouch (reach further) · Shift brace (steadier)',
};

// ======================================================================= settings
const settings = Object.assign({ name: '', volume: 0.6, scale: 1, reduced: false, contrast: false, labels: false }, JSON.parse(localStorage.getItem('ob.settings') || '{}'));
function saveSettings() { localStorage.setItem('ob.settings', JSON.stringify(settings)); applySettings(); }
function applySettings() {
  document.documentElement.style.setProperty('--ui-scale', settings.scale);
  document.body.classList.toggle('reduced', settings.reduced);
  document.body.classList.toggle('contrast', settings.contrast);
  sfx.setVolume(settings.volume);
  if (scene) { scene.reducedMotion = settings.reduced; scene.showLabels = settings.labels; scene.contrast = settings.contrast; }
}

// ======================================================================= app state
const scene = new KitchenScene($('stage'));
const app = {
  seats: [],            // local seats on this screen; seats[0] is the primary
  lobby: null,
  intro: null,          // 'match' message
  players: new Map(),   // id -> { name, color, bot }
  owners: [-1, -1, -1, -1, -1, -1],
  phase: null,
  snaps: [],            // [{ at: performance.now(), s }]
  last: null,           // latest snapshot (primary)
  board: null,
  voteResult: null,
  eliminated: new Map(),
  results: null,
  inGame: false,
  chatFocus: false,
  lastSend: 0,
  sabLeft: false,
};

function newSeat(idx, input) {
  return { idx, conn: null, input, you: -1, spectator: false, role: null, channels: [], objectives: [], missions: {}, hijack: null,
    obs: [], voted: null, my: [], sab: null, rec: null, cust: null, overridden: new Set(), revealed: idx === 0, name: '' };
}

function primary() { return app.seats[0]; }
function playerName(id) { return id < 0 ? 'nobody' : (app.players.get(id)?.name ?? lobbySeat(id)?.name ?? ('Player ' + id)); }
function playerColor(id) { const c = app.players.get(id)?.color ?? lobbySeat(id)?.color; return c === undefined ? '#888' : PLAYER_COLORS[c % PLAYER_COLORS.length]; }
function lobbySeat(id) { return app.lobby?.seats.find((s) => s.id === id); }
function isLocal(id) { return app.seats.some((s) => s.you === id); }
function seatById(id) { return app.seats.find((s) => s.you === id); }

function toast(text, kind = '') {
  const t = document.createElement('div');
  t.className = 'toast ' + kind;
  t.textContent = text;
  $('toasts').appendChild(t);
  setTimeout(() => t.remove(), 3300);
}

function chatLine(html, cls = '') {
  const d = document.createElement('div');
  d.className = cls;
  d.innerHTML = html;
  const log = $('chat-log');
  log.appendChild(d);
  while (log.children.length > 80) log.firstChild.remove();
  log.scrollTop = log.scrollHeight;
}

// ======================================================================= screens
function screen(name) {
  for (const s of ['home', 'lobby', 'game']) show('screen-' + s, s === name);
  show('chat', name !== 'home');
  app.inGame = name === 'game';
}

function connectPrimary(first) {
  const seat = newSeat(0, new SeatInput({ keyset: 'K1', mouse: true, pad: null }));
  app.seats = [seat];
  seat.conn = new Conn(0, onMessage, (up) => show('connection', !up && !!seat.conn.token));
  seat.name = settings.name;
  if (first) seat.conn.open(first);
  refreshPads();
  return seat;
}

function addLocalSeat(name) {
  if (!app.lobby) return;
  const idx = app.seats.length;
  if (idx >= 4) { toast('At most four people on one screen.'); return; }
  const seat = newSeat(idx, new SeatInput({ keyset: idx === 1 ? 'K2' : null, mouse: false, pad: null }));
  seat.name = name;
  seat.conn = new Conn(idx, onMessage);
  app.seats.push(seat);
  refreshPads();
  seat.conn.open({ t: 'join', code: app.lobby.code, name });
  renderLocalList();
}

/** Gamepads go to extra local seats first; a lone player gets pad 1 as well as keyboard and mouse. */
function refreshPads() {
  const pads = connectedPads();
  app.seats.forEach((s) => { s.input.pad = null; });
  const extras = app.seats.slice(1);
  let i = 0;
  for (const s of extras) if (i < pads.length) s.input.pad = pads[i++];
  if (extras.length === 0 && pads.length) app.seats[0].input.pad = pads[0];
  for (const s of extras) if (s.input.pad === null && !s.input.keyset && !app.seats.some((o) => o.input.keyset === 'K2')) s.input.keyset = 'K2';
  renderLocalList();
}
window.addEventListener('gamepadconnected', refreshPads);
window.addEventListener('gamepaddisconnected', refreshPads);

function renderLocalList() {
  $('local-list').textContent = app.seats.length > 1 ? app.seats.map((s, i) => (i + 1) + ': ' + (s.name || '?') + ' (' + s.input.describe() + ')').join(' · ') : '';
}

// ======================================================================= messages
function onMessage(msg, conn) {
  const seat = app.seats.find((s) => s.conn === conn);
  if (!seat) return;
  const isPrimary = seat.idx === 0;
  switch (msg.t) {
    case 'joined':
      seat.you = msg.you;
      seat.spectator = !!msg.spectator;
      if (isPrimary && !msg.spectator && !app.inGame && !msg.keepScreen) screen('lobby');
      if (isPrimary && msg.spectator) screen('game');
      if (!isPrimary && !msg.spectator) conn.send({ t: 'ready', on: true }); // extra people on this screen have no lobby UI of their own
      break;
    case 'lobby':
      if (!isPrimary) { renderLocalList(); break; }
      app.lobby = msg;
      if (!msg.inMatch && !app.inGame && $('screen-results').classList.contains('hidden')) screen('lobby');
      renderLobby();
      break;
    case 'err':
      if (msg.text === 'resume_failed') { if (isPrimary) { screen('home'); } break; }
      if (isPrimary && !app.lobby) $('home-error').textContent = msg.text;
      toast(msg.text, 'bad');
      break;
    case 'match': if (isPrimary) startMatchView(msg); seat.spectator = !!msg.spectator; seat.role = null; seat.missions = {}; seat.obs = []; seat.overridden.clear(); seat.hijack = null; seat.voted = null; if (!isPrimary) conn.send({ t: 'loaded' }); break;
    case 'ev': onEvent(seat, msg, isPrimary); break;
    case 's': onSnapshot(seat, msg, isPrimary); break;
    case 'chat':
      if (!isPrimary) break;
      chatLine('<b style="color:' + playerColor(msg.p) + '">' + esc(msg.name) + '</b>' + (msg.spec ? ' <i>(spectator)</i>' : '') + ': ' + esc(msg.text), msg.spec ? 'spec' : '');
      sfx.play('chat');
      break;
    case 'emote':
      if (!isPrimary) break;
      chatLine('<b style="color:' + playerColor(msg.p) + '">' + esc(playerName(msg.p)) + '</b> ' + ({ laugh: '😂', panic: '😱', sus: '🤔', sorry: '🙏', nice: '👍', help: '🆘' }[msg.e] || ''));
      break;
    case 'ping':
      if (!isPrimary) break;
      scene.marker(msg.x, msg.y, playerColor(msg.p), playerName(msg.p));
      sfx.play('Ping');
      break;
    case 'hijackResult':
      toast(HIJACK_TEXT[msg.r] || msg.r, msg.r === 'Started' ? 'good' : 'bad');
      if (msg.r === 'Started') sfx.play('hijack');
      break;
    case 'pilotResult': toast(PILOT_TEXT[msg.r] || msg.r, msg.r === 'Accepted' ? 'good' : 'bad'); break;
    case 'voteResult': if (msg.r !== 'Accepted') toast(VOTE_TEXT[msg.r] || msg.r, 'bad'); break;
    case 'toast': toast(msg.text, 'good'); break;
    case 'results': if (isPrimary) showResults(msg); break;
  }
}

function startMatchView(msg) {
  app.intro = msg;
  app.players = new Map(msg.players.map((p) => [p.id, { name: p.name, color: p.color, bot: p.bot }]));
  app.owners = [-1, -1, -1, -1, -1, -1];
  app.snaps = [];
  app.last = null;
  app.board = null;
  app.voteResult = null;
  app.eliminated = new Map();
  app.results = null;
  app.sabLeft = false;
  app.phase = 'Loading';
  scene.build(msg.layout);
  screen('game');
  show('screen-results', false);
  show('hud-spectator', !!msg.spectator);
  primary().conn.send({ t: 'loaded' });
  renderPredict();
}

function onEvent(seat, e, isPrimary) {
  const replay = !!e.replay;
  switch (e.k) {
    case 'phase':
      if (!isPrimary) break;
      app.phase = e.phase;
      onPhase(e.phase, replay);
      break;
    case 'assign': if (isPrimary) app.owners = e.owners; break;
    case 'brief':
      seat.role = e.role; seat.channels = e.channels; seat.objectives = e.objectives;
      if (app.phase === 'RoleAssignment' || app.phase === 'Loading') showBriefing();
      break;
    case 'mission': seat.missions[e.id] = { s: e.s, note: e.note }; if (!replay && e.s === 'Completed') toast('Secret mission complete! ' + (e.note || ''), 'good'); break;
    case 'hijack': seat.hijack = e; break;
    case 'override':
      if (e.on) { seat.overridden.add(e.c); if (!replay) sfx.play('override'); }
      else seat.overridden.delete(e.c);
      break;
    case 'obs': seat.obs.push(e); break;
    case 'voted': seat.voted = e.target; if (!replay) sfx.play('vote'); renderMeeting(); break;
    case 'task':
      if (isPrimary && !replay && e.s === 'Completed') toast('Task complete: ' + taskTitle(e.id), 'good');
      break;
    case 'board': if (isPrimary) { app.board = e; app.voteResult = null; app.seats.forEach((s) => { s.voted = null; }); renderMeeting(); } break;
    case 'vote': if (isPrimary) { app.voteResult = e.vote; renderMeeting(); } break;
    case 'elim':
      if (!isPrimary) break;
      app.eliminated.set(e.p, e.sab);
      if (!replay) {
        sfx.play('eliminated');
        toast(playerName(e.p) + (e.sab ? ' was the Saboteur!' : ' was innocent.'), e.sab ? 'good' : 'bad');
        if (e.sab) setTimeout(() => banner('Saboteur caught! No more hijacks. Finish the soup before time runs out to win.', 6), 1500);
      }
      if (isLocal(e.p)) { const s = seatById(e.p); s.spectator = true; show('hud-spectator', app.seats.every((x) => x.spectator)); }
      break;
    case 'sabLeft': if (isPrimary) { app.sabLeft = true; if (!replay) toast('The Saboteur left. Finish the soup together (unranked).'); } break;
    case 'conn':
      if (isPrimary && !replay) chatLine(esc(playerName(e.p)) + ' ' + ({ Lost: 'lost connection', Restored: 'reconnected', Departed: 'left the match' }[e.change] || e.change), 'sys');
      break;
    case 'pilot':
      if (isPrimary && !replay) chatLine(esc(CH_NAMES[e.c]) + (e.p >= 0 ? ' is now piloted by ' + esc(playerName(e.p)) : ' is back on automatic assistance'), 'sys');
      break;
  }
}

function onPhase(phase, replay) {
  show('screen-brief', phase === 'RoleAssignment' && !!primary().role);
  const meeting = phase === 'Discussion' || phase === 'Voting' || phase === 'Resolution';
  show('screen-meeting', meeting);
  if (phase === 'Discussion' && !replay) sfx.play('meeting');
  if (phase === 'Warmup') banner('WARM-UP: practice kitchen, nothing counts yet', 4);
  if (phase === 'Gameplay' && !replay && app.board) banner('Back to work!', 2);
  if (phase === 'Gameplay' && !replay && !app.board) banner('COOK THE SOUP!', 2.5);
  if (meeting) renderMeeting();
}

let bannerTimer = 0;
function banner(text, seconds) {
  $('hud-banner').textContent = text;
  show('hud-banner', true);
  clearTimeout(bannerTimer);
  bannerTimer = setTimeout(() => show('hud-banner', false), seconds * 1000);
}

function taskTitle(id) {
  return ({ gather_ingredients: 'Gather ingredients', chop_vegetables: 'Chop vegetables', cook_soup: 'Cook the soup', clean_station: 'Clean the station', serve_customer: 'Serve the customer' })[id] || id;
}

// ======================================================================= snapshots
function onSnapshot(seat, s, isPrimary) {
  seat.my = s.my || [];
  seat.sab = s.sab || null;
  seat.rec = s.rec ?? null;
  seat.cust = s.cust ?? null;
  if (!isPrimary) return;
  if (app.last && s.k < app.last.k) return;
  // fx come once per snapshot: play them now
  for (const e of s.fx || []) { scene.fx(e); sfx.play(e[0]); }
  app.last = s;
  app.snaps.push({ at: performance.now(), s });
  while (app.snaps.length > 6) app.snaps.shift();
  if (s.ph !== app.phase) { app.phase = s.ph; onPhase(s.ph, true); }
}

const lerp = (a, b, t) => a + (b - a) * t;
const lerpAngle = (a, b, t) => { let d = b - a; while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI; return a + d * t; };

/** Interpolated view ~90 ms in the past for smooth motion. */
function viewState() {
  const snaps = app.snaps;
  if (!snaps.length) return null;
  const t = performance.now() - 90;
  let a = snaps[0], b = snaps[snaps.length - 1];
  for (let i = 0; i < snaps.length - 1; i++) if (snaps[i].at <= t && snaps[i + 1].at >= t) { a = snaps[i]; b = snaps[i + 1]; break; }
  const span = b.at - a.at;
  const k = span > 0 ? Math.max(0, Math.min(1, (t - a.at) / span)) : 1;
  const A = a.s, B = b.s;
  const v = { world: B.w, objects: B.o, body: B.b };
  if (A.b && B.b) {
    const L = (x, y) => [lerp(x[0], y[0], k), lerp(x[1], y[1], k)];
    v.body = Object.assign({}, B.b, {
      p: L(A.b.p, B.b.p), v: L(A.b.v, B.b.v), st: Math.abs(B.b.st - A.b.st) < 2 ? lerp(A.b.st, B.b.st, k) : B.b.st, f: lerpAngle(A.b.f, B.b.f, k), h: lerpAngle(A.b.h, B.b.h, k), bal: lerp(A.b.bal, B.b.bal, k),
      hd: B.b.hd.map((h, i) => [lerp(A.b.hd[i][0], h[0], k), lerp(A.b.hd[i][1], h[1], k), h[2], h[3], h[4]]),
      ft: B.b.ft.map((f, i) => [lerp(A.b.ft[i][0], f[0], k), lerp(A.b.ft[i][1], f[1], k), lerp(A.b.ft[i][2], f[2], k)]),
    });
  }
  if (A.o && B.o) {
    v.objects = B.o.map((o, i) => {
      const p = A.o[i];
      if (!p || p[0] !== o[0] || (o[5] & 4) || (p[5] & 4)) return o;
      return [o[0], o[1], lerp(p[2], o[2], k), lerp(p[3], o[3], k), lerp(p[4], o[4], k), o[5], o[6], o[7]];
    });
  }
  // Secrets known to anyone on this screen (they share it).
  for (const s of app.seats) { if (s.rec !== null) v.recipe = s.rec; if (s.cust !== null) v.customer = s.cust; }
  v.showReach = app.seats.some((s) => s.my.some(isArm));
  v.labelsHeld = keyDown('AltLeft');
  return v;
}

// ======================================================================= input loop
function shoulderOf(body, c) {
  const fx = Math.cos(body.f), fy = Math.sin(body.f);
  const side = c === 0 ? [fy, -fx] : [-fy, fx];
  return { x: body.p[0] + side[0] * 0.26 + fx * 0.05, y: body.p[1] + side[1] * 0.26 + fy * 0.05 };
}

function sendInputs(now) {
  if (now - app.lastSend < 33) return;
  app.lastSend = now;
  const s = app.last;
  if (!s || !s.b || (s.ph !== 'Gameplay' && s.ph !== 'Warmup')) return;
  const m = mousePos();
  const pointer = m.inside && !app.chatFocus ? scene.pick(m.x, m.y) : null;
  const ctx = { body: { x: s.b.p[0], y: s.b.p[1] }, shoulder: (c) => shoulderOf(s.b, c), reach: app.intro?.layout.reach || 0.95, pointer };
  for (const seat of app.seats) {
    if (!seat.my.length || seat.spectator) continue;
    if (app.chatFocus && seat.idx === 0) { for (const c of seat.my) seat.conn.send({ t: 'in', c, x: 0, y: 0, g: !!seat.input.lastGrab[c], a: false }); continue; }
    for (const p of seat.input.compute(seat.my, ctx)) seat.conn.send({ t: 'in', ...p });
  }
}

// ======================================================================= HUD rendering
function vacant(c, s) {
  const owner = s.ch[c][0];
  if (owner < 0) return true;
  const pl = s.pl.find((p) => p[0] === owner);
  return !pl || (pl[1] & (2 | 4 | 8)) !== 0;
}

let hudTick = 0;
function renderHud() {
  const s = app.last;
  if (!s || !app.inGame) return;
  if (++hudTick % 6 !== 0) return; // ~10 Hz is plenty for DOM
  const cfg = app.intro.config;
  $('hud-phase').textContent = PHASE_NAMES[s.ph] || s.ph;
  const live = s.ph === 'Gameplay';
  $('hud-timer').textContent = s.ph === 'Gameplay' || s.ph === 'Discussion' || s.ph === 'Voting' || s.ph === 'Resolution' ? clock(s.mis) : clock(s.rem);
  $('hud-timer').classList.toggle('low', live && s.mis < 30);
  const next = (cfg.meetings || []).find((m) => m > s.at + 0.05);
  $('hud-next').textContent = live && next !== undefined && !app.sabLeft ? 'meeting in ' + clock(next - s.at) : s.ph === 'Warmup' ? 'practice: nothing counts yet' : '';

  // tasks
  const html = app.intro.tasks.map((t, i) => {
    const [state, n] = s.ts[i] || ['Locked', 0];
    const cls = state === 'Completed' ? 'done' : state === 'Locked' ? 'locked' : state === 'Recovery' ? 'recovery' : '';
    const steps = t.steps.map((st, j) => '<li class="' + (j < n ? 'done' : j === n && state !== 'Locked' ? 'next' : '') + '">' + (j < n ? '✔ ' : '') + esc(st) + '</li>').join('');
    const lockNote = state === 'Locked' ? (t.gate > 0 ? ' <span class="muted small">(after meeting ' + t.gate + ')</span>' : t.pre.length ? ' <span class="muted small">(after: ' + t.pre.map(taskTitle).join(', ') + ')</span>' : '') : '';
    const extra = t.id === 'chop_vegetables' && state !== 'Completed' && s.w ? ' · chops ' + s.w.chop + '/' + app.intro.layout.chops : '';
    return '<div class="task ' + cls + '"><div class="title">' + esc(taskTitle(t.id)) + lockNote + (state === 'Recovery' ? ' <span class="small">RECOVERING</span>' : '') + '</div>'
      + '<div class="progress"><div style="width:' + Math.round(100 * n / t.steps.length) + '%"></div></div>'
      + (state === 'Completed' ? '' : '<ul class="steps">' + steps + '</ul>') + '<div class="muted small">' + extra + '</div></div>';
  }).join('');
  setHtml('hud-tasks', '<b>Orders</b>' + html);

  // balance
  if (s.b) {
    const bal = Math.max(0, Math.min(1, s.b.bal));
    $('hud-balance-fill').style.width = (bal * 100) + '%';
    $('hud-balance-fill').style.background = bal > 0.6 ? 'var(--ok)' : bal > 0.3 ? '#ffd43b' : 'var(--danger)';
    $('hud-balance').querySelector('span').textContent = s.b.fall ? 'DOWN!' : s.b.sp ? 'THE SPLITS!' : 'Balance';
  }

  // channels
  const p0 = primary();
  const chans = [];
  for (let c = 0; c < 6; c++) {
    const [owner, pilot] = s.ch[c];
    const driver = pilot >= 0 ? pilot : vacant(c, s) ? -1 : owner;
    const local = app.seats.filter((x) => x.my.includes(c));
    const mineDev = local.map((x) => (app.seats.length > 1 ? 'P' + (x.idx + 1) + ' ' : '') + (x.input.assignment[c] || '')).join(', ');
    let btn = '';
    if (vacant(c, s) && !p0.spectator && (s.ph === 'Gameplay' || s.ph === 'Warmup')) {
      if (pilot < 0) btn = '<button data-pilot="' + c + '">Pilot</button>';
      else if (isLocal(pilot)) btn = '<button data-unpilot="' + pilot + '">Release</button>';
    }
    chans.push('<div class="chan' + (local.length ? ' mine' : '') + '" style="border-bottom-color:' + (driver >= 0 ? playerColor(driver) : '#666') + '">'
      + (local.length ? '<span class="dev">' + esc(mineDev || 'you') + '</span>' : '')
      + '<div class="cname">' + CH_NAMES[c] + '</div><div class="who">' + (driver >= 0 ? esc(playerName(driver)) + (pilot >= 0 ? ' ✈' : '') : '<span class="muted">auto</span>') + '</div>' + btn + '</div>');
  }
  setHtml('hud-channels', chans.join(''));

  // limb colours on the body: the public driver (owner or pilot); hijacks look identical
  const colors = [], hl = [];
  for (let c = 0; c < 6; c++) {
    const [owner, pilot] = s.ch[c];
    const driver = pilot >= 0 ? pilot : vacant(c, s) ? -1 : owner;
    colors.push(driver >= 0 ? playerColor(driver) : null);
    hl.push(app.seats.some((x) => x.my.includes(c)));
  }
  scene.setLimbColors(colors, hl);

  // control hints for the primary seat
  const hints = p0.my.map((c) => '<div><b>' + CH_NAMES[c] + '</b> (' + esc(p0.input.assignment[c] || '') + '): ' + CONTROL_HINTS[isArm(c) ? 'arm' : isLeg(c) ? 'leg' : c === 4 ? 'head' : 'torso'] + '</div>');
  if (p0.my.length > 1) hints.push('<div>Tab swaps which channel the mouse drives.</div>');
  if (!p0.my.length && !p0.spectator && (s.ph === 'Gameplay' || s.ph === 'Warmup')) hints.push('<div>You are not driving anything right now' + (p0.overridden.size ? ' (overridden!)' : '') + '.</div>');
  hints.push('<div class="muted">G ping · B bookmark · Enter chat · hold Alt for labels</div>');
  setHtml('hud-controls', hints.join(''));

  // override warning (any local seat)
  const over = app.seats.flatMap((x) => [...x.overridden].map((c) => (app.seats.length > 1 ? x.name + ': ' : '') + 'YOUR ' + CH_NAMES[c].toUpperCase() + ' IS BEING CONTROLLED!'));
  $('hud-override').textContent = over.join(' / ');
  show('hud-override', over.length > 0 && live);

  renderSabPanel(s);
  renderSeatCards();
}

function renderSabPanel(s) {
  // Only shown for a local Saboteur. With several people on one screen it stays hidden until H is held.
  const sab = app.seats.find((x) => x.role === 'Saboteur' && !x.spectator);
  const visible = sab && (app.seats.length === 1 || keyDown('KeyH')) && (s.ph === 'Gameplay' || s.ph === 'Warmup');
  show('hud-sab', !!visible);
  if (!visible) return;
  const info = sab.sab || {};
  const active = info.active >= 0 ? info.active : -1;
  const targets = [0, 1, 2, 3, 4, 5].map((c) => {
    const [owner, pilot] = s.ch[c];
    const driver = pilot >= 0 ? pilot : vacant(c, s) ? -1 : owner;
    const own = sab.channels.includes(c) || driver === sab.you;
    const disabled = own || driver < 0 || active >= 0 || !info.enabled || info.charges <= 0 || info.cd > 0 || s.ph !== 'Gameplay';
    return '<button data-hijack="' + c + '" data-seat="' + sab.idx + '"' + (disabled ? ' disabled' : '') + '>' + (c + 1) + ' ' + CH_NAMES[c] + (driver >= 0 && !own ? '<br><span class="small">' + esc(playerName(driver)) + '</span>' : '') + '</button>';
  }).join('');
  const missions = Object.entries(sab.missions).map(([id, m]) => '<div class="mission ' + m.s + '">' + esc(prettyMission(id)) + ' · ' + m.s + '</div>').join('');
  setHtml('hud-sab', '<h3>Saboteur' + (app.seats.length > 1 ? ' (' + esc(sab.name) + ')' : '') + '</h3>'
    + '<div>Charges: <b>' + (info.charges ?? 0) + '</b>' + (info.cd > 0 ? ' · cooldown ' + Math.ceil(info.cd) + 's' : '') + (!info.enabled ? ' · <b>disabled</b>' : '') + '</div>'
    + (active >= 0 ? '<div class="role-sab"><b>HIJACKING ' + CH_NAMES[active].toUpperCase() + '</b>: your controls drive it now</div>' : '<div class="muted small">Hijack (keys 1-6) gives you someone\'s limb for a few seconds.</div>')
    + '<div class="targets">' + targets + '</div>'
    + '<div style="margin-top:0.4em"><b>Secret missions</b>' + (missions || '<div class="muted small">none yet</div>') + '</div>'
    + '<div class="muted small">' + sab.objectives.map(esc).join('<br>') + '</div>');
}

function prettyMission(id) { return id.replace(/_/g, ' '); }

function renderSeatCards() {
  if (app.seats.length < 2) { setHtml('hud-seats', ''); return; }
  setHtml('hud-seats', app.seats.map((x) => '<div class="seatcard"><b style="color:' + playerColor(x.you) + '">P' + (x.idx + 1) + ' ' + esc(x.name) + '</b> · ' + esc(x.input.describe())
    + '<br>' + (x.my.length ? x.my.map((c) => CH_NAMES[c] + ' (' + (x.input.assignment[c] || '') + ')').join(', ') : '<span class="muted">no channel</span>')
    + (x.spectator ? ' · spectating' : '') + '</div>').join(''));
}

function renderPredict() {
  const p0 = primary();
  if (!app.intro || p0.spectator) { $('hud-predict').innerHTML = ''; return; }
  const others = app.intro.players.filter((p) => p.id !== p0.you);
  $('hud-predict').innerHTML = 'Secret guess: <select id="predict-sel">' + others.map((p) => '<option value="' + p.id + '">' + esc(p.name) + '</option>').join('') + '</select> <button id="predict-btn">Lock in</button>';
  $('predict-btn').onclick = () => { p0.conn.send({ t: 'predict', p: +$('predict-sel').value }); $('hud-predict').innerHTML = '<span class="muted">Guess locked in. Revealed at the end.</span>'; };
}

function confettiRain(n = 90) {
  const colors = ['#ff6b6b', '#ffd43b', '#69db7c', '#4dabf7', '#da77f2', '#ff922b'];
  for (let i = 0; i < n; i++) {
    const d = document.createElement('div');
    d.className = 'confetti';
    d.style.left = Math.random() * 100 + 'vw';
    d.style.background = colors[i % colors.length];
    d.style.animationDuration = 2.2 + Math.random() * 2.2 + 's';
    d.style.animationDelay = Math.random() * 0.8 + 's';
    d.style.transform = 'rotate(' + Math.random() * 360 + 'deg)';
    document.body.appendChild(d);
    setTimeout(() => d.remove(), 5500);
  }
}

// ======================================================================= briefing
function showBriefing() {
  const cards = app.seats.filter((s) => s.role).map((s) => {
    const sab = s.role === 'Saboteur';
    const hidden = app.seats.length > 1 && !s.revealed;
    const body = '<h2 class="' + (sab ? 'role-sab' : 'role-crew') + '">' + (sab ? 'YOU ARE THE SABOTEUR' : 'YOU ARE CREW') + '</h2>'
      + '<p>You control: <b>' + s.channels.map((c) => CH_NAMES[c]).join(' + ') + '</b></p>'
      + '<ul>' + s.objectives.map((o) => '<li>' + esc(o) + '</li>').join('') + '</ul>'
      + (sab ? '<p class="muted">Keep your own limb looking busy. Hijack with keys 1-6 or the red panel.</p>' : '<p class="muted">Someone on this body is secretly working against you.</p>');
    if (!hidden) return '<div>' + (app.seats.length > 1 ? '<h3>' + esc(s.name) + '</h3>' : '') + body + '</div>';
    return '<div class="peek"><h3>' + esc(s.name) + '</h3><button data-peek="' + s.idx + '">Hold to read your secret role (others look away)</button><div class="peekbody hidden" id="peek-' + s.idx + '">' + body + '</div></div>';
  });
  $('brief-card').innerHTML = cards.join('<hr>') + '<p class="muted small">Warm-up starts in a moment: a practice kitchen to learn your limb.</p><button class="close-modal">OK</button>';
  show('screen-brief', true);
}

// ======================================================================= meeting
function renderMeeting() {
  const b = app.board;
  const s = app.last;
  if (!b) return;
  $('meeting-title').textContent = 'Emergency Staff Meeting #' + (b.i + 1);
  setHtml('meeting-incidents', b.incidents.length ? b.incidents.map((i) => '<li>#' + i.id + ' ' + esc(i.text) + '</li>').join('') : '<li class="muted">No incidents. Suspiciously clean.</li>');
  setHtml('meeting-traces', b.traces.length ? b.traces.map((t) => '<li>Around ' + t.at + ', the body was tampered with. One of: <b>' + t.cands.map((p) => '<span style="color:' + playerColor(p) + '">' + esc(playerName(p)) + '</span>').join(', ') + '</b></li>').join('') : '<li class="muted">No interference detected.</li>');
  const obs = app.seats.flatMap((x) => x.obs.filter((o) => b.incidents.some((i) => i.id === o.inc)).map((o) => '<li>' + (app.seats.length > 1 ? esc(x.name) + ': ' : '') + 'During #' + o.inc + ' you <b>' + (o.you ? 'WERE' : 'were NOT') + '</b> in control of the ' + CH_NAMES[o.c] + '</li>'));
  setHtml('meeting-obs', obs.join('') || '<li class="muted">Nothing private this time.</li>');

  const ph = s?.ph || app.phase;
  $('vote-title').textContent = ph === 'Discussion' ? 'Discuss! Voting opens soon' : ph === 'Voting' ? 'Vote! (' + b.need + ' votes needed to remove someone)' : 'Result';
  let votes = '';
  if (ph === 'Voting') {
    for (const seat of app.seats) {
      if (!b.voters.includes(seat.you)) continue;
      votes += (app.seats.length > 1 ? '<h4>' + esc(seat.name) + '</h4>' : '');
      votes += b.cands.filter((p) => p !== seat.you).map((p) => '<button class="votebtn' + (seat.voted === p ? ' chosen' : '') + '" data-vote="' + p + '" data-seat="' + seat.idx + '"><span><span class="dot" style="display:inline-block;background:' + playerColor(p) + '"></span> ' + esc(playerName(p)) + '</span>' + (seat.voted === p ? '<span>your vote</span>' : '') + '</button>').join('');
      votes += '<button class="votebtn' + (seat.voted === -1 ? ' chosen' : '') + '" data-vote="-1" data-seat="' + seat.idx + '"><span>Skip vote</span>' + (seat.voted === -1 ? '<span>your vote</span>' : '') + '</button>';
    }
    if (!votes) votes = '<p class="muted">You are not voting in this meeting.</p>';
  } else if (ph === 'Discussion') {
    votes = '<p>Talk it out. Who was holding what? Who was near the incident? Remember the Head might be lying.</p>'
      + '<p class="muted">Candidates: ' + b.cands.map((p) => '<span style="color:' + playerColor(p) + '">' + esc(playerName(p)) + '</span>').join(', ') + '</p>';
  }
  setHtml('meeting-votes', votes);
  const r = app.voteResult;
  if (r && r.i === b.i) {
    const tallies = r.tallies.map(([p, n]) => esc(playerName(p)) + ': ' + n).join(' · ');
    setHtml('meeting-result', '<p>' + (tallies || 'No votes against anyone') + ' · skip ' + r.skip + ' · abstained ' + r.abstain + '</p>'
      + (r.elim >= 0 ? '<p class="result-banner ' + (r.wasSab ? 'win' : 'lose') + '">' + esc(playerName(r.elim)) + (r.wasSab ? ' WAS the Saboteur!' : ' was innocent...') + '</p>' : '<p class="result-banner">Nobody was removed.</p>'));
  } else setHtml('meeting-result', '');
}

// ======================================================================= results
function showResults(msg) {
  app.results = msg;
  const r = msg.result;
  const names = new Map(msg.players.map((p) => [p.id, p]));
  const nm = (id) => names.get(id)?.name ?? playerName(id);
  const col = (id) => PLAYER_COLORS[(names.get(id)?.color ?? 0) % PLAYER_COLORS.length];
  const tag = (id) => '<b style="color:' + col(id) + '">' + esc(nm(id)) + '</b>';
  let html = '';
  if (!r) html = '<h2>Match over</h2>';
  else {
    const p0 = primary();
    const myRole = names.get(p0.you)?.role;
    const won = (r.winner === 'Crew' && myRole === 'Crew') || (r.winner === 'Saboteur' && myRole === 'Saboteur');
    html += '<div class="result-banner ' + (r.winner === 'None' ? '' : won ? 'win' : 'lose') + '">' + (OUTCOME_TEXT[r.outcome] || r.outcome) + '</div>';
    html += '<p style="text-align:center">' + (REASON_TEXT[r.reason] || r.reason) + (r.ranked ? '' : ' <span class="muted">(unranked)</span>') + '</p>';
    html += '<p style="text-align:center;font-size:1.3em">The Saboteur was ' + (r.saboteur >= 0 ? tag(r.saboteur) : '?') + (r.identified ? ', and got caught.' : '.') + '</p>';
    html += '<p style="text-align:center" class="muted">Tasks ' + r.tasksDone + '/' + r.tasks + ' · ' + clock(r.seconds) + ' of cooking · sabotage score ' + r.sabotageScore + '</p>';
    sfx.play(won ? 'win' : 'lose');
    if (won && !settings.reduced) confettiRain();
  }
  if (msg.awards.length) html += '<h3>Awards</h3><div class="awards">' + msg.awards.map((a) => '<div class="award"><div class="t">' + esc(a.title) + '</div>' + tag(a.p) + '<div class="muted small">' + esc(a.blurb) + '</div></div>').join('') + '</div>';
  if (r && r.hijacks.length) html += '<h3>What really happened: hijacks</h3><ul class="list timeline">' + r.hijacks.map((h) => '<li>' + h.at + ' <span class="hj">HIJACK</span> ' + tag(h.sab) + ' took ' + tag(h.victim) + "'s " + CH_NAMES[h.c] + ' <span class="muted">(' + h.end + (h.traced ? ', left a trace' : ', untraced') + ')</span></li>').join('') + '</ul>';
  if (msg.highlights.length) html += '<h3>Highlights</h3><ul class="list timeline">' + msg.highlights.map((h) => '<li>' + h.at + ' ' + esc(h.text) + (h.p >= 0 ? ' · really ' + tag(h.p) : '') + (h.hijacked ? ' <span class="hj">(HIJACKED!)</span>' : '') + '</li>').join('') + '</ul>';
  if (msg.bookmarks.length) html += '<h3>Bookmarked moments</h3><ul class="list">' + msg.bookmarks.map((b) => '<li>' + b.at + ' ' + esc(b.text) + '</li>').join('') + '</ul>';
  if (r && r.votes.length) html += '<h3>Votes</h3><ul class="list">' + r.votes.map((v) => '<li>Meeting ' + (v.i + 1) + ': ' + (v.tallies.map(([p, n]) => esc(nm(p)) + ' ' + n).join(', ') || 'no accusations') + ', skip ' + v.skip + (v.elim >= 0 ? ' → removed ' + tag(v.elim) + (v.wasSab ? ' (Saboteur)' : ' (innocent)') : '') + '</li>').join('') + '</ul>';
  if (r && r.missions.length) html += '<h3>Secret missions</h3><ul class="list">' + r.missions.map((m) => '<li>' + esc(m) + '</li>').join('') + '</ul>';
  if (msg.predictions.length) html += '<h3>Predictions</h3><ul class="list">' + msg.predictions.map((p) => '<li>' + tag(p.p) + ' guessed ' + tag(p.guess) + (p.right ? ' ✔' : ' ✘') + '</li>').join('') + '</ul>';
  html += '<h3>Roles</h3><p>' + msg.players.map((p) => tag(p.id) + ' ' + (p.role === 'Saboteur' ? '<span class="role-sab">Saboteur</span>' : '<span class="muted">Crew</span>') + (p.bot ? ' 🤖' : '')).join(' · ') + '</p>';
  html += '<div class="row"><button id="btn-results-close" class="big">Back to lobby</button></div>';
  $('results-card').innerHTML = html;
  show('screen-meeting', false);
  show('screen-brief', false);
  show('screen-results', true);
  $('btn-results-close').onclick = () => { show('screen-results', false); app.intro = null; app.last = null; screen('lobby'); renderLobby(); };
}

// ======================================================================= lobby
function renderLobby() {
  const l = app.lobby;
  if (!l) return;
  const me = primary().you;
  $('lobby-code').textContent = l.code;
  setHtml('lobby-seats', l.seats.map((s) => '<li><span class="dot" style="background:' + PLAYER_COLORS[s.color % PLAYER_COLORS.length] + '"></span><span class="name">' + esc(s.name) + (isLocal(s.id) ? ' <span class="muted">(you' + (app.seats.length > 1 ? ', P' + (seatById(s.id).idx + 1) : '') + ')</span>' : '') + '</span>'
    + (s.id === l.host ? '<span class="tag host">host</span>' : '') + (s.bot ? '<span class="tag">bot</span>' : '') + (!s.connected ? '<span class="tag off">offline</span>' : '')
    + '<span class="tag ' + (s.ready ? 'ready' : '') + '">' + (s.ready ? 'ready' : 'not ready') + '</span>'
    + (me === l.host && s.id !== me && !isLocal(s.id) ? '<button class="link" data-kick="' + s.id + '">remove</button>' : '') + '</li>').join('')
    + (l.watchers ? '<li class="muted">' + l.watchers + ' watching</li>' : ''));
  const host = me === l.host;
  show('lobby-host', host);
  show('btn-start', host);
  const mySeat = l.seats.find((s) => s.id === me);
  $('btn-ready').textContent = mySeat && mySeat.ready && !host ? 'Not ready' : 'Ready';
  show('btn-ready', !host);
  $('btn-start').disabled = !!l.canStart;
  $('lobby-why').textContent = l.inMatch ? 'A match is running; you will join the next one.' : (l.canStart || (host ? 'Ready to start!' : 'Waiting for the host to start.'));
  $('set-length').value = l.settings.length;
  $('set-botsab').checked = l.settings.botsSab;
  $('set-chaos').checked = l.settings.chaos;
  const used = new Set(l.seats.filter((s) => s.id !== me).map((s) => s.color));
  setHtml('lobby-colors', PLAYER_COLORS.map((c, i) => '<button style="background:' + c + (mySeat && mySeat.color === i ? ';outline:3px solid #fff' : '') + '" data-color="' + i + '"' + (used.has(i) ? ' disabled' : '') + ' title="colour ' + (i + 1) + '"></button>').join(''));
  renderLocalList();
}

// ======================================================================= DOM wiring
function wire() {
  $('home-name').value = settings.name || '';
  const params = new URLSearchParams(location.search);
  if (params.get('room')) $('home-code').value = params.get('room').toUpperCase();
  const name = () => { const n = $('home-name').value.trim() || 'Idiot'; settings.name = n; saveSettings(); return n; };

  $('btn-create').onclick = () => { sfx.unlock(); connectPrimary({ t: 'create', name: name() }); };
  $('btn-join').onclick = () => {
    sfx.unlock();
    const code = $('home-code').value.trim().toUpperCase();
    if (code.length !== 4) { $('home-error').textContent = 'Room codes have 4 letters.'; return; }
    connectPrimary({ t: 'join', code, name: name() });
  };
  $('home-code').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('btn-join').click(); });
  $('btn-quick').onclick = () => {
    sfx.unlock();
    const seat = connectPrimary({ t: 'create', name: name() });
    for (let i = 0; i < 3; i++) seat.conn.send({ t: 'addBot' });
    seat.conn.send({ t: 'start' });
  };
  $('btn-howto').onclick = () => show('screen-howto', true);
  $('btn-settings').onclick = () => show('screen-settings', true);
  document.addEventListener('click', (e) => {
    const t = e.target.closest('button');
    if (!t) return;
    if (t.classList.contains('close-modal')) { t.closest('.modal').classList.add('hidden'); return; }
    const p0 = primary();
    if (t.dataset.pilot !== undefined) p0.conn.send({ t: 'pilot', c: +t.dataset.pilot });
    if (t.dataset.unpilot !== undefined) seatById(+t.dataset.unpilot)?.conn.send({ t: 'unpilot' });
    if (t.dataset.hijack !== undefined) app.seats[+t.dataset.seat]?.conn.send({ t: 'hijack', c: +t.dataset.hijack });
    if (t.dataset.vote !== undefined) app.seats[+t.dataset.seat]?.conn.send({ t: 'vote', p: +t.dataset.vote });
    if (t.dataset.kick !== undefined) p0.conn.send({ t: 'kick', p: +t.dataset.kick });
    if (t.dataset.color !== undefined) p0.conn.send({ t: 'profile', color: +t.dataset.color });
    if (t.dataset.e !== undefined) p0.conn.send({ t: 'emote', e: t.dataset.e });
    sfx.play('click');
  });
  document.addEventListener('pointerdown', (e) => {
    const t = e.target.closest('[data-peek]');
    if (!t) return;
    const body = $('peek-' + t.dataset.peek);
    body.classList.remove('hidden');
    const hide = () => { body.classList.add('hidden'); window.removeEventListener('pointerup', hide); };
    window.addEventListener('pointerup', hide);
  });

  $('btn-ready').onclick = () => {
    const mine = app.lobby?.seats.find((s) => s.id === primary().you);
    primary().conn.send({ t: 'ready', on: !(mine && mine.ready) });
  };
  $('btn-start').onclick = () => primary().conn.send({ t: 'start' });
  $('btn-addbot').onclick = () => primary().conn.send({ t: 'addBot' });
  $('btn-rmbot').onclick = () => primary().conn.send({ t: 'removeBot' });
  $('set-length').onchange = () => primary().conn.send({ t: 'settings', length: +$('set-length').value });
  $('set-botsab').onchange = () => primary().conn.send({ t: 'settings', botsSab: $('set-botsab').checked });
  $('set-chaos').onchange = () => primary().conn.send({ t: 'settings', chaos: $('set-chaos').checked });
  $('btn-copy-link').onclick = () => {
    const url = location.origin + location.pathname + '?room=' + app.lobby.code;
    (navigator.clipboard ? navigator.clipboard.writeText(url) : Promise.reject()).then(() => toast('Invite link copied'), () => prompt('Invite link', url));
  };
  $('btn-leave').onclick = () => { for (const s of app.seats) s.conn.close(); app.seats = []; app.lobby = null; screen('home'); };
  $('btn-add-local').onclick = () => {
    const n = prompt('Name for the local player?', 'Player ' + (app.seats.length + 1));
    if (n) addLocalSeat(n.trim().slice(0, 16) || 'Local');
  };

  // chat
  const input = $('chat-input');
  input.addEventListener('focus', () => { app.chatFocus = true; });
  input.addEventListener('blur', () => { app.chatFocus = false; });
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      const text = input.value.trim();
      if (text) primary().conn.send({ t: 'chat', text });
      input.value = '';
      input.blur();
    }
    if (e.key === 'Escape') input.blur();
    e.stopPropagation();
  });

  // hotkeys
  window.addEventListener('keydown', (e) => {
    if (app.chatFocus || e.target.tagName === 'INPUT' || e.target.tagName === 'SELECT') return;
    if (e.key === 'Escape') { for (const id of ['screen-howto', 'screen-settings', 'screen-brief']) show(id, false); }
    if (!app.inGame || !app.seats.length) return;
    const p0 = primary();
    if (e.key === 'Enter') { e.preventDefault(); input.focus(); }
    if (e.code === 'KeyB') p0.conn.send({ t: 'bookmark' });
    if (e.code === 'KeyG') {
      const m = mousePos();
      const p = m.inside ? scene.pick(m.x, m.y) : null;
      if (p) p0.conn.send({ t: 'ping', x: p.x, y: p.y });
    }
    if (/^Digit[1-6]$/.test(e.code)) {
      const sab = app.seats.find((x) => x.role === 'Saboteur');
      if (sab) sab.conn.send({ t: 'hijack', c: +e.code.slice(5) - 1 });
    }
  });

  // settings modal
  $('opt-volume').value = settings.volume;
  $('opt-scale').value = settings.scale;
  $('opt-reduced').checked = settings.reduced;
  $('opt-contrast').checked = settings.contrast;
  $('opt-labels').checked = settings.labels;
  $('opt-volume').oninput = () => { settings.volume = +$('opt-volume').value; saveSettings(); };
  $('opt-scale').oninput = () => { settings.scale = +$('opt-scale').value; saveSettings(); };
  $('opt-reduced').onchange = () => { settings.reduced = $('opt-reduced').checked; saveSettings(); };
  $('opt-contrast').onchange = () => { settings.contrast = $('opt-contrast').checked; saveSettings(); };
  $('opt-labels').onchange = () => { settings.labels = $('opt-labels').checked; saveSettings(); };
}

// ======================================================================= main loop
let lastFrame = performance.now();
function frame(now) {
  const dt = Math.min(0.1, (now - lastFrame) / 1000);
  lastFrame = now;
  try {
    if (app.inGame && app.last) {
      sendInputs(now);
      const v = viewState();
      if (v) scene.update(v, dt);
      renderHud();
      if (app.board && !$('screen-meeting').classList.contains('hidden') && hudTick % 6 === 0) {
        const s = app.last;
        $('meeting-timer').textContent = clock(s.rem);
        if (s.ph !== app.renderedMeetingPhase) { app.renderedMeetingPhase = s.ph; renderMeeting(); }
      }
    } else {
      // idle camera drift over an empty kitchen
      scene.update({}, dt);
    }
  } catch (err) { console.error(err); }
  requestAnimationFrame(frame);
}

// ======================================================================= boot
initInput(scene.canvas, () => app.chatFocus || ['INPUT', 'SELECT', 'TEXTAREA'].includes(document.activeElement?.tagName));
wire();
applySettings();
screen('home');
const saved = Conn.saved(0);
if (saved && saved.code && saved.token) {
  const seat = connectPrimary(null);
  seat.conn.code = saved.code;
  seat.conn.token = saved.token;
  seat.conn.open(null);
}
fetch('layout.json').then((r) => r.json()).then((layout) => scene.build(layout)).catch(() => { });
// Debug/testing hook (read-only view of client state).
window.__onebrain = { app, scene };
requestAnimationFrame(frame);
