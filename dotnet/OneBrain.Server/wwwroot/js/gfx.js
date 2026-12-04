// Shared look: materials, procedural textures, cartoon outlines and text sprites.
import * as THREE from 'three';
import { RoundedBoxGeometry } from '../vendor/addons/RoundedBoxGeometry.js';

export const FONT = 'Fredoka, "Trebuchet MS", sans-serif';
export const OUTLINE = '#2a1d2e';

const matCache = new Map();
/** Soft cartoon PBR material (cached per colour + options). */
export function mat(color, { rough = 0.65, metal = 0, emissive = null, side = THREE.FrontSide, map = null, transparent = false, opacity = 1 } = {}) {
  const key = [color, rough, metal, emissive, side, map ? map.uuid : '', transparent, opacity].join('|');
  if (!map && matCache.has(key)) return matCache.get(key);
  const m = new THREE.MeshStandardMaterial({ color, roughness: rough, metalness: metal, side, map, transparent, opacity });
  if (emissive) { m.emissive = new THREE.Color(emissive); m.emissiveIntensity = 1; }
  if (!map) matCache.set(key, m);
  return m;
}

export function rbox(w, h, d, r = 0.04, seg = 3) { return new RoundedBoxGeometry(w, h, d, seg, Math.min(r, w / 2, h / 2, d / 2)); }

const outlineMat = new THREE.MeshBasicMaterial({ color: OUTLINE, side: THREE.BackSide });
/** Inverted-hull outline: a dark back-face copy slightly larger than the mesh. */
export function outline(mesh, s = 1.08) {
  if (!gfxOptions.outlines) return new THREE.Object3D();
  const o = new THREE.Mesh(mesh.geometry, outlineMat);
  o.scale.setScalar(s);
  o.castShadow = false;
  o.userData.isOutline = true;
  mesh.add(o);
  return o;
}

export function shadowy(obj, cast = true, receive = true) {
  obj.traverse((m) => { if (m.isMesh && !m.userData.isOutline) { m.castShadow = cast; m.receiveShadow = receive; } });
  return obj;
}

// ---------------------------------------------------------------- canvas textures

function canvasTex(w, h, draw, repeat = null) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  draw(c.getContext('2d'), w, h);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 4;
  if (repeat) { t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(repeat[0], repeat[1]); }
  return t;
}

function noise(ctx, w, h, alpha = 0.05, n = 4000) {
  for (let i = 0; i < n; i++) {
    ctx.fillStyle = Math.random() < 0.5 ? `rgba(0,0,0,${alpha})` : `rgba(255,255,255,${alpha})`;
    ctx.fillRect(Math.random() * w, Math.random() * h, 2, 2);
  }
}

export const tex = {
  floor: (rx, ry) => canvasTex(512, 512, (g, w, h) => {
    const n = 4, s = w / n;
    for (let i = 0; i < n; i++) for (let j = 0; j < n; j++) {
      const light = (i + j) % 2 === 0;
      const base = light ? [244, 236, 220] : [214, 196, 170];
      const v = (Math.random() - 0.5) * 10;
      g.fillStyle = `rgb(${base[0] + v},${base[1] + v},${base[2] + v})`;
      g.fillRect(i * s, j * s, s, s);
      g.fillStyle = 'rgba(255,255,255,0.18)';
      g.fillRect(i * s + 6, j * s + 6, s - 12, 6);
    }
    g.strokeStyle = 'rgba(120,96,70,0.55)'; g.lineWidth = 4;
    for (let i = 0; i <= n; i++) { g.beginPath(); g.moveTo(i * s, 0); g.lineTo(i * s, h); g.stroke(); g.beginPath(); g.moveTo(0, i * s); g.lineTo(w, i * s); g.stroke(); }
    noise(g, w, h, 0.035, 6000);
  }, [rx, ry]),
  subway: (rx, ry) => canvasTex(256, 256, (g, w, h) => {
    g.fillStyle = '#cfd8dc'; g.fillRect(0, 0, w, h);
    const tw = 64, th = 32;
    for (let row = 0; row < h / th; row++) for (let col = -1; col < w / tw + 1; col++) {
      const x = col * tw + (row % 2 ? tw / 2 : 0), y = row * th;
      const grad = g.createLinearGradient(0, y, 0, y + th);
      grad.addColorStop(0, '#ffffff'); grad.addColorStop(1, '#e8eef1');
      g.fillStyle = grad; g.fillRect(x + 2, y + 2, tw - 4, th - 4);
    }
  }, [rx, ry]),
  wood: (rx, ry, base = '#c98c55') => canvasTex(256, 256, (g, w, h) => {
    g.fillStyle = base; g.fillRect(0, 0, w, h);
    for (let i = 0; i < 40; i++) {
      g.strokeStyle = `rgba(90,50,20,${0.05 + Math.random() * 0.12})`; g.lineWidth = 1 + Math.random() * 3;
      const y = Math.random() * h;
      g.beginPath(); g.moveTo(0, y);
      for (let x = 0; x <= w; x += 32) g.lineTo(x, y + Math.sin(x / 40 + i) * 4);
      g.stroke();
    }
    for (let i = 1; i < 4; i++) { g.fillStyle = 'rgba(60,30,10,0.25)'; g.fillRect(0, i * h / 4, w, 2); }
  }, [rx, ry]),
  marble: (rx, ry) => canvasTex(256, 256, (g, w, h) => {
    g.fillStyle = '#f5f3ef'; g.fillRect(0, 0, w, h);
    for (let i = 0; i < 14; i++) {
      g.strokeStyle = `rgba(150,150,160,${0.08 + Math.random() * 0.12})`; g.lineWidth = 0.5 + Math.random() * 1.5;
      g.beginPath(); let x = Math.random() * w, y = 0; g.moveTo(x, y);
      while (y < h) { x += (Math.random() - 0.5) * 30; y += 10 + Math.random() * 20; g.lineTo(x, y); }
      g.stroke();
    }
    noise(g, w, h, 0.02, 2000);
  }, [rx, ry]),
  splat: (color) => canvasTex(128, 128, (g, w, h) => {
    g.fillStyle = color;
    g.beginPath(); g.arc(w / 2, h / 2, w * 0.28, 0, Math.PI * 2); g.fill();
    for (let i = 0; i < 12; i++) {
      const a = Math.random() * Math.PI * 2, r = w * (0.25 + Math.random() * 0.18), s = 4 + Math.random() * 10;
      g.beginPath(); g.arc(w / 2 + Math.cos(a) * r, h / 2 + Math.sin(a) * r, s, 0, Math.PI * 2); g.fill();
    }
  }),
  soft: () => canvasTex(64, 64, (g, w, h) => {
    const grad = g.createRadialGradient(w / 2, h / 2, 0, w / 2, h / 2, w / 2);
    grad.addColorStop(0, 'rgba(255,255,255,1)'); grad.addColorStop(0.5, 'rgba(255,255,255,0.5)'); grad.addColorStop(1, 'rgba(255,255,255,0)');
    g.fillStyle = grad; g.fillRect(0, 0, w, h);
  }),
  blob: () => canvasTex(64, 64, (g, w, h) => {
    const grad = g.createRadialGradient(w / 2, h / 2, 0, w / 2, h / 2, w / 2);
    grad.addColorStop(0, 'rgba(0,0,0,0.55)'); grad.addColorStop(0.7, 'rgba(0,0,0,0.25)'); grad.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = grad; g.fillRect(0, 0, w, h);
  }),
  sky: () => canvasTex(128, 128, (g, w, h) => {
    const grad = g.createLinearGradient(0, 0, 0, h);
    grad.addColorStop(0, '#7ec8f5'); grad.addColorStop(1, '#ffe9c4');
    g.fillStyle = grad; g.fillRect(0, 0, w, h);
    g.fillStyle = 'rgba(255,255,255,0.85)';
    for (const [x, y, r] of [[30, 40, 12], [42, 36, 15], [56, 42, 11], [90, 70, 9], [100, 66, 12]]) { g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fill(); }
  }),
  chalk: (lines) => canvasTex(256, 160, (g, w, h) => {
    g.fillStyle = '#2f3b33'; g.fillRect(0, 0, w, h);
    g.strokeStyle = '#8d6e63'; g.lineWidth = 12; g.strokeRect(0, 0, w, h);
    g.fillStyle = '#f1f1e6'; g.textAlign = 'center';
    lines.forEach((l, i) => { g.font = (i === 0 ? '700 30px ' : '600 20px ') + FONT; g.fillText(l, w / 2, 42 + i * 32); });
  }),
};

// ---------------------------------------------------------------- text sprites

export function textCanvas(text, { size = 48, color = '#fff', bg = 'rgba(30,22,40,0.75)', stroke = null, weight = 700, pad = 0.45 } = {}) {
  const c = document.createElement('canvas');
  const g = c.getContext('2d');
  const font = weight + ' ' + size + 'px ' + FONT;
  g.font = font;
  const w = Math.ceil(g.measureText(text).width + size * pad * 2) + (stroke ? size * 0.2 : 0);
  c.width = Math.max(8, w); c.height = Math.ceil(size * 1.45);
  g.font = font;
  if (bg) { g.fillStyle = bg; roundRect(g, 0, 0, c.width, c.height, size * 0.42); g.fill(); }
  g.textAlign = 'center'; g.textBaseline = 'middle';
  if (stroke) { g.lineJoin = 'round'; g.lineWidth = size * 0.18; g.strokeStyle = stroke; g.strokeText(text, c.width / 2, c.height / 2 + 2); }
  g.fillStyle = color;
  g.fillText(text, c.width / 2, c.height / 2 + 2);
  return c;
}

export function roundRect(g, x, y, w, h, r) {
  g.beginPath();
  g.moveTo(x + r, y); g.arcTo(x + w, y, x + w, y + h, r); g.arcTo(x + w, y + h, x, y + h, r);
  g.arcTo(x, y + h, x, y, r); g.arcTo(x, y, x + w, y, r); g.closePath();
}

export function textSprite(text, opts = {}) {
  const scale = opts.scale ?? 0.5;
  const c = textCanvas(text, opts);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  const s = new THREE.Sprite(new THREE.SpriteMaterial({ map: t, depthTest: opts.depthTest ?? false, transparent: true }));
  s.scale.set(scale * c.width / c.height, scale, 1);
  s.renderOrder = 20;
  s.userData = { text, opts };
  return s;
}

export function setSpriteText(s, text, opts = s.userData.opts) {
  if (s.userData.text === text && s.userData.opts === opts) return;
  const c = textCanvas(text, opts);
  s.material.map.dispose();
  s.material.map = new THREE.CanvasTexture(c);
  s.material.map.colorSpace = THREE.SRGBColorSpace;
  s.material.needsUpdate = true;
  const scale = opts.scale ?? 0.5;
  s.scale.set(scale * c.width / c.height, scale, 1);
  s.userData = { text, opts };
}

/** A tapered limb segment stretched between two points. */
export class Segment {
  constructor(rTop, rBottom, material, withOutline = true) {
    this.mesh = new THREE.Mesh(new THREE.CylinderGeometry(rTop, rBottom, 1, 12, 1), material);
    this.mesh.castShadow = true;
    if (withOutline && gfxOptions.outlines) { const o = outline(this.mesh, 1); o.scale.set(1.22, 1, 1.22); }
  }
  set(a, b) {
    const d = new THREE.Vector3().subVectors(b, a);
    const len = Math.max(0.001, d.length());
    this.mesh.position.copy(a).addScaledVector(d, 0.5);
    this.mesh.scale.set(1, len, 1);
    this.mesh.quaternion.setFromUnitVectors(UP, d.multiplyScalar(1 / len));
  }
}
const UP = new THREE.Vector3(0, 1, 0);

/** Critically-damped-ish spring for secondary motion. */
export class Spring {
  constructor(k = 120, damp = 12, v0 = 0) { this.k = k; this.d = damp; this.x = v0; this.v = 0; }
  step(target, dt) {
    const steps = Math.max(1, Math.ceil(dt / 0.008));
    const h = dt / steps;
    for (let i = 0; i < steps; i++) {
      const a = this.k * (target - this.x) - this.d * this.v;
      this.v += a * h;
      this.x += this.v * h;
    }
    return this.x;
  }
  kick(v) { this.v += v; }
}

/** Rendering options set once before building (low = software WebGL). */
export const gfxOptions = { outlines: true };

/**
 * Bakes every mesh under `group` into one mesh per material and shadow setting, then adds the results
 * (and any sprites/lights, untouched) to `target`. Cuts hundreds of draw calls for the static set.
 */
export function mergeStatic(group, target) {
  group.updateMatrixWorld(true);
  const buckets = new Map();
  const keep = [];
  group.traverse((o) => {
    if (o.isMesh) {
      const key = o.material.uuid + '|' + o.castShadow + '|' + o.receiveShadow;
      if (!buckets.has(key)) buckets.set(key, { material: o.material, cast: o.castShadow, receive: o.receiveShadow, geos: [] });
      let g = o.geometry.index ? o.geometry.toNonIndexed() : o.geometry.clone();
      g.applyMatrix4(o.matrixWorld);
      buckets.get(key).geos.push(g);
    } else if (o.isSprite || o.isLight) keep.push(o);
  });
  for (const b of buckets.values()) {
    let n = 0;
    for (const g of b.geos) n += g.attributes.position.count;
    const pos = new Float32Array(n * 3), nor = new Float32Array(n * 3), uv = new Float32Array(n * 2);
    let at = 0;
    for (const g of b.geos) {
      const c = g.attributes.position.count;
      pos.set(g.attributes.position.array, at * 3);
      if (g.attributes.normal) nor.set(g.attributes.normal.array, at * 3);
      if (g.attributes.uv) uv.set(g.attributes.uv.array, at * 2);
      at += c;
      g.dispose();
    }
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    geo.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
    geo.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
    geo.computeBoundingSphere();
    const m = new THREE.Mesh(geo, b.material);
    m.castShadow = b.cast; m.receiveShadow = b.receive;
    m.matrixAutoUpdate = false;
    target.add(m);
  }
  for (const o of keep) {
    const p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
    o.matrixWorld.decompose(p, q, s);
    o.removeFromParent();
    o.position.copy(p); o.quaternion.copy(q); o.scale.copy(s);
    target.add(o);
  }
}
