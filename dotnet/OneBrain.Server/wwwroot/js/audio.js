// Tiny synthesized sound effects (no audio files needed).
let ctx = null;
let master = null;
let volume = 0.6;

function ensure() {
  if (!ctx) {
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return null;
    ctx = new AC();
    master = ctx.createGain();
    master.gain.value = volume;
    master.connect(ctx.destination);
  }
  if (ctx.state === 'suspended') ctx.resume();
  return ctx;
}

export function setVolume(v) { volume = v; if (master) master.gain.value = v; }
export function unlock() { ensure(); }

function tone(freq, dur, type = 'sine', gain = 0.3, slide = 0, delay = 0) {
  const c = ensure(); if (!c) return;
  const t = c.currentTime + delay;
  const o = c.createOscillator();
  const g = c.createGain();
  o.type = type;
  o.frequency.setValueAtTime(freq, t);
  if (slide) o.frequency.exponentialRampToValueAtTime(Math.max(30, freq + slide), t + dur);
  g.gain.setValueAtTime(gain, t);
  g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
  o.connect(g); g.connect(master);
  o.start(t); o.stop(t + dur + 0.02);
}

function noise(dur, gain = 0.3, filterFreq = 2000, delay = 0, q = 1) {
  const c = ensure(); if (!c) return;
  const t = c.currentTime + delay;
  const len = Math.max(1, Math.floor(c.sampleRate * dur));
  const buf = c.createBuffer(1, len, c.sampleRate);
  const d = buf.getChannelData(0);
  for (let i = 0; i < len; i++) d[i] = (Math.random() * 2 - 1) * (1 - i / len);
  const src = c.createBufferSource();
  src.buffer = buf;
  const f = c.createBiquadFilter();
  f.type = 'bandpass'; f.frequency.value = filterFreq; f.Q.value = q;
  const g = c.createGain();
  g.gain.setValueAtTime(gain, t);
  g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
  src.connect(f); f.connect(g); g.connect(master);
  src.start(t);
}

const sounds = {
  Grab: () => tone(520, 0.06, 'triangle', 0.12),
  Drop: () => { noise(0.18, 0.35, 400); tone(120, 0.15, 'sine', 0.25, -60); },
  Throw: () => noise(0.25, 0.2, 1200, 0, 0.6),
  Break: () => { noise(0.4, 0.5, 3500, 0, 0.5); noise(0.3, 0.3, 6000, 0.05); tone(900, 0.1, 'square', 0.08, -500); },
  Spill: () => { noise(0.5, 0.35, 700, 0, 0.4); tone(300, 0.4, 'sine', 0.12, -200); },
  Fall: () => { tone(300, 0.35, 'sawtooth', 0.15, -240); noise(0.25, 0.45, 250, 0.3); },
  GetUp: () => tone(260, 0.2, 'triangle', 0.12, 200),
  Bump: () => noise(0.08, 0.2, 300),
  Kick: () => { noise(0.08, 0.3, 500); tone(160, 0.08, 'sine', 0.2, -80); },
  Chop: () => { noise(0.05, 0.45, 2500, 0, 2); tone(1400, 0.03, 'square', 0.05); },
  ChopSlip: () => tone(220, 0.15, 'square', 0.1, -80),
  Dial: () => tone(1800, 0.03, 'square', 0.08),
  Stir: () => noise(0.12, 0.08, 900),
  Tip: () => { noise(0.4, 0.25, 500, 0, 0.5); tone(200, 0.3, 'sine', 0.15, -60); },
  Ladle: () => { noise(0.2, 0.2, 800); tone(500, 0.15, 'sine', 0.1, -200); },
  Absorb: () => tone(700, 0.08, 'sine', 0.14, 300),
  TaskStep: () => { tone(660, 0.1, 'triangle', 0.2); tone(990, 0.16, 'triangle', 0.2, 0, 0.1); },
  WrongDelivery: () => { tone(300, 0.3, 'sawtooth', 0.2); tone(200, 0.4, 'sawtooth', 0.2, 0, 0.25); },
  Delivered: () => { [523, 659, 784, 1046].forEach((f, i) => tone(f, 0.22, 'triangle', 0.22, 0, i * 0.11)); },
  CartWarning: () => { tone(880, 0.25, 'square', 0.12); tone(660, 0.25, 'square', 0.12, 0, 0.3); },
  CartHit: () => { noise(0.4, 0.5, 400); tone(90, 0.4, 'sine', 0.35, -40); },
  LightsOut: () => tone(120, 0.6, 'sawtooth', 0.15, -60),
  LightsOn: () => tone(300, 0.25, 'triangle', 0.12, 400),
  SlickWarning: () => { noise(0.3, 0.2, 600, 0, 0.5); },
  Ping: () => { tone(1200, 0.12, 'sine', 0.15); tone(1600, 0.12, 'sine', 0.12, 0, 0.1); },
  Tug: () => tone(180, 0.25, 'sawtooth', 0.12, 60),
  meeting: () => { for (let i = 0; i < 4; i++) { tone(780, 0.18, 'square', 0.14, 0, i * 0.36); tone(620, 0.18, 'square', 0.14, 0, i * 0.36 + 0.18); } },
  override: () => { tone(160, 0.5, 'sawtooth', 0.25, 120); noise(0.3, 0.2, 1500); },
  hijack: () => { tone(90, 0.35, 'sawtooth', 0.2, 300); },
  vote: () => tone(880, 0.08, 'triangle', 0.15),
  eliminated: () => { tone(400, 0.6, 'sawtooth', 0.2, -300); },
  win: () => { [523, 659, 784, 1046, 1318].forEach((f, i) => tone(f, 0.3, 'triangle', 0.22, 0, i * 0.13)); },
  lose: () => { [400, 340, 280, 200].forEach((f, i) => tone(f, 0.35, 'sawtooth', 0.16, 0, i * 0.22)); },
  chat: () => tone(1000, 0.04, 'sine', 0.06),
  click: () => tone(700, 0.03, 'triangle', 0.08),
};

export function play(name) {
  const s = sounds[name];
  if (s && volume > 0) { try { s(); } catch { } }
}
