// drawerHandle.mjs — the Deskware printed Drawer Handle as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module `DrawerHandle`. A bar to pull on with
// two pegs standing off the back of it, each peg bored with a female thread that the T-Screw goes
// into from the far side of the drawer front. The pegs pass through the drawer front's clearance
// holes; the screws hold the whole thing on.
//
// Built as it prints and as the plates place it, `anchor = BOT`: flat on the bed at z = 0, the bar
// along x, the pegs running back along +y. The reference render says `anchor=BOT` too, so both are
// read in the same frame with nothing to move.
//
// THE THREAD IS THE THREAD STUDIO, DERIVED — one derive placed at two mate connectors, since a
// second derive of the same source is refused. What the source asks for is the internal mask at
// `$slop = 0.075` with a teardrop, six deep, flared out at both ends; the profile inputs pass
// through so the handle and the T-Screw stay to the same thread.
//
// TWO THINGS THE PEG'S HOLE DEPENDS ON, both from the source and both worth stating because they
// are a hair each and would otherwise read as rounding:
//
//   * the peg is drawn 0.01 SHORT of where it belongs (`back(D/2 + T/2 - 0.01)`), which is why the
//     part measures 24.99 deep rather than 25 and why the peg overlaps the bar rather than meeting
//     it on a coincident face;
//   * the thread mask is then shifted 0.01 the other way (`shiftout=0.01`), so the hole's mouth
//     lands exactly on 12.5 while the peg's own back face stops at 12.49.
//
// The teardrop points UP in this frame — a roof over a horizontal hole, so it prints without
// support — which is what the mask's own +y becomes when it is turned a quarter turn about x to
// lay the hole along -y. Measured on the render, the bore reaches -3.52 below the peg's centre and
// +3.71 above it, and the difference is the roof.
//
// `DrawerHandle_Connection_Type` is not an input: the source fixes it to "Screw" in the same block
// that computes the drawer's pull-hole count, so there is no other way for the handle to attach.
import { SketchBuilder } from '../../sketch.mjs';
import { quantityParam, booleanParam } from '../../sketch.mjs';
import { extrude, mateConnector, booleanBodies, derivePartStudio, derivedEnum, q } from '../../features.mjs';
import { quantityInput, angleInput } from '../../lib.mjs';

const DEFAULTS = {
  outsideWidth: 100, insideDepth: 15, thickness: 10, pegSpacing: 70,
  outerDiameter: 6.747, pitch: 3, flankAngle: 60, threadDepth: 0.5,
};

// Deskware constants (Deskware_Main.scad).
const SHIFTOUT = 0.01;
const THREAD_LENGTH = 6;
const THREAD_SLOP = 0.075; // $slop on DrawerHandleScrewFemale

const WIDTH = '#outsideWidth';
const DEPTH = '#insideDepth';
const THICK = '#thickness';
// The bar sits in front of the origin by half the pegs' depth, which is what `fwd(D/2)` leaves.
const BAR_CENTRE = `-(${DEPTH})/2`;
// The peg reaches from the bar's back face, less the source's hair of overlap, one depth further.
const PEG_CENTRE = `(${THICK})/2 - ${SHIFTOUT} mm`;
const PEG_OFFSET = '#pegSpacing/2';
// Where the hole's mouth is: the peg's own back face plus the mask's shiftout, which cancels the
// peg's and puts it on the round number.
const HOLE_MOUTH = `((${THICK}) + (${DEPTH}))/2`;

/**
 * The handle in plan: the bar across, and a peg behind it at each screw centre. Drawn as three
 * overlapping rectangles in one sketch because that is what the source unions, overlap and all.
 */
function planSketch() {
  const { outsideWidth, insideDepth, thickness, pegSpacing } = DEFAULTS;
  const sketch = new SketchBuilder({ name: 'Handle plan', plane: 'Top' });
  sketch.rectangle('bar', {
    center: [0, -insideDepth / 2], size: [outsideWidth, thickness],
    exprs: { cy: BAR_CENTRE, w: WIDTH, h: THICK },
  });
  for (const side of [-1, 1]) {
    sketch.rectangle(side < 0 ? 'pegLeft' : 'pegRight', {
      center: [(side * pegSpacing) / 2, thickness / 2 - SHIFTOUT], size: [thickness, insideDepth],
      exprs: { cx: `${side < 0 ? '-' : ''}(${PEG_OFFSET})`, cy: PEG_CENTRE, w: THICK, h: DEPTH },
    });
  }
  return sketch;
}

// Deskware threads at `$fn = 50` and sets it inside the module, so no render can raise it. The
// facets that leaves are about 1.3 mm2 once the thread has broken them up; the face comparison's
// floor sits above them, and every face the handle really has is larger.
const FACET_FLOOR = 2;

const REFERENCE = {
  standard: { volume: 12561.3600, size: [100.000, 24.990, 10.000] },
  narrow: { volume: 5578.7200, size: [78.000, 19.990, 8.000] },
  closeCentres: { volume: 12561.3600, size: [100.000, 24.990, 10.000] },
  biggerThread: { volume: 12383.5496, size: [100.000, 24.990, 10.000] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectHandle = (ref) => (bodies) => {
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
  name: 'Drawer Handle',
  references: { thread: 'Trapezoidal Thread' },
  configuration: [
    quantityInput('outsideWidth', 'Outside width', DEFAULTS.outsideWidth, [20, 500]),
    quantityInput('insideDepth', 'Peg depth', DEFAULTS.insideDepth, [2, 200]),
    quantityInput('thickness', 'Thickness', DEFAULTS.thickness, [2, 100]),
    quantityInput('pegSpacing', 'Distance between screw centres', DEFAULTS.pegSpacing, [10, 400]),
    quantityInput('outerDiameter', 'Thread outer diameter', DEFAULTS.outerDiameter, [1, 100]),
    quantityInput('pitch', 'Thread pitch', DEFAULTS.pitch, [0.1, 50]),
    angleInput('flankAngle', 'Thread flank angle', DEFAULTS.flankAngle, [1, 80]),
    quantityInput('threadDepth', 'Thread depth', DEFAULTS.threadDepth, [0.05, 20]),
  ],
  steps: [
    { key: 'plan', make: () => planSketch().build() },
    { key: 'body', make: (ids) => extrude({ name: 'Handle', regions: q.sketchRegions(ids.plan), depth: THICK }) },
    // A quarter turn about x lays the mask's axis along -y and stands its teardrop roof up the z
    // axis, which is the whole of the orientation this part needs.
    ...[-1, 1].map((side) => ({
      key: side < 0 ? 'holeLeft' : 'holeRight',
      make: () => mateConnector({
        name: `${side < 0 ? 'Left' : 'Right'} screw hole`,
        dx: `${side < 0 ? '-' : ''}(${PEG_OFFSET})`,
        dy: HOLE_MOUTH,
        dz: `(${THICK})/2`,
        rotation: '90 deg',
        rotationAxis: 'ABOUT_X',
      }),
    })),
    {
      key: 'threadTools',
      make: (ids, refs) => derivePartStudio({
        name: 'Screw thread masks',
        reference: refs.thread,
        partQuery: 'query = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);',
        configuration: [
          quantityParam('outerDiameter', '#outerDiameter'),
          quantityParam('pitch', '#pitch'),
          quantityParam('flankAngle', '#flankAngle'),
          quantityParam('threadDepth', '#threadDepth'),
          quantityParam('length', `${THREAD_LENGTH} mm`),
          quantityParam('slop', `${THREAD_SLOP} mm`),
          derivedEnum('bevelStart', refs.thread, 'OUTWARD'),
          derivedEnum('bevelEnd', refs.thread, 'OUTWARD'),
          booleanParam('teardrop', true),
        ],
        locations: q.mateConnectors([ids.holeLeft, ids.holeRight]),
      }),
    },
    { key: 'bore', make: (ids) => booleanBodies({ name: 'Bore the pegs', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.threadTools), targets: q.bodiesOf(ids.body) }) },
  ],
  partName: () => 'Drawer Handle',
  checks: [
    { label: 'standard handle', configuration: null, expect: expectHandle(REFERENCE.standard), scad: scad({}), minFaceArea: FACET_FLOOR },
    // The pegs reach past the bar at this size, so the part is wider than the width asked for.
    { label: 'narrow handle', configuration: { outsideWidth: 70, insideDepth: 12, thickness: 8 }, expect: expectHandle(REFERENCE.narrow), scad: scad({ width: 70, depth: 12, thickness: 8 }), minFaceArea: FACET_FLOOR },
    { label: 'screw centres 50 apart', configuration: { pegSpacing: 50 }, expect: expectHandle(REFERENCE.closeCentres), scad: scad({ spacing: 50 }), minFaceArea: FACET_FLOOR },
    { label: 'thread 8 mm across', configuration: { outerDiameter: 8 }, expect: expectHandle(REFERENCE.biggerThread), scad: scad({ d: 8 }), minFaceArea: FACET_FLOOR },
  ],
};

/** The OpenSCAD render of `DrawerHandle`, anchored the way the print plates place it. */
function scad({ width = null, depth = null, thickness = null, spacing = null, d = null }) {
  const assignments = { Show_Plate: 99, MakerWorld_Render_Mode: true };
  if (spacing !== null) assignments.handleDovetail_DistanceBetweenCenters = spacing;
  if (d !== null) assignments.Outer_Diameter_Sm = d;
  const args = ['anchor=BOT'];
  if (width !== null) args.unshift(`handle_OutsideWidth=${width}`);
  if (depth !== null) args.unshift(`handle_InsideDepth=${depth}`);
  if (thickness !== null) args.unshift(`handle_Thickness=${thickness}`);
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments,
    call: `DrawerHandle(${args.join(', ')});`,
  };
}
