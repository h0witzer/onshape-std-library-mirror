// reference.mjs — OpenSCAD renders as the parity reference: volume, bounding box and a planar-face
// inventory, plus the comparison of that inventory against the faces Onshape reports.
//
// A volume check cannot see a feature that landed on the wrong side of a symmetric part (two
// pockets on one side weigh the same as one on each). Matching every planar face of the OpenSCAD
// render against every planar face of the Onshape body, by normal, plane offset and extent, can.
//
// Rendering needs the development snapshot (`roof()` is experimental, hence `--enable=roof`) with
// BOSL2 in OpenSCAD's default library folder, and the QuackWorks sources; see the README.
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdtempSync, rmSync, existsSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

export const OPENSCAD = process.env.OPENSCAD ?? join(process.env.LOCALAPPDATA ?? '', 'Programs', 'OpenSCAD-Nightly', 'openscad.com');
export const QUACKWORKS = process.env.QUACKWORKS ?? 'C:/Github/QuackWorks';

export const openscadAvailable = () => existsSync(OPENSCAD);

/** Triangles of an STL file, binary or ASCII, as [[x,y,z],[x,y,z],[x,y,z]] in millimetres. */
export function readStl(path) {
  const buf = readFileSync(path);
  const triangles = [];
  if (buf.toString('latin1', 0, 5) === 'solid' && buf.toString('latin1', 0, 400).includes('facet')) {
    const numbers = buf.toString().match(/vertex\s+([-\d.eE+]+)\s+([-\d.eE+]+)\s+([-\d.eE+]+)/g).map((l) => l.split(/\s+/).slice(1).map(Number));
    for (let i = 0; i < numbers.length; i += 3) triangles.push([numbers[i], numbers[i + 1], numbers[i + 2]]);
  } else {
    const count = buf.readUInt32LE(80);
    for (let i = 0; i < count; i += 1) {
      const at = 84 + i * 50 + 12;
      const vertex = (k) => [buf.readFloatLE(at + k * 12), buf.readFloatLE(at + k * 12 + 4), buf.readFloatLE(at + k * 12 + 8)];
      triangles.push([vertex(0), vertex(1), vertex(2)]);
    }
  }
  return triangles;
}

/** Volume (mm^3) and bounding box (mm) of a triangle soup. */
export function measureTriangles(triangles) {
  let volume = 0;
  const min = [Infinity, Infinity, Infinity];
  const max = [-Infinity, -Infinity, -Infinity];
  for (const [a, b, c] of triangles) {
    volume += (a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0]) + a[2] * (b[0] * c[1] - b[1] * c[0])) / 6;
    for (const p of [a, b, c]) for (let k = 0; k < 3; k += 1) { min[k] = Math.min(min[k], p[k]); max[k] = Math.max(max[k], p[k]); }
  }
  return { triangles: triangles.length, volume: Math.abs(volume), min, max };
}

/**
 * Planar faces of a triangle soup: triangles grouped by plane (normal and offset), each group with
 * its area and bounding box. Coplanar regions merge into one entry, which is what the comparison
 * wants, since Onshape's separate coplanar faces are merged the same way before matching.
 */
export function faceInventory(triangles, { minArea = 1 } = {}) {
  const groups = new Map();
  const key = (v) => (Math.abs(v) < 0.005 ? 0 : v).toFixed(2);
  for (const [a, b, c] of triangles) {
    const ab = [b[0] - a[0], b[1] - a[1], b[2] - a[2]];
    const ac = [c[0] - a[0], c[1] - a[1], c[2] - a[2]];
    const cross = [ab[1] * ac[2] - ab[2] * ac[1], ab[2] * ac[0] - ab[0] * ac[2], ab[0] * ac[1] - ab[1] * ac[0]];
    const length = Math.hypot(...cross);
    if (length < 1e-9) continue;
    const n = cross.map((v) => v / length);
    const d = n[0] * a[0] + n[1] * a[1] + n[2] * a[2];
    addFace(groups, key, { n, d, area: length / 2, min: [...a], max: [...a] }, [a, b, c]);
  }
  return [...groups.values()].filter((g) => g.area >= minArea);
}

function addFace(groups, key, face, points) {
  const k = `${key(face.n[0])},${key(face.n[1])},${key(face.n[2])}|${key(face.d)}`;
  if (!groups.has(k)) groups.set(k, { n: face.n, d: face.d, area: 0, min: [Infinity, Infinity, Infinity], max: [-Infinity, -Infinity, -Infinity] });
  const g = groups.get(k);
  g.area += face.area;
  for (const p of points) for (let j = 0; j < 3; j += 1) { g.min[j] = Math.min(g.min[j], p[j]); g.max[j] = Math.max(g.max[j], p[j]); }
}

/** Group Onshape's per-face records ({ n, d, area, min, max }) by plane the same way. */
export function mergeCoplanar(faces, { minArea = 1 } = {}) {
  const groups = new Map();
  const key = (v) => (Math.abs(v) < 0.005 ? 0 : v).toFixed(2);
  for (const f of faces) addFace(groups, key, f, [f.min, f.max]);
  return [...groups.values()].filter((g) => g.area >= minArea);
}

/**
 * Render a module of a QuackWorks file. `include` is the path under the QuackWorks checkout,
 * `assignments` override the file's top-level variables (the including file wins), `call` is the
 * statement to render. Returns { triangles, volume, min, max, faces }.
 */
export function renderScad({ include, assignments = {}, call }, { minArea = 1 } = {}) {
  const work = mkdtempSync(join(tmpdir(), 'scad-reference-'));
  try {
    const wrapper = join(work, 'wrapper.scad');
    const lines = [`include <${QUACKWORKS}/${include}>`];
    for (const [name, value] of Object.entries(assignments)) lines.push(`${name} = ${typeof value === 'string' ? JSON.stringify(value) : value};`);
    lines.push(call);
    writeFileSync(wrapper, lines.join('\n') + '\n');
    const stl = join(work, 'out.stl');
    execFileSync(OPENSCAD, ['--enable=roof', '--backend=Manifold', '-o', stl, wrapper], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
    const triangles = readStl(stl);
    return { ...measureTriangles(triangles), faces: faceInventory(triangles, { minArea }) };
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

/**
 * Take out of a render's face inventory the FACETS its curved surfaces leave behind.
 *
 * A surface of revolution about `axis` comes out of OpenSCAD as a ring of flat facets: each has
 * the same area, the same plane offset and the same component of normal along the axis, and only
 * the direction about the axis differs from one to the next. Three or more faces like that are one
 * curved surface — a torus, a cone, a cylinder — and a kernel model has nothing planar for them to
 * match against, so they are not counted. Anything that fails to be part of such a ring stays, and
 * an Onshape face left with no counterpart still reports, so a ring wrongly taken out can only
 * ever show up as a failure, never hide one.
 */
export function dropFacetRuns(faces, { axis = [0, 0, 1], minRun = 3, areaRatio = 0.02, distance = 0.05 } = {}) {
  const along = (f) => f.n[0] * axis[0] + f.n[1] * axis[1] + f.n[2] * axis[2];
  const sameRing = (a, b) => Math.abs(a.d - b.d) <= distance
    && Math.abs(a.area - b.area) <= areaRatio * Math.max(a.area, b.area)
    && Math.abs(along(a) - along(b)) <= 0.01
    && Math.hypot(a.n[0] - b.n[0], a.n[1] - b.n[1], a.n[2] - b.n[2]) > 0.02;
  return faces.filter((f) => faces.filter((g) => g !== f && sameRing(f, g)).length < minRun - 1);
}

/**
 * Match two planar-face inventories. A face matches when normals agree within `normal`, plane
 * offsets within `distance`, every bounding-box coordinate within `distance`, and areas within
 * `areaRatio`. A face that finds a counterpart on the same plane but with a different extent is
 * reported separately as `extentDiffers`: that is what the SCAD's 0.01 mm gaps produce (a board
 * floating 0.01 above its window exposes the window floor under it, and merges or splits coplanar
 * regions), whereas a face with no plane counterpart at all is a feature in the wrong place.
 * Returns { matched, extentDiffers, unmatchedReference, unmatchedCandidate }.
 */
export function compareFaces(reference, candidate, { normal = 0.02, distance = 0.06, areaRatio = 0.05, minArea = 0 } = {}) {
  const samePlane = (r, c) => Math.abs(r.n[0] - c.n[0]) <= normal && Math.abs(r.n[1] - c.n[1]) <= normal && Math.abs(r.n[2] - c.n[2]) <= normal && Math.abs(r.d - c.d) <= distance;
  const sameExtent = (r, c) => r.min.every((v, k) => Math.abs(v - c.min[k]) <= distance) && r.max.every((v, k) => Math.abs(v - c.max[k]) <= distance)
    && Math.abs(r.area - c.area) <= areaRatio * Math.max(r.area, c.area);
  const used = new Set();
  const matched = [];
  const extentDiffers = [];
  const gapArtifacts = [];
  const unmatchedReference = [];
  // One side of a sliver gap: the inventory itself holds the antiparallel plane within `gap` of it.
  // That is how a body floating 0.01 mm above its seat, or a block 0.01 mm proud of a face, shows up.
  const gap = 0.03;
  const isGapFace = (faces, f) => faces.some((g) => g !== f && Math.abs(g.n[0] + f.n[0]) <= normal && Math.abs(g.n[1] + f.n[1]) <= normal && Math.abs(g.n[2] + f.n[2]) <= normal && Math.abs(g.d + f.d) <= gap);
  for (const r of reference) {
    const full = candidate.findIndex((c, i) => !used.has(i) && samePlane(r, c) && sameExtent(r, c));
    if (full >= 0) { used.add(full); matched.push([r, candidate[full]]); continue; }
    // Same plane, other extent: several reference faces may share one candidate plane when a fudge
    // offset split what Onshape keeps coplanar, so the candidate is not consumed here.
    const plane = candidate.findIndex((c) => samePlane(r, c));
    if (plane >= 0) { extentDiffers.push([r, candidate[plane]]); continue; }
    if (isGapFace(reference, r)) { gapArtifacts.push(r); continue; }
    unmatchedReference.push(r);
  }
  // A candidate face smaller than the reference's area floor may simply have been filtered out of
  // the render's inventory (tessellation slivers sit right at that floor), so it is not reported.
  const unmatchedCandidate = [];
  candidate.forEach((c, i) => {
    if (used.has(i)) return;
    if (c.area < minArea * 1.1) return;
    if (reference.some((r) => samePlane(r, c))) extentDiffers.push([null, c]);
    else unmatchedCandidate.push(c);
  });
  return { matched, extentDiffers, gapArtifacts, unmatchedReference, unmatchedCandidate };
}

export const describeFace = (f) => `n(${f.n.map((v) => v.toFixed(2)).join(',')}) d=${f.d.toFixed(2)} area=${f.area.toFixed(1)} x[${f.min[0].toFixed(2)}, ${f.max[0].toFixed(2)}] y[${f.min[1].toFixed(2)}, ${f.max[1].toFixed(2)}] z[${f.min[2].toFixed(2)}, ${f.max[2].toFixed(2)}]`;
