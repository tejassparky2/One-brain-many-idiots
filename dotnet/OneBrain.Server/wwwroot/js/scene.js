// Three.js view of the kitchen. Sim (x, y) maps to three (x, height, y): +x east, +z south.
// This file wires the renderer, lights and camera; the set, props, character and effects live in
// kitchen.js, props.js, chef.js and fx.js.
import * as THREE from 'three';
import { RoomEnvironment } from '../vendor/addons/RoomEnvironment.js';
import { Chef } from './chef.js';
import { Fx } from './fx.js';
import { Kitchen } from './kitchen.js';
import { OBJ_KINDS, makeObject, updateObject } from './props.js';
import { FONT, Spring, gfxOptions, mergeStatic, textSprite } from './gfx.js';

export const PLAYER_COLORS = ['#ff6b6b', '#4dabf7', '#ffd43b', '#69db7c', '#da77f2', '#ff922b', '#3bc9db', '#f783ac', '#a9e34b', '#9775fa', '#ffa8a8', '#ced4da'];

const DEMO_POS = [4.3, 5.8];
const CAM_CENTER = new THREE.Vector3(6, 0.4, 5.0);

/** Software WebGL (headless browsers, VMs) gets cheaper settings unless ?gfx=high. */
function pickQuality(renderer) {
  const q = new URLSearchParams(location.search).get('gfx');
  if (q === 'high' || q === 'low') return q;
  try {
    const gl = renderer.getContext();
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    const name = String(gl.getParameter(ext ? ext.UNMASKED_RENDERER_WEBGL : gl.RENDERER));
    if (/swiftshader|llvmpipe|software/i.test(name)) return 'low';
  } catch { /* ignore */ }
  return 'high';
}

export class KitchenScene {
  constructor(container) {
    this.container = container;
    this.renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true, powerPreference: 'high-performance' });
    this.quality = pickQuality(this.renderer);
    const high = this.quality === 'high';
    // software renderers draw fewer pixels (upscaled) and skip outlines
    this.renderer.setPixelRatio(high ? Math.min(2, window.devicePixelRatio || 1) : 0.6);
    gfxOptions.outlines = high;
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.05;
    this.renderer.shadowMap.enabled = high;
    this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    container.appendChild(this.renderer.domElement);
    this.canvas = this.renderer.domElement;

    const scene = this.scene = new THREE.Scene();
    scene.background = new THREE.Color('#2a2233');
    scene.fog = new THREE.Fog('#2a2233', 22, 40);
    // image-based reflections (skipped on software renderers; a brighter sky light stands in)
    if (high) scene.environment = new THREE.PMREMGenerator(this.renderer).fromScene(new RoomEnvironment(), 0.04).texture;
    scene.environmentIntensity = 0.45;
    this.hemiBase = high ? 1.25 : 1.9;

    this.camera = new THREE.PerspectiveCamera(42, 1, 0.1, 100);
    this.camTarget = CAM_CENTER.clone();
    this.camBlend = new Spring(6, 5, 0);
    this.shake = 0;
    this.reducedMotion = false;
    this.showLabels = false;
    this.contrast = false;
    this.time = 0;

    this.hemi = new THREE.HemisphereLight('#fff4e0', '#7a5a66', this.hemiBase);
    scene.add(this.hemi);
    this.sun = new THREE.DirectionalLight('#ffeccc', 2.4);
    this.sun.position.set(2.5, 13, 8);
    this.sun.target.position.set(6, 0, 4);
    this.sun.castShadow = true;
    this.sun.shadow.mapSize.set(2048, 2048);
    this.sun.shadow.bias = -0.0004;
    this.sun.shadow.normalBias = 0.02;
    this.sun.shadow.radius = 4;
    Object.assign(this.sun.shadow.camera, { left: -9, right: 9, top: 8, bottom: -8, near: 2, far: 30 });
    scene.add(this.sun, this.sun.target);
    this.fill = new THREE.DirectionalLight('#bcd7ff', 0.55);
    this.fill.position.set(14, 6, 2);
    scene.add(this.fill);
    this.flash = new THREE.SpotLight('#ffe9b0', 0, 10, 0.55, 0.5, 1.2);
    this.flash.castShadow = high;
    scene.add(this.flash, this.flash.target);

    this.raycaster = new THREE.Raycaster();
    this.handPlane = new THREE.Plane(new THREE.Vector3(0, 1, 0), -0.95);
    this.layout = null;
    this.ready = false;
    this.objects = new Map();
    this.markers = [];
    this.limbColors = null;
    this.prevLift = [0, 0];

    window.addEventListener('resize', () => this.resize());
    this.resize();
  }

  resize() {
    const w = window.innerWidth, h = window.innerHeight;
    this.renderer.setSize(w, h);
    this.camera.aspect = w / h;
    // Keep the whole 12 m kitchen in view on narrow screens.
    const dist = Math.max(12.5, 12.5 * (1.6 / Math.max(0.6, this.camera.aspect)));
    this.camBase = new THREE.Vector3(6, dist * 0.95, CAM_CENTER.z + dist * 0.55);
    this.camera.updateProjectionMatrix();
    this.placeCamera(0);
  }

  // ================================================================ build

  build(layout) {
    if (this.layout) return;
    this.layout = layout;
    const go = () => {
      this.kitchen = new Kitchen(this.scene, layout);
      this.chef = new Chef(this.scene);
      this.fxs = new Fx(this.scene);
      this.kinds = layout.kinds || OBJ_KINDS;
      this.buildHelpers();
      if (this.limbColors) this.chef.setColors(...this.limbColors);
      this.ready = true;
    };
    // Canvas text needs the web font loaded first.
    const fonts = document.fonts ? Promise.all(['600 20px Fredoka', '700 20px Fredoka'].map((f) => document.fonts.load(f))) : Promise.resolve();
    Promise.race([fonts, new Promise((r) => setTimeout(r, 1500))]).then(go, go);
  }

  buildHelpers() {
    const H = this.layout.counterH;
    // balance meter: a ring of ticks under the chef
    // balance meter: an arc under the chef (one geometry per tick count, built on demand)
    this.balanceGeos = [];
    this.balance = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshBasicMaterial({ color: '#7ddc6a', transparent: true, opacity: 0.75, depthWrite: false, side: THREE.DoubleSide }));
    this.balanceN = -1;
    this.scene.add(this.balance);
    // reach ring: dashed, at counter height
    this.reachRing = new THREE.Group();
    const dashMat = new THREE.MeshBasicMaterial({ color: '#ffffff', transparent: true, opacity: 0.35, depthWrite: false });
    const dashes = new THREE.Group();
    for (let i = 0; i < 40; i++) {
      const m = new THREE.Mesh(new THREE.RingGeometry(0.92, 0.96, 4, 1, (i / 40) * Math.PI * 2, Math.PI / 40), dashMat);
      m.rotation.x = -Math.PI / 2;
      dashes.add(m);
    }
    mergeStatic(dashes, this.reachRing);
    this.reachRing.visible = false;
    this.scene.add(this.reachRing);
    this.steadyMarks = [0, 1].map(() => {
      const g = new THREE.Group();
      const r = new THREE.Mesh(new THREE.RingGeometry(0.12, 0.16, 24), new THREE.MeshBasicMaterial({ color: '#5ad1c4', transparent: true, depthWrite: false }));
      r.rotation.x = -Math.PI / 2;
      g.add(r);
      g.visible = false;
      this.scene.add(g);
      return g;
    });
    void H;
  }

  // ================================================================ API used by main.js

  setLimbColors(colors, highlight) {
    const key = JSON.stringify([colors, highlight]);
    if (this.limbKey === key) return;
    this.limbKey = key;
    this.limbColors = [colors, highlight];
    if (this.chef) this.chef.setColors(colors, highlight);
  }

  /** Sim point (+ height) to client pixel coordinates; used by automated browser tests. */
  toScreen(x, y, h = 0.95) {
    const v = new THREE.Vector3(x, h, y).project(this.camera);
    const r = this.canvas.getBoundingClientRect();
    return { x: r.left + (v.x + 1) / 2 * r.width, y: r.top + (1 - v.y) / 2 * r.height };
  }

  /** Projects a screen point onto the hand-height plane. Returns sim coords or null. */
  pick(clientX, clientY) {
    const r = this.canvas.getBoundingClientRect();
    const ndc = new THREE.Vector2(((clientX - r.left) / r.width) * 2 - 1, -((clientY - r.top) / r.height) * 2 + 1);
    this.raycaster.setFromCamera(ndc, this.camera);
    const p = new THREE.Vector3();
    if (!this.raycaster.ray.intersectPlane(this.handPlane, p)) return null;
    return { x: p.x, y: p.z };
  }

  marker(x, y, color, text) {
    if (!this.ready) return;
    const g = new THREE.Group();
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.2, 0.3, 32), new THREE.MeshBasicMaterial({ color, transparent: true, depthWrite: false }));
    ring.rotation.x = -Math.PI / 2; ring.position.y = 0.03;
    const pin = new THREE.Mesh(new THREE.ConeGeometry(0.09, 0.24, 14), new THREE.MeshBasicMaterial({ color }));
    pin.rotation.x = Math.PI; pin.position.y = 0.75;
    const tag = textSprite(text, { size: 36, scale: 0.2, bg: color, color: '#1b1320' });
    tag.position.y = 1.05;
    g.add(ring, pin, tag);
    g.position.set(x, 0, y);
    g.userData = { life: 3, ring, pin };
    this.scene.add(g);
    this.markers.push(g);
  }

  /** World events from snapshots: particles, pop-up words, camera shake, reactions. */
  fx(e) {
    if (!this.ready) return;
    const [kind, x, y, , text] = e;
    const F = this.fxs;
    const H = this.layout.counterH;
    const chef = this.chef;
    switch (kind) {
      case 'Break': F.shards(x, y, 0.25, ['#ffffff', '#dfe7ee', '#9bd0ff'], 18, 2.6, 0.06); F.puff(x, y, 0.1, '#ffffff', 6); F.ring(x, y, 0.03, '#ffffff', 1.1); F.text(x, y, 1.5, 'CRASH!', '#ff5d5d'); this.shake = 0.15; chef.react('shock'); break;
      case 'Spill': F.droplets(x, y, 0.5, '#e0602a', 20, 2.2); F.splat(x, y, '#e0602a', 1.0); F.text(x, y, 1.5, 'SPLASH!', '#ff922b'); this.shake = 0.08; chef.react('shock'); break;
      case 'Fall': F.puff(x, y, 0.1, '#efe6da', 12, 1.2, 0.5, 0.45); F.ring(x, y, 0.03, '#ffffff', 1.4); F.stars(x, y, 0.6, 7); F.text(x, y, 1.4, 'OOF!', '#ffd43b'); this.shake = 0.22; break;
      case 'Drop': F.puff(x, y, 0.08, '#efe6da', 4, 0.5, 0.3, 0.25); F.ring(x, y, 0.02, '#ffffff', 0.5, 0.3); break;
      case 'Chop': F.shards(x, y, H + 0.1, ['#ff8a3d', '#e8433a', '#b07cc6', '#8bc34a'], 6, 0.9, 0.03); F.text(x, y, H + 0.55, 'chop!', '#c5f08a', 0.3); break;
      case 'ChopSlip': F.text(x, y, H + 0.6, text || 'slip!', '#ffab91', 0.32); break;
      case 'TaskStep': F.confetti(x, y, H + 0.4, 30, 2); F.stars(x, y, H + 0.4, 6, '#7ddc6a'); F.text(x, y, H + 0.9, 'STEP DONE!', '#7ddc6a', 0.48); chef.react('happy'); break;
      case 'Delivered': F.confetti(x, y, H + 0.6, 80, 3.2); F.text(x, y, H + 1.0, 'SERVED!', '#7ddc6a', 0.6); this.kitchen.reactCustomer(x, y, true); chef.react('happy'); break;
      case 'WrongDelivery': F.text(x, y, H + 1.0, 'WRONG CUSTOMER!', '#ff5d5d', 0.45); this.kitchen.reactCustomer(x, y, false); this.shake = 0.1; chef.react('shock'); break;
      case 'CartHit': F.stars(x, y, 1.2, 8); F.puff(x, y, 0.2, '#efe6da', 8); F.text(x, y, 1.6, 'BONK!', '#ff922b', 0.5); this.shake = 0.3; chef.react('hit'); break;
      case 'Tug': F.text(x, y, H + 0.7, 'TUG OF WAR!', '#ffd43b', 0.36); break;
      case 'Kick': if (text === 'hit') { F.puff(x, y, 0.1, '#efe6da', 4); F.text(x, y, 0.9, 'kick!', '#ffffff', 0.3); } break;
      case 'Throw': F.puff(x, y, 1.0, '#ffffff', 3, 0.4, 0.2, 0.2); F.text(x, y, 1.6, 'yeet!', '#ffffff', 0.34); break;
      case 'Absorb': F.droplets(x, y, 0.2, '#7fd3ff', 6, 0.8); break;
      case 'Tip': F.shards(x, y, H + 0.4, ['#ff8a3d', '#e8433a', '#b07cc6'], 10, 0.8, 0.035); F.puff(x, y, H + 0.3, '#ffffff', 4, 0.3, 0.6, 0.3); break;
    }
  }

  // ================================================================ per-frame

  overCounter(x, y) {
    return this.layout.counters.some(([, x0, y0, x1, y1]) => x > x0 && x < x1 && y > y0 && y < y1);
  }

  /** v: interpolated view state built by main.js ({} on menus). */
  update(v, dt) {
    if (!this.ready) { this.renderer.render(this.scene, this.camera); return; }
    this.time += dt;
    const t = this.time;
    const H = this.layout.counterH;
    this.fxs.reduced = this.reducedMotion;

    const k = this.kitchen.update(v, t, dt, { showLabels: this.showLabels });

    // ---- the body (a demo chef idles on the menus)
    const live = !!v.body;
    const b = live ? v.body : this.chef.demoState(t, DEMO_POS);
    if (!live && !this.demoColors) { this.chef.setColors(['#ff6b6b', '#4dabf7', '#ffd43b', '#69db7c', '#da77f2', '#ff922b'], [false, false, false, false, false, false]); this.demoColors = true; }
    if (live && this.demoColors) { this.demoColors = false; this.limbKey = null; if (this.limbColors) this.setLimbColors(...this.limbColors); }
    this.chef.setVisible(true);
    this.chef.update(b, { dt, counterH: H, overCounter: (x, y) => this.overCounter(x, y) });

    // dust when a foot lands at speed
    const speed = Math.hypot(b.v[0], b.v[1]);
    b.ft.forEach((ft, i) => {
      const lift = ft[2] || 0;
      if (live && this.prevLift[i] > 0.02 && lift <= 0.005 && speed > 0.9) this.fxs.puff(ft[0], ft[1], 0.05, '#efe6da', 2, 0.35, 0.25, 0.18);
      this.prevLift[i] = lift;
    });
    if (live && b.sp && Math.random() < dt * 6) this.fxs.puff(b.ft[Math.random() < 0.5 ? 0 : 1][0], b.ft[0][1], 0.05, '#efe6da', 1, 0.3, 0.2, 0.2);

    // balance meter + helpers
    this.balance.visible = live;
    if (live) {
      const bal = Math.max(0, Math.min(1, b.bal));
      const n = Math.round(bal * 28);
      if (n !== this.balanceN) {
        this.balanceN = n;
        if (!this.balanceGeos[n]) {
          const ticks = new THREE.Group();
          for (let i = 0; i < n; i++) {
            const m = new THREE.Mesh(new THREE.RingGeometry(0.5, 0.58, 3, 1, (i / 28) * Math.PI * 2 + 0.02, Math.PI * 2 / 28 - 0.04));
            m.rotation.x = -Math.PI / 2;
            ticks.add(m);
          }
          const tmp = new THREE.Group();
          if (n) mergeStatic(ticks, tmp);
          this.balanceGeos[n] = n ? tmp.children[0].geometry : new THREE.BufferGeometry();
        }
        this.balance.geometry = this.balanceGeos[n];
      }
      this.balance.material.color.set(bal > 0.6 ? '#7ddc6a' : bal > 0.3 ? '#ffd43b' : '#ff5d5d');
      this.balance.position.set(b.p[0], 0.02, b.p[1]);
      this.balance.rotation.y = -b.f + Math.PI / 2;
      const pulse = bal < 0.3 && !this.reducedMotion ? 1 + 0.06 * Math.sin(t * 14) : 1;
      this.balance.scale.setScalar(pulse);
      this.reachRing.position.set(b.p[0], H + 0.075, b.p[1]);
      this.reachRing.rotation.y = t * 0.2;
      this.reachRing.visible = !!v.showReach;
      b.hd.forEach((h, i) => {
        const m = this.steadyMarks[i];
        m.visible = !!h[3];
        if (m.visible) { m.position.set(h[0], H + 0.075, h[1]); m.scale.setScalar(1 + 0.15 * Math.sin(t * 8)); }
      });
    } else { this.reachRing.visible = false; for (const m of this.steadyMarks) m.visible = false; }

    // ---- objects
    const seen = new Set();
    if (v.objects) {
      for (const o of v.objects) {
        const id = o[0];
        seen.add(id);
        let g = this.objects.get(id);
        if (!g) { g = makeObject(this.kinds[o[1]]); this.scene.add(g); this.objects.set(id, g); }
        const steam = updateObject(g, o, t, dt, this.reducedMotion);
        g.userData.label.visible = this.showLabels || !!v.labelsHeld;
        if (steam) {
          g.userData.steamT -= dt;
          if (g.userData.steamT < 0) { g.userData.steamT = 0.15; this.fxs.steam(o[2], o[3], o[4] + (g.userData.kind === 'Pot' ? 0.32 : 0.12)); }
        }
      }
    }
    for (const [id, g] of this.objects) if (!seen.has(id)) g.visible = false;

    // ---- lights: blackout, flicker
    const dark = k.dark;
    this.hemi.intensity = dark ? 0.05 : this.hemiBase * k.flicker;
    this.sun.intensity = dark ? 0 : 2.4 * k.flicker;
    this.fill.intensity = dark ? 0.04 : 0.55 * k.flicker;
    this.scene.environmentIntensity = dark ? 0.03 : 0.45 * k.flicker;
    this.flash.intensity = dark && live ? 60 : 0;
    if (live) {
      this.flash.position.set(b.p[0], 3.2, b.p[1]);
      this.flash.target.position.set(b.p[0] + Math.cos(b.h) * 2.2, 0, b.p[1] + Math.sin(b.h) * 2.2);
    }

    // ---- markers
    for (let i = this.markers.length - 1; i >= 0; i--) {
      const m = this.markers[i];
      m.userData.life -= dt;
      m.userData.ring.scale.setScalar(1 + 0.3 * Math.sin(t * 8));
      m.userData.pin.position.y = 0.75 + 0.08 * Math.abs(Math.sin(t * 5));
      if (m.userData.life <= 0) { this.scene.remove(m); this.markers.splice(i, 1); }
    }

    this.fxs.update(dt, t);
    this.placeCamera(dt, live ? b : null);
    this.renderer.render(this.scene, this.camera);
  }

  /** Overhead view in play; a close, slowly orbiting shot of the demo chef on the menus. */
  placeCamera(dt, body = null) {
    if (!this.camBase) return;
    const blend = Math.max(0, Math.min(1, this.camBlend.step(body ? 1 : 0, dt)));
    if (body) {
      const tx = 6 + (body.p[0] - 6) * 0.18, tz = CAM_CENTER.z + (body.p[1] - 4) * 0.12;
      this.camTarget.x += (tx - this.camTarget.x) * Math.min(1, dt * 2);
      this.camTarget.z += (tz - this.camTarget.z) * Math.min(1, dt * 2);
    }
    const gamePos = new THREE.Vector3(this.camBase.x + (this.camTarget.x - 6), this.camBase.y, this.camBase.z + (this.camTarget.z - CAM_CENTER.z));
    const a = Math.sin(this.time * 0.12) * 0.5;
    const demoTarget = new THREE.Vector3(DEMO_POS[0] - 1.9, 1.1, DEMO_POS[1] - 0.6);
    const demoPos = new THREE.Vector3(demoTarget.x + Math.sin(a) * 3.2, 2.5, demoTarget.z + 4.4 + Math.cos(a) * 0.4);
    const pos = demoPos.lerp(gamePos, blend);
    const look = demoTarget.lerp(this.camTarget, blend);
    const shake = this.reducedMotion ? 0 : this.shake;
    pos.x += (Math.random() - 0.5) * shake; pos.y += (Math.random() - 0.5) * shake; pos.z += (Math.random() - 0.5) * shake;
    this.camera.position.copy(pos);
    this.camera.lookAt(look);
    this.shake = Math.max(0, this.shake - dt * 1.5);
  }
}

export { FONT };
