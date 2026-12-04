// Turns keyboard / mouse / gamepad state into per-channel intents for each local seat.
// Axes are in kitchen coordinates: +x east (screen right), +y south (screen down).

export const CH = { LeftArm: 0, RightArm: 1, LeftLeg: 2, RightLeg: 3, Head: 4, Torso: 5 };
export const CH_NAMES = ['Left Arm', 'Right Arm', 'Left Leg', 'Right Leg', 'Head', 'Torso'];
export const isArm = (c) => c === 0 || c === 1;
export const isLeg = (c) => c === 2 || c === 3;

const KEYSETS = {
  K1: { up: ['KeyW', 'ArrowUp'], down: ['KeyS', 'ArrowDown'], left: ['KeyA', 'ArrowLeft'], right: ['KeyD', 'ArrowRight'],
        action: ['Space'], grab: ['ShiftLeft', 'ShiftRight'], swap: ['Tab'], label: 'WASD' },
  K2: { up: ['KeyI'], down: ['KeyK'], left: ['KeyJ'], right: ['KeyL'], action: ['KeyO'], grab: ['KeyU'], swap: ['KeyP'], label: 'IJKL' },
};

const keys = new Set();
const mouse = { x: 0, y: 0, inside: false, left: false, right: false, moved: 0 };
let typing = () => false;

export function initInput(canvasEl, isTyping) {
  typing = isTyping;
  window.addEventListener('keydown', (e) => {
    if (typing()) return;
    if (e.code === 'Tab' || e.code === 'Space' || e.code.startsWith('Arrow')) e.preventDefault();
    keys.add(e.code);
  });
  window.addEventListener('keyup', (e) => keys.delete(e.code));
  window.addEventListener('blur', () => { keys.clear(); mouse.left = mouse.right = false; });
  canvasEl.addEventListener('mousemove', (e) => { mouse.x = e.clientX; mouse.y = e.clientY; mouse.inside = true; mouse.moved = performance.now(); });
  canvasEl.addEventListener('mouseleave', () => { mouse.inside = false; mouse.left = mouse.right = false; });
  canvasEl.addEventListener('mousedown', (e) => {
    mouse.x = e.clientX; mouse.y = e.clientY; mouse.inside = true;
    if (e.button === 0) mouse.left = true;
    if (e.button === 2) mouse.right = true;
  });
  window.addEventListener('mouseup', (e) => {
    if (e.button === 0) mouse.left = false;
    if (e.button === 2) mouse.right = false;
  });
  canvasEl.addEventListener('contextmenu', (e) => e.preventDefault());
}

export function mousePos() { return mouse; }
export function keyDown(code) { return keys.has(code); }

function any(list) { return list.some((k) => keys.has(k)); }

function keyAxis(set) {
  let x = 0, y = 0;
  if (any(set.left)) x -= 1;
  if (any(set.right)) x += 1;
  if (any(set.up)) y -= 1;
  if (any(set.down)) y += 1;
  if (x === 0 && y === 0) return null;
  const l = Math.hypot(x, y);
  return { x: x / l, y: y / l };
}

function dead(x, y, dz = 0.2) {
  const l = Math.hypot(x, y);
  if (l < dz) return null;
  const s = Math.min(1, (l - dz) / (1 - dz)) / l;
  return { x: x * s, y: y * s };
}

/** Input settings for one local seat. */
export class SeatInput {
  constructor({ keyset = null, mouse = false, pad = null } = {}) {
    this.keyset = keyset;
    this.mouse = mouse;
    this.pad = pad;
    this.swapped = false;
    this.relaxed = false;
    this.lastGrab = {};
    this.prevSwap = false;
    this.prevPadSwap = false;
    this.assignment = {}; // channel -> device label, for the HUD
  }

  describe() {
    const parts = [];
    if (this.keyset) parts.push(KEYSETS[this.keyset].label);
    if (this.mouse) parts.push('Mouse');
    if (this.pad !== null) parts.push('Pad ' + (this.pad + 1));
    return parts.join(' + ') || 'no controls';
  }

  pollSwap() {
    if (this.keyset) {
      const s = any(KEYSETS[this.keyset].swap);
      if (s && !this.prevSwap) this.swapped = !this.swapped;
      this.prevSwap = s;
    }
    const gp = this.gamepad();
    if (gp) {
      const s = !!(gp.buttons[3] && gp.buttons[3].pressed);
      if (s && !this.prevPadSwap) this.swapped = !this.swapped;
      this.prevPadSwap = s;
    }
  }

  gamepad() {
    if (this.pad === null || !navigator.getGamepads) return null;
    return navigator.getGamepads()[this.pad] || null;
  }

  /**
   * @param mine channels this seat currently drives (from the latest snapshot)
   * @param ctx { body:{x,y}, shoulder(i), reach, pointer: {x,y}|null }
   * @returns list of { c, x, y, g, a }
   */
  compute(mine, ctx) {
    this.pollSwap();
    const out = [];
    this.assignment = {};
    if (!mine.length) return out;

    // Which device drives which channel.
    const pointerish = (c) => isArm(c) || c === 4;
    const devices = []; // { kind, label }
    if (this.mouse) devices.push({ kind: 'mouse', label: 'Mouse', pointer: true });
    if (this.pad !== null) { devices.push({ kind: 'padR', label: 'R-stick', pointer: true }); devices.push({ kind: 'padL', label: 'L-stick', pointer: false }); }
    if (this.keyset) devices.push({ kind: 'keys', label: KEYSETS[this.keyset].label, pointer: false });

    const drive = {}; // channel -> [devices]
    if (mine.length === 1) {
      drive[mine[0]] = devices;
    } else {
      // newest channel (e.g. a hijacked or piloted one) last in `mine` order from server; sort by fit per device
      let pointerCh = mine.find(pointerish);
      let otherCh = mine.find((c) => c !== pointerCh && !pointerish(c));
      if (pointerCh === undefined) { pointerCh = mine[0]; otherCh = mine[1]; }
      if (otherCh === undefined) otherCh = mine.find((c) => c !== pointerCh);
      if (this.swapped) [pointerCh, otherCh] = [otherCh, pointerCh];
      for (const d of devices) {
        const target = d.pointer ? pointerCh : otherCh;
        (drive[target] = drive[target] || []).push(d);
      }
      // A seat with only a keyboard (or only a mouse) drives one channel at a time.
      if (devices.every((d) => d.pointer) || devices.every((d) => !d.pointer)) {
        const only = this.swapped ? otherCh : pointerCh;
        for (const k of Object.keys(drive)) delete drive[k];
        drive[only] = devices;
      }
    }

    for (const c of mine) {
      const devs = drive[c] || [];
      this.assignment[c] = devs.map((d) => d.label).join('+') || 'idle';
      let axis = null, grab = false, action = false;
      for (const d of devs) {
        const r = this.read(d.kind, c, ctx);
        if (!r) continue;
        if (r.axis && (!axis || d.kind !== 'mouse')) axis = r.axis; // keys and sticks win over the pointer
        grab = grab || r.grab;
        action = action || r.action;
      }
      if (!devs.length) grab = !!this.lastGrab[c]; // channel not driven right now: keep its grip
      this.lastGrab[c] = grab;
      out.push({ c, x: axis ? round(axis.x) : 0, y: axis ? round(axis.y) : 0, g: grab, a: action });
    }
    return out;
  }

  read(kind, c, ctx) {
    if (kind === 'keys') {
      const set = KEYSETS[this.keyset];
      return { axis: keyAxis(set), grab: any(set.grab), action: any(set.action) };
    }
    if (kind === 'mouse') {
      if (keys.has('KeyF') && !this._fWas) this.relaxed = !this.relaxed;
      this._fWas = keys.has('KeyF');
      const p = mouse.inside ? ctx.pointer : null;
      if (!p) return { axis: null, grab: mouse.left, action: mouse.right };
      if (isArm(c)) {
        const s = ctx.shoulder(c);
        let ax = (p.x - s.x) / ctx.reach, ay = (p.y - s.y) / ctx.reach;
        const l = Math.hypot(ax, ay);
        if (l > 1) { ax /= l; ay /= l; }
        return { axis: this.relaxed ? null : { x: ax, y: ay }, grab: mouse.left, action: mouse.right };
      }
      const dx = p.x - ctx.body.x, dy = p.y - ctx.body.y, dl = Math.hypot(dx, dy);
      if (c === 4) return { axis: dl > 0.3 ? { x: dx / dl, y: dy / dl } : null, grab: false, action: mouse.left || mouse.right };
      if (isLeg(c)) {
        if (!mouse.left || dl < 0.15) return { axis: null, grab: false, action: mouse.right };
        const m = Math.min(1, dl / 1.2);
        return { axis: { x: dx / dl * m, y: dy / dl * m }, grab: false, action: mouse.right };
      }
      return { axis: dl > 0.5 ? { x: dx / dl, y: dy / dl } : null, grab: mouse.left, action: mouse.right }; // torso
    }
    const gp = this.gamepad();
    if (!gp) return null;
    const ax = gp.axes || [];
    const btn = (i) => !!(gp.buttons[i] && (gp.buttons[i].pressed || gp.buttons[i].value > 0.4));
    if (kind === 'padL') return { axis: dead(ax[0] || 0, ax[1] || 0), grab: btn(6), action: btn(4) || btn(2) };
    return { axis: dead(ax[2] || 0, ax[3] || 0), grab: btn(7), action: btn(5) || btn(0) };
  }
}

function round(v) { return Math.round(v * 1000) / 1000; }

export function connectedPads() {
  if (!navigator.getGamepads) return [];
  return Array.from(navigator.getGamepads()).filter(Boolean).map((g) => g.index);
}
