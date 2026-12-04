// Three.js view of the kitchen. Sim (x, y) maps to three (x, height, y): +x east, +z south.
import * as THREE from 'three';

export const PLAYER_COLORS = ['#ff6b6b', '#4dabf7', '#ffd43b', '#69db7c', '#da77f2', '#ff922b', '#3bc9db', '#f783ac', '#a9e34b', '#9775fa', '#ffa8a8', '#ced4da'];
const AUTO_COLOR = '#8a8f9c';
const SKIN = '#f2c9a0';

const OBJ_KINDS = ['Carrot', 'Tomato', 'Onion', 'PrepBowl', 'Knife', 'Ladle', 'Pot', 'SoupBowl', 'Sponge'];
const OBJ_LABELS = { Carrot: 'carrot', Tomato: 'tomato', Onion: 'onion', PrepBowl: 'prep bowl', Knife: 'knife', Ladle: 'ladle', Pot: 'pot', SoupBowl: 'soup bowl', Sponge: 'sponge' };

function mat(color, opts = {}) { return new THREE.MeshLambertMaterial({ color, ...opts }); }

function textSprite(text, { size = 48, color = '#fff', bg = 'rgba(0,0,0,0.55)', scale = 0.5, bold = true } = {}) {
  const canvas = document.createElement('canvas');
  const ctx = canvas.getContext('2d');
  const font = (bold ? 'bold ' : '') + size + 'px Trebuchet MS, sans-serif';
  ctx.font = font;
  const w = Math.ceil(ctx.measureText(text).width) + size * 0.6;
  canvas.width = w; canvas.height = size * 1.4;
  ctx.font = font;
  if (bg) { ctx.fillStyle = bg; roundRect(ctx, 0, 0, canvas.width, canvas.height, size * 0.3); ctx.fill(); }
  ctx.fillStyle = color; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
  ctx.fillText(text, canvas.width / 2, canvas.height / 2 + 2);
  const tex = new THREE.CanvasTexture(canvas);
  tex.colorSpace = THREE.SRGBColorSpace;
  const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: tex, depthTest: false, transparent: true }));
  sprite.scale.set(scale * canvas.width / canvas.height, scale, 1);
  sprite.renderOrder = 10;
  sprite.userData.text = text;
  return sprite;
}

function roundRect(ctx, x, y, w, h, r) {
  ctx.beginPath();
  ctx.moveTo(x + r, y); ctx.arcTo(x + w, y, x + w, y + h, r); ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r); ctx.arcTo(x, y, x + w, y, r); ctx.closePath();
}

function setSpriteText(sprite, text, opts) {
  if (sprite.userData.text === text) return;
  const fresh = textSprite(text, opts);
  sprite.material.map.dispose();
  sprite.material.map = fresh.material.map;
  sprite.scale.copy(fresh.scale);
  sprite.userData.text = text;
}

function bowlGeometry(r, h) {
  const pts = [];
  for (let i = 0; i <= 8; i++) {
    const t = i / 8;
    pts.push(new THREE.Vector2(r * (0.55 + 0.45 * Math.sin(t * Math.PI / 2)), h * t));
  }
  return new THREE.LatheGeometry(pts, 20);
}

/** A cylinder stretched between two points (for limbs). */
class Segment {
  constructor(radius, material) {
    this.mesh = new THREE.Mesh(new THREE.CylinderGeometry(radius, radius, 1, 10), material);
    this.mesh.castShadow = true;
  }
  set(a, b) {
    const d = new THREE.Vector3().subVectors(b, a);
    const len = Math.max(0.001, d.length());
    this.mesh.position.copy(a).addScaledVector(d, 0.5);
    this.mesh.scale.set(1, len, 1);
    this.mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.normalize());
  }
}

export class KitchenScene {
  constructor(container) {
    this.container = container;
    this.renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
    this.renderer.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    container.appendChild(this.renderer.domElement);
    this.canvas = this.renderer.domElement;

    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color('#2b2f3a');
    this.camera = new THREE.PerspectiveCamera(42, 1, 0.1, 100);
    this.camTarget = new THREE.Vector3(6, 0.4, 4.7);
    this.shake = 0;
    this.reducedMotion = false;
    this.showLabels = false;
    this.contrast = false;

    this.hemi = new THREE.HemisphereLight('#fff7e8', '#4a4f60', 1.6);
    this.scene.add(this.hemi);
    this.sun = new THREE.DirectionalLight('#ffffff', 1.6);
    this.sun.position.set(3, 12, 6);
    this.sun.target.position.set(6, 0, 4);
    this.sun.castShadow = true;
    this.sun.shadow.mapSize.set(1024, 1024);
    Object.assign(this.sun.shadow.camera, { left: -9, right: 9, top: 9, bottom: -9, near: 1, far: 30 });
    this.scene.add(this.sun, this.sun.target);
    this.flash = new THREE.SpotLight('#ffe9b0', 0, 9, 0.6, 0.6, 1.2);
    this.scene.add(this.flash, this.flash.target);

    this.raycaster = new THREE.Raycaster();
    this.handPlane = new THREE.Plane(new THREE.Vector3(0, 1, 0), -0.95);
    this.layout = null;
    this.objects = new Map();
    this.particles = [];
    this.floaters = [];
    this.markers = [];
    this.puddles = [];
    this.fxDone = 0;

    window.addEventListener('resize', () => this.resize());
    this.resize();
  }

  resize() {
    const w = window.innerWidth, h = window.innerHeight;
    this.renderer.setSize(w, h);
    this.camera.aspect = w / h;
    // Keep the whole 12 m kitchen in view on narrow screens.
    const dist = Math.max(12.5, 12.5 * (1.6 / Math.max(0.6, this.camera.aspect)));
    this.camera.position.set(6, dist * 0.95, 4.7 + dist * 0.55);
    this.camera.lookAt(this.camTarget);
    this.camBase = this.camera.position.clone();
    this.camera.updateProjectionMatrix();
  }

  // ================================================================ static kitchen

  build(layout) {
    if (this.layout) return;
    this.layout = layout;
    const s = layout.stations;
    const W = layout.w, D = layout.d, H = layout.counterH;
    const scene = this.scene;

    // floor: checker tiles
    const c = document.createElement('canvas'); c.width = c.height = 256;
    const g = c.getContext('2d');
    for (let i = 0; i < 8; i++) for (let j = 0; j < 8; j++) { g.fillStyle = (i + j) % 2 ? '#d9d2c3' : '#efe9dc'; g.fillRect(i * 32, j * 32, 32, 32); }
    const tex = new THREE.CanvasTexture(c);
    tex.colorSpace = THREE.SRGBColorSpace;
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping; tex.repeat.set(W / 4, D / 4);
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(W, D), new THREE.MeshLambertMaterial({ map: tex }));
    floor.rotation.x = -Math.PI / 2; floor.position.set(W / 2, 0, D / 2); floor.receiveShadow = true;
    scene.add(floor);
    const outside = new THREE.Mesh(new THREE.PlaneGeometry(60, 60), mat('#3a3f4d'));
    outside.rotation.x = -Math.PI / 2; outside.position.set(W / 2, -0.01, D / 2);
    scene.add(outside);

    // walls (north tall, sides low so the camera sees in)
    const wallMat = mat('#c8d6e5');
    const north = new THREE.Mesh(new THREE.BoxGeometry(W + 0.4, 2.6, 0.2), wallMat);
    north.position.set(W / 2, 1.3, -0.1); north.receiveShadow = true; scene.add(north);
    for (const x of [-0.1, W + 0.1]) {
      const side = new THREE.Mesh(new THREE.BoxGeometry(0.2, 1.1, D), wallMat);
      side.position.set(x, 0.55, D / 2); scene.add(side);
    }
    const tiles = new THREE.Mesh(new THREE.BoxGeometry(W, 0.6, 0.05), mat('#ffffff'));
    tiles.position.set(W / 2, 1.25, 0.02); scene.add(tiles);

    // counters
    for (const [name, x0, y0, x1, y1] of layout.counters) {
      const body = new THREE.Mesh(new THREE.BoxGeometry(x1 - x0, H - 0.05, y1 - y0), mat(name === 'island' ? '#8d6e63' : '#90a4ae'));
      body.position.set((x0 + x1) / 2, (H - 0.05) / 2, (y0 + y1) / 2);
      body.castShadow = body.receiveShadow = true;
      const top = new THREE.Mesh(new THREE.BoxGeometry(x1 - x0 + 0.04, 0.05, y1 - y0 + 0.04), mat(name === 'island' ? '#d7ccc8' : '#eceff1'));
      top.position.set((x0 + x1) / 2, H - 0.025, (y0 + y1) / 2);
      top.receiveShadow = true;
      scene.add(body, top);
    }

    const at = (p, h = H) => new THREE.Vector3(p[0], h, p[1]);
    // pantry crate
    const crate = new THREE.Mesh(new THREE.BoxGeometry(1.3, 0.03, 0.55), mat('#a1887f'));
    crate.position.copy(at(s.pantry, H + 0.015)); scene.add(crate);
    for (const dz of [-0.27, 0.27]) {
      const rim = new THREE.Mesh(new THREE.BoxGeometry(1.3, 0.08, 0.03), mat('#8d6e63'));
      rim.position.copy(at(s.pantry, H + 0.04)); rim.position.z += dz; scene.add(rim);
    }
    // chopping board
    const board = new THREE.Mesh(new THREE.BoxGeometry(0.7, 0.04, 0.45), mat('#c69c6d'));
    board.position.copy(at(s.board, H + 0.02)); board.receiveShadow = true; scene.add(board);
    this.boardLabel = textSprite('0/8', { size: 40, scale: 0.28 });
    this.boardLabel.position.copy(at(s.board, H + 0.45)); scene.add(this.boardLabel);
    // stove
    const stove = new THREE.Mesh(new THREE.BoxGeometry(0.8, 0.06, 0.6), mat('#37474f'));
    stove.position.copy(at(s.stove, H + 0.03)); scene.add(stove);
    this.burner = new THREE.Mesh(new THREE.TorusGeometry(0.2, 0.025, 6, 24), new THREE.MeshBasicMaterial({ color: '#ff5722' }));
    this.burner.rotation.x = Math.PI / 2; this.burner.position.copy(at(s.stove, H + 0.07)); scene.add(this.burner);
    this.dialMesh = new THREE.Mesh(new THREE.CylinderGeometry(0.07, 0.07, 0.06, 16), mat('#eeeeee'));
    this.dialMesh.rotation.x = Math.PI / 2; this.dialMesh.position.copy(at(s.dial, H - 0.1)); scene.add(this.dialMesh);
    const pointer = new THREE.Mesh(new THREE.BoxGeometry(0.015, 0.06, 0.02), mat('#d32f2f'));
    pointer.position.y = 0.035; pointer.position.z = 0; this.dialMesh.add(pointer);
    this.dialLabel = textSprite('dial 1', { size: 40, scale: 0.24 });
    this.dialLabel.position.copy(at(s.dial, H + 0.25)); this.dialLabel.position.z += 0.2; scene.add(this.dialLabel);
    this.stirLabel = textSprite('', { size: 36, scale: 0.22, bg: null });
    this.stirLabel.position.copy(at(s.stove, H + 0.75)); scene.add(this.stirLabel);
    // recipe card on the wall
    this.recipeCard = textSprite('RECIPE ?', { size: 44, color: '#222', bg: '#fffbe6', scale: 0.34 });
    this.recipeCard.position.copy(at(s.recipe, 1.55)); scene.add(this.recipeCard);
    // bowl shelf
    const shelf = new THREE.Mesh(new THREE.BoxGeometry(0.7, 0.04, 0.45), mat('#795548'));
    shelf.position.copy(at(s.shelf, H + 0.02)); scene.add(shelf);
    // sink
    const sink = new THREE.Mesh(new THREE.BoxGeometry(0.9, 0.04, 0.5), mat('#78909c'));
    sink.position.copy(at(s.sink, H + 0.005)); scene.add(sink);
    const tap = new THREE.Mesh(new THREE.CylinderGeometry(0.03, 0.03, 0.35), mat('#b0bec5'));
    tap.position.copy(at(s.sink, H + 0.17)); tap.position.z += 0.25; scene.add(tap);
    // grease spot on the island
    this.grease = new THREE.Mesh(new THREE.CircleGeometry(0.42, 24), new THREE.MeshLambertMaterial({ color: '#5d4037', transparent: true, opacity: 0.85 }));
    this.grease.rotation.x = -Math.PI / 2; this.grease.position.copy(at(s.grease, H + 0.006)); scene.add(this.grease);

    // customers beyond the hatch
    this.customers = [s.customerA, s.customerB].map((p, i) => {
      const grp = new THREE.Group();
      const bodyMesh = new THREE.Mesh(new THREE.CapsuleGeometry(0.28, 0.6, 4, 10), mat(i ? '#7e57c2' : '#26a69a'));
      bodyMesh.position.y = 0.75; grp.add(bodyMesh);
      const head = new THREE.Mesh(new THREE.SphereGeometry(0.22, 16, 12), mat(SKIN));
      head.position.y = 1.5; grp.add(head);
      const bubble = textSprite(i ? 'Customer B' : 'Customer A', { size: 36, scale: 0.24 });
      bubble.position.y = 2.05; grp.add(bubble);
      grp.position.set(p[0], 0, p[1] + 0.9);
      grp.userData.bubble = bubble;
      scene.add(grp);
      return grp;
    });

    // station labels
    this.labels = [];
    const label = (text, p, h = H + 0.35) => { const l = textSprite(text, { size: 34, scale: 0.2, bg: 'rgba(0,0,0,0.4)' }); l.position.copy(at(p, h)); l.visible = false; scene.add(l); this.labels.push(l); };
    label('pantry', s.pantry); label('board', s.board); label('stove', s.stove, H + 0.55); label('ladle', s.ladle);
    label('bowls', s.shelf); label('sink', s.sink); label('grease', s.grease); label('sponge', s.sponge);

    this.buildBody();
    this.buildObjects(layout);
    this.buildChaos();
  }

  buildBody() {
    const grp = new THREE.Group();
    this.body = grp;
    this.limbMats = [0, 1, 2, 3, 4, 5].map(() => mat(AUTO_COLOR));
    this.torsoMesh = new THREE.Mesh(new THREE.CapsuleGeometry(0.27, 0.45, 4, 12), this.limbMats[5]);
    this.torsoMesh.castShadow = true;
    this.headMesh = new THREE.Mesh(new THREE.SphereGeometry(0.2, 18, 14), this.limbMats[4]);
    this.headMesh.castShadow = true;
    const face = new THREE.Group();
    const eyeMat = new THREE.MeshBasicMaterial({ color: '#111' });
    for (const side of [-1, 1]) {
      const eye = new THREE.Mesh(new THREE.SphereGeometry(0.035, 8, 6), eyeMat);
      eye.position.set(0.17, 0.04, side * 0.08);
      face.add(eye);
    }
    const nose = new THREE.Mesh(new THREE.ConeGeometry(0.04, 0.1, 8), mat(SKIN));
    nose.rotation.z = -Math.PI / 2; nose.position.set(0.22, -0.02, 0); face.add(nose);
    this.face = face;
    this.headMesh.add(face);
    this.arms = [0, 1].map((i) => ({ upper: new Segment(0.07, this.limbMats[i]), hand: new THREE.Mesh(new THREE.SphereGeometry(0.085, 12, 10), this.limbMats[i]) }));
    this.legs = [2, 3].map((i) => ({ seg: new Segment(0.09, this.limbMats[i]), foot: new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.08, 0.12), this.limbMats[i]) }));
    for (const a of this.arms) { a.hand.castShadow = true; this.scene.add(a.upper.mesh, a.hand); }
    for (const l of this.legs) { l.foot.castShadow = true; this.scene.add(l.seg.mesh, l.foot); }
    grp.add(this.torsoMesh, this.headMesh);
    this.scene.add(grp);
    this.balanceRing = new THREE.Mesh(new THREE.RingGeometry(0.42, 0.48, 32), new THREE.MeshBasicMaterial({ color: '#7ddc6a', transparent: true, opacity: 0.6 }));
    this.balanceRing.rotation.x = -Math.PI / 2;
    this.scene.add(this.balanceRing);
    this.reachRing = new THREE.Mesh(new THREE.RingGeometry(0.93, 0.95, 48), new THREE.MeshBasicMaterial({ color: '#ffffff', transparent: true, opacity: 0.18 }));
    this.reachRing.rotation.x = -Math.PI / 2;
    this.scene.add(this.reachRing);
    this.steadyMarks = [0, 1].map(() => {
      const m = new THREE.Mesh(new THREE.RingGeometry(0.1, 0.13, 16), new THREE.MeshBasicMaterial({ color: '#5ad1c4' }));
      m.rotation.x = -Math.PI / 2; m.visible = false; this.scene.add(m); return m;
    });
  }

  buildObjects(layout) {
    const kinds = layout.kinds || OBJ_KINDS;
    this.kinds = kinds;
    this.makeObject = (kind) => {
      const grp = new THREE.Group();
      let m;
      switch (kind) {
        case 'Carrot': m = new THREE.Mesh(new THREE.ConeGeometry(0.05, 0.22, 10), mat('#ff8a3d')); m.rotation.z = Math.PI / 2; break;
        case 'Tomato': m = new THREE.Mesh(new THREE.SphereGeometry(0.075, 14, 10), mat('#e53935')); break;
        case 'Onion': m = new THREE.Mesh(new THREE.SphereGeometry(0.075, 14, 10), mat('#b39ddb')); m.scale.y = 1.15; break;
        case 'PrepBowl': m = new THREE.Mesh(bowlGeometry(0.16, 0.11), mat('#90caf9', { side: THREE.DoubleSide })); break;
        case 'Knife': {
          m = new THREE.Group();
          const blade = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.01, 0.045), mat('#cfd8dc'));
          blade.position.x = 0.08;
          const handle = new THREE.Mesh(new THREE.BoxGeometry(0.11, 0.025, 0.035), mat('#4e342e'));
          handle.position.x = -0.07;
          m.add(blade, handle);
          break;
        }
        case 'Ladle': {
          m = new THREE.Group();
          const cup = new THREE.Mesh(new THREE.SphereGeometry(0.05, 12, 8, 0, Math.PI * 2, Math.PI / 2, Math.PI / 2), mat('#b0bec5', { side: THREE.DoubleSide }));
          cup.position.set(0.12, 0.05, 0);
          const stick = new THREE.Mesh(new THREE.CylinderGeometry(0.012, 0.012, 0.32), mat('#90a4ae'));
          stick.rotation.z = Math.PI / 2.4; stick.position.set(-0.02, 0.1, 0);
          m.add(cup, stick);
          break;
        }
        case 'Pot': m = new THREE.Mesh(bowlGeometry(0.2, 0.22), mat('#546e7a', { side: THREE.DoubleSide })); break;
        case 'SoupBowl': m = new THREE.Mesh(bowlGeometry(0.13, 0.08), mat('#fafafa', { side: THREE.DoubleSide })); break;
        default: m = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.05, 0.09), mat('#fdd835')); break;
      }
      m.traverse((x) => { if (x.isMesh) x.castShadow = true; });
      grp.add(m);
      grp.userData.main = m;
      if (kind === 'PrepBowl' || kind === 'Pot' || kind === 'SoupBowl') {
        const fill = new THREE.Mesh(new THREE.CircleGeometry(kind === 'Pot' ? 0.17 : kind === 'PrepBowl' ? 0.13 : 0.11, 20), mat('#e65100'));
        fill.rotation.x = -Math.PI / 2; fill.position.y = kind === 'Pot' ? 0.16 : 0.06; fill.visible = false;
        grp.add(fill);
        grp.userData.fill = fill;
      }
      const lbl = textSprite(OBJ_LABELS[kind] || kind, { size: 30, scale: 0.16, bg: 'rgba(0,0,0,0.45)' });
      lbl.position.y = 0.3; lbl.visible = false; grp.add(lbl);
      grp.userData.label = lbl;
      m.scale.multiplyScalar(1.45); // readable from the overhead camera
      this.scene.add(grp);
      return grp;
    };
  }

  buildChaos() {
    const cart = new THREE.Group();
    const box = new THREE.Mesh(new THREE.BoxGeometry(1.0, 0.7, 0.6), mat('#ef6c00'));
    box.position.y = 0.55; box.castShadow = true; cart.add(box);
    for (const [x, z] of [[-0.4, -0.25], [0.4, -0.25], [-0.4, 0.25], [0.4, 0.25]]) {
      const w = new THREE.Mesh(new THREE.CylinderGeometry(0.1, 0.1, 0.06, 12), mat('#212121'));
      w.rotation.x = Math.PI / 2; w.position.set(x, 0.1, z); cart.add(w);
    }
    const sign = textSprite('DELIVERY!', { size: 40, scale: 0.3, bg: '#fff59d', color: '#bf360c' });
    sign.position.y = 1.2; cart.add(sign);
    cart.visible = false;
    this.cart = cart;
    this.scene.add(cart);
    this.warnStripe = new THREE.Mesh(new THREE.PlaneGeometry(12, 0.9), new THREE.MeshBasicMaterial({ color: '#ffeb3b', transparent: true, opacity: 0.35 }));
    this.warnStripe.rotation.x = -Math.PI / 2; this.warnStripe.visible = false; this.scene.add(this.warnStripe);
    this.warnCircle = new THREE.Mesh(new THREE.RingGeometry(0.5, 0.7, 32), new THREE.MeshBasicMaterial({ color: '#4fc3f7', transparent: true, opacity: 0.5 }));
    this.warnCircle.rotation.x = -Math.PI / 2; this.warnCircle.visible = false; this.scene.add(this.warnCircle);
    this.headPing = new THREE.Group();
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.25, 0.33, 32), new THREE.MeshBasicMaterial({ color: '#ffffff' }));
    ring.rotation.x = -Math.PI / 2; ring.position.y = 0.02;
    const pin = new THREE.Mesh(new THREE.ConeGeometry(0.1, 0.3, 12), new THREE.MeshBasicMaterial({ color: '#ffffff' }));
    pin.rotation.x = Math.PI; pin.position.y = 1.3;
    this.headPing.add(ring, pin); this.headPing.visible = false; this.scene.add(this.headPing);
  }

  // ================================================================ per-frame

  setLimbColors(colors, highlight) {
    for (let i = 0; i < 6; i++) {
      this.limbMats[i].color.set(colors[i] || AUTO_COLOR);
      this.limbMats[i].emissive = new THREE.Color(highlight[i] ? '#332200' : '#000000');
    }
  }

  setBodyVisible(on) {
    if (this.bodyVisible === on) return;
    this.bodyVisible = on;
    this.body.visible = this.balanceRing.visible = on;
    for (const a of this.arms) a.upper.mesh.visible = a.hand.visible = on;
    for (const l of this.legs) l.seg.mesh.visible = l.foot.visible = on;
    if (!on) { this.reachRing.visible = false; for (const m of this.steadyMarks) m.visible = false; }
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

  /** v: interpolated view state built by main.js. */
  update(v, dt) {
    if (!this.layout) return;
    const H = this.layout.counterH;
    const b = v.body;
    this.setBodyVisible(!!b);
    if (b) {
      const fall = b.fall ? 1 : 0;
      const crouch = b.cr || 0;
      const f = b.f, fx = Math.cos(f), fy = Math.sin(f);
      const bob = Math.abs(Math.sin((b.st || 0) * Math.PI)) * 0.05 * Math.min(1, Math.hypot(b.v[0], b.v[1]));
      const torsoY = fall ? 0.3 : 0.95 - crouch * 0.3 + bob;
      this.torsoMesh.position.set(b.p[0], torsoY, b.p[1]);
      this.torsoMesh.rotation.set(0, -f, fall ? Math.PI / 2 : (b.br ? 0.15 : 0) + (b.sp ? 0.25 * Math.sin(performance.now() / 60) : 0));
      if (fall) this.torsoMesh.rotation.set(0, -f, Math.PI / 2);
      const headPos = fall ? new THREE.Vector3(b.p[0] + fx * 0.6, 0.25, b.p[1] + fy * 0.6) : new THREE.Vector3(b.p[0], torsoY + 0.58, b.p[1]);
      this.headMesh.position.copy(headPos);
      this.headMesh.rotation.set(0, -b.h, 0);
      const shoulderY = fall ? 0.3 : torsoY + 0.28;
      b.hd.forEach((h, i) => {
        const side = i === 0 ? [fy, -fx] : [-fy, fx];
        const sh = new THREE.Vector3(b.p[0] + side[0] * 0.26 + fx * 0.05, shoulderY, b.p[1] + side[1] * 0.26 + fy * 0.05);
        const overCounter = this.layout.counters.some(([, x0, y0, x1, y1]) => h[0] > x0 && h[0] < x1 && h[1] > y0 && h[1] < y1);
        const hy = fall ? 0.15 : overCounter ? H + 0.08 : Math.max(0.55, torsoY + 0.05);
        const hp = new THREE.Vector3(h[0], hy, h[1]);
        this.arms[i].upper.set(sh, hp);
        this.arms[i].hand.position.copy(hp);
        this.arms[i].hand.scale.setScalar(h[3] ? 1.25 : 1);
        this.steadyMarks[i].visible = !!h[3];
        this.steadyMarks[i].position.set(h[0], H + 0.03, h[1]);
      });
      b.ft.forEach((ft, i) => {
        const side = i === 0 ? [fy, -fx] : [-fy, fx];
        const hip = new THREE.Vector3(b.p[0] + side[0] * 0.12, fall ? 0.25 : torsoY - 0.35, b.p[1] + side[1] * 0.12);
        const fp = new THREE.Vector3(ft[0], 0.05 + (ft[2] || 0) * 0.25, ft[1]);
        this.legs[i].seg.set(hip, fp);
        this.legs[i].foot.position.copy(fp);
        this.legs[i].foot.rotation.y = -f;
      });
      this.balanceRing.position.set(b.p[0], 0.02, b.p[1]);
      const bal = Math.max(0, Math.min(1, b.bal));
      this.balanceRing.material.color.set(bal > 0.6 ? '#7ddc6a' : bal > 0.3 ? '#ffd43b' : '#ff5d5d');
      this.balanceRing.scale.setScalar(0.6 + 0.4 * bal);
      this.reachRing.position.set(b.p[0], H + 0.01, b.p[1]);
      this.reachRing.visible = !!v.showReach;
      this.flash.position.set(b.p[0], 3.2, b.p[1]);
      this.flash.target.position.set(b.p[0] + Math.cos(b.h) * 2.2, 0, b.p[1] + Math.sin(b.h) * 2.2);
    }

    // objects
    if (v.objects) {
      const seen = new Set();
      for (const o of v.objects) {
        const [id, kindIdx, x, y, z, flags, wobble, contents] = o;
        seen.add(id);
        let g = this.objects.get(id);
        if (!g) { g = this.makeObject(this.kinds[kindIdx]); this.objects.set(id, g); }
        const kind = this.kinds[kindIdx];
        g.visible = !(flags & 4);
        g.position.set(x, z, y);
        const flying = flags & 128;
        g.rotation.set(wobble ? Math.sin(performance.now() / 70) * wobble * 0.6 : 0, flying ? performance.now() / 90 : g.rotation.y, 0);
        const fill = g.userData.fill;
        if (fill) {
          if (kind === 'PrepBowl') { fill.visible = contents > 0; fill.material.color.set(flags & 16 ? '#ff7043' : '#8bc34a'); fill.position.y = 0.02 + contents * 0.025; }
          if (kind === 'Pot') { fill.visible = !!(flags & (32 | 64)); fill.material.color.set(flags & 64 ? '#d84315' : '#9ccc65'); }
          if (kind === 'SoupBowl') { fill.visible = !!(flags & 8); fill.material.color.set('#e64a19'); }
        }
        g.userData.label.visible = this.showLabels || !!v.labelsHeld;
      }
      for (const [id, g] of this.objects) if (!seen.has(id)) g.visible = false;
    }

    // world state
    const w = v.world;
    if (w) {
      setSpriteText(this.dialLabel, 'dial ' + w.dial, { size: 40, scale: 0.24 });
      this.dialMesh.rotation.y = (w.dial - 1) * 0.9;
      this.burner.material.color.set(['#5d4037', '#ff8a65', '#ff7043', '#ff5722', '#f4511e', '#dd2c00'][Math.min(5, w.dial)] || '#ff5722');
      setSpriteText(this.boardLabel, 'chops ' + w.chop + '/' + this.layout.chops, { size: 40, scale: 0.26 });
      const stirPct = Math.min(100, Math.round(100 * w.stir / this.layout.stir));
      setSpriteText(this.stirLabel, stirPct > 0 ? 'stirred ' + stirPct + '%' : '', { size: 36, scale: 0.22, bg: stirPct > 0 ? 'rgba(0,0,0,0.5)' : null });
      this.grease.material.opacity = 0.85 * Math.max(0, 1 - w.wipe / this.layout.wipe);
      const rec = v.recipe;
      setSpriteText(this.recipeCard, rec ? 'RECIPE: DIAL ' + rec : 'RECIPE ?', { size: 44, color: '#222', bg: rec ? '#fff59d' : '#fffbe6', scale: 0.34 });
      this.customers.forEach((c, i) => {
        const known = v.customer !== undefined && v.customer !== null;
        setSpriteText(c.userData.bubble, known && v.customer === i ? 'ORDERED SOUP!' : (i ? 'Customer B' : 'Customer A'),
          { size: 36, scale: 0.24, bg: known && v.customer === i ? '#fff59d' : 'rgba(0,0,0,0.55)', color: known && v.customer === i ? '#bf360c' : '#fff' });
      });
      // puddles
      while (this.puddles.length < w.pud.length) {
        const m = new THREE.Mesh(new THREE.CircleGeometry(1, 28), new THREE.MeshLambertMaterial({ color: '#4fc3f7', transparent: true, opacity: 0.55 }));
        m.rotation.x = -Math.PI / 2; m.position.y = 0.012; this.scene.add(m); this.puddles.push(m);
      }
      this.puddles.forEach((m, i) => {
        const p = w.pud[i];
        m.visible = !!p;
        if (p) { m.position.set(p[0], 0.012, p[1]); m.scale.setScalar(p[2]); }
      });
      // chaos
      this.cart.visible = !!w.cart;
      if (w.cart) this.cart.position.set(w.cart[0], 0, w.cart[1]);
      this.warnStripe.visible = w.chaos === 'Cart' && w.warn;
      if (this.warnStripe.visible) { this.warnStripe.position.set(6, 0.02, w.cpos[1]); this.warnStripe.material.opacity = 0.2 + 0.25 * Math.abs(Math.sin(performance.now() / 150)); }
      this.warnCircle.visible = w.chaos === 'Slick' && w.warn;
      if (this.warnCircle.visible) this.warnCircle.position.set(w.cpos[0], 0.02, w.cpos[1]);
      const dark = w.dark;
      const dim = w.chaos === 'Lights' && w.warn ? (Math.sin(performance.now() / 40) > 0 ? 0.6 : 1) : 1;
      this.hemi.intensity = dark ? 0.08 : 1.6 * dim;
      this.sun.intensity = dark ? 0.0 : 1.6 * dim;
      this.flash.intensity = dark ? 40 : 0;
      this.headPing.visible = !!w.ping;
      if (w.ping) { this.headPing.position.set(w.ping[0], 0, w.ping[1]); this.headPing.children[1].position.y = 1.1 + 0.15 * Math.sin(performance.now() / 120); }
    }
    for (const l of this.labels) l.visible = this.showLabels;

    this.updateEffects(dt);

    // camera follows the body a little; shakes on impacts
    if (b && this.camBase) {
      const tx = 6 + (b.p[0] - 6) * 0.18, tz = 4.7 + (b.p[1] - 4) * 0.12;
      this.camTarget.x += (tx - this.camTarget.x) * Math.min(1, dt * 2);
      this.camTarget.z += (tz - this.camTarget.z) * Math.min(1, dt * 2);
    }
    const shake = this.reducedMotion ? 0 : this.shake;
    this.camera.position.set(this.camBase.x + (this.camTarget.x - 6) + (Math.random() - 0.5) * shake, this.camBase.y + (Math.random() - 0.5) * shake,
      this.camBase.z + (this.camTarget.z - 4.7) + (Math.random() - 0.5) * shake);
    this.camera.lookAt(this.camTarget);
    this.shake = Math.max(0, this.shake - dt * 1.5);
    this.renderer.render(this.scene, this.camera);
  }

  // ================================================================ effects

  burst(x, y, h, color, n = 10, speed = 2) {
    if (this.reducedMotion) n = Math.min(n, 3);
    for (let i = 0; i < n; i++) {
      const m = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.05, 0.05), new THREE.MeshBasicMaterial({ color }));
      m.position.set(x, h, y);
      const a = Math.random() * Math.PI * 2;
      m.userData.v = new THREE.Vector3(Math.cos(a) * speed * Math.random(), 1.5 + Math.random() * speed, Math.sin(a) * speed * Math.random());
      m.userData.life = 0.7 + Math.random() * 0.4;
      this.scene.add(m);
      this.particles.push(m);
    }
  }

  floatText(x, y, text, color = '#fff') {
    const s = textSprite(text, { size: 44, color, bg: null, scale: 0.36 });
    s.position.set(x, 1.6, y);
    s.userData.life = 1.2;
    this.scene.add(s);
    this.floaters.push(s);
  }

  marker(x, y, color, text) {
    const g = new THREE.Group();
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.2, 0.3, 24), new THREE.MeshBasicMaterial({ color, transparent: true }));
    ring.rotation.x = -Math.PI / 2; ring.position.y = 0.03;
    const s = textSprite(text, { size: 34, scale: 0.22, bg: color });
    s.position.y = 1.0;
    g.add(ring, s);
    g.position.set(x, 0.92 > 0 ? 0 : 0, y);
    g.userData.life = 3;
    this.scene.add(g);
    this.markers.push(g);
  }

  updateEffects(dt) {
    for (let i = this.particles.length - 1; i >= 0; i--) {
      const p = this.particles[i];
      p.userData.v.y -= 9 * dt;
      p.position.addScaledVector(p.userData.v, dt);
      if (p.position.y < 0.03) { p.position.y = 0.03; p.userData.v.multiplyScalar(0.4); }
      p.userData.life -= dt;
      if (p.userData.life <= 0) { this.scene.remove(p); p.geometry.dispose(); this.particles.splice(i, 1); }
    }
    for (let i = this.floaters.length - 1; i >= 0; i--) {
      const s = this.floaters[i];
      s.position.y += dt * 0.6;
      s.userData.life -= dt;
      s.material.opacity = Math.min(1, s.userData.life * 2);
      if (s.userData.life <= 0) { this.scene.remove(s); this.floaters.splice(i, 1); }
    }
    for (let i = this.markers.length - 1; i >= 0; i--) {
      const m = this.markers[i];
      m.userData.life -= dt;
      m.children[0].scale.setScalar(1 + 0.3 * Math.sin(performance.now() / 120));
      if (m.userData.life <= 0) { this.scene.remove(m); this.markers.splice(i, 1); }
    }
  }

  /** World events from snapshots: particles, floating text, camera shake. */
  fx(e) {
    const [kind, x, y, , text] = e;
    switch (kind) {
      case 'Break': this.burst(x, y, 0.2, '#ffffff', 16, 2.5); this.floatText(x, y, 'CRASH!', '#ff5d5d'); this.shake = 0.12; break;
      case 'Spill': this.burst(x, y, 0.3, '#e65100', 18, 2); this.floatText(x, y, 'SPLASH!', '#ff8a65'); this.shake = 0.08; break;
      case 'Fall': this.burst(x, y, 0.1, '#d7ccc8', 10, 1.2); this.floatText(x, y, 'OOF!', '#ffd43b'); this.shake = 0.2; break;
      case 'Drop': this.burst(x, y, 0.1, '#bdbdbd', 4, 0.8); break;
      case 'Chop': this.burst(x, y, 1.0, '#8bc34a', 5, 1); this.floatText(x, y, 'chop', '#c5e1a5'); break;
      case 'ChopSlip': this.floatText(x, y, text || 'slip!', '#ffab91'); break;
      case 'TaskStep': this.burst(x, y, 1.2, '#ffd43b', 14, 1.6); this.floatText(x, y, 'STEP DONE!', '#7ddc6a'); break;
      case 'Delivered': this.burst(x, y, 1.2, '#7ddc6a', 30, 3); this.floatText(x, y, 'SERVED!', '#7ddc6a'); break;
      case 'WrongDelivery': this.floatText(x, y, 'WRONG CUSTOMER!', '#ff5d5d'); this.shake = 0.1; break;
      case 'CartHit': this.floatText(x, y, 'BONK!', '#ff922b'); this.shake = 0.3; break;
      case 'Tug': this.floatText(x, y, 'TUG OF WAR', '#ffd43b'); break;
      case 'Kick': if (text === 'hit') this.floatText(x, y, 'kick!', '#fff'); break;
      case 'Throw': this.floatText(x, y, 'yeet', '#fff'); break;
      case 'Absorb': this.burst(x, y, 1.0, '#a5d6a7', 6, 0.8); break;
      case 'Tip': this.burst(x, y, 1.1, '#9ccc65', 10, 1); break;
    }
  }
}
