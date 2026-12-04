// Kitchen props: vegetables, cookware and their contents, built from simple shapes in a cartoon style.
import * as THREE from 'three';
import { mat, mergeStatic, outline, rbox, textSprite } from './gfx.js';

export const OBJ_KINDS = ['Carrot', 'Tomato', 'Onion', 'PrepBowl', 'Knife', 'Ladle', 'Pot', 'SoupBowl', 'Sponge'];
const LABELS = { Carrot: 'carrot', Tomato: 'tomato', Onion: 'onion', PrepBowl: 'prep bowl', Knife: 'knife', Ladle: 'ladle', Pot: 'pot', SoupBowl: 'soup bowl', Sponge: 'sponge' };
const VEG_COLORS = ['#ff8a3d', '#e8433a', '#b07cc6'];
const SCALE = 1.45; // readable from the overhead camera

function lathe(profile, seg = 28) {
  const g = new THREE.LatheGeometry(profile.map(([r, y]) => new THREE.Vector2(r, y)), seg);
  g.computeVertexNormals();
  return g;
}

/** Bowl with thickness: outer wall up, rim, inner wall down. */
function bowl(r, h, wall = 0.012, flare = 0.45) {
  const prof = [];
  for (let i = 0; i <= 8; i++) { const t = i / 8; prof.push([r * (1 - flare + flare * Math.sin(t * Math.PI / 2)), h * t]); }
  const inner = prof.slice().reverse().map(([x, y]) => [Math.max(0.001, x - wall), Math.max(wall, y)]);
  return lathe([[0.001, 0], ...prof, ...inner, [0.001, wall]]);
}

const vegGeo = {
  Carrot: lathe([[0.001, -0.13], [0.012, -0.1], [0.03, -0.03], [0.042, 0.04], [0.046, 0.09], [0.035, 0.115], [0.001, 0.12]], 14),
  Tomato: new THREE.SphereGeometry(0.075, 20, 14),
  Onion: lathe([[0.001, -0.075], [0.04, -0.065], [0.072, -0.02], [0.07, 0.03], [0.04, 0.07], [0.012, 0.1], [0.001, 0.115]], 18),
};

function leaf(color, len = 0.09) {
  const g = new THREE.ConeGeometry(0.018, len, 6);
  g.translate(0, len / 2, 0);
  return new THREE.Mesh(g, mat(color, { rough: 0.7 }));
}

function makeVeg(kind) {
  const g = new THREE.Group();
  const body = new THREE.Mesh(vegGeo[kind], mat({ Carrot: '#ff8a3d', Tomato: '#e8433a', Onion: '#b07cc6' }[kind], { rough: kind === 'Tomato' ? 0.25 : 0.55 }));
  outline(body, 1.1);
  g.add(body);
  if (kind === 'Carrot') {
    body.rotation.z = Math.PI / 2; // lies on its side, leaves toward -x
    for (let i = 0; i < 3; i++) {
      const l = leaf('#4caf50', 0.08 + i * 0.015);
      l.position.set(-0.12, 0, 0);
      l.rotation.set((i - 1) * 0.45, 0, Math.PI / 2 + 0.2);
      g.add(l);
    }
    for (let i = 0; i < 3; i++) {
      const ridge = new THREE.Mesh(new THREE.TorusGeometry(0.038 - i * 0.008, 0.004, 4, 12), mat('#e8732a'));
      ridge.rotation.y = Math.PI / 2; ridge.position.x = 0.04 - i * 0.04;
      g.add(ridge);
    }
  } else if (kind === 'Tomato') {
    body.scale.set(1, 0.82, 1);
    for (let i = 0; i < 5; i++) {
      const l = leaf('#3f9b3f', 0.05);
      l.position.y = 0.055;
      l.rotation.set(Math.PI / 2 - 0.35, (i / 5) * Math.PI * 2, 0, 'YXZ');
      g.add(l);
    }
    const stem = new THREE.Mesh(new THREE.CylinderGeometry(0.008, 0.01, 0.03), mat('#3f7d2c'));
    stem.position.y = 0.07; g.add(stem);
    const shine = new THREE.Mesh(new THREE.SphereGeometry(0.018, 8, 6), new THREE.MeshBasicMaterial({ color: '#ffd6d0', transparent: true, opacity: 0.7 }));
    shine.position.set(0.04, 0.035, -0.03); g.add(shine);
  } else {
    for (let i = 0; i < 4; i++) {
      const line = new THREE.Mesh(new THREE.TorusGeometry(0.068, 0.003, 4, 16, Math.PI), mat('#8e5aa8'));
      line.rotation.set(0, (i / 4) * Math.PI, Math.PI / 2);
      line.position.y = 0.005; line.scale.set(1, 1.4, 1);
      g.add(line);
    }
    const tip = leaf('#a1887f', 0.04); tip.position.y = 0.11; g.add(tip);
  }
  return g;
}

/** Diced pieces or whole vegetables sitting inside a container. */
function contentsGroup(radius) {
  const g = new THREE.Group();
  g.userData.pieces = [];
  for (let i = 0; i < 12; i++) {
    const m = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), mat(VEG_COLORS[i % 3], { rough: 0.5 }));
    const a = i * 2.4, r = radius * (0.25 + 0.6 * ((i * 37) % 10) / 10);
    m.userData.home = new THREE.Vector3(Math.cos(a) * r, 0, Math.sin(a) * r);
    m.rotation.set(i, i * 2, i * 3);
    g.add(m);
    g.userData.pieces.push(m);
  }
  return g;
}

function setContents(g, count, chopped, y) {
  const pieces = g.userData.pieces;
  pieces.forEach((m, i) => {
    const veg = chopped ? i % 3 : i;
    const show = chopped ? veg < count : i < count;
    m.visible = show;
    if (!show) return;
    m.material = mat(VEG_COLORS[veg % 3], { rough: 0.5 });
    const s = chopped ? 0.035 : 0.075;
    m.scale.set(s, s, s);
    m.position.copy(m.userData.home).multiplyScalar(chopped ? 1 : 0.7);
    m.position.y = y + (chopped ? (i % 3) * 0.012 : 0.02);
    if (!chopped) m.geometry = m.userData.sphere || (m.userData.sphere = new THREE.SphereGeometry(0.5, 12, 8));
    else m.geometry = m.userData.box || (m.userData.box = new THREE.BoxGeometry(1, 1, 1));
  });
}

function soupSurface(r) {
  const m = new THREE.Mesh(new THREE.CircleGeometry(r, 28), mat('#e0602a', { rough: 0.15 }));
  m.rotation.x = -Math.PI / 2;
  m.visible = false;
  // a few bobbing chunks
  for (let i = 0; i < 6; i++) {
    const c = new THREE.Mesh(new THREE.BoxGeometry(0.025, 0.025, 0.012), mat(VEG_COLORS[i % 3]));
    const a = i * 1.9, rr = r * (0.2 + (i % 3) * 0.25);
    c.position.set(Math.cos(a) * rr, Math.sin(a) * rr, 0.006);
    c.userData.a = a;
    m.add(c);
  }
  return m;
}

function makeKnife() {
  const g = new THREE.Group();
  const shape = new THREE.Shape();
  shape.moveTo(0, -0.022); shape.lineTo(0.17, -0.022); shape.quadraticCurveTo(0.2, -0.018, 0.21, 0.02); shape.lineTo(0, 0.022); shape.closePath();
  const bladeGeo = new THREE.ExtrudeGeometry(shape, { depth: 0.006, bevelEnabled: false });
  bladeGeo.rotateX(Math.PI / 2);
  const blade = new THREE.Mesh(bladeGeo, mat('#dfe6ea', { rough: 0.15, metal: 0.9 }));
  blade.position.set(0.0, 0.005, 0);
  const handle = new THREE.Mesh(rbox(0.11, 0.028, 0.038, 0.012), mat('#6d4c41', { rough: 0.6 }));
  handle.position.x = -0.06;
  outline(handle, 1.12);
  for (const x of [-0.085, -0.04]) {
    const rivet = new THREE.Mesh(new THREE.CylinderGeometry(0.006, 0.006, 0.03, 8), mat('#cfd8dc', { metal: 0.8, rough: 0.3 }));
    rivet.position.set(x, 0, 0); g.add(rivet);
  }
  g.add(blade, handle);
  return g;
}

function makeLadle() {
  const g = new THREE.Group();
  const steel = mat('#c4cdd3', { rough: 0.2, metal: 0.85, side: THREE.DoubleSide });
  const cup = new THREE.Mesh(new THREE.SphereGeometry(0.055, 16, 10, 0, Math.PI * 2, Math.PI / 2, Math.PI / 2), steel);
  cup.position.set(0.12, 0.055, 0);
  const curve = new THREE.QuadraticBezierCurve3(new THREE.Vector3(0.07, 0.06, 0), new THREE.Vector3(-0.02, 0.2, 0), new THREE.Vector3(-0.17, 0.2, 0));
  const stick = new THREE.Mesh(new THREE.TubeGeometry(curve, 12, 0.011, 6), steel);
  const grip = new THREE.Mesh(new THREE.CapsuleGeometry(0.016, 0.06, 4, 8), mat('#e74c3c', { rough: 0.5 }));
  grip.rotation.z = Math.PI / 2; grip.position.set(-0.17, 0.2, 0);
  g.add(cup, stick, grip);
  return g;
}

function makePot() {
  const g = new THREE.Group();
  const body = new THREE.Mesh(bowl(0.2, 0.22, 0.012, 0.08), mat('#9aa7b0', { rough: 0.3, metal: 0.75, side: THREE.DoubleSide }));
  const band = new THREE.Mesh(new THREE.CylinderGeometry(0.2, 0.188, 0.06, 28, 1, true), mat('#e85d4a', { rough: 0.45 }));
  band.position.y = 0.11;
  const rim = new THREE.Mesh(new THREE.TorusGeometry(0.2, 0.012, 8, 32), mat('#c4cdd3', { rough: 0.25, metal: 0.8 }));
  rim.rotation.x = Math.PI / 2; rim.position.y = 0.22;
  for (const s of [-1, 1]) {
    const h = new THREE.Mesh(new THREE.TorusGeometry(0.035, 0.012, 6, 12, Math.PI), mat('#3a3a44', { rough: 0.5 }));
    h.position.set(0, 0.17, s * 0.215); h.rotation.set(0, 0, 0);
    h.rotation.x = s > 0 ? 0 : Math.PI; h.rotation.y = Math.PI / 2;
    g.add(h);
  }
  g.add(body, band, rim);
  return g;
}

function makeSoupBowl() {
  const g = new THREE.Group();
  const body = new THREE.Mesh(bowl(0.13, 0.085, 0.01, 0.5), mat('#fbf7ef', { rough: 0.35, side: THREE.DoubleSide }));
  const band = new THREE.Mesh(new THREE.TorusGeometry(0.115, 0.006, 6, 28), mat('#3d7fc1'));
  band.rotation.x = Math.PI / 2; band.position.y = 0.055;
  const foot = new THREE.Mesh(new THREE.CylinderGeometry(0.06, 0.065, 0.012, 20), mat('#fbf7ef', { rough: 0.35 }));
  g.add(body, band, foot);
  return g;
}

function makePrepBowl() {
  const g = new THREE.Group();
  const body = new THREE.Mesh(bowl(0.16, 0.11, 0.012, 0.45), mat('#7fc4e8', { rough: 0.3, side: THREE.DoubleSide }));
  const rim = new THREE.Mesh(new THREE.TorusGeometry(0.158, 0.01, 6, 28), mat('#ffffff', { rough: 0.3 }));
  rim.rotation.x = Math.PI / 2; rim.position.y = 0.11;
  const dots = new THREE.Group();
  for (let i = 0; i < 10; i++) {
    const d = new THREE.Mesh(new THREE.SphereGeometry(0.01, 6, 4), mat('#ffffff'));
    const a = i / 10 * Math.PI * 2;
    d.position.set(Math.cos(a) * 0.135, 0.065, Math.sin(a) * 0.135);
    dots.add(d);
  }
  g.add(body, rim, dots);
  return g;
}

function makeSponge() {
  const g = new THREE.Group();
  const base = new THREE.Mesh(rbox(0.14, 0.04, 0.09, 0.015), mat('#ffd54a', { rough: 0.95 }));
  base.position.y = 0.02;
  const scrub = new THREE.Mesh(rbox(0.14, 0.018, 0.09, 0.008), mat('#43a047', { rough: 0.95 }));
  scrub.position.y = 0.048;
  outline(base, 1.08);
  g.add(base, scrub);
  return g;
}

export function makeObject(kind) {
  const root = new THREE.Group();
  let m;
  switch (kind) {
    case 'Carrot': case 'Tomato': case 'Onion': m = makeVeg(kind); break;
    case 'PrepBowl': m = makePrepBowl(); break;
    case 'Knife': m = makeKnife(); break;
    case 'Ladle': m = makeLadle(); break;
    case 'Pot': m = makePot(); break;
    case 'SoupBowl': m = makeSoupBowl(); break;
    default: m = makeSponge(); break;
  }
  m.traverse((x) => { if (x.isMesh && !x.userData.isOutline) x.castShadow = true; });
  const merged = new THREE.Group(); // props are rigid: one draw call per material
  mergeStatic(m, merged);
  m = merged;
  const spin = new THREE.Group(); // wobble / tumble pivot
  spin.add(m);
  root.add(spin);
  root.userData = { kind, spin, main: m, steamT: Math.random() };
  if (kind === 'PrepBowl') { const c = contentsGroup(0.1); m.add(c); root.userData.contents = c; }
  if (kind === 'Pot') {
    const s = soupSurface(0.185); s.position.y = 0.17; m.add(s); root.userData.soup = s;
    const c = contentsGroup(0.12); m.add(c); root.userData.contents = c;
  }
  if (kind === 'SoupBowl') { const s = soupSurface(0.11); s.position.y = 0.06; m.add(s); root.userData.soup = s; }
  const lbl = textSprite(LABELS[kind] || kind, { size: 30, scale: 0.17 });
  lbl.position.y = 0.42; lbl.visible = false;
  root.add(lbl);
  root.userData.label = lbl;
  m.scale.multiplyScalar(SCALE);
  return root;
}

/**
 * Applies a snapshot entry [id, kind, x, y, z, flags, wobble, contents] to a prop.
 * Returns true when the prop should emit steam this frame.
 */
export function updateObject(g, o, t, dt, reduced) {
  const [, , x, y, z, flags, wobble, contents] = o;
  const u = g.userData;
  g.visible = !(flags & 4);
  g.position.set(x, z, y);
  const held = flags & 2, flying = flags & 128;
  if (flying && !reduced) { u.spin.rotation.x += dt * 9; u.spin.rotation.z += dt * 6; }
  else {
    u.spin.rotation.x *= 0.8; u.spin.rotation.z = wobble ? Math.sin(t * 14) * wobble * 0.5 : u.spin.rotation.z * 0.8;
  }
  u.spin.position.y = held && !reduced ? Math.sin(t * 6 + x) * 0.01 : 0;
  let steam = false;
  if (u.kind === 'PrepBowl') setContents(u.contents, Math.min(3, contents | 0), !!(flags & 16), 0.02);
  if (u.kind === 'Pot') {
    const soup = !!(flags & 64), veg = !!(flags & 32);
    u.soup.visible = soup || veg;
    u.soup.material = mat(soup ? '#e0602a' : '#b9d77a', { rough: 0.15 });
    u.soup.children.forEach((c, i) => { c.visible = soup; c.position.z = 0.006 + Math.sin(t * 3 + i) * 0.004; });
    setContents(u.contents, veg && !soup ? 3 : 0, true, 0.14);
    steam = soup;
  }
  if (u.kind === 'SoupBowl') {
    u.soup.visible = !!(flags & 8);
    u.soup.children.forEach((c, i) => { c.position.z = 0.006 + Math.sin(t * 3 + i) * 0.003; });
    steam = u.soup.visible;
  }
  return steam && g.visible;
}
