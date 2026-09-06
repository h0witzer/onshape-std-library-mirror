// scad-reference.mjs — render an OpenSCAD file and report the volume and bounding box of the result.
//
// The reference figures a Deskware model's checks compare against come from here: the SCAD source
// rendered by OpenSCAD itself, so parity is measured against the original rather than against a
// re-derivation of it. The STL is read back and integrated directly.
//
//   OPENSCAD="C:/path/to/openscad.com" OPENSCADPATH="C:/path/holding/BOSL2" \
//     node scad-reference.mjs "Deskware/HOK Connector.scad" [-D Half=true ...]
//
// Two requirements the stable release does not meet: the Deskware files call `roof()`, which is
// still an experimental feature, so a DEVELOPMENT SNAPSHOT is needed and `--enable=roof` is passed
// (without it roof() silently renders nothing and every chamfered part comes out thin); and BOSL2
// must be on OPENSCADPATH. Snapshots: https://files.openscad.org/snapshots/ (the x86-64 zip runs
// unpacked, no install). BOSL2: https://github.com/BelfrySCAD/BOSL2.
import { execFileSync } from 'node:child_process';
import { readFileSync, mkdtempSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

// The development snapshot is installed (2026-09-05) as a portable unpack under the user's
// Programs folder, with BOSL2 in OpenSCAD's default user library folder (Documents/OpenSCAD/libraries)
// and the QuackWorks sources sparse-checked out at C:/Github/QuackWorks. OPENSCAD overrides the binary.
const OPENSCAD = process.env.OPENSCAD ?? join(process.env.LOCALAPPDATA ?? '', 'Programs', 'OpenSCAD-Nightly', 'openscad.com');
const [source, ...defines] = process.argv.slice(2);
if (!source) throw new Error('usage: node scad-reference.mjs <file.scad> [-D name=value ...]');

/** Volume in mm^3 and bounding box in mm of an STL file (binary or ASCII). */
export function measureStl(path) {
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
  let volume = 0;
  const min = [Infinity, Infinity, Infinity];
  const max = [-Infinity, -Infinity, -Infinity];
  for (const [a, b, c] of triangles) {
    volume += (a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0]) + a[2] * (b[0] * c[1] - b[1] * c[0])) / 6;
    for (const p of [a, b, c]) for (let k = 0; k < 3; k += 1) { min[k] = Math.min(min[k], p[k]); max[k] = Math.max(max[k], p[k]); }
  }
  return { triangles: triangles.length, volume: Math.abs(volume), min, max };
}

const work = mkdtempSync(join(tmpdir(), 'scad-reference-'));
try {
  const stl = join(work, 'out.stl');
  const output = execFileSync(OPENSCAD, ['--enable=roof', '--backend=Manifold', ...defines, '-o', stl, source], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  const warnings = output.split('\n').filter((l) => /WARNING|ERROR/.test(l));
  for (const w of warnings) console.log(w);
  const m = measureStl(stl);
  const size = m.max.map((v, i) => v - m.min[i]);
  console.log(`${source}${defines.length ? ' ' + defines.join(' ') : ''}`);
  console.log(`  volume ${m.volume.toFixed(3)} mm3  size ${size.map((v) => v.toFixed(3)).join(' x ')}  min ${m.min.map((v) => v.toFixed(3)).join(', ')}  max ${m.max.map((v) => v.toFixed(3)).join(', ')}  (${m.triangles} triangles)`);
} finally {
  rmSync(work, { recursive: true, force: true });
}
