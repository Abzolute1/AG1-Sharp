// The browser half of the 3D stage: three.js renders a pose off screen and the stage draws that picture into the
// film's 2D canvas. Built once per stage (meshes, lights, studio environment), then every frame sets everything that
// can change (matrices, opacity, camera, light rig) from the pose alone, so a frame never depends on an earlier one.
// Not used in Node (no document, no WebGL): there the stage draws its flat stand-in instead.
import { THREE, seeded } from './three.mjs';
import { W, H, isLight } from '../theme.mjs';
import { rng } from '../time.mjs';

const DEG = Math.PI / 180;
let RENDERER;          // one WebGL renderer for the page; null when WebGL is not available
const BUILT = new WeakMap();

function makeRenderer(quality) {
  if (RENDERER !== undefined) return RENDERER;
  try {
    const canvas = document.createElement('canvas');
    const r = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true, premultipliedAlpha: true, preserveDrawingBuffer: true, powerPreference: 'high-performance' });
    r.setPixelRatio(quality);
    r.setSize(W, H, false);
    r.outputColorSpace = THREE.SRGBColorSpace;
    r.toneMapping = THREE.NeutralToneMapping;
    r.shadowMap.enabled = true;
    r.shadowMap.type = THREE.PCFSoftShadowMap;
    r.setClearColor(0x000000, 0);
    RENDERER = r;
  } catch (error) {
    RENDERER = null;
    globalThis.__film3dError = String(error && error.message ? error.message : error);
  }
  return RENDERER;
}

// Textures drawn once with the kit's seeded generator: a radial fade (floor edge, contact shadow) and wood grain.
function radialTexture(inner = 0.25) {
  const c = document.createElement('canvas');
  c.width = c.height = 256;
  const g = c.getContext('2d');
  const grad = g.createRadialGradient(128, 128, 128 * inner, 128, 128, 128);
  grad.addColorStop(0, '#ffffff');
  grad.addColorStop(0.55, '#8a8a8a');
  grad.addColorStop(1, '#000000');
  g.fillStyle = grad;
  g.fillRect(0, 0, 256, 256);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.NoColorSpace;
  return t;
}
function grainTexture(seed) {
  const c = document.createElement('canvas');
  c.width = c.height = 512;
  const g = c.getContext('2d');
  const r = rng(seed);
  g.fillStyle = '#f2f2f2';
  g.fillRect(0, 0, 512, 512);
  // Long growth lines along x, gently waving, in bands of slightly different tone.
  for (let band = 0; band < 26; band++) {
    const y = r() * 512, hgt = 6 + r() * 30;
    g.fillStyle = `rgba(0, 0, 0, ${(0.012 + r() * 0.03).toFixed(3)})`;
    g.fillRect(0, y, 512, hgt);
  }
  for (let k = 0; k < 120; k++) {
    const y0 = r() * 512, amp = 2 + r() * 7, len = 160 + r() * 360, phase = r() * 6.3;
    g.strokeStyle = `rgba(60, 40, 20, ${(0.03 + r() * 0.08).toFixed(3)})`;
    g.lineWidth = 0.6 + r() * 1.8;
    g.beginPath();
    for (let x = -8; x <= 520; x += 8) {
      const y = y0 + amp * Math.sin(x / len * 6.28 + phase) + amp * 0.4 * Math.sin(x / 37 + phase * 2);
      if (x === -8) g.moveTo(x, y); else g.lineTo(x, y);
    }
    g.stroke();
  }
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(1.4, 1.4);
  return t;
}

function roundedRectShape(w, h, r) {
  const s = new THREE.Shape();
  const x = -w / 2, y = -h / 2;
  r = Math.min(r, w / 2, h / 2);
  s.moveTo(x + r, y);
  s.lineTo(x + w - r, y); s.quadraticCurveTo(x + w, y, x + w, y + r);
  s.lineTo(x + w, y + h - r); s.quadraticCurveTo(x + w, y + h, x + w - r, y + h);
  s.lineTo(x + r, y + h); s.quadraticCurveTo(x, y + h, x, y + h - r);
  s.lineTo(x, y + r); s.quadraticCurveTo(x, y, x + r, y);
  return s;
}
// Geometry for a shape (sizes in metres), centred as the shape's bounds say.
function geometryOf(shape) {
  if (shape.type === 'box') {
    const [w, h, d] = shape.size, r = shape.radius;
    const depth = Math.max(0.0002, d - 2 * r);
    const segs = r > 0.006 ? 4 : 2;
    const g = new THREE.ExtrudeGeometry(roundedRectShape(w, h, r), { depth, bevelEnabled: true, bevelThickness: r, bevelSize: r, bevelOffset: -r, bevelSegments: segs, curveSegments: segs });
    g.translate(0, 0, -depth / 2);
    return g;
  }
  if (shape.type === 'cylinder') {
    const g = new THREE.CylinderGeometry(shape.radius, shape.radius, shape.height, 64, 1);
    if (shape.axis === 'x') g.rotateZ(Math.PI / 2);
    if (shape.axis === 'z') g.rotateX(Math.PI / 2);
    return g;
  }
  if (shape.type === 'sphere') return new THREE.SphereGeometry(shape.radius, 64, 32);
  const s = new THREE.Shape(shape.points.map(([x, y]) => new THREE.Vector2(x, y)));
  const b = shape.bevel;
  const depth = Math.max(0.0002, shape.depth - 2 * b);
  const g = new THREE.ExtrudeGeometry(s, { depth, bevelEnabled: b > 0, bevelThickness: b, bevelSize: b, bevelOffset: -b, bevelSegments: 2, curveSegments: 12 });
  g.translate(0, 0, -depth / 2);
  return g;
}

// A soft studio around the stage for reflections: a grey room with three bright panels (softboxes).
function studioEnvironment(renderer, light) {
  const env = new THREE.Scene();
  const room = new THREE.Mesh(new THREE.BoxGeometry(12, 7, 12), new THREE.MeshBasicMaterial({ color: light ? 0x9c9c9c : 0x3a3d42, side: THREE.BackSide }));
  room.position.y = 3;
  env.add(room);
  const box = (w, h, x, y, z, k, ry = 0, rx = 0) => {
    const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({ color: new THREE.Color(k, k, k), side: THREE.DoubleSide }));
    m.position.set(x, y, z); m.rotation.set(rx, ry, 0); m.lookAt(0, 1, 0);
    env.add(m);
  };
  box(5, 3, 0, 6.4, 0, 3.2, 0, Math.PI / 2);   // overhead
  box(3, 4, -5.5, 3, 2.5, 4.5);                // key side
  box(1.2, 5, 5.5, 3, -1.5, 2.6);              // strip on the other side (metal highlights)
  box(4, 1.2, 0, 1.2, -5.8, 1.6);              // low back strip
  const pmrem = new THREE.PMREMGenerator(renderer);
  const target = pmrem.fromScene(env, 0.035);
  pmrem.dispose();
  env.traverse((o) => { if (o.isMesh) { o.geometry.dispose(); o.material.dispose(); } });
  return target.texture;
}

function build(S, renderer) {
  const light = isLight(S.pal);
  const scene = new THREE.Scene();
  scene.environment = studioEnvironment(renderer, light);
  scene.environmentIntensity = light ? 0.55 : 0.5;
  const camera = new THREE.PerspectiveCamera(30, W / H, 0.1, 100);
  camera.matrixAutoUpdate = false;

  const R = S.radius;
  const C = new THREE.Vector3(...S.centre);
  const hemi = new THREE.HemisphereLight(0xffffff, new THREE.Color(S.colours.floor), light ? 0.6 : 0.55);
  scene.add(hemi);
  const key = new THREE.SpotLight(0xfff3e6, light ? 3.0 : 4.2, 0, 0.5, 0.85, 0);
  key.castShadow = true;
  key.shadow.mapSize.set(2048, 2048);
  key.shadow.bias = -0.00025;
  key.shadow.normalBias = 0.012;
  key.shadow.intensity = light ? 0.75 : 0.9;
  scene.add(key, key.target);
  const rim = new THREE.DirectionalLight(0xdbe6ff, light ? 1.0 : 2.2);
  scene.add(rim, rim.target);
  const fill = new THREE.DirectionalLight(0xffffff, light ? 0.6 : 0.9);
  scene.add(fill, fill.target);

  const floorRadius = Math.max(4, R * 7);
  const fade = radialTexture(0.05);
  let floorMesh = null, gridLines = null;
  if (S.floor !== 'none') {
    floorMesh = new THREE.Mesh(new THREE.CircleGeometry(floorRadius, 128), new THREE.MeshStandardMaterial({ color: new THREE.Color(S.colours.floor), roughness: 0.94, metalness: 0, alphaMap: fade, transparent: true, depthWrite: false }));
    floorMesh.rotation.x = -Math.PI / 2;
    floorMesh.position.set(C.x, 0, C.z);
    floorMesh.receiveShadow = true;
    floorMesh.renderOrder = -2;
    scene.add(floorMesh);
  }
  if (S.floor === 'grid') {
    // Lines every 0.25 m, fading out with distance from the middle (vertex alpha).
    const step = 0.25, reach = Math.max(2, R * 4), pos = [], col = [];
    const gc = new THREE.Color(S.colours.grid);
    const a = (x, z) => Math.max(0, 1 - Math.hypot(x, z) / reach) ** 1.5;
    for (let k = -reach; k <= reach + 1e-9; k += step) {
      for (let u = -reach; u < reach - 1e-9; u += step / 2) {
        pos.push(C.x + k, 0.001, C.z + u, C.x + k, 0.001, C.z + u + step / 2);
        col.push(gc.r, gc.g, gc.b, a(k, u), gc.r, gc.g, gc.b, a(k, u + step / 2));
        pos.push(C.x + u, 0.001, C.z + k, C.x + u + step / 2, 0.001, C.z + k);
        col.push(gc.r, gc.g, gc.b, a(u, k), gc.r, gc.g, gc.b, a(u + step / 2, k));
      }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    g.setAttribute('color', new THREE.Float32BufferAttribute(col, 4));
    gridLines = new THREE.LineSegments(g, new THREE.LineBasicMaterial({ vertexColors: true, transparent: true, depthWrite: false }));
    gridLines.renderOrder = -1;
    scene.add(gridLines);
  }
  // A soft contact shadow under whatever stands on the floor.
  const contact = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.MeshBasicMaterial({ color: 0x000000, alphaMap: radialTexture(0.0), transparent: true, depthWrite: false }));
  contact.rotation.x = -Math.PI / 2;
  contact.renderOrder = -1;
  contact.matrixAutoUpdate = false;
  scene.add(contact);

  const grains = { light: grainTexture(11), dark: grainTexture(23) };
  const meshes = S.partNames.map(() => null);
  const pose0 = S.pose(0);
  pose0.parts.forEach((q, i) => {
    const m = q.material;
    const mat = new THREE.MeshPhysicalMaterial({
      color: new THREE.Color(m.color), roughness: m.roughness, metalness: m.metalness, clearcoat: m.clearcoat, clearcoatRoughness: 0.35,
      envMapIntensity: m.metalness > 0.5 ? 1.0 : 0.7,
    });
    if (m.grain) {
      const tex = grains[m.grain].clone();
      tex.needsUpdate = true;
      // Grain runs along the longer side of a part's big face.
      if (q.shape.type === 'box' && q.shape.size[1] > q.shape.size[0]) { tex.center.set(0.5, 0.5); tex.rotation = Math.PI / 2; }
      mat.map = tex;
    }
    const mesh = new THREE.Mesh(geometryOf(q.shape), mat);
    mesh.matrixAutoUpdate = false;
    mesh.castShadow = true;
    mesh.receiveShadow = true;
    mesh.userData.baseOpacity = m.opacity;
    scene.add(mesh);
    meshes[i] = mesh;
  });
  return { scene, camera, key, rim, fill, hemi, contact, meshes, C, R, light };
}

// Renders pose P of stage S; returns the WebGL canvas (1280 x 720 times the stage's quality), or null without WebGL.
export function renderWebGL(S, P) {
  const renderer = makeRenderer(S.quality);
  if (!renderer) return null;
  let B = BUILT.get(S);
  if (B === undefined) {
    try { B = seeded(() => build(S, renderer)); }
    catch (error) { B = null; globalThis.__film3dError = String(error && error.stack ? error.stack : error); }
    BUILT.set(S, B);
  }
  if (!B) return null;
  seeded(() => {
    // Camera: exactly the pose's matrices.
    const cam = B.camera;
    cam.matrix.copy(P.camera.world);
    cam.matrixWorld.copy(P.camera.world);
    cam.matrixWorldInverse.copy(P.camera.view);
    cam.projectionMatrix.copy(P.camera.proj);
    cam.projectionMatrixInverse.copy(P.camera.proj).invert();
    cam.near = P.camera.near; cam.far = P.camera.far;
    // The light rig turns with the camera, as in a studio where the object turns: key from the front left and
    // above, rim from behind, a low fill from the right.
    const yaw = P.camera.yaw * DEG, { C, R } = B;
    const at = (yawOff, elev, dist) => new THREE.Vector3(
      C.x + dist * Math.cos(elev * DEG) * Math.sin(yaw + yawOff * DEG), C.y + dist * Math.sin(elev * DEG), C.z + dist * Math.cos(elev * DEG) * Math.cos(yaw + yawOff * DEG));
    const keyDist = R * 4 + 2;
    B.key.position.copy(at(-30, 48, keyDist));
    B.key.target.position.copy(C);
    B.key.angle = Math.min(1.2, Math.atan((R * 2.4) / keyDist));
    B.key.shadow.camera.near = Math.max(0.05, keyDist - R * 3);
    B.key.shadow.camera.far = keyDist + R * 6;
    B.rim.position.copy(at(165, 38, keyDist)); B.rim.target.position.copy(C);
    B.fill.position.copy(at(62, 14, keyDist)); B.fill.target.position.copy(C);
    // Parts.
    let fx0 = Infinity, fz0 = Infinity, fx1 = -Infinity, fz1 = -Infinity, ground = 0;
    P.parts.forEach((q, i) => {
      const mesh = B.meshes[i];
      const o = Math.max(0, Math.min(1, q.opacity));
      mesh.visible = o > 0.002;
      mesh.matrix.copy(q.world);
      const base = mesh.userData.baseOpacity;
      mesh.material.opacity = o * base;
      const see = o * base < 0.999;
      // A material's program depends on whether it is see-through: tell three.js when that changes.
      if (mesh.material.transparent !== see) { mesh.material.transparent = see; mesh.material.needsUpdate = true; }
      mesh.material.depthWrite = o > 0.5 && base > 0.9;
      mesh.castShadow = o > 0.35 && base > 0.6;
      if (mesh.visible) {
        let low = Infinity;
        for (const c of q.corners) low = Math.min(low, c.y);
        if (low < 0.04) {
          for (const c of q.corners) { fx0 = Math.min(fx0, c.x); fx1 = Math.max(fx1, c.x); fz0 = Math.min(fz0, c.z); fz1 = Math.max(fz1, c.z); }
          ground = Math.max(ground, o * (1 - low / 0.04));
        }
      }
    });
    const ct = B.contact;
    ct.visible = ground > 0.01;
    if (ct.visible) {
      const sx = (fx1 - fx0) * 1.35 + 0.08, sz = (fz1 - fz0) * 1.35 + 0.08;
      ct.matrix.compose(new THREE.Vector3((fx0 + fx1) / 2, 0.0015, (fz0 + fz1) / 2), new THREE.Quaternion().setFromEuler(new THREE.Euler(-Math.PI / 2, 0, 0)), new THREE.Vector3(sx, sz, 1));
      ct.material.opacity = (B.light ? 0.32 : 0.55) * ground;
    }
    renderer.render(B.scene, cam);
  });
  return renderer.domElement;
}
