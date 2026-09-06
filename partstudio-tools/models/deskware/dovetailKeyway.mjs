// dovetailKeyway.mjs — Deskware's female dovetail keyway, as an AMALGAM TOOL Part Studio.
//
// The keyway is ecosystem geometry: the baseplate, both squared end plates and the arc baseplate
// all cut the same slot, and until now all four redrew it. This studio holds it once. An AMALGAM
// TAG marks its body as a SUBTRACTION tool, so a consumer places one Amalgamate at a list of mate
// connectors and the boolean travels with the shape — nothing downstream redraws the section, and
// nothing downstream has to remember that it is a cut.
//
// FRAME, to the ecosystem standard. Everything is drawn about the ORIGIN so that a mate connector's
// own +Z does the intended thing: the slot's MOUTH lies in the z = 0 plane and the tool runs DOWN
// from it, so a connector on the face the keyway opens into — its +Z out of that face, which is what
// a connector on a planar face gives you — cuts the slot inward. The slot runs along +X from the end
// face it opens on, and is centred across on Y.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, `Dovetail_Female`. The two sections are read off
// cross sections of the render rather than from BOSL2's numbers, because its chamfer construction
// does not reduce to the width, height, slope and chamfer it is given; the mouth is the larger, and
// the 3.15 mm between them is the dovetail's slide.
import { loft, offsetPlane, amalgamTag, q } from '../../features.mjs';
import { KEYWAY_FLOOR_SECTION, KEYWAY_MOUTH_SECTION, DOVETAIL_SLIDE, keywaySketch } from './dovetail.mjs';

const AT_ORIGIN = { value: 0, expression: '0 mm' };

/** One section in the plane given, its open end on x = 0 and running along +x, centred on y. */
const section = (name, plane, points) => keywaySketch({
  name, plane, section: points, faceAt: AT_ORIGIN, inward: 1, centre: AT_ORIGIN,
}).build();

const near = (a, b, tol) => Math.abs(a - b) <= tol;

/**
 * The tool is checked against its own section arithmetic rather than against a render: the sections
 * ARE the reference — they were measured off one — and what matters here is that the loft between
 * them lands in the frame the standard asks for, mouth on z = 0 and body below it.
 */
const expectTool = (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const across = Math.max(...KEYWAY_MOUTH_SECTION.map(([v]) => v));
  const depth = Math.max(...KEYWAY_MOUTH_SECTION.map(([, u]) => u));
  results.push({
    name: 'mouth on z = 0, tool below it',
    ok: near(body.max[2], 0, 0.001) && near(body.min[2], -DOVETAIL_SLIDE, 0.001),
    detail: `z from ${body.min[2].toFixed(3)} to ${body.max[2].toFixed(3)}`,
  });
  results.push({
    name: 'opens on x = 0 and runs along +x',
    ok: near(body.min[0], 0, 0.001) && near(body.max[0], depth, 0.001),
    detail: `x from ${body.min[0].toFixed(3)} to ${body.max[0].toFixed(3)}`,
  });
  results.push({
    name: 'centred across y at the mouth width',
    ok: near(body.min[1], -across, 0.001) && near(body.max[1], across, 0.001),
    detail: `y from ${body.min[1].toFixed(3)} to ${body.max[1].toFixed(3)}`,
  });
  return results;
};

export const model = {
  name: 'Dovetail Keyway',
  configuration: [],
  steps: [
    { key: 'floorPlane', make: () => offsetPlane({ name: 'Keyway floor', plane: q.plane('Top'), offset: `${DOVETAIL_SLIDE} mm`, oppositeDirection: true }) },
    { key: 'mouth', make: () => section('Keyway at the mouth', 'Top', KEYWAY_MOUTH_SECTION) },
    { key: 'floor', make: (ids) => section('Keyway at the floor', `query=qCreatedBy(makeId("${ids.floorPlane}"), EntityType.FACE);`, KEYWAY_FLOOR_SECTION) },
    { key: 'tool', make: (ids) => loft({ name: 'Keyway tool', profiles: [q.sketchRegions(ids.mouth), q.sketchRegions(ids.floor)] }) },
    // What makes this an amalgam tool rather than a body to derive: the tag says the shape is a
    // cut, so every consumer gets the boolean along with the geometry.
    { key: 'tag', make: (ids) => amalgamTag({ negative: q.bodiesOf(ids.tool), featureName: 'Dovetail keyway' }) },
  ],
  partName: () => 'Dovetail Keyway',
  checks: [
    { label: 'tool in the standard frame', configuration: null, expect: expectTool },
  ],
};
