// The shared body: a cartoon chef animated procedurally from the server's body state.
// Local frame of the root: +x = facing, +z = right side, +y = up.
import * as THREE from 'three';
import { mat, mergeStatic, outline, Segment, Spring, tex } from './gfx.js';

const SKIN = '#f6c4a0';
const JACKET = '#fbfaf5';
const AUTO = '#a3a8b4';
const V = (x = 0, y = 0, z = 0) => new THREE.Vector3(x, y, z);
const tmp = V(), tmp2 = V();

const ARM_UP = 0.34, ARM_LO = 0.34, LEG_UP = 0.31, LEG_LO = 0.3;

/** Two-bone IK: returns the middle joint. Stretches (rubber limbs) when the target is out of reach. */
function solveIK(a, t, l1, l2, pole, out) {
  const d = tmp.subVectors(t, a);
  const dist = d.length();
  if (dist < 1e-4) return out.copy(a).add(pole.clone().setLength(l1));
  d.multiplyScalar(1 / dist);
  if (dist >= l1 + l2 - 1e-3) return out.copy(a).addScaledVector(d, dist * l1 / (l1 + l2));
  const a1 = (l1 * l1 - l2 * l2 + dist * dist) / (2 * dist);
  const h = Math.sqrt(Math.max(0, l1 * l1 - a1 * a1));
  const p = tmp2.copy(pole).addScaledVector(d, -pole.dot(d));
  if (p.lengthSq() < 1e-6) p.set(0, -1, 0);
  p.normalize();
  return out.copy(a).addScaledVector(d, a1).addScaledVector(p, h);
}

function torsoGeometry() {
  // Pear-shaped body, widest at the belly.
  const pts = [];
  const prof = [[0.0, 0.0], [0.2, 0.02], [0.27, 0.1], [0.3, 0.22], [0.29, 0.36], [0.25, 0.5], [0.2, 0.58], [0.12, 0.63], [0.0, 0.65]];
  for (const [r, y] of prof) pts.push(new THREE.Vector2(r, y));
  const g = new THREE.LatheGeometry(new THREE.SplineCurve(pts).getPoints(24), 28);
  g.computeVertexNormals();
  return g;
}

export class Chef {
  constructor(scene) {
    this.scene = scene;
    this.root = new THREE.Group();
    scene.add(this.root);
    this.limbMat = [0, 1, 2, 3].map(() => mat(AUTO).clone());
    this.apronMat = mat(AUTO).clone();
    this.bandMat = mat(AUTO).clone();
    this.limbMat.forEach((m) => { m.roughness = 0.7; });
    this.apronMat.roughness = 0.8;
    const skin = mat(SKIN, { rough: 0.55 });
    const white = mat(JACKET, { rough: 0.7 });
    const dark = mat('#2a1d2e', { rough: 0.4 });

    // contact shadow (always readable, even in dim light)
    this.blob = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.MeshBasicMaterial({ map: tex.blob(), transparent: true, depthWrite: false }));
    this.blob.rotation.x = -Math.PI / 2;
    this.blob.renderOrder = 1;
    scene.add(this.blob);

    this.pelvis = new THREE.Group();
    this.root.add(this.pelvis);
    this.torso = new THREE.Mesh(torsoGeometry(), white);
    this.torso.castShadow = true;
    outline(this.torso, 1.05);
    this.pelvis.add(this.torso);
    // apron: a front shell in the torso owner's colour
    const apron = new THREE.Mesh(new THREE.CylinderGeometry(0.305, 0.31, 0.36, 24, 1, true, -Math.PI * 0.32 + Math.PI / 2, Math.PI * 0.64), this.apronMat);
    apron.position.y = 0.2;
    this.pelvis.add(apron);
    const pocket = new THREE.Mesh(new THREE.BoxGeometry(0.02, 0.08, 0.16), mat('#ffffff', { rough: 0.9 }));
    pocket.position.set(0.31, 0.17, 0);
    this.pelvis.add(pocket);
    for (let i = 0; i < 2; i++) for (const s of [-1, 1]) {
      const b = new THREE.Mesh(new THREE.SphereGeometry(0.018, 8, 6), mat('#c9a227', { rough: 0.3, metal: 0.6 }));
      b.position.set(0.24 - i * 0.05, 0.43 + i * 0.07, s * 0.07);
      this.pelvis.add(b);
    }
    const belt = new THREE.Mesh(new THREE.TorusGeometry(0.29, 0.02, 6, 28), dark);
    belt.rotation.x = Math.PI / 2; belt.position.y = 0.1; belt.scale.set(1.02, 1.02, 1);
    this.pelvis.add(belt);

    this.shoulders = [V(0.04, 0.5, -0.25), V(0.04, 0.5, 0.25)];
    this.hips = [V(0, 0.04, -0.13), V(0, 0.04, 0.13)];

    // neck + head
    this.neck = new THREE.Group();
    this.neck.position.y = 0.62;
    this.pelvis.add(this.neck);
    this.head = new THREE.Group();
    this.head.position.y = 0.2;
    this.neck.add(this.head);
    const skull = new THREE.Mesh(new THREE.SphereGeometry(0.23, 28, 20), skin);
    skull.castShadow = true;
    outline(skull, 1.05);
    this.head.add(skull);
    for (const s of [-1, 1]) {
      const ear = new THREE.Mesh(new THREE.SphereGeometry(0.055, 12, 8), skin);
      ear.position.set(-0.01, 0, s * 0.225); ear.scale.set(0.7, 1, 0.5);
      this.head.add(ear);
      const cheek = new THREE.Mesh(new THREE.SphereGeometry(0.04, 12, 8), mat('#ff9a9a', { rough: 0.9 }));
      cheek.position.set(0.19, -0.06, s * 0.12); cheek.scale.set(0.3, 0.7, 1);
      this.head.add(cheek);
    }
    const nose = new THREE.Mesh(new THREE.SphereGeometry(0.05, 14, 10), mat('#f0a882', { rough: 0.5 }));
    nose.position.set(0.23, -0.01, 0); nose.scale.set(1, 0.9, 1);
    this.head.add(nose);
    const stache = new THREE.Group();
    for (const s of [-1, 1]) {
      const m = new THREE.Mesh(new THREE.CapsuleGeometry(0.022, 0.07, 4, 8), mat('#5b3a29', { rough: 0.8 }));
      m.rotation.x = Math.PI / 2 + s * 0.5; m.position.set(0.215, -0.06, s * 0.045);
      stache.add(m);
    }
    this.head.add(stache);

    // eyes: white + pupil, with lids for blinking and "X" for dizzy
    this.eyes = [-1, 1].map((s) => {
      const g = new THREE.Group();
      g.position.set(0.17, 0.07, s * 0.085);
      const white = new THREE.Mesh(new THREE.SphereGeometry(0.058, 16, 12), mat('#ffffff', { rough: 0.2 }));
      white.scale.set(0.6, 1.1, 0.9);
      const pupil = new THREE.Mesh(new THREE.SphereGeometry(0.027, 12, 10), mat('#1b1320', { rough: 0.2 }));
      pupil.position.set(0.035, 0, 0);
      const shine = new THREE.Mesh(new THREE.SphereGeometry(0.008, 6, 6), new THREE.MeshBasicMaterial({ color: '#ffffff' }));
      shine.position.set(0.024, 0.012, 0.008); pupil.add(shine);
      const x = new THREE.Group();
      for (const r of [0.8, -0.8]) { const bar = new THREE.Mesh(new THREE.BoxGeometry(0.01, 0.07, 0.014), dark); bar.rotation.x = r; x.add(bar); }
      x.position.x = 0.04; x.visible = false;
      g.add(white, pupil, x);
      this.head.add(g);
      const brow = new THREE.Mesh(new THREE.CapsuleGeometry(0.012, 0.06, 4, 6), mat('#5b3a29'));
      brow.rotation.x = Math.PI / 2;
      brow.position.set(0.2, 0.15, s * 0.085);
      this.head.add(brow);
      return { g, pupil, x, brow, s };
    });
    // mouths: smile arc and "O"
    this.smile = new THREE.Mesh(new THREE.TorusGeometry(0.05, 0.012, 6, 16, Math.PI), dark);
    this.smile.position.set(0.205, -0.1, 0);
    this.smile.rotation.set(0, Math.PI / 2, Math.PI);
    this.oMouth = new THREE.Mesh(new THREE.SphereGeometry(0.032, 12, 10), mat('#7a2030'));
    this.oMouth.position.set(0.205, -0.11, 0); this.oMouth.scale.set(0.5, 1.2, 1);
    this.head.add(this.smile, this.oMouth);

    // chef's hat: band in the Head owner's colour, puffy top
    this.hat = new THREE.Group();
    this.hat.position.set(-0.02, 0.17, 0);
    this.head.add(this.hat);
    const band = new THREE.Mesh(new THREE.CylinderGeometry(0.19, 0.2, 0.1, 24), this.bandMat);
    const hatParts = new THREE.Group();
    band.position.y = 0.04; hatParts.add(band);
    outline(band, 1.06);
    const puffMat = mat('#ffffff', { rough: 0.85 });
    for (const [x, y, z, r] of [[0, 0.17, 0, 0.17], [0.09, 0.15, 0.08, 0.12], [-0.09, 0.15, 0.08, 0.12], [0.09, 0.15, -0.08, 0.12], [-0.09, 0.15, -0.08, 0.12], [0, 0.26, 0, 0.13]]) {
      const p = new THREE.Mesh(new THREE.SphereGeometry(r, 16, 12), puffMat);
      p.position.set(x, y, z); p.castShadow = true;
      outline(p, 1.05);
      hatParts.add(p);
    }
    mergeStatic(hatParts, this.hat);

    // dizzy stars + sweat drop
    this.stars = new THREE.Group();
    for (let i = 0; i < 3; i++) {
      const s = new THREE.Mesh(new THREE.OctahedronGeometry(0.045), new THREE.MeshBasicMaterial({ color: '#ffd43b' }));
      s.userData.a = i * Math.PI * 2 / 3;
      this.stars.add(s);
    }
    this.stars.visible = false;
    scene.add(this.stars);
    this.sweat = new THREE.Mesh(new THREE.SphereGeometry(0.03, 10, 8), mat('#7fd3ff', { rough: 0.1 }));
    this.sweat.scale.set(1, 1.5, 1);
    this.sweat.position.set(0.1, 0.17, 0.2);
    this.head.add(this.sweat);

    // limbs live in world space (driven by IK)
    this.arms = [0, 1].map((i) => {
      const upper = new Segment(0.058, 0.05, this.limbMat[i]);
      const lower = new Segment(0.05, 0.044, this.limbMat[i]);
      const elbow = new THREE.Mesh(new THREE.SphereGeometry(0.05, 12, 10), this.limbMat[i]);
      const shoulder = new THREE.Mesh(new THREE.SphereGeometry(0.075, 14, 10), this.limbMat[i]);
      const hand = new THREE.Group();
      const palm = new THREE.Mesh(new THREE.SphereGeometry(0.072, 14, 12), mat('#ffffff', { rough: 0.6 }));
      palm.scale.set(1.1, 0.85, 1);
      outline(palm, 1.1);
      const thumb = new THREE.Mesh(new THREE.SphereGeometry(0.03, 10, 8), mat('#ffffff', { rough: 0.6 }));
      thumb.position.set(0.03, 0.03, i === 0 ? 0.05 : -0.05);
      const cuff = new THREE.Mesh(new THREE.TorusGeometry(0.052, 0.018, 6, 16), this.limbMat[i]);
      cuff.rotation.y = Math.PI / 2; cuff.position.x = -0.06;
      hand.add(palm, thumb, cuff);
      for (const m of [elbow, shoulder, palm]) m.castShadow = true;
      this.scene.add(upper.mesh, lower.mesh, elbow, shoulder, hand);
      return { upper, lower, elbow, shoulder, hand, palm, thumb, grip: new Spring(200, 20, 0) };
    });
    this.legs = [2, 3].map((c) => {
      const upper = new Segment(0.075, 0.062, this.limbMat[c]);
      const lower = new Segment(0.062, 0.052, this.limbMat[c]);
      const knee = new THREE.Mesh(new THREE.SphereGeometry(0.062, 12, 10), this.limbMat[c]);
      const shoe = new THREE.Group();
      const sole = new THREE.Mesh(new THREE.CapsuleGeometry(0.065, 0.13, 4, 10), mat('#4e342e', { rough: 0.5 }));
      sole.rotation.z = Math.PI / 2; sole.scale.set(1, 1, 1.05); sole.position.set(0.05, 0.02, 0);
      outline(sole, 1.08);
      const toe = new THREE.Mesh(new THREE.SphereGeometry(0.045, 10, 8), this.limbMat[c]);
      toe.position.set(0.14, 0.03, 0); toe.scale.set(0.6, 0.6, 1);
      shoe.add(sole, toe);
      sole.castShadow = knee.castShadow = true;
      this.scene.add(upper.mesh, lower.mesh, knee, shoe);
      return { upper, lower, knee, shoe };
    });

    // animation state
    this.lean = new Spring(70, 9);
    this.roll = new Spring(70, 9);
    this.fall = new Spring(45, 7);
    this.squash = new Spring(260, 12);
    this.hop = new Spring(120, 10);
    this.headLag = new Spring(90, 8);
    this.hatFlop = new Spring(60, 5);
    this.hatSide = new Spring(60, 5);
    this.prevVel = V();
    this.prevFall = false;
    this.blinkT = 2;
    this.blink = 0;
    this.happyT = 0;
    this.shockT = 0;
    this.time = 0;
    this.highlight = [false, false, false, false, false, false];
  }

  setColors(colors, highlight) {
    const c = (i) => colors[i] || AUTO;
    for (let i = 0; i < 4; i++) this.limbMat[i].color.set(c(i));
    this.bandMat.color.set(c(4));
    this.apronMat.color.set(c(5));
    this.highlight = highlight;
  }

  react(kind) {
    if (kind === 'happy') { this.happyT = 1.4; this.hop.kick(2.2); }
    if (kind === 'shock') { this.shockT = 1.2; this.squash.kick(-2.5); }
    if (kind === 'hit') { this.shockT = 1.0; this.squash.kick(-4); }
  }

  setVisible(on) {
    if (this.visible === on) return;
    this.visible = on;
    this.root.visible = this.blob.visible = on;
    for (const a of this.arms) for (const m of [a.upper.mesh, a.lower.mesh, a.elbow, a.shoulder, a.hand]) m.visible = on;
    for (const l of this.legs) for (const m of [l.upper.mesh, l.lower.mesh, l.knee, l.shoe]) m.visible = on;
    if (!on) this.stars.visible = false;
  }

  /**
   * b: interpolated body state from the server, or a synthetic one (home screen).
   * env: { counterH, overCounter(x, y), held: [objOrNull, objOrNull], dt }
   */
  update(b, env) {
    const dt = env.dt;
    this.time += dt;
    const t = this.time;
    const f = b.f;
    const fwd = V(Math.cos(f), 0, Math.sin(f));
    const right = V(-Math.sin(f), 0, Math.cos(f));
    const vel = V(b.v[0], 0, b.v[1]);
    const speed = vel.length();
    const acc = vel.clone().sub(this.prevVel).multiplyScalar(1 / Math.max(dt, 1e-3));
    this.prevVel.copy(vel);
    const bal = Math.max(0, Math.min(1, b.bal));

    // ---------------------------------------------------------------- root and pelvis
    this.root.position.set(b.p[0], 0, b.p[1]);
    this.root.rotation.y = -f;

    if (b.fall && !this.prevFall) { this.squash.kick(-5); this.shockT = 0; }
    if (!b.fall && this.prevFall) this.hop.kick(1.5);
    this.prevFall = b.fall;
    const fallAmt = this.fall.step(b.fall ? 1 : 0, dt);

    const feetDist = Math.hypot(b.ft[0][0] - b.ft[1][0], b.ft[0][1] - b.ft[1][1]);
    const spread = Math.max(0, feetDist - 0.26);
    const legLen = LEG_UP + LEG_LO;
    let hipY = Math.min(0.58, Math.sqrt(Math.max(0.05, legLen * legLen - (spread / 2) ** 2)) - 0.03);
    hipY -= (b.cr || 0) * 0.17 + (b.br ? 0.05 : 0);
    const amp = Math.min(1, speed / 1.5);
    const bob = Math.abs(Math.cos(b.st || 0)) * 0.045 * amp;
    const hop = Math.max(0, this.hop.step(0, dt)) * 0.12;
    const pelvisY = THREE.MathUtils.lerp(hipY + bob + hop, 0.24, Math.min(1, Math.max(0, fallAmt)));
    this.pelvis.position.set(0, pelvisY, 0);

    // lean into motion with spring overshoot; wobble when balance is low or doing the splits
    const vF = vel.dot(fwd), vS = vel.dot(right);
    const aF = acc.dot(fwd), aS = acc.dot(right);
    const wob = (1 - bal) * 0.32 * Math.sin(t * 9.5) + (b.sp ? 0.18 * Math.sin(t * 17) : 0) + (b.lp ? 0.1 * Math.sin(t * 9) : 0);
    const leanT = -vF * 0.1 - THREE.MathUtils.clamp(aF, -8, 8) * 0.012 - (b.cr || 0) * 0.35 - (b.br ? 0.1 : 0);
    const rollT = vS * 0.1 + THREE.MathUtils.clamp(aS, -8, 8) * 0.012 + wob;
    const lean = this.lean.step(leanT, dt);
    const roll = this.roll.step(rollT, dt);
    this.pelvis.rotation.set(roll, 0, THREE.MathUtils.lerp(lean, -1.5, Math.min(1.15, fallAmt)), 'YXZ');
    const sq = this.squash.step(0, dt);
    const breathe = Math.sin(t * 2.2) * 0.012;
    this.torso.scale.set(1 - sq * 0.4, 1 + sq + breathe, 1 - sq * 0.4);

    // ---------------------------------------------------------------- head and face
    const rel = THREE.MathUtils.clamp(Math.atan2(Math.sin(b.h - f), Math.cos(b.h - f)), -2.2, 2.2);
    const nod = this.headLag.step(-lean * 0.6 + (fallAmt > 0.5 ? 0.3 : 0), dt);
    this.neck.rotation.set(-roll * 0.5, -rel, nod * 0.5, 'YXZ');
    this.head.position.y = 0.2 + sq * 0.1;
    this.hat.rotation.z = this.hatFlop.step(-lean * 1.2 - aF * 0.02, dt) * 0.6 + 0.05;
    this.hat.rotation.x = this.hatSide.step(roll * 1.4 + aS * 0.02, dt) * 0.6;

    this.blinkT -= dt;
    if (this.blinkT < 0) { this.blink = 0.15; this.blinkT = 2 + Math.random() * 3.5; }
    this.blink = Math.max(0, this.blink - dt);
    this.happyT = Math.max(0, this.happyT - dt);
    this.shockT = Math.max(0, this.shockT - dt);
    const worried = bal < 0.45 || b.sp || this.shockT > 0;
    const dizzy = fallAmt > 0.6;
    const happy = this.happyT > 0 && !worried && !dizzy;
    for (const e of this.eyes) {
      const open = this.blink > 0 ? 0.12 : happy ? 0.35 : worried ? 1.25 : 1;
      e.g.scale.set(1, open, worried ? 1.15 : 1);
      e.pupil.visible = !dizzy;
      e.x.visible = dizzy;
      e.pupil.position.y = Math.sin(t * 0.7 + e.s) * 0.006;
      e.pupil.position.z = Math.sin(t * 0.5) * 0.008 + (worried ? Math.sin(t * 20) * 0.006 : 0);
      e.brow.position.y = worried ? 0.17 : happy ? 0.165 : 0.15;
      e.brow.rotation.y = worried ? e.s * 0.45 : happy ? -e.s * 0.15 : 0;
    }
    this.smile.visible = !worried && !dizzy;
    this.smile.scale.setScalar(happy ? 1.35 : 1);
    this.oMouth.visible = worried || dizzy;
    this.oMouth.scale.set(0.5, worried ? 1.2 + Math.sin(t * 12) * 0.2 : 0.8, 1);
    this.sweat.visible = bal < 0.4 && !dizzy;
    if (this.sweat.visible) this.sweat.position.y = 0.17 - ((t * 0.6) % 1) * 0.2;

    this.root.updateMatrixWorld(true);

    // dizzy stars orbit the head
    this.stars.visible = dizzy;
    if (dizzy) {
      const hp = this.head.getWorldPosition(V());
      this.stars.children.forEach((s) => {
        const a = s.userData.a + t * 4;
        s.position.set(hp.x + Math.cos(a) * 0.3, hp.y + 0.28 + Math.sin(a * 2) * 0.04, hp.z + Math.sin(a) * 0.3);
        s.rotation.y = t * 6;
      });
    }

    // ---------------------------------------------------------------- arms (IK to the server's hand positions)
    const H = env.counterH;
        for (let i = 0; i < 2; i++) {
      const a = this.arms[i];
      const h = b.hd[i];
      const sh = this.pelvis.localToWorld(this.shoulders[i].clone());
      let hy;
      if (h.length > 5 && h[5] !== undefined) hy = h[5]; // explicit height (demo)
      else if (fallAmt > 0.5) hy = 0.12;
      else if (env.overCounter(h[0], h[1])) hy = H + 0.09;
      else if (h[2] >= 0) hy = 1.02; // carried objects ride at 1.1 m
      else {
        // relaxed hands hang low; reaching hands rise toward counter height
        const hz = Math.hypot(h[0] - sh.x, h[1] - sh.z);
        hy = THREE.MathUtils.lerp(0.6, 0.98, THREE.MathUtils.clamp((hz - 0.2) / 0.5, 0, 1)) + (h[4] ? 0.1 : 0) + (this.pelvis.position.y - 0.55);
      }
      // low balance: hands flail a little
      const flail = (1 - bal) * 0.08;
      const target = V(h[0] + Math.sin(t * 13 + i) * flail, hy + Math.cos(t * 11 + i) * flail, h[1]);
      const side = i === 0 ? -1 : 1;
      const pole = V().addScaledVector(right, side * 0.7).addScaledVector(fwd, -0.6).add(V(0, -0.7, 0));
      const elbow = solveIK(sh, target, ARM_UP, ARM_LO, pole, V());
      a.upper.set(sh, elbow);
      a.lower.set(elbow, target);
      a.elbow.position.copy(elbow);
      a.shoulder.position.copy(sh);
      a.hand.position.copy(target);
      const dir = V().subVectors(target, elbow).normalize();
      a.hand.quaternion.setFromUnitVectors(V(1, 0, 0), dir);
      const g = a.grip.step(h[2] >= 0 || h[3] ? 1 : 0, dt);
      a.palm.scale.set(1.1 - g * 0.15, 0.85 + g * 0.1, 1 - g * 0.1);
      a.thumb.position.x = 0.03 + g * 0.02;
      const hl = this.highlight[i];
      this.limbMat[i].emissive.set(hl ? '#ffb547' : '#000000');
      this.limbMat[i].emissiveIntensity = hl ? 0.12 + 0.06 * Math.sin(t * 4) : 0;
    }

    // ---------------------------------------------------------------- legs (IK to the server's feet)
    for (let i = 0; i < 2; i++) {
      const l = this.legs[i];
      const ft = b.ft[i];
      const hip = this.pelvis.localToWorld(this.hips[i].clone());
      const foot = V(ft[0], 0.075 + (ft[2] || 0) * 1.1, ft[1]);
      if (fallAmt > 0.5) foot.y = 0.08;
      const pole = V().addScaledVector(fwd, 1).addScaledVector(right, (i === 0 ? -1 : 1) * 0.25);
      const knee = solveIK(hip, foot, LEG_UP, LEG_LO, pole, V());
      l.upper.set(hip, knee);
      l.lower.set(knee, foot);
      l.knee.position.copy(knee);
      l.shoe.position.set(foot.x, foot.y - 0.055, foot.z);
      l.shoe.rotation.set(0, -f, (ft[2] || 0) * -2.2);
      const hl = this.highlight[i + 2];
      this.limbMat[i + 2].emissive.set(hl ? '#ffb547' : '#000000');
      this.limbMat[i + 2].emissiveIntensity = hl ? 0.12 + 0.06 * Math.sin(t * 4) : 0;
    }
    this.bandMat.emissive.set(this.highlight[4] ? '#ffb547' : '#000000');
    this.bandMat.emissiveIntensity = this.highlight[4] ? 0.15 : 0;
    this.apronMat.emissive.set(this.highlight[5] ? '#ffb547' : '#000000');
    this.apronMat.emissiveIntensity = this.highlight[5] ? 0.12 : 0;

    const blobS = 0.9 + fallAmt * 0.6 + spread * 0.5;
    this.blob.position.set(b.p[0] + fwd.x * fallAmt * 0.4, 0.012, b.p[1] + fwd.z * fallAmt * 0.4);
    this.blob.scale.set(blobS, blobS, 1);
  }

  /** Synthetic state for the title screen: the chef idles, looks around and waves. */
  demoState(t, p = [6, 5.6]) {
    const f = Math.PI / 2 + Math.sin(t * 0.4) * 0.25;
    const fx = Math.cos(f), fy = Math.sin(f);
    const sh = (s) => [p[0] + -fy * 0.26 * s + fx * 0.05, p[1] + fx * 0.26 * s + fy * 0.05];
    const l = sh(-1), r = sh(1);
    const wave = Math.sin(t * 7) * 0.12;
    return {
      p, v: [0, 0], f, h: f + Math.sin(t * 0.9) * 0.6, bal: 1, fall: false, cr: 0, br: false, sp: false, lp: false, st: 0,
      hd: [[l[0] + fx * 0.15 - (-fy) * 0.12, l[1] + fy * 0.15 - fx * 0.12, -1, false, false, 0.62],
        [r[0] + fx * 0.1 + (-fy) * (0.2 + wave), r[1] + fy * 0.1 + fx * (0.2 + wave), -1, false, true, 1.45 + Math.abs(wave)]],
      ft: [[p[0] + fy * 0.14, p[1] - fx * 0.14, 0], [p[0] - fy * 0.14, p[1] + fx * 0.14, 0]],
    };
  }
}
