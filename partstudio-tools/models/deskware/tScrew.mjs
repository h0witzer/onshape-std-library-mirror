// tScrew.mjs — Deskware's T-Screw as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module `T_Screw`. The screw that holds the
// printed drawer handle on: a bar for a head with a threaded shank standing off it, and the whole
// of it milled flat on two sides so that the shank passes through the same 4 mm slot the head
// does. Turn it a quarter turn behind the drawer front and the head bears on the inside.
//
// Built as it prints and as the source models it before its final placement: head down on the bed
// at z = 0, shank standing up the z axis. The source ends with `up(2) yrot(90)`, which lays the
// screw on its side for the print plate; the reference render undoes exactly that so both are read
// in the same frame.
//
// THE SHANK IS THE THREAD STUDIO, DERIVED. The source calls `trapezoidal_threaded_rod` with the
// Small Screw Profile and nothing else — no bevel argument that does anything, no blunt start — so
// what it asks for is the thread studio at its own defaults, and this studio derives it rather than
// building a second thread of its own. The profile inputs pass straight through to that derive,
// which is what keeps the screw and the handle it goes into to the same thread.
//
// The milling is `left_half(x=2) right_half(x=-2)` applied to head and shank together. The head is
// already 4 mm wide, so all it really does is take two flats off the thread — and it takes them
// off the thread's ROOT as well as its crest wherever the root is wider than the slot, which is why
// it has to be one cut across the finished screw rather than a section the shank is swept from.
//
// The source's own bevel argument is a red herring: `bevel2 = true` with `blunt_start = false`
// takes the same branch as no argument at all, and both ends come out chamfered inward by one
// thread depth (see the upstream findings). That is the thread studio's default, so nothing here
// has to say it.
import { SketchBuilder } from '../../sketch.mjs';
import { quantityParam } from '../../sketch.mjs';
import { extrude, translateBodies, booleanBodies, derivePartStudio, q } from '../../features.mjs';
import { quantityInput, angleInput } from '../../lib.mjs';

const DEFAULTS = { outerDiameter: 6.747, pitch: 3, flankAngle: 60, threadDepth: 0.5 };

// Deskware constants (Deskware_Main.scad, module T_Screw).
const SLOT_WIDTH = 4; // what the head and the milled shank both have to pass through
const HEAD_LENGTH = 14;
const HEAD_THICKNESS = 2.5;
const HEAD_CHAMFER = 0.75;
const SHANK_LENGTH = 10;

/**
 * The head in plan: a bar as wide as the slot, chamfered on all four upright edges. Drawn as the
 * octagon those chamfers leave rather than cut afterwards — every number in it is a literal of the
 * source's, so there is nothing for a chamfer feature to track that a sketch cannot state.
 */
function headSketch() {
  const halfWidth = SLOT_WIDTH / 2;
  const halfLength = HEAD_LENGTH / 2;
  const flat = halfLength - HEAD_CHAMFER;
  const corner = halfWidth - HEAD_CHAMFER;
  const sketch = new SketchBuilder({ name: 'Screw head', plane: 'Top' });
  sketch.polygon('head', [
    [halfWidth, -flat], [halfWidth, flat], [corner, halfLength], [-corner, halfLength],
    [-halfWidth, flat], [-halfWidth, -flat], [-corner, -halfLength], [corner, -halfLength],
  ]);
  return sketch;
}

/** The slot the whole screw has to pass through, as a section to keep. */
function slotSketch() {
  const sketch = new SketchBuilder({ name: 'Slot', plane: 'Top' });
  sketch.rectangle('slot', { center: [0, 0], size: [SLOT_WIDTH, 2 * HEAD_LENGTH] });
  return sketch;
}

// Deskware threads at `$fn = 50`, and the module sets it itself so no render can raise it. A
// 50-gon on a 6.7 mm bore leaves facets of about 1.3 mm2 once the thread has broken them up, and
// they are faceting rather than geometry — so the face comparison's floor sits above them. Every
// face the screw really has is larger: the smallest is a head chamfer at 2.7 mm2.
const FACET_FLOOR = 2;

const REFERENCE = {
  standard: { volume: 367.3909, size: [4.000, 14.000, 12.500] },
  bigger: { volume: 420.9405, size: [4.000, 14.000, 12.500] },
  finePitch: { volume: 367.2876, size: [4.000, 14.000, 12.500] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectScrew = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], 0.03)) && near(body.min[2], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

export const model = {
  name: 'T-Screw',
  references: { thread: 'Trapezoidal Thread' },
  configuration: [
    quantityInput('outerDiameter', 'Thread outer diameter', DEFAULTS.outerDiameter, [1, 100]),
    quantityInput('pitch', 'Thread pitch', DEFAULTS.pitch, [0.1, 50]),
    angleInput('flankAngle', 'Thread flank angle', DEFAULTS.flankAngle, [1, 80]),
    quantityInput('threadDepth', 'Thread depth', DEFAULTS.threadDepth, [0.05, 20]),
  ],
  steps: [
    { key: 'head', make: () => headSketch().build() },
    { key: 'headBody', make: (ids) => extrude({ name: 'Screw head', regions: q.sketchRegions(ids.head), depth: `${HEAD_THICKNESS} mm` }) },
    // The shank is the thread studio at its own defaults, with only the profile passed through.
    {
      key: 'shank',
      make: (ids, refs) => derivePartStudio({
        name: 'Threaded shank',
        reference: refs.thread,
        partQuery: 'query = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);',
        configuration: [
          quantityParam('outerDiameter', '#outerDiameter'),
          quantityParam('pitch', '#pitch'),
          quantityParam('flankAngle', '#flankAngle'),
          quantityParam('threadDepth', '#threadDepth'),
          quantityParam('length', `${SHANK_LENGTH} mm`),
        ],
      }),
    },
    { key: 'shankSeat', make: (ids) => translateBodies({ name: 'Stand the shank on the head', bodies: q.bodiesOf(ids.shank), dz: `${HEAD_THICKNESS} mm` }) },
    { key: 'join', make: () => booleanBodies({ name: 'Screw', operation: 'UNION', tools: q.allSolids() }) },
    { key: 'slot', make: () => slotSketch().build() },
    { key: 'mill', make: (ids) => extrude({ name: 'Mill the flats', regions: q.sketchRegions(ids.slot), operation: 'INTERSECT', throughAll: true }) },
  ],
  partName: () => 'T-Screw',
  checks: [
    { label: 'standard T-screw', configuration: null, expect: expectScrew(REFERENCE.standard), scad: scad({}), minFaceArea: FACET_FLOOR },
    // The profile inputs reach the shank only through the derive's configuration, so a case that
    // moves each of them is what says the pass-through is live rather than decorative.
    { label: 'thread 8 mm across', configuration: { outerDiameter: 8 }, expect: expectScrew(REFERENCE.bigger), scad: scad({ d: 8 }), minFaceArea: FACET_FLOOR },
    { label: 'pitch 2, flank angle 30', configuration: { pitch: 2, flankAngle: '30+degree' }, expect: expectScrew(REFERENCE.finePitch), scad: scad({ pitch: 2, flank: 30 }), minFaceArea: FACET_FLOOR },
  ],
};

/**
 * The OpenSCAD render of `T_Screw`, turned back out of the placement the module ends with so that
 * it stands the way this studio builds it. Rendered through Deskware's file because that is what
 * defines the module and the profile it reads.
 */
function scad({ d = null, pitch = null, flank = null, depth = null }) {
  const assignments = { Show_Plate: 99, MakerWorld_Render_Mode: true };
  if (d !== null) assignments.Outer_Diameter_Sm = d;
  if (pitch !== null) assignments.Pitch_Sm = pitch;
  if (flank !== null) assignments.Flank_Angle_Sm = flank;
  if (depth !== null) assignments.Thread_Depth_Sm = depth;
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments,
    call: 'yrot(-90) down(2) T_Screw();',
  };
}
