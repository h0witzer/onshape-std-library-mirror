// scad-csg.mjs — read what OpenSCAD ITSELF evaluated a model to, instead of reading the source.
//
// `openscad --export-format csg` runs the whole program — every module expanded, every variable
// resolved, every `attach` and `anchor` and `$idx` worked out — and writes the result as a plain
// CSG tree: booleans, 4x4 `multmatrix` transforms, and primitives with their numbers filled in.
// That is a neutral account of the model, and it settles the questions a reader of the source is
// worst at: exactly where a thing ended up, exactly which way round it is, and exactly how many of
// it there are.
//
// WHAT IT CAN AND CANNOT TELL YOU. The dump is honest about its own limits, and the split is the
// useful part of using it:
//
//   * A `cube`, `cylinder` or `sphere` comes through ANALYTIC, with its dimensions and its exact
//     placement. Anything built from these ports across as itself.
//   * A `polyhedron` comes through as a MESH — a `rotate_extrude`, a `path_sweep`, a `roof`, an
//     `offset`, a hull and BOSL2's own rounded primitives all collapse to one. The dump says where
//     it is and how big it is, and nothing about the construction that made it. Those are the parts
//     to go and read the source for.
//
// So the tool does not remove the reading; it removes the GUESSING, and it says which is which. It
// also does the arithmetic a person gets wrong: a placement here is the product of every transform
// above it, decomposed back into a translation, an axis and an angle.
//
// The dump is fully EVALUATED, so it holds for one set of inputs and says nothing about which
// numbers are parametric. `compareRuns` is the answer to that: dump the same model at two or three
// values of an input and it reports which numbers moved and how, which turns a constant in the dump
// into a coefficient.
//
//   node scad-csg.mjs "Deskware/Deskware_Main.scad" "riserBuilderPath(70, 107.5, arc=45);" [-D name=value ...]
import { execFileSync } from 'node:child_process';
import { writeFileSync, readFileSync, mkdtempSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { OPENSCAD, QUACKWORKS } from './reference.mjs';

/** Booleans, as OpenSCAD writes them. `group` is a union; the root is a group. */
const BOOLEANS = new Set(['group', 'union', 'difference', 'intersection', 'hull', 'minkowski', 'render', 'offset', 'linear_extrude', 'rotate_extrude', 'projection', 'resize', 'color']);

/**
 * Parse a .csg file into a tree of { kind, args, children }. The format is a nested call syntax:
 * `name(arg, arg) { child; child; }` or `name(arg);` — argument text is kept verbatim and read
 * later, because only a handful of primitives need their arguments understood.
 */
export function parseCsg(text) {
  let at = 0;
  const skipSpace = () => { while (at < text.length && /\s/.test(text[at])) at += 1; };

  const readArgs = () => {
    // From the '(' to its matching ')', respecting nesting and strings.
    const start = at;
    let depth = 0;
    let inString = false;
    while (at < text.length) {
      const c = text[at];
      if (inString) { if (c === '"' && text[at - 1] !== '\\') inString = false; }
      else if (c === '"') inString = true;
      else if (c === '(' || c === '[') depth += 1;
      else if (c === ')' || c === ']') { depth -= 1; if (depth === 0 && c === ')') { at += 1; return text.slice(start + 1, at - 1); } }
      at += 1;
    }
    throw new Error(`unterminated arguments from ${start}`);
  };

  const readNodes = (stopAtBrace) => {
    const nodes = [];
    for (;;) {
      skipSpace();
      if (at >= text.length) return nodes;
      if (text[at] === '}') { if (stopAtBrace) return nodes; throw new Error(`unexpected } at ${at}`); }
      if (text[at] === ';') { at += 1; continue; }
      const nameMatch = /^[A-Za-z_$][A-Za-z_0-9$]*/.exec(text.slice(at));
      if (!nameMatch) throw new Error(`expected a node name at ${at}: ${JSON.stringify(text.slice(at, at + 40))}`);
      const kind = nameMatch[0];
      at += kind.length;
      skipSpace();
      const args = text[at] === '(' ? readArgs() : '';
      skipSpace();
      let children = [];
      if (text[at] === '{') { at += 1; children = readNodes(true); skipSpace(); at += 1; }
      else if (text[at] === ';') at += 1;
      nodes.push({ kind, args, children });
    }
  };

  const nodes = readNodes(false);
  return nodes.length === 1 ? nodes[0] : { kind: 'group', args: '', children: nodes };
}

/** The 4x4 in a `multmatrix([[...],[...],[...],[...]])` argument, as a flat array of 16. */
const readMatrix = (args) => {
  const numbers = (args.match(/-?\d+(?:\.\d+)?(?:e[-+]?\d+)?/gi) ?? []).map(Number);
  if (numbers.length < 16) throw new Error(`multmatrix wants 16 numbers, got ${numbers.length}`);
  return numbers.slice(0, 16);
};

const IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

/** Row-major 4x4 product. */
const multiply = (a, b) => {
  const out = new Array(16).fill(0);
  for (let r = 0; r < 4; r += 1) {
    for (let c = 0; c < 4; c += 1) {
      let sum = 0;
      for (let k = 0; k < 4; k += 1) sum += a[r * 4 + k] * b[k * 4 + c];
      out[r * 4 + c] = sum;
    }
  }
  return out;
};

const apply = (m, [x, y, z]) => [
  m[0] * x + m[1] * y + m[2] * z + m[3],
  m[4] * x + m[5] * y + m[6] * z + m[7],
  m[8] * x + m[9] * y + m[10] * z + m[11],
];

/**
 * Named arguments of a primitive: `h = 2, r1 = 1, center = true` -> { h: 2, r1: 1, center: true }.
 *
 * Values are read by BALANCING brackets rather than by pattern, because a polyhedron's `points` is
 * an array of arrays and any regular expression that stops at the first `]` truncates it to one
 * point — which reads as a real answer rather than as a parse failure. An array comes back flat:
 * `points` as x, y, z in turn, `faces` as vertex indices, which is what the readers here want.
 */
export function readParams(args) {
  const out = {};
  let at = 0;
  const flatNumbers = (text) => (text.match(/-?\d+(?:\.\d+)?(?:e[-+]?\d+)?/gi) ?? []).map(Number);
  while (at < args.length) {
    const nameMatch = /^\s*([A-Za-z_$][A-Za-z_0-9$]*)\s*=\s*/.exec(args.slice(at));
    if (!nameMatch) break;
    at += nameMatch[0].length;
    const start = at;
    let depth = 0;
    let inString = false;
    while (at < args.length) {
      const c = args[at];
      if (inString) { if (c === '"' && args[at - 1] !== '\\') inString = false; }
      else if (c === '"') inString = true;
      else if (c === '[' || c === '(') depth += 1;
      else if (c === ']' || c === ')') depth -= 1;
      else if (c === ',' && depth === 0) break;
      at += 1;
    }
    const text = args.slice(start, at).trim();
    at += 1; // the comma
    if (text === 'true' || text === 'false') out[nameMatch[1]] = text === 'true';
    else if (text.startsWith('[')) out[nameMatch[1]] = flatNumbers(text);
    else if (/^-?[\d.]/.test(text)) out[nameMatch[1]] = Number(text);
    else out[nameMatch[1]] = text.replace(/^"|"$/g, '');
  }
  return out;
}

/**
 * Walk the tree, carrying each node's transform down to the leaves, and return one entry per
 * primitive: { kind, params, matrix, path }, where `path` is the chain of booleans above it so a
 * reader can tell a body from a tool that was cut out of it.
 *
 * `group` with one child is BOSL2's attachable wrapper and says nothing; it is not recorded in the
 * path. Everything that DOES change the result — difference, intersection, hull — is.
 */
export function placedPrimitives(node, { matrix = IDENTITY, path = [] } = {}) {
  const out = [];
  const walk = (n, m, p) => {
    if (n.kind === 'multmatrix') {
      const next = multiply(m, readMatrix(n.args));
      for (const c of n.children) walk(c, next, p);
      return;
    }
    if (BOOLEANS.has(n.kind)) {
      // A plain union of one child carries no information; anything else names itself, and a
      // difference names which of its children is the target and which are the tools.
      const named = n.kind === 'group' || n.kind === 'union';
      n.children.forEach((c, i) => {
        const step = named ? null
          : n.kind === 'difference' ? (i === 0 ? 'difference:target' : 'difference:tool')
            : `${n.kind}:${i}`;
        walk(c, m, step ? [...p, step] : p);
      });
      return;
    }
    out.push({ kind: n.kind, params: readParams(n.args), matrix: m, path: p });
  };
  walk(node, matrix, path);
  return out;
}

/** Translation, and the rotation as an axis and an angle in degrees, of a placement. */
export function decompose(m) {
  const translation = [m[3], m[7], m[11]];
  const basis = [[m[0], m[4], m[8]], [m[1], m[5], m[9]], [m[2], m[6], m[10]]];
  const scale = basis.map((v) => Math.hypot(...v));
  const r = basis.map((v, i) => v.map((c) => (scale[i] > 1e-9 ? c / scale[i] : 0)));
  // r is column-major here (basis[i] is the image of axis i), which is what the trace needs.
  const trace = r[0][0] + r[1][1] + r[2][2];
  const angle = (Math.acos(Math.min(1, Math.max(-1, (trace - 1) / 2))) * 180) / Math.PI;
  let axis = [r[1][2] - r[2][1], r[2][0] - r[0][2], r[0][1] - r[1][0]];
  const norm = Math.hypot(...axis);
  axis = norm > 1e-9 ? axis.map((v) => v / norm) : [0, 0, 1];
  return { translation, scale, axis, angle };
}

/** The axis-aligned box a primitive occupies once placed, for the ones whose extent is known. */
export function extentOf({ kind, params, matrix }) {
  let corners = null;
  if (kind === 'cube') {
    const size = Array.isArray(params.size) ? params.size : [params.size ?? 1, params.size ?? 1, params.size ?? 1];
    const low = params.center ? size.map((v) => -v / 2) : [0, 0, 0];
    corners = [];
    for (let i = 0; i < 8; i += 1) corners.push([low[0] + (i & 1 ? size[0] : 0), low[1] + (i & 2 ? size[1] : 0), low[2] + (i & 4 ? size[2] : 0)]);
  } else if (kind === 'cylinder') {
    const r1 = params.r1 ?? params.r ?? 1;
    const r2 = params.r2 ?? params.r ?? 1;
    const h = params.h ?? 1;
    const z0 = params.center ? -h / 2 : 0;
    corners = [];
    for (const [z, r] of [[z0, r1], [z0 + h, r2]]) for (const [sx, sy] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) corners.push([sx * r, sy * r, z]);
  } else if (kind === 'sphere') {
    const r = params.r ?? 1;
    corners = [];
    for (let i = 0; i < 8; i += 1) corners.push([(i & 1 ? r : -r), (i & 2 ? r : -r), (i & 4 ? r : -r)]);
  } else if (kind === 'polyhedron' && Array.isArray(params.points)) {
    corners = [];
    for (let i = 0; i + 2 < params.points.length; i += 3) corners.push(params.points.slice(i, i + 3));
  }
  if (!corners) return null;
  const placed = corners.map((c) => apply(matrix, c));
  const min = [0, 1, 2].map((k) => Math.min(...placed.map((p) => p[k])));
  const max = [0, 1, 2].map((k) => Math.max(...placed.map((p) => p[k])));
  return { min, max };
}

/** Run OpenSCAD's own evaluator over a QuackWorks module and hand back its CSG tree. */
export function dumpCsg({ include, assignments = {}, call }) {
  const work = mkdtempSync(join(tmpdir(), 'scad-csg-'));
  try {
    const wrapper = join(work, 'wrapper.scad');
    const lines = [`include <${QUACKWORKS}/${include}>`];
    for (const [name, value] of Object.entries(assignments)) lines.push(`${name} = ${typeof value === 'string' ? JSON.stringify(value) : value};`);
    lines.push(call);
    writeFileSync(wrapper, lines.join('\n') + '\n');
    const out = join(work, 'out.csg');
    execFileSync(OPENSCAD, ['--enable=roof', '--export-format', 'csg', '-o', out, wrapper], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
    return parseCsg(readFileSync(out, 'utf8'));
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

/** Everything a model placed, ready to read. */
export function inventory(spec) {
  return placedPrimitives(dumpCsg(spec)).map((p) => ({ ...p, ...decompose(p.matrix), extent: extentOf(p) }));
}

/** A point given in a placed primitive's OWN frame, carried to the world. */
export const worldPoint = (primitive, local) => apply(primitive.matrix, local);

/**
 * The translation that moves a render into a studio's own frame, read off the model rather than
 * reasoned about: the point `local` of the model's main body — the arc centre of a swept arc, say,
 * which for BOSL2's `arc()` is the sweep's own origin — lands somewhere in the source's frame, and
 * the studio wants it on `wanted`. BOSL2 anchors a sweep to its bounding box and then rotates it,
 * so where the source's frame ends up is an artifact of that, and this is how the checks stop
 * caring. Returns [dx, dy, dz] for `renderScad`'s `translate`.
 */
export function frameShift(spec, { local = [0, 0, 0], wanted = [0, 0, 0], body = null } = {}) {
  const placed = placedPrimitives(dumpCsg(spec));
  const main = body
    ? body(placed)
    : placed.find((p) => p.kind === 'polyhedron' && p.path[0] === 'difference:target') ?? placed.find((p) => p.kind === 'polyhedron') ?? placed[0];
  if (!main) throw new Error('frameShift: the model placed nothing');
  const landed = worldPoint(main, local);
  return wanted.map((w, i) => w - landed[i]);
}

const round = (v, places = 4) => Number(v.toFixed(places));

/** One line per placed primitive: what it is, how big, where, and which way round. */
export function describePlacement(p) {
  const where = p.translation.map((v) => round(v, 3)).join(', ');
  const turn = p.angle > 0.01 ? `  turned ${round(p.angle, 2)} deg about (${p.axis.map((v) => round(v, 3)).join(', ')})` : '';
  const size = p.extent ? `  box ${p.extent.max.map((v, i) => round(v - p.extent.min[i], 3)).join(' x ')} at ${p.extent.min.map((v) => round(v, 3)).join(', ')}` : '';
  const what = p.kind === 'polyhedron'
    ? `polyhedron (${(p.params.points?.length ?? 0) / 3} points) — a MESH, read the source for the construction`
    : `${p.kind}(${Object.entries(p.params).filter(([k]) => !k.startsWith('$')).map(([k, v]) => `${k}=${Array.isArray(v) ? `[${v.join(',')}]` : v}`).join(', ')})`;
  return `${(p.path.join(' > ') || 'body').padEnd(22)} ${what}\n${' '.repeat(22)} at ${where}${turn}${size}`;
}

/**
 * The same model at two sets of inputs, matched primitive for primitive in dump order, reporting
 * which numbers moved. This is how an evaluated dump gives up its parametrics: a placement that
 * shifts by exactly the change in an input is that input, and one that does not move is a constant.
 */
export function compareRuns(specA, specB) {
  const a = inventory(specA);
  const b = inventory(specB);
  const rows = [];
  for (let i = 0; i < Math.max(a.length, b.length); i += 1) {
    if (!a[i] || !b[i]) { rows.push({ index: i, note: a[i] ? 'only in the first run' : 'only in the second run', kind: (a[i] ?? b[i]).kind }); continue; }
    const moved = a[i].translation.map((v, k) => round(b[i].translation[k] - v, 4));
    const turned = round(b[i].angle - a[i].angle, 3);
    const sizeChange = a[i].extent && b[i].extent
      ? a[i].extent.max.map((v, k) => round((b[i].extent.max[k] - b[i].extent.min[k]) - (v - a[i].extent.min[k]), 4))
      : null;
    if (moved.some((v) => Math.abs(v) > 1e-4) || Math.abs(turned) > 1e-3 || (sizeChange && sizeChange.some((v) => Math.abs(v) > 1e-4))) {
      rows.push({ index: i, kind: a[i].kind, path: a[i].path.join(' > '), moved, turned, sizeChange });
    }
  }
  return { count: a.length, changed: rows };
}

if (process.argv[1] && process.argv[1].endsWith('scad-csg.mjs')) {
  const [include, call, ...defines] = process.argv.slice(2);
  if (!include || !call) throw new Error('usage: node scad-csg.mjs <file.scad under QuackWorks> "<call>;" [-D name=value ...]');
  const assignments = {};
  for (let i = 0; i < defines.length; i += 1) {
    if (defines[i] !== '-D') continue;
    const [name, value] = defines[i + 1].split('=');
    assignments[name] = /^-?[\d.]+$/.test(value) ? Number(value) : value;
  }
  const placed = inventory({ include, assignments, call });
  const meshes = placed.filter((p) => p.kind === 'polyhedron').length;
  console.log(`${placed.length} placed primitives: ${placed.length - meshes} analytic, ${meshes} meshes\n`);
  for (const p of placed) console.log(describePlacement(p) + '\n');
}
