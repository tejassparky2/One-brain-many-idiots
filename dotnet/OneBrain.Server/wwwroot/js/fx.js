// Particles and juice: puffs, shards, droplets, confetti, steam, shockwaves, floor splats and pop-up text.
import * as THREE from 'three';
import { tex, textSprite } from './gfx.js';

const MAX = 500;
const softTex = tex.soft();
const shardGeo = new THREE.BoxGeometry(1, 1, 1);
const dropGeo = new THREE.SphereGeometry(1, 8, 6);
const confettiGeo = new THREE.PlaneGeometry(1, 0.6);
const starGeo = (() => {
  const s = new THREE.Shape();
  for (let i = 0; i < 10; i++) {
    const r = i % 2 ? 0.45 : 1, a = (i / 10) * Math.PI * 2 - Math.PI / 2;
    if (i === 0) s.moveTo(Math.cos(a) * r, Math.sin(a) * r); else s.lineTo(Math.cos(a) * r, Math.sin(a) * r);
  }
  return new THREE.ShapeGeometry(s);
})();
const basic = new Map();
const basicMat = (color, extra = {}) => {
  const key = color + JSON.stringify(extra);
  if (!basic.has(key)) basic.set(key, new THREE.MeshBasicMaterial({ color, ...extra }));
  return basic.get(key);
};
const rnd = (a, b) => a + Math.random() * (b - a);
const CONFETTI = ['#ff6b6b', '#ffd43b', '#69db7c', '#4dabf7', '#da77f2', '#ff922b'];

export class Fx {
  constructor(scene) {
    this.scene = scene;
    this.items = [];
    this.splats = [];
    this.reduced = false;
    this.splatTex = {};
  }

  add(obj, life, step) {
    if (this.items.length >= MAX) { const old = this.items.shift(); this.scene.remove(old.obj); }
    obj.userData.life = obj.userData.max = life;
    this.scene.add(obj);
    this.items.push({ obj, step });
    return obj;
  }

  n(count) { return this.reduced ? Math.ceil(count / 4) : count; }

  /** Soft dust or steam puffs. */
  puff(x, y, h, color = '#efe6da', count = 8, spread = 0.6, rise = 0.6, size = 0.35) {
    for (let i = 0; i < this.n(count); i++) {
      const s = new THREE.Sprite(new THREE.SpriteMaterial({ map: softTex, color, transparent: true, depthWrite: false, opacity: 0.8 }));
      s.position.set(x + rnd(-0.1, 0.1), h, y + rnd(-0.1, 0.1));
      const a = Math.random() * Math.PI * 2, sp = rnd(0.3, 1) * spread;
      const v = new THREE.Vector3(Math.cos(a) * sp, rise * rnd(0.5, 1.2), Math.sin(a) * sp);
      const s0 = size * rnd(0.6, 1.1);
      this.add(s, rnd(0.6, 1.1), (o, dt, k) => {
        o.position.addScaledVector(v, dt); v.multiplyScalar(1 - dt * 2.5);
        const sc = s0 * (1 + (1 - k) * 1.6); o.scale.set(sc, sc, 1);
        o.material.opacity = 0.8 * k;
      });
    }
  }

  /** Solid bits flying out with gravity, bounce and spin. */
  shards(x, y, h, colors, count = 10, speed = 2.2, size = 0.05, geo = shardGeo) {
    for (let i = 0; i < this.n(count); i++) {
      const m = new THREE.Mesh(geo, basicMat(Array.isArray(colors) ? colors[i % colors.length] : colors));
      const s = size * rnd(0.6, 1.3);
      m.scale.set(s, s, s);
      m.position.set(x, h, y);
      const a = Math.random() * Math.PI * 2, sp = rnd(0.3, 1) * speed;
      const v = new THREE.Vector3(Math.cos(a) * sp, rnd(1.5, 3.2), Math.sin(a) * sp);
      const w = new THREE.Vector3(rnd(-12, 12), rnd(-12, 12), rnd(-12, 12));
      this.add(m, rnd(0.8, 1.3), (o, dt, k) => {
        v.y -= 9.8 * dt;
        o.position.addScaledVector(v, dt);
        if (o.position.y < s / 2) { o.position.y = s / 2; v.y *= -0.35; v.x *= 0.6; v.z *= 0.6; w.multiplyScalar(0.6); }
        o.rotation.x += w.x * dt; o.rotation.y += w.y * dt; o.rotation.z += w.z * dt;
        if (k < 0.25) o.scale.setScalar(s * k * 4);
      });
    }
  }

  droplets(x, y, h, color, count = 14, speed = 2) {
    for (let i = 0; i < this.n(count); i++) {
      const m = new THREE.Mesh(dropGeo, basicMat(color));
      const s = rnd(0.02, 0.045);
      m.scale.setScalar(s);
      m.position.set(x, h, y);
      const a = Math.random() * Math.PI * 2, sp = rnd(0.3, 1) * speed;
      const v = new THREE.Vector3(Math.cos(a) * sp, rnd(1.2, 2.8), Math.sin(a) * sp);
      this.add(m, 1.2, (o, dt) => {
        v.y -= 9.8 * dt;
        o.position.addScaledVector(v, dt);
        o.scale.set(s, s * (1 + Math.min(1.5, v.length() * 0.3)), s);
        if (o.position.y < 0.02) { o.userData.life = 0; this.splat(o.position.x, o.position.z, color, s * 5, 0.02); }
      });
    }
  }

  confetti(x, y, h, count = 40, speed = 2.5) {
    for (let i = 0; i < this.n(count); i++) {
      const m = new THREE.Mesh(i % 4 === 0 ? starGeo : confettiGeo, basicMat(CONFETTI[i % CONFETTI.length], { side: THREE.DoubleSide }));
      const s = rnd(0.04, 0.07);
      m.scale.setScalar(s);
      m.position.set(x, h, y);
      const a = Math.random() * Math.PI * 2, sp = rnd(0.2, 1) * speed;
      const v = new THREE.Vector3(Math.cos(a) * sp, rnd(2.5, 4.5), Math.sin(a) * sp);
      const ph = Math.random() * 6;
      this.add(m, rnd(1.6, 2.4), (o, dt, k, t) => {
        v.y = Math.max(-0.7, v.y - 9 * dt);
        v.x *= 1 - dt * 1.5; v.z *= 1 - dt * 1.5;
        o.position.addScaledVector(v, dt);
        o.position.x += Math.sin(t * 6 + ph) * dt * 0.3;
        o.rotation.set(t * 5 + ph, t * 3, t * 4 + ph);
        if (o.position.y < 0.01) { o.position.y = 0.01; v.set(0, 0, 0); }
      });
    }
  }

  /** Expanding ring on the floor or a counter. */
  ring(x, y, h, color = '#ffffff', size = 1.2, life = 0.45) {
    const m = new THREE.Mesh(new THREE.RingGeometry(0.85, 1, 40), new THREE.MeshBasicMaterial({ color, transparent: true, depthWrite: false, side: THREE.DoubleSide }));
    m.rotation.x = -Math.PI / 2;
    m.position.set(x, h, y);
    this.add(m, life, (o, dt, k) => { const s = 0.1 + size * (1 - k * k); o.scale.set(s, s, s); o.material.opacity = k; });
  }

  stars(x, y, h, count = 6, color = '#ffd43b') {
    for (let i = 0; i < this.n(count); i++) {
      const m = new THREE.Mesh(starGeo, basicMat(color, { side: THREE.DoubleSide }));
      const a = (i / count) * Math.PI * 2;
      const v = new THREE.Vector3(Math.cos(a) * 1.4, rnd(0.8, 1.6), Math.sin(a) * 1.4);
      m.position.set(x, h, y);
      this.add(m, 0.7, (o, dt, k) => {
        o.position.addScaledVector(v, dt); v.multiplyScalar(1 - dt * 3);
        o.scale.setScalar(0.09 * Math.sin(k * Math.PI)); o.rotation.z += dt * 8; o.lookAt(o.position.x, o.position.y + 10, o.position.z + 6);
      });
    }
  }

  /** Stain on the floor that fades out. */
  splat(x, y, color, size = 0.5, h = 0.015) {
    if (!this.splatTex[color]) this.splatTex[color] = tex.splat(color);
    const m = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.MeshBasicMaterial({ map: this.splatTex[color], transparent: true, depthWrite: false, opacity: 0.85 }));
    m.rotation.set(-Math.PI / 2, 0, Math.random() * 6);
    m.position.set(x, h + this.splats.length * 0.0004, y);
    m.renderOrder = 2;
    this.splats.push(m);
    if (this.splats.length > 24) { const old = this.splats.shift(); this.scene.remove(old); }
    this.add(m, 7, (o, dt, k) => {
      const grow = Math.min(1, (1 - k) * 7 * 8);
      o.scale.setScalar(size * (0.3 + 0.7 * Math.min(1, grow)));
      o.material.opacity = 0.85 * Math.min(1, k * 3);
      if (k <= 0.001) { const i = this.splats.indexOf(o); if (i >= 0) this.splats.splice(i, 1); }
    });
  }

  steam(x, y, h) {
    if (this.reduced && Math.random() < 0.7) return;
    const s = new THREE.Sprite(new THREE.SpriteMaterial({ map: softTex, color: '#ffffff', transparent: true, depthWrite: false, opacity: 0 }));
    s.position.set(x + rnd(-0.08, 0.08), h, y + rnd(-0.08, 0.08));
    const drift = rnd(-0.15, 0.15), ph = Math.random() * 6;
    this.add(s, rnd(1.2, 1.8), (o, dt, k, t) => {
      o.position.y += dt * 0.45;
      o.position.x += Math.sin(t * 2 + ph) * dt * 0.12 + drift * dt;
      const sc = 0.12 + (1 - k) * 0.35; o.scale.set(sc, sc, 1);
      o.material.opacity = 0.45 * Math.sin(k * Math.PI);
    });
  }

  /** Comic-style pop-up word: overshoots in, floats up, fades. */
  text(x, y, h, text, color = '#ffffff', size = 0.42) {
    const s = textSprite(text, { size: 64, color, bg: null, stroke: '#2a1d2e', weight: 700, scale: size });
    const base = s.scale.clone();
    s.position.set(x, h, y);
    s.material.rotation = rnd(-0.15, 0.15);
    this.add(s, 1.4, (o, dt, k) => {
      const age = 1.4 * (1 - k);
      const pop = age < 0.25 ? 1 + Math.sin((age / 0.25) * Math.PI) * 0.35 : 1;
      const grow = Math.min(1, age / 0.12);
      o.scale.set(base.x * pop * grow, base.y * pop * grow, 1);
      o.position.y += dt * 0.5;
      o.material.opacity = Math.min(1, k * 3);
    });
  }

  update(dt, t) {
    for (let i = this.items.length - 1; i >= 0; i--) {
      const it = this.items[i];
      const u = it.obj.userData;
      u.life -= dt;
      const k = Math.max(0, u.life / u.max);
      it.step(it.obj, dt, k, t);
      if (u.life <= 0) {
        this.scene.remove(it.obj);
        if (it.obj.isSprite && it.obj.material.map && it.obj.material.map !== softTex) it.obj.material.map.dispose();
        if (it.obj.isSprite || it.obj.material?.map) it.obj.material.dispose();
        this.items.splice(i, 1);
      }
    }
  }
}
