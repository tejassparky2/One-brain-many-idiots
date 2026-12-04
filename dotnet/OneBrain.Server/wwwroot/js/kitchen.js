// The static kitchen set (built from the server's layout) plus its animated parts: stove, badges,
// recipe card, grease, customers, chaos props and pings.
import * as THREE from 'three';
import { FONT, mat, mergeStatic, outline, rbox, roundRect, shadowy, tex, textSprite, Spring } from './gfx.js';

const V = (x, y, z) => new THREE.Vector3(x, y, z);
const CAB = { north: ['#5fb3a5', '#79c8ba'], island: ['#c48a5a', '#d9a273'], sink: ['#5fb3a5', '#79c8ba'], hatch: ['#e07a5f', '#ec9479'] };

// ---------------------------------------------------------------- canvas sprites

function canvasSprite(w, h, scale) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  const s = new THREE.Sprite(new THREE.SpriteMaterial({ map: t, transparent: true, depthTest: false }));
  s.scale.set(scale * w / h, scale, 1);
  s.renderOrder = 15;
  s.userData.canvas = c;
  s.userData.key = null;
  return s;
}

/** Round progress badge: ring + big text + caption. */
function badge(caption, scale = 0.58) {
  const s = canvasSprite(160, 190, scale);
  s.userData.draw = (frac, text, color) => {
    const key = [frac.toFixed(2), text, color].join('|');
    if (s.userData.key === key) return;
    s.userData.key = key;
    const g = s.userData.canvas.getContext('2d');
    g.clearRect(0, 0, 160, 190);
    g.fillStyle = 'rgba(42,29,46,0.25)'; g.beginPath(); g.arc(82, 84, 70, 0, Math.PI * 2); g.fill();
    g.fillStyle = '#fffaf0'; g.beginPath(); g.arc(80, 80, 68, 0, Math.PI * 2); g.fill();
    g.lineWidth = 14; g.lineCap = 'round';
    g.strokeStyle = '#eadfce'; g.beginPath(); g.arc(80, 80, 54, 0, Math.PI * 2); g.stroke();
    if (frac > 0) { g.strokeStyle = color; g.beginPath(); g.arc(80, 80, 54, -Math.PI / 2, -Math.PI / 2 + Math.PI * 2 * Math.min(1, frac)); g.stroke(); }
    g.fillStyle = '#2a1d2e'; g.textAlign = 'center'; g.textBaseline = 'middle';
    g.font = '700 ' + (text.length > 3 ? 34 : 46) + 'px ' + FONT;
    g.fillText(text, 80, 82);
    g.fillStyle = '#2a1d2e'; roundRect(g, 30, 152, 100, 34, 14); g.fill();
    g.fillStyle = '#fff'; g.font = '700 22px ' + FONT; g.fillText(caption, 80, 170);
    s.material.map.needsUpdate = true;
  };
  return s;
}

/** Paper recipe card pinned to the wall. */
function recipeCard() {
  const s = canvasSprite(240, 170, 0.55);
  s.userData.draw = (rec) => {
    const key = String(rec);
    if (s.userData.key === key) return;
    s.userData.key = key;
    const g = s.userData.canvas.getContext('2d');
    g.clearRect(0, 0, 240, 170);
    g.save(); g.translate(120, 90); g.rotate(-0.04); g.translate(-120, -90);
    g.fillStyle = 'rgba(0,0,0,0.25)'; roundRect(g, 18, 22, 210, 140, 10); g.fill();
    g.fillStyle = rec ? '#fff7c2' : '#fffdf4'; roundRect(g, 12, 14, 210, 140, 10); g.fill();
    g.fillStyle = '#e85d4a'; g.fillRect(12, 40, 210, 6);
    g.strokeStyle = 'rgba(80,120,200,0.25)'; g.lineWidth = 2;
    for (let y = 70; y < 150; y += 22) { g.beginPath(); g.moveTo(20, y); g.lineTo(214, y); g.stroke(); }
    g.fillStyle = '#2a1d2e'; g.textAlign = 'center'; g.textBaseline = 'middle';
    g.font = '700 24px ' + FONT; g.fillText('RECIPE', 117, 30);
    g.font = '700 ' + (rec ? 44 : 34) + 'px ' + FONT;
    g.fillStyle = rec ? '#c0392b' : '#8d7f86';
    g.fillText(rec ? 'DIAL ' + rec : 'DIAL ?', 117, 98);
    g.font = '600 15px ' + FONT; g.fillStyle = '#6d5f66';
    g.fillText(rec ? 'stir it, serve it hot!' : 'the Head can read this', 117, 136);
    g.fillStyle = '#e53935'; g.beginPath(); g.arc(117, 16, 9, 0, Math.PI * 2); g.fill();
    g.fillStyle = '#ff8a80'; g.beginPath(); g.arc(114, 13, 3, 0, Math.PI * 2); g.fill();
    g.restore();
    s.material.map.needsUpdate = true;
  };
  return s;
}

/** Comic speech bubble above a customer. */
function bubble() {
  const s = canvasSprite(300, 120, 0.42);
  s.userData.draw = (text, hot) => {
    const key = text + hot;
    if (s.userData.key === key) return;
    s.userData.key = key;
    const g = s.userData.canvas.getContext('2d');
    g.clearRect(0, 0, 300, 120);
    g.font = '700 30px ' + FONT;
    const w = Math.min(290, g.measureText(text).width + 44);
    const x = (300 - w) / 2;
    g.fillStyle = hot ? '#ffd43b' : '#ffffff';
    g.strokeStyle = '#2a1d2e'; g.lineWidth = 5;
    roundRect(g, x, 8, w, 70, 30); g.fill(); g.stroke();
    g.beginPath(); g.moveTo(140, 76); g.lineTo(150, 104); g.lineTo(166, 76); g.closePath(); g.fill(); g.stroke();
    g.fillRect(138, 70, 30, 7);
    g.fillStyle = hot ? '#c0392b' : '#2a1d2e'; g.textAlign = 'center'; g.textBaseline = 'middle';
    g.fillText(text, 150, 45);
    s.material.map.needsUpdate = true;
  };
  return s;
}

function stripes(a, b, n = 8) {
  const c = document.createElement('canvas'); c.width = c.height = 64;
  const g = c.getContext('2d');
  g.fillStyle = a; g.fillRect(0, 0, 64, 64);
  g.fillStyle = b;
  for (let i = -n; i < n * 2; i++) { g.beginPath(); g.moveTo(i * 16, 0); g.lineTo(i * 16 + 8, 0); g.lineTo(i * 16 - 56, 64); g.lineTo(i * 16 - 64, 64); g.fill(); }
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}

function dialPlate() {
  const c = document.createElement('canvas'); c.width = c.height = 128;
  const g = c.getContext('2d');
  g.fillStyle = '#2e3138'; g.beginPath(); g.arc(64, 64, 62, 0, Math.PI * 2); g.fill();
  g.fillStyle = '#f1e9da'; g.font = '700 20px ' + FONT; g.textAlign = 'center'; g.textBaseline = 'middle';
  for (let i = 0; i <= 5; i++) {
    const ang = Math.PI * 1.25 - i * (Math.PI * 1.5 / 5);
    g.fillText(String(i), 64 + Math.cos(ang) * 48, 64 - Math.sin(ang) * 48);
  }
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  return t;
}

// ---------------------------------------------------------------- customers

const CUSTOMER_STYLES = [
  { shirt: '#3fa7d6', skin: '#e8b48a', hair: '#3b2a20', hat: 'cap', hatColor: '#f25f5c' },
  { shirt: '#9b5de5', skin: '#8d5a3b', hair: '#1d1520', hat: 'bun', hatColor: '#1d1520' },
];

class Customer {
  constructor(scene, pos, style, name) {
    this.name = name;
    this.base = pos.clone();
    this.g = new THREE.Group();
    this.g.position.copy(pos);
    scene.add(this.g);
    const shirt = mat(style.shirt, { rough: 0.7 });
    const skin = mat(style.skin, { rough: 0.55 });
    const dark = mat('#2a1d2e', { rough: 0.4 });
    this.body = new THREE.Group();
    this.g.add(this.body);
    const bodyParts = new THREE.Group();
    const torso = new THREE.Mesh(new THREE.CapsuleGeometry(0.27, 0.45, 6, 16), shirt);
    torso.position.y = 0.95; torso.castShadow = true; outline(torso, 1.05);
    bodyParts.add(torso);
    const collar = new THREE.Mesh(new THREE.TorusGeometry(0.12, 0.03, 6, 16), mat('#ffffff'));
    collar.rotation.x = Math.PI / 2; collar.position.y = 1.32; bodyParts.add(collar);
    mergeStatic(bodyParts, this.body);
    this.head = new THREE.Group();
    this.head.position.y = 1.58;
    this.body.add(this.head);
    const headParts = new THREE.Group();
    const skull = new THREE.Mesh(new THREE.SphereGeometry(0.22, 24, 18), skin);
    skull.castShadow = true; outline(skull, 1.05);
    headParts.add(skull);
    // the customer faces -z (towards the kitchen)
    this.eyes = [-1, 1].map((s) => {
      const e = new THREE.Mesh(new THREE.SphereGeometry(0.035, 12, 10), dark);
      e.position.set(s * 0.08, 0.04, -0.19); e.scale.set(1, 1.3, 0.6);
      this.head.add(e);
      return e;
    });
    this.brows = [-1, 1].map((s) => {
      const b = new THREE.Mesh(new THREE.BoxGeometry(0.07, 0.016, 0.02), dark);
      b.position.set(s * 0.08, 0.11, -0.2);
      this.head.add(b);
      return b;
    });
    this.mouth = new THREE.Mesh(new THREE.TorusGeometry(0.045, 0.011, 6, 14, Math.PI), dark);
    this.mouth.position.set(0, -0.07, -0.205); this.mouth.rotation.z = Math.PI;
    this.head.add(this.mouth);
    const hair = new THREE.Mesh(new THREE.SphereGeometry(0.225, 20, 12, 0, Math.PI * 2, 0, Math.PI * 0.42), mat(style.hair, { rough: 0.8 }));
    hair.position.y = 0.02; hair.rotation.x = 0.35;
    headParts.add(hair);
    if (style.hat === 'cap') {
      const cap = new THREE.Mesh(new THREE.SphereGeometry(0.23, 20, 10, 0, Math.PI * 2, 0, Math.PI / 2), mat(style.hatColor));
      cap.position.y = 0.05; headParts.add(cap);
      const brim = new THREE.Mesh(new THREE.CylinderGeometry(0.14, 0.14, 0.02, 16, 1, false, 0, Math.PI), mat(style.hatColor));
      brim.position.set(0, 0.06, -0.15); brim.rotation.y = Math.PI / 2; headParts.add(brim);
    } else {
      const bun = new THREE.Mesh(new THREE.SphereGeometry(0.1, 14, 10), mat(style.hatColor, { rough: 0.8 }));
      bun.position.set(0, 0.22, 0.06); headParts.add(bun);
    }
    mergeStatic(headParts, this.head);
    this.arms = [-1, 1].map((s) => {
      const a = new THREE.Group(), parts = new THREE.Group();
      a.position.set(s * 0.3, 1.22, 0);
      const arm = new THREE.Mesh(new THREE.CapsuleGeometry(0.06, 0.32, 4, 8), shirt);
      arm.position.y = -0.18; parts.add(arm);
      const hand = new THREE.Mesh(new THREE.SphereGeometry(0.065, 10, 8), skin);
      hand.position.y = -0.38; parts.add(hand);
      mergeStatic(parts, a);
      a.rotation.z = s * 0.15;
      this.body.add(a);
      return a;
    });
    this.bubble = bubble();
    this.bubble.position.y = 2.15;
    this.g.add(this.bubble);
    this.jump = new Spring(140, 9);
    this.mood = 0; // >0 happy, <0 angry
    this.moodT = 0;
    this.blinkT = Math.random() * 3;
    this.phase = Math.random() * 6;
  }

  react(happy) { this.mood = happy ? 1 : -1; this.moodT = 2.5; this.jump.kick(happy ? 3.2 : 1.2); }

  update(t, dt, look, ordered, known) {
    this.moodT = Math.max(0, this.moodT - dt);
    if (this.moodT === 0) this.mood = 0;
    const j = Math.max(0, this.jump.step(0, dt));
    this.body.position.y = Math.abs(Math.sin(t * 2 + this.phase)) * 0.025 + j * 0.15;
    const angry = this.mood < 0;
    this.body.position.x = angry ? Math.sin(t * 40) * 0.02 : 0;
    // look at the chef
    if (look) {
      const dx = look.x - this.g.position.x, dz = look.z - this.g.position.z;
      const yaw = THREE.MathUtils.clamp(Math.atan2(-dx, -dz), -0.9, 0.9);
      this.head.rotation.y += (yaw - this.head.rotation.y) * Math.min(1, dt * 4);
    }
    this.blinkT -= dt;
    const blink = this.blinkT < 0.12;
    if (this.blinkT < 0) this.blinkT = 2 + Math.random() * 3;
    for (const e of this.eyes) e.scale.y = blink ? 0.2 : this.mood > 0 ? 0.5 : 1.3;
    this.brows.forEach((b, i) => { b.rotation.z = angry ? (i ? -0.5 : 0.5) : 0; b.position.y = angry ? 0.09 : 0.11; });
    this.mouth.rotation.z = angry ? 0 : Math.PI;
    this.mouth.position.y = angry ? -0.1 : -0.07;
    this.mouth.scale.setScalar(this.mood > 0 ? 1.4 : 1);
    const wave = ordered && known ? Math.sin(t * 8) * 0.35 : 0;
    this.arms[1].rotation.z = this.mood > 0 ? 2.6 + Math.sin(t * 12) * 0.3 : ordered && known ? 2.4 + wave : 0.15;
    this.arms[0].rotation.z = this.mood > 0 ? -2.6 - Math.sin(t * 12) * 0.3 : -0.15;
    const text = this.mood > 0 ? 'Yum!!' : angry ? 'Not mine!' : known && ordered ? 'ORDERED SOUP!' : this.name;
    this.bubble.userData.draw(text, (known && ordered) || this.mood !== 0);
    this.bubble.position.y = 2.15 + (known && ordered ? Math.sin(t * 5) * 0.04 : 0);
  }
}

// ---------------------------------------------------------------- the kitchen

export class Kitchen {
  constructor(scene, layout) {
    this.scene = scene;
    this.layout = layout;
    const W = layout.w, D = layout.d, H = layout.counterH;
    const s = layout.stations;
    const at = (p, h = H) => V(p[0], h, p[1]);
    this.at = at;
    // static parts go into one group that is merged into a few meshes at the end
    this.st = new THREE.Group();
    const add = (...o) => { for (const x of o) this.st.add(x); return o[0]; };
    const live = (...o) => { for (const x of o) scene.add(x); return o[0]; };

    // ---- floors
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(W, D), mat('#ffffff', { rough: 0.55, map: tex.floor(W / 4, D / 4) }));
    floor.rotation.x = -Math.PI / 2; floor.position.set(W / 2, 0, D / 2); floor.receiveShadow = true;
    add(floor);
    const dining = new THREE.Mesh(new THREE.PlaneGeometry(W + 6, 6), mat('#ffffff', { rough: 0.7, map: tex.wood(6, 3, '#b07a4f') }));
    dining.rotation.x = -Math.PI / 2; dining.position.set(W / 2, -0.005, D + 3); dining.receiveShadow = true;
    add(dining);
    const ground = new THREE.Mesh(new THREE.PlaneGeometry(80, 80), mat('#3a2e40', { rough: 1 }));
    ground.rotation.x = -Math.PI / 2; ground.position.set(W / 2, -0.02, D / 2);
    add(ground);

    // ---- walls
    const paint = mat('#f6dcae', { rough: 0.9 });
    const trim = mat('#e9c58a', { rough: 0.6 });
    const north = new THREE.Mesh(rbox(W + 0.6, 3.0, 0.3, 0.05), paint);
    north.position.set(W / 2, 1.5, -0.15); north.receiveShadow = true;
    add(north);
    const splash = new THREE.Mesh(new THREE.PlaneGeometry(W - 0.8, 0.8), mat('#ffffff', { rough: 0.3, map: tex.subway((W - 0.8) / 1.2, 0.8 / 0.6) }));
    splash.position.set(W / 2, H + 0.4, 0.004); splash.receiveShadow = true;
    add(splash);
    const crown = new THREE.Mesh(rbox(W + 0.7, 0.12, 0.38, 0.03), trim);
    crown.position.set(W / 2, 3.0, -0.12); add(crown);
    for (const x of [-0.15, W + 0.15]) {
      const side = new THREE.Mesh(rbox(0.3, 1.1, D + 0.3, 0.05), paint);
      side.position.set(x, 0.55, D / 2 - 0.15); side.castShadow = side.receiveShadow = true;
      const cap = new THREE.Mesh(rbox(0.38, 0.08, D + 0.36, 0.03), trim);
      cap.position.set(x, 1.12, D / 2 - 0.15);
      const panel = new THREE.Mesh(new THREE.PlaneGeometry(D - 0.6, 0.55), mat('#efc98f', { rough: 0.8 }));
      panel.position.set(x + (x < 0 ? 0.152 : -0.152), 0.45, D / 2);
      panel.rotation.y = x < 0 ? Math.PI / 2 : -Math.PI / 2;
      add(side, cap, panel);
    }
    // low planter wall between the sink and the hatch, with plants
    const sinkC = layout.counters.find((c) => c[0] === 'sink'), hatchC = layout.counters.find((c) => c[0] === 'hatch');
    if (sinkC && hatchC) {
      const x0 = sinkC[3], x1 = hatchC[1];
      const low = new THREE.Mesh(rbox(x1 - x0, 0.42, 0.3, 0.05), mat('#d9a273', { rough: 0.7 }));
      low.position.set((x0 + x1) / 2, 0.21, D + 0.15); shadowy(low);
      add(low);
      for (let x = x0 + 0.4; x < x1 - 0.2; x += 0.8) add(this.plant(V(x, 0.42, D + 0.15), 0.8 + (x * 7 % 3) * 0.1));
    }

    // ---- counters
    for (const c of layout.counters) this.counter(...c, H);

    // ---- wall dressing
    this.window(V(2.6, 2.15, 0.01));
    this.wallShelf(V(5.9, 2.0, 0), 2.8);
    this.hood(at(s.stove, 0));
    this.potRail(V(10.85, 2.25, 0.06));
    this.clock = this.wallClock(V(3.6, 2.55, 0.02));
    add(this.plant(V(11.4, H, 0.3), 0.9));
    add(this.plant(V(0.6, H, 7.6), 0.7));

    // ---- stations
    // pantry: slatted crate tray
    const crate = new THREE.Group();
    const woodMat = mat('#ffffff', { map: tex.wood(1, 1, '#d4a373'), rough: 0.7 });
    const base = new THREE.Mesh(rbox(1.35, 0.03, 0.55, 0.01), woodMat);
    crate.add(base);
    for (const dz of [-0.27, 0.27]) { const r = new THREE.Mesh(rbox(1.35, 0.07, 0.035, 0.01), woodMat); r.position.set(0, 0.035, dz); crate.add(r); }
    for (const dx of [-0.67, 0.67]) { const r = new THREE.Mesh(rbox(0.035, 0.07, 0.55, 0.01), woodMat); r.position.set(dx, 0.035, 0); crate.add(r); }
    crate.position.copy(at(s.pantry, H + 0.015)); shadowy(crate);
    add(crate);
    const crateTag = textSprite('VEGGIES', { size: 30, scale: 0.13, bg: '#fff3d6', color: '#7a4b2a' });
    crateTag.position.copy(at(s.pantry, H + 0.05)); crateTag.position.z += 0.32;
    add(crateTag);

    // chopping board
    const board = new THREE.Mesh(rbox(0.72, 0.045, 0.46, 0.02), mat('#ffffff', { map: tex.wood(1, 1, '#d9a066'), rough: 0.6 }));
    board.position.copy(at(s.board, H + 0.022)); shadowy(board);
    const groove = new THREE.Mesh(new THREE.TorusGeometry(0.2, 0.006, 4, 40), mat('#b5793f'));
    groove.rotation.x = Math.PI / 2; groove.scale.set(1.5, 1, 1); groove.position.copy(at(s.board, H + 0.046));
    add(board, groove);
    this.chopBadge = live(badge('CHOP'));
    this.chopBadge.position.set(s.board[0], H + 0.32, 1.0);

    // stove top with burner, flames and glow
    const stoveTop = new THREE.Mesh(rbox(0.86, 0.05, 0.62, 0.02), mat('#2b2d33', { rough: 0.25, metal: 0.3 }));
    stoveTop.position.copy(at(s.stove, H + 0.025)); shadowy(stoveTop);
    add(stoveTop);
    for (const dx of [-0.24, 0.24]) {
      const small = new THREE.Mesh(new THREE.TorusGeometry(0.08, 0.012, 6, 20), mat('#555963', { metal: 0.6, rough: 0.4 }));
      small.rotation.x = Math.PI / 2; small.position.copy(at(s.stove, H + 0.055)); small.position.x += dx; small.position.z += 0.18;
      add(small);
    }
    this.burner = new THREE.Mesh(new THREE.TorusGeometry(0.19, 0.022, 8, 36), mat('#3a3d44', { emissive: '#ff4d1a', rough: 0.4 }));
    this.burner.material = this.burner.material.clone();
    this.burner.rotation.x = Math.PI / 2; this.burner.position.copy(at(s.stove, H + 0.06));
    live(this.burner);
    const flameParts = new THREE.Group();
    for (let i = 0; i < 14; i++) {
      const f = new THREE.Mesh(new THREE.ConeGeometry(0.028, 0.12, 6), mat(i % 2 ? '#ffb02e' : '#4fa3ff', { emissive: i % 2 ? '#ffb02e' : '#4fa3ff', transparent: true, opacity: 0.85 }));
      const a = (i / 14) * Math.PI * 2;
      f.position.set(Math.cos(a) * 0.27, 0.05, Math.sin(a) * 0.27);
      flameParts.add(f);
    }
    this.flames = new THREE.Group();
    mergeStatic(flameParts, this.flames);
    this.flames.position.copy(at(s.stove, H + 0.06));
    live(this.flames);
    this.glow = new THREE.PointLight('#ff7a2e', 0, 2.2, 1.6);
    this.glow.position.copy(at(s.stove, H + 0.3));
    live(this.glow);
    this.stirBadge = live(badge('STIR'));
    this.stirBadge.position.set(s.stove[0] - 0.55, H + 0.32, 1.0);

    // dial on the counter front, with numbers
    const dialBase = new THREE.Mesh(new THREE.CircleGeometry(0.13, 32), new THREE.MeshStandardMaterial({ map: dialPlate(), roughness: 0.5 }));
    dialBase.position.set(s.dial[0], H - 0.14, 0.756);
    add(dialBase);
    this.dialMesh = new THREE.Group();
    const knob = new THREE.Mesh(new THREE.CylinderGeometry(0.065, 0.075, 0.06, 20), mat('#f1f1f1', { rough: 0.3 }));
    knob.rotation.x = Math.PI / 2;
    outline(knob, 1.1);
    const pointer = new THREE.Mesh(rbox(0.018, 0.075, 0.03, 0.006), mat('#e53935'));
    pointer.position.set(0, 0.03, 0.03);
    this.dialMesh.add(knob, pointer);
    this.dialMesh.position.set(s.dial[0], H - 0.14, 0.79);
    live(this.dialMesh);
    this.dialBadge = live(badge('DIAL', 0.5));
    this.dialBadge.position.set(s.dial[0] + 0.5, H + 0.28, 1.0);

    // recipe card on the wall
    this.recipeCard = live(recipeCard());
    this.recipeCard.position.copy(at(s.recipe, 1.62));
    this.recipeCard.position.z += 0.05;

    // ladle hook + bowl shelf
    const rack = new THREE.Mesh(rbox(0.72, 0.04, 0.46, 0.015), mat('#ffffff', { map: tex.wood(1, 1, '#a86f45'), rough: 0.6 }));
    rack.position.copy(at(s.shelf, H + 0.02)); shadowy(rack);
    add(rack);
    for (let i = 0; i < 3; i++) {
      const plate = new THREE.Mesh(new THREE.CylinderGeometry(0.13, 0.09, 0.025, 24), mat('#fbf7ef', { rough: 0.35 }));
      plate.position.copy(at(s.shelf, H + 0.05 + i * 0.03)); plate.position.x += 0.42; plate.castShadow = true;
      add(plate);
    }
    const ladleMat = new THREE.Mesh(new THREE.CircleGeometry(0.2, 24), mat('#d9cbb5', { rough: 0.9 }));
    ladleMat.rotation.x = -Math.PI / 2; ladleMat.position.copy(at(s.ladle, H + 0.004));
    add(ladleMat);

    // sink: steel basin set into the counter, faucet
    const sink = new THREE.Group();
    const steel = mat('#c9d1d6', { rough: 0.2, metal: 0.85 });
    const rim = new THREE.Mesh(rbox(0.95, 0.03, 0.55, 0.02), steel);
    const basin = new THREE.Mesh(rbox(0.8, 0.02, 0.4, 0.01), mat('#8fa3ad', { rough: 0.15, metal: 0.7 }));
    basin.position.y = 0.012;
    const water = new THREE.Mesh(new THREE.PlaneGeometry(0.78, 0.38), mat('#7fd3ff', { rough: 0.05, transparent: true, opacity: 0.55 }));
    water.rotation.x = -Math.PI / 2; water.position.y = 0.025;
    const pipe = new THREE.Mesh(new THREE.TubeGeometry(new THREE.CatmullRomCurve3([V(0, 0, 0.3), V(0, 0.32, 0.3), V(0, 0.38, 0.22), V(0, 0.3, 0.12)]), 16, 0.022, 8), steel);
    const handle = new THREE.Mesh(new THREE.CylinderGeometry(0.03, 0.03, 0.08, 10), mat('#e53935'));
    handle.position.set(0.16, 0.06, 0.3);
    sink.add(rim, basin, water, pipe, handle);
    sink.position.copy(at(s.sink, H + 0.01)); shadowy(sink);
    add(sink);
    this.drip = new THREE.Mesh(new THREE.SphereGeometry(0.014, 8, 6), mat('#9fe0ff', { rough: 0.05 }));
    this.drip.userData.origin = at(s.sink, H + 0.3); this.drip.userData.origin.z += 0.12;
    live(this.drip);
    const soap = new THREE.Mesh(rbox(0.07, 0.14, 0.07, 0.02), mat('#ff8fab', { rough: 0.3 }));
    soap.position.copy(at(s.sink, H + 0.07)); soap.position.x += 0.6; soap.position.z += 0.2; soap.castShadow = true;
    add(soap);

    // grease stain and its badge
    this.grease = new THREE.Mesh(new THREE.PlaneGeometry(1.0, 1.0), new THREE.MeshBasicMaterial({ map: tex.splat('#6d4c2f'), transparent: true, depthWrite: false, opacity: 0.85 }));
    this.grease.rotation.x = -Math.PI / 2; this.grease.position.copy(at(s.grease, H + 0.064));
    live(this.grease);
    this.wipeBadge = live(badge('WIPE', 0.5));
    this.wipeBadge.position.copy(at(s.grease, H + 0.6));

    // service bell on the hatch
    const bell = new THREE.Group();
    const dome = new THREE.Mesh(new THREE.SphereGeometry(0.08, 18, 10, 0, Math.PI * 2, 0, Math.PI / 2), mat('#f2c14e', { metal: 0.8, rough: 0.25 }));
    const plate = new THREE.Mesh(new THREE.CylinderGeometry(0.1, 0.1, 0.015, 20), mat('#3a3d44'));
    const nub = new THREE.Mesh(new THREE.SphereGeometry(0.02, 8, 6), mat('#f2c14e', { metal: 0.8, rough: 0.25 }));
    nub.position.y = 0.085;
    bell.add(dome, plate, nub);
    bell.position.set(hatchC ? hatchC[3] - 0.25 : 11.3, H + 0.06, D - 0.35);
    shadowy(bell);
    add(bell);

    // customers beyond the hatch
    this.customers = [s.customerA, s.customerB].map((p, i) => new Customer(scene, V(p[0], 0, p[1] + 0.9), CUSTOMER_STYLES[i], i ? 'Customer B' : 'Customer A'));

    // station labels (optional setting)
    this.labels = [];
    const label = (text, p, h = H + 0.35) => { const l = textSprite(text, { size: 34, scale: 0.18 }); l.position.copy(at(p, h)); l.visible = false; live(l); this.labels.push(l); };
    label('pantry', s.pantry); label('board', s.board, H + 0.25); label('stove', s.stove, H + 0.55); label('ladle', s.ladle);
    label('bowls', s.shelf); label('sink', s.sink); label('grease', s.grease, H + 0.25); label('sponge', s.sponge);

    mergeStatic(this.st, scene);
    this.buildChaos();
    this.puddles = [];
    this.wipeSeen = 0;
  }

  counter(name, x0, y0, x1, y1, H) {
    const w = x1 - x0, d = y1 - y0, cx = (x0 + x1) / 2, cz = (y0 + y1) / 2;
    const [bodyC, doorC] = CAB[name] || CAB.north;
    const g = new THREE.Group();
    g.position.set(cx, 0, cz);
    const kick = new THREE.Mesh(new THREE.BoxGeometry(w - 0.1, 0.09, d - 0.1), mat('#3b2f36', { rough: 0.9 }));
    kick.position.y = 0.045;
    const body = new THREE.Mesh(rbox(w, H - 0.14, d, 0.03), mat(bodyC, { rough: 0.6 }));
    body.position.y = 0.09 + (H - 0.14) / 2;
    const isWood = name === 'island';
    const topMat = isWood ? mat('#ffffff', { map: tex.wood(w / 1.2, d / 1.2, '#e0b07a'), rough: 0.55 }) : mat('#ffffff', { map: tex.marble(w / 1.5, d / 1.5), rough: 0.3 });
    const top = new THREE.Mesh(rbox(w + 0.06, 0.07, d + 0.06, 0.025), topMat);
    top.position.y = H - 0.035;
    g.add(kick, body, top);
    // doors on the faces the camera sees (+z), and the island's ends
    const faces = name === 'north' || name === 'island' ? [1] : [1];
    const doorMat = mat(doorC, { rough: 0.55 });
    const knobMat = mat('#f2c14e', { rough: 0.3, metal: 0.7 });
    for (const sz of faces) {
      const n = Math.max(1, Math.round(w / 0.62));
      const dw = w / n;
      for (let i = 0; i < n; i++) {
        const door = new THREE.Mesh(rbox(dw - 0.07, H - 0.3, 0.03, 0.02), doorMat);
        door.position.set(-w / 2 + dw * (i + 0.5), 0.1 + (H - 0.3) / 2 + 0.02, sz * (d / 2 + 0.005));
        const knob = new THREE.Mesh(new THREE.SphereGeometry(0.025, 10, 8), knobMat);
        knob.position.set(door.position.x + (i % 2 ? -1 : 1) * (dw / 2 - 0.1), H - 0.32, sz * (d / 2 + 0.03));
        g.add(door, knob);
      }
    }
    if (name === 'island') {
      for (const sx of [-1, 1]) {
        const door = new THREE.Mesh(rbox(0.03, H - 0.3, d - 0.12, 0.02), doorMat);
        door.position.set(sx * (w / 2 + 0.005), 0.1 + (H - 0.3) / 2 + 0.02, 0);
        g.add(door);
      }
    }
    shadowy(g);
    this.st.add(g);
  }

  plant(pos, s = 1) {
    const g = new THREE.Group();
    const pot = new THREE.Mesh(new THREE.CylinderGeometry(0.12, 0.09, 0.18, 16), mat('#d9673b', { rough: 0.7 }));
    pot.position.y = 0.09;
    const soil = new THREE.Mesh(new THREE.CircleGeometry(0.11, 16), mat('#4e342e'));
    soil.rotation.x = -Math.PI / 2; soil.position.y = 0.17;
    g.add(pot, soil);
    const leafMat = mat('#4caf50', { rough: 0.6 }), leafMat2 = mat('#66bb6a', { rough: 0.6 });
    for (let i = 0; i < 7; i++) {
      const l = new THREE.Mesh(new THREE.SphereGeometry(0.07, 10, 8), i % 2 ? leafMat : leafMat2);
      const a = i * 2.2;
      l.scale.set(0.6, 1.6, 0.35);
      l.position.set(Math.cos(a) * 0.06, 0.28 + (i % 3) * 0.04, Math.sin(a) * 0.06);
      l.rotation.set(Math.sin(a) * 0.6, a, Math.cos(a) * 0.6);
      g.add(l);
    }
    g.position.copy(pos);
    g.scale.setScalar(s);
    shadowy(g);
    return g;
  }

  window(pos) {
    const g = new THREE.Group();
    const frame = new THREE.Mesh(rbox(1.7, 0.95, 0.1, 0.04), mat('#ffffff', { rough: 0.5 }));
    const glass = new THREE.Mesh(new THREE.PlaneGeometry(1.52, 0.78), new THREE.MeshBasicMaterial({ map: tex.sky() }));
    glass.position.z = 0.055;
    const barMat = mat('#ffffff', { rough: 0.5 });
    const v = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.8, 0.04), barMat); v.position.z = 0.07;
    const h = new THREE.Mesh(new THREE.BoxGeometry(1.55, 0.05, 0.04), barMat); h.position.z = 0.07;
    const sill = new THREE.Mesh(rbox(1.85, 0.06, 0.2, 0.02), mat('#e9c58a'));
    sill.position.set(0, -0.5, 0.08);
    g.add(frame, glass, v, h, sill);
    for (const x of [-0.6, 0.55]) {
      const cactus = new THREE.Mesh(new THREE.CapsuleGeometry(0.035, 0.08, 4, 8), mat('#5c9e4f'));
      cactus.position.set(x, -0.4, 0.1);
      const pot = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.04, 0.07, 10), mat('#e07a5f'));
      pot.position.set(x, -0.44, 0.1);
      g.add(cactus, pot);
    }
    g.position.copy(pos);
    this.st.add(g);
  }

  wallShelf(pos, w) {
    const g = new THREE.Group();
    const board = new THREE.Mesh(rbox(w, 0.05, 0.3, 0.02), mat('#ffffff', { map: tex.wood(2, 1, '#b5793f'), rough: 0.6 }));
    board.position.z = 0.15;
    g.add(board);
    for (const x of [-w / 2 + 0.2, w / 2 - 0.2]) { const br = new THREE.Mesh(new THREE.BoxGeometry(0.04, 0.18, 0.2), mat('#3b2f36')); br.position.set(x, -0.1, 0.1); g.add(br); }
    const jarColors = ['#ffb4a2', '#ffd166', '#a0e7a0', '#9bd0ff', '#d0a7ff', '#ffadad'];
    let x = -w / 2 + 0.25;
    jarColors.forEach((c, i) => {
      const hgt = 0.18 + (i % 3) * 0.05;
      const jar = new THREE.Mesh(new THREE.CylinderGeometry(0.07, 0.07, hgt, 16), mat('#e8f4f8', { rough: 0.1, transparent: true, opacity: 0.6 }));
      jar.position.set(x, 0.025 + hgt / 2, 0.15);
      const fill = new THREE.Mesh(new THREE.CylinderGeometry(0.06, 0.06, hgt * 0.7, 14), mat(c, { rough: 0.8 }));
      fill.position.set(x, 0.025 + hgt * 0.36, 0.15);
      const lid = new THREE.Mesh(new THREE.CylinderGeometry(0.075, 0.075, 0.035, 16), mat(['#e85d4a', '#3d7fc1', '#2a9d8f'][i % 3]));
      lid.position.set(x, 0.025 + hgt + 0.017, 0.15);
      g.add(fill, jar, lid);
      x += 0.22;
      if (i === 2) x += 0.5;
    });
    // leaning plates
    for (let i = 0; i < 2; i++) {
      const p = new THREE.Mesh(new THREE.CylinderGeometry(0.16, 0.16, 0.02, 24), mat(i ? '#fbf7ef' : '#9bd0ff', { rough: 0.35 }));
      p.rotation.x = Math.PI / 2 - 0.2; p.position.set(-0.05 + i * 0.12, 0.18, 0.1 + i * 0.03);
      g.add(p);
    }
    g.position.copy(pos);
    shadowy(g);
    this.st.add(g);
  }

  hood(pos) {
    const steel = mat('#c9d1d6', { rough: 0.3, metal: 0.8 });
    const hood = new THREE.Mesh(new THREE.CylinderGeometry(0.3, 0.62, 0.4, 4, 1), steel);
    hood.rotation.y = Math.PI / 4; hood.scale.set(1, 1, 0.55);
    hood.position.set(pos.x, 2.15, 0.3);
    const duct = new THREE.Mesh(new THREE.BoxGeometry(0.4, 0.7, 0.3), steel);
    duct.position.set(pos.x, 2.65, 0.15);
    const lamp = new THREE.Mesh(new THREE.PlaneGeometry(0.5, 0.06), new THREE.MeshBasicMaterial({ color: '#fff2c4' }));
    lamp.rotation.x = Math.PI / 2; lamp.position.set(pos.x, 1.94, 0.35);
    shadowy(hood, true, false);
    this.st.add(hood, duct, lamp);
  }

  potRail(pos) {
    const g = new THREE.Group();
    const steel = mat('#c9d1d6', { rough: 0.3, metal: 0.8 });
    const rail = new THREE.Mesh(new THREE.CylinderGeometry(0.015, 0.015, 1.3, 8), steel);
    rail.rotation.z = Math.PI / 2; rail.position.z = 0.05;
    g.add(rail);
    this.hanging = [];
    const items = [['pan', -0.45, '#3a3d44'], ['spatula', -0.15, '#e85d4a'], ['pan', 0.15, '#c97b47'], ['whisk', 0.45, '#c9d1d6']];
    for (const [kind, x, c] of items) {
      const h = new THREE.Group();
      h.position.set(x, 0, 0.07);
      const hook = new THREE.Mesh(new THREE.TorusGeometry(0.025, 0.006, 4, 10, Math.PI * 1.4), steel);
      h.add(hook);
      if (kind === 'pan') {
        const handle = new THREE.Mesh(new THREE.BoxGeometry(0.03, 0.22, 0.02), mat('#3b2f36'));
        handle.position.y = -0.13;
        const pan = new THREE.Mesh(new THREE.CylinderGeometry(0.16, 0.13, 0.04, 20), mat(c, { rough: 0.35, metal: 0.5 }));
        pan.rotation.x = Math.PI / 2; pan.position.set(0, -0.38, 0.02);
        h.add(handle, pan);
      } else if (kind === 'spatula') {
        const st = new THREE.Mesh(new THREE.BoxGeometry(0.02, 0.28, 0.02), mat('#3b2f36')); st.position.y = -0.16;
        const head = new THREE.Mesh(rbox(0.09, 0.12, 0.012, 0.01), mat(c)); head.position.y = -0.36;
        h.add(st, head);
      } else {
        const st = new THREE.Mesh(new THREE.CylinderGeometry(0.012, 0.012, 0.16, 8), mat('#3b2f36')); st.position.y = -0.1;
        h.add(st);
        for (let i = 0; i < 4; i++) {
          const loop = new THREE.Mesh(new THREE.TorusGeometry(0.05, 0.004, 4, 16), steel);
          loop.scale.set(1, 1.9, 1); loop.position.y = -0.28; loop.rotation.y = (i / 4) * Math.PI;
          h.add(loop);
        }
      }
      const hm = new THREE.Group();
      hm.position.copy(h.position);
      h.position.set(0, 0, 0);
      mergeStatic(h, hm);
      g.add(hm);
      this.hanging.push(hm);
    }
    g.position.copy(pos);
    shadowy(g, true, false);
    this.scene.add(g);
  }

  wallClock(pos) {
    const g = new THREE.Group();
    const parts = new THREE.Group();
    const face = new THREE.Mesh(new THREE.CylinderGeometry(0.2, 0.2, 0.05, 32), mat('#fffdf4'));
    face.rotation.x = Math.PI / 2;
    const ring = new THREE.Mesh(new THREE.TorusGeometry(0.2, 0.025, 8, 32), mat('#e85d4a'));
    parts.add(face, ring);
    for (let i = 0; i < 12; i++) {
      const tick = new THREE.Mesh(new THREE.BoxGeometry(0.012, i % 3 ? 0.025 : 0.045, 0.01), mat('#2a1d2e'));
      const a = (i / 12) * Math.PI * 2;
      tick.position.set(Math.sin(a) * 0.16, Math.cos(a) * 0.16, 0.03); tick.rotation.z = -a;
      parts.add(tick);
    }
    mergeStatic(parts, g);
    const hand = (len, w) => { const p = new THREE.Group(); const m = new THREE.Mesh(new THREE.BoxGeometry(w, len, 0.01), mat('#2a1d2e')); m.position.y = len / 2; p.add(m); p.position.z = 0.035; g.add(p); return p; };
    g.userData.min = hand(0.14, 0.014);
    g.userData.hr = hand(0.09, 0.02);
    g.position.copy(pos);
    this.scene.add(g);
    return g;
  }

  buildChaos() {
    const scene = this.scene;
    // delivery cart: a trolley stacked with crates
    const cart = new THREE.Group();
    const frame = new THREE.Mesh(rbox(1.1, 0.08, 0.66, 0.03), mat('#3d7fc1', { rough: 0.4, metal: 0.3 }));
    frame.position.y = 0.25; cart.add(frame);
    const crateMat = mat('#ffffff', { map: tex.wood(1, 1, '#d4a373'), rough: 0.7 });
    for (const [x, y, z, sx, sy, sz] of [[-0.25, 0.47, 0, 0.5, 0.36, 0.55], [0.27, 0.45, 0, 0.48, 0.32, 0.5], [-0.2, 0.83, 0.02, 0.42, 0.36, 0.45]]) {
      const c = new THREE.Mesh(rbox(sx, sy, sz, 0.02), crateMat);
      c.position.set(x, y, z); cart.add(c);
    }
    const lettuce = new THREE.Mesh(new THREE.SphereGeometry(0.1, 12, 10), mat('#8bc34a'));
    lettuce.position.set(0.25, 0.67, 0.1); cart.add(lettuce);
    const handle = new THREE.Mesh(new THREE.TorusGeometry(0.25, 0.02, 6, 16, Math.PI), mat('#c9d1d6', { metal: 0.8, rough: 0.3 }));
    handle.position.set(-0.6, 0.55, 0); handle.rotation.y = Math.PI / 2; cart.add(handle);
    this.cartWheels = [];
    for (const [x, z] of [[-0.42, -0.28], [0.42, -0.28], [-0.42, 0.28], [0.42, 0.28]]) {
      const w = new THREE.Mesh(new THREE.CylinderGeometry(0.1, 0.1, 0.06, 14), mat('#2a1d2e'));
      w.rotation.x = Math.PI / 2; w.position.set(x, 0.1, z); cart.add(w); this.cartWheels.push(w);
    }
    const sign = textSprite('DELIVERY!', { size: 48, scale: 0.3, bg: '#ffd43b', color: '#b3261e' });
    sign.position.y = 1.35; cart.add(sign);
    shadowy(cart);
    cart.visible = false;
    this.cart = cart;
    scene.add(cart);
    this.cartLast = null;

    const hazard = stripes('#ffd43b', '#2a1d2e');
    hazard.repeat.set(24, 1.5);
    this.warnStripe = new THREE.Mesh(new THREE.PlaneGeometry(12, 0.9), new THREE.MeshBasicMaterial({ map: hazard, transparent: true, opacity: 0.5, depthWrite: false }));
    this.warnStripe.rotation.x = -Math.PI / 2; this.warnStripe.visible = false; scene.add(this.warnStripe);
    this.warnCircle = new THREE.Group();
    const dash = new THREE.Mesh(new THREE.RingGeometry(0.55, 0.7, 48), new THREE.MeshBasicMaterial({ color: '#4fc3f7', transparent: true, opacity: 0.6, depthWrite: false }));
    dash.rotation.x = -Math.PI / 2;
    const icon = textSprite('SLIPPERY!', { size: 40, scale: 0.2, bg: '#4fc3f7', color: '#ffffff' });
    icon.position.y = 0.5;
    this.warnCircle.add(dash, icon);
    this.warnCircle.visible = false; scene.add(this.warnCircle);

    this.headPing = new THREE.Group();
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.25, 0.33, 36), new THREE.MeshBasicMaterial({ color: '#ffffff', transparent: true, depthWrite: false }));
    ring.rotation.x = -Math.PI / 2; ring.position.y = 0.02;
    const pinGeo = new THREE.SphereGeometry(0.12, 16, 12);
    const pinMat = mat('#ff5d73', { emissive: '#ff5d73', rough: 0.4 });
    const ball = new THREE.Mesh(pinGeo, pinMat); ball.position.y = 1.35;
    const cone = new THREE.Mesh(new THREE.ConeGeometry(0.11, 0.26, 16), pinMat);
    cone.rotation.x = Math.PI; cone.position.y = 1.17;
    const dot = new THREE.Mesh(new THREE.SphereGeometry(0.05, 10, 8), new THREE.MeshBasicMaterial({ color: '#ffffff' }));
    dot.position.set(0, 1.36, 0.09);
    const pin = new THREE.Group(); pin.add(ball, cone, dot);
    outline(ball, 1.12);
    this.headPing.add(ring, pin);
    this.headPing.userData = { ring, pin };
    this.headPing.visible = false; scene.add(this.headPing);
  }

  /** Customer `i` reacts (happy or not). */
  reactCustomer(x, y, happy) {
    let best = null, bd = 1e9;
    for (const c of this.customers) { const d = Math.hypot(c.base.x - x, c.base.z - y); if (d < bd) { bd = d; best = c; } }
    if (best) best.react(happy);
  }

  update(v, t, dt, opts) {
    const L = this.layout;
    const w = v.world;
    // ambient animation
    if (this.hanging) this.hanging.forEach((h, i) => { h.rotation.z = Math.sin(t * 1.3 + i * 1.7) * 0.04; });
    const mins = t * 6;
    this.clock.userData.min.rotation.z = -mins;
    this.clock.userData.hr.rotation.z = -mins / 12;
    const dp = (t * 0.7) % 1;
    this.drip.position.copy(this.drip.userData.origin); this.drip.position.y -= dp * 0.25;
    this.drip.scale.setScalar(dp < 0.1 ? dp * 10 : 1);

    const chefPos = v.body ? V(v.body.p[0], 1.2, v.body.p[1]) : null;
    const known = v.customer !== undefined && v.customer !== null;
    this.customers.forEach((c, i) => c.update(t, dt, chefPos, v.customer === i, known));

    for (const l of this.labels) l.visible = opts.showLabels;
    if (!w) {
      this.setDial(0, t); this.chopBadge.visible = this.stirBadge.visible = this.wipeBadge.visible = false;
      this.dialBadge.visible = false;
      this.recipeCard.userData.draw(null);
      this.cart.visible = this.warnStripe.visible = this.warnCircle.visible = this.headPing.visible = false;
      for (const p of this.puddles) p.visible = false;
      return { dark: false, flicker: 1 };
    }
    this.setDial(w.dial, t);
    this.dialBadge.visible = true;
    this.dialBadge.userData.draw(w.dial / 5, String(w.dial), '#ff7a2e');
    this.chopBadge.visible = true;
    this.chopBadge.userData.draw(w.chop / L.chops, w.chop + '/' + L.chops, w.chop >= L.chops ? '#4caf50' : '#ffb02e');
    const stirFrac = Math.min(1, w.stir / L.stir);
    this.stirBadge.visible = stirFrac > 0;
    this.stirBadge.userData.draw(stirFrac, Math.round(stirFrac * 100) + '%', stirFrac >= 1 ? '#4caf50' : '#4dabf7');
    const wipeFrac = Math.min(1, w.wipe / L.wipe);
    this.grease.material.opacity = 0.85 * (1 - wipeFrac);
    this.grease.visible = wipeFrac < 1;
    this.wipeBadge.visible = wipeFrac > 0 && wipeFrac < 1;
    this.wipeBadge.userData.draw(wipeFrac, Math.round(wipeFrac * 100) + '%', '#5ad1c4');
    this.recipeCard.userData.draw(v.recipe || null);

    // puddles: glossy water with a ripple
    while (this.puddles.length < w.pud.length) {
      const g = new THREE.Group();
      const m = new THREE.Mesh(new THREE.CircleGeometry(1, 36), mat('#6ec6ff', { rough: 0.04, metal: 0.1, transparent: true, opacity: 0.55 }));
      m.rotation.x = -Math.PI / 2;
      const r = new THREE.Mesh(new THREE.RingGeometry(0.9, 1, 36), new THREE.MeshBasicMaterial({ color: '#ffffff', transparent: true, opacity: 0.4, depthWrite: false }));
      r.rotation.x = -Math.PI / 2; r.position.y = 0.002;
      g.add(m, r); g.userData.ripple = r;
      this.scene.add(g); this.puddles.push(g);
    }
    this.puddles.forEach((g, i) => {
      const p = w.pud[i];
      g.visible = !!p;
      if (!p) return;
      g.position.set(p[0], 0.012, p[1]); g.scale.setScalar(p[2]);
      const k = (t * 0.6 + i * 0.3) % 1;
      g.userData.ripple.scale.setScalar(0.2 + k * 0.8);
      g.userData.ripple.material.opacity = 0.4 * (1 - k);
    });

    // chaos
    this.cart.visible = !!w.cart;
    if (w.cart) {
      if (this.cartLast) {
        const dx = w.cart[0] - this.cartLast[0], dz = w.cart[1] - this.cartLast[1];
        if (Math.hypot(dx, dz) > 1e-3) this.cart.rotation.y = -Math.atan2(dz, dx);
        for (const wh of this.cartWheels) wh.rotation.y += Math.hypot(dx, dz) * 10;
      }
      this.cart.position.set(w.cart[0], Math.abs(Math.sin(t * 25)) * 0.01, w.cart[1]);
      this.cartLast = w.cart.slice();
    } else this.cartLast = null;
    this.warnStripe.visible = w.chaos === 'Cart' && w.warn;
    if (this.warnStripe.visible) {
      this.warnStripe.position.set(6, 0.02, w.cpos[1]);
      this.warnStripe.material.opacity = 0.3 + 0.3 * Math.abs(Math.sin(t * 7));
      this.warnStripe.material.map.offset.x = (t * 0.8) % 1;
    }
    this.warnCircle.visible = w.chaos === 'Slick' && w.warn;
    if (this.warnCircle.visible) {
      this.warnCircle.position.set(w.cpos[0], 0.02, w.cpos[1]);
      this.warnCircle.children[0].scale.setScalar(1 + 0.12 * Math.sin(t * 9));
    }
    this.headPing.visible = !!w.ping;
    if (w.ping) {
      const { ring, pin } = this.headPing.userData;
      this.headPing.position.set(w.ping[0], 0, w.ping[1]);
      pin.position.y = 0.1 * Math.abs(Math.sin(t * 5));
      pin.rotation.y = t * 2;
      const k = (t * 1.2) % 1;
      ring.scale.setScalar(0.6 + k * 1.2); ring.material.opacity = 1 - k;
    }
    const flicker = w.chaos === 'Lights' && w.warn ? (Math.sin(t * 25) > 0.2 ? 0.45 : 1) : 1;
    return { dark: !!w.dark, flicker };
  }

  setDial(dial, t) {
    this.dialMesh.rotation.z = -(dial * (Math.PI * 1.5 / 5) - Math.PI * 0.75);
    const on = dial > 0;
    const heat = dial / 5;
    this.burner.material.emissiveIntensity = on ? 0.6 + heat * 1.6 : 0;
    this.flames.visible = on;
    if (on) {
      const fl = 0.6 + heat * 0.9;
      this.flames.children.forEach((f, i) => { f.scale.set(1, fl + Math.sin(t * 22 + i * 1.7) * 0.15, 1); });
      this.flames.rotation.y = t * 0.8;
    }
    this.glow.intensity = on ? (1.5 + heat * 3) * (0.9 + 0.1 * Math.sin(t * 30)) : 0;
  }
}
