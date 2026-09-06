// riser.mjs — the Deskware Riser as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module Riser. A tall box, Riser_Width less
// clearance wide, Riser_Depth deep and Core_Section_Height high, with: drawer-slide grooves on its
// left and right faces (a 4 by 10.5 mm section with a 45-degree ramp at the bottom, every 40 mm
// from 11.75 mm up, as many as fit under a 16.75 mm top margin); HOK cutouts in its top and
// bottom faces (two side by side, 4.425 mm off centre, at plus and minus half the connector
// spacing along the depth); two tab pockets in its back face for the backer's tabs; and an
// optional chamfer on its two front vertical edges.
//
// The cutouts are the HOK Connector studio's cutout tool, derived and placed: turned so its width
// runs along the depth, seated base-down at the bottom face, then mirrored across the Right plane,
// the Front plane and the riser's mid-height plane — mirrors rather than patterns because a mirror
// has no direction sign to guess. The tab pockets are cut with a chamfered tool body built here,
// the SCAD's own TopPlateTab delete tool.
//
// Inputs mirror the SCAD customizer: Core_Section_Depth, Total_Height, Slide_Side_Selection, and
// Riser_Front_Chamfer split into an on/off and a size because a zero chamfer is not a feature.
// Deskware's fixed numbers (Riser_Width 22, clearance 0.15, the slide and tab dimensions, the
// openGrid unit of 28 and the plates' 8.5 and 19 mm thicknesses) stay literal in the expressions.
// Reference volumes are OpenSCAD renders of the module (see docs/specs/DESKWARE_PORT_SPEC.md).
import { SketchBuilder } from '../../sketch.mjs';
import {
  extrude, chamfer, mirrorParts, rotateBodies, translateBodies, booleanBodies, derivePartStudio, offsetPlane,
  linearPatternFeatures, queryVariable, suppressedByInput, suppressedByEnumValues, q,
} from '../../features.mjs';
import { quantityInput, booleanInput, enumInput } from '../../lib.mjs';

const DEFAULTS = { coreSectionDepth: 196.5, totalHeight: 107.5, slideSides: 'BOTH', chamferFront: false, frontChamfer: 2 };
const SIDES = ['BOTH', 'LEFT', 'RIGHT', 'NONE'];
const SIDES_ENUM = 'slideSides_conf';

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const RISER_WIDTH = 22;
const PLATES = 8.5 + 19; // Top_Plate_Thickness + Base_Plate_Thickness, taken off Total_Height
const SLIDE_WIDTH = 4;
const SLIDE_HEIGHT = 10.5;
const SLIDE_SPACING = 40;
const SLIDE_FROM_BOTTOM = 11.75;
const SLIDE_TOP_MARGIN = 16.75;
const HOK_INSET = 4.5;
const CUTOUT_HEIGHT = 15.2;
const TAB_WIDTH = 3;
const TAB_DEPTH_ACROSS = 20;
const TAB_INSET = 2;
const TAB_POCKET_DEPTH = 8 + CLEARANCE; // Backer_To_Riser_Tab_Depth + clearance, plus the tool's own clearance below

// Expressions shared by several features.
const WIDTH = `${RISER_WIDTH} mm - ${2 * CLEARANCE} mm`;
const DEPTH = '#coreSectionDepth - 7.5 mm';
const HEIGHT = `#totalHeight - ${PLATES} mm`;
// A unit divisor has to be parenthesised: `x/(40 mm)` is accepted for an integer count, `x/40 mm` is not.
// The 0.0001 inside each floor absorbs the metre-based evaluation of an exact-integer ratio (56/28
// evaluating to 1.9999999 and flooring one short).
const SLIDE_COUNT = `floor((${HEIGHT} - ${SLIDE_FROM_BOTTOM} mm - ${SLIDE_HEIGHT} mm - ${SLIDE_TOP_MARGIN} mm)/(${SLIDE_SPACING} mm) + 1.0001)`;
// HOK_Connector_Spacing_Depth: three openGrid units when the baseplate's grid depth count is even, two when odd.
const GRID_DEPTH_UNITS = 'floor((#coreSectionDepth + 10.5 mm - 36 mm)/(28 mm) + 0.0001)';
const CUTOUT_SPACING = `((${GRID_DEPTH_UNITS})/2 == floor((${GRID_DEPTH_UNITS})/2) ? 84 mm : 56 mm)`;

const nominal = {
  width: RISER_WIDTH - 2 * CLEARANCE,
  depth: DEFAULTS.coreSectionDepth - 7.5,
  height: DEFAULTS.totalHeight - PLATES,
};

/** The riser footprint, centred on the origin. */
function bodySketch() {
  const sketch = new SketchBuilder({ name: 'Riser footprint', plane: 'Top' });
  sketch.loop('footprint', {
    start: [-nominal.width / 2, -nominal.depth / 2], heading: 0,
    anchor: { x: `(${WIDTH})/2`, y: `(${DEPTH})/2` },
  }).run([
    ['move', nominal.width, WIDTH], ['left', 90],
    ['move', nominal.depth, DEPTH], ['left', 90],
    ['move', nominal.width, WIDTH], ['left', 90],
    ['move', nominal.depth, DEPTH],
  ]).close();
  return sketch;
}

/**
 * One drawer-slide groove section on the Front plane (x across the riser, y up): open at the side
 * face, a 45-degree ramp rising inward from the bottom, then the flat back wall. `side` is +1 for
 * the right (+x) face, -1 for the left.
 */
function grooveSketch(side) {
  const sketch = new SketchBuilder({ name: `${side > 0 ? 'Right' : 'Left'} slide groove`, plane: 'Front' });
  const face = side * nominal.width / 2;
  const back = side * (nominal.width / 2 - SLIDE_WIDTH);
  sketch.polygon('groove', [
    [face, SLIDE_FROM_BOTTOM],
    [back, SLIDE_FROM_BOTTOM + SLIDE_WIDTH],
    [back, SLIDE_FROM_BOTTOM + SLIDE_HEIGHT],
    [face, SLIDE_FROM_BOTTOM + SLIDE_HEIGHT],
  ], {
    anchor: { x: `(${WIDTH})/2`, y: `${SLIDE_FROM_BOTTOM} mm` },
    exprs: {
      0: { dx: `${SLIDE_WIDTH} mm`, dy: `${SLIDE_WIDTH} mm` },
      1: `${SLIDE_HEIGHT - SLIDE_WIDTH} mm`,
      2: `${SLIDE_WIDTH} mm`,
    },
  });
  return sketch;
}

/** A fixed construction line through the origin along the sketch plane's y axis. */
function axisSketch(name, plane) {
  const sketch = new SketchBuilder({ name, plane });
  sketch.constructionLine('axis', [0, -10], [0, 10]);
  return sketch;
}

/**
 * The two tab-pocket tools as one sketch on the Front plane: TAB_WIDTH + 2 clearance wide,
 * TAB_DEPTH_ACROSS + 2 clearance tall, centred at mid-height, TAB_WIDTH + 2 TAB_INSET apart.
 */
function tabToolSketch() {
  const sketch = new SketchBuilder({ name: 'Tab pocket tools', plane: 'Front' });
  const w = TAB_WIDTH + 2 * CLEARANCE;
  const h = TAB_DEPTH_ACROSS + 2 * CLEARANCE;
  const centre = (TAB_WIDTH + 2 * TAB_INSET) / 2;
  for (const [id, sign] of [['tabRight', 1], ['tabLeft', -1]]) {
    sketch.rectangle(id, {
      center: [sign * centre, nominal.height / 2], size: [w, h],
      exprs: { cx: `${sign * centre} mm`, cy: `(${HEIGHT})/2`, w: `${w} mm`, h: `${h} mm` },
    });
  }
  return sketch;
}

const grooveSuppression = (side) => (featureJson) => suppressedByEnumValues(featureJson, 'slideSides', SIDES_ENUM, SIDES, side > 0 ? ['LEFT', 'NONE'] : ['RIGHT', 'NONE']);

// OpenSCAD renders of Riser() (snapshot 2026.09.03, --enable=roof). The SCAD's 0.01 mm shiftouts
// leave its grooves 3.99 deep, its cutouts 15.19 deep and its pockets 8.29 deep; this studio uses
// the design values, which removes about 85 mm3 more at the defaults, within the 0.2% allowance.
const REFERENCE = {
  defaults: { volume: 295670.533, size: [21.7, 189, 80] },
  height147: { volume: 446910.204, size: [21.7, 189, 120] },
  depth280: { volume: 430105.796, size: [21.7, 273, 80] },
  chamfer2: { volume: 295429.120, size: [21.7, 189, 80] },
  left: { volume: 308482.862, size: [21.7, 189, 80] },
  none: { volume: 321295.191, size: [21.7, 189, 80] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectRiser = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({ name: 'size', ok: size.every((v, i) => near(v, ref.size[i], 0.02)) && near(body.min[2], 0, 0.02), detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}` });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({ name: 'volume against OpenSCAD', ok: Math.abs(err) < 0.002, detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)` });
  return results;
};

export const model = {
  name: 'Riser',
  references: { hokConnector: 'HOK Connector' },
  configuration: [
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    quantityInput('totalHeight', 'Total height', DEFAULTS.totalHeight, [67.5, 387.5]),
    enumInput('slideSides', 'Slide sides', [
      { id: 'BOTH', name: 'Both' }, { id: 'LEFT', name: 'Left' }, { id: 'RIGHT', name: 'Right' }, { id: 'NONE', name: 'None' },
    ], DEFAULTS.slideSides),
    booleanInput('chamferFront', 'Chamfer front edges', DEFAULTS.chamferFront),
    quantityInput('frontChamfer', 'Front chamfer', DEFAULTS.frontChamfer, [0.2, 10]),
  ],
  steps: [
    { key: 'footprint', make: () => bodySketch().build() },
    { key: 'body', make: (ids) => extrude({ name: 'Riser body', regions: q.sketchRegions(ids.footprint), depth: HEIGHT }) },
    // Before the grooves reach the front face, its only vertical edges are the two corners. The
    // two-argument qParallelPlanes accepts antiparallel planes, so the back face must be excluded explicitly.
    {
      key: 'frontEdges',
      make: (ids) => suppressedByInput(queryVariable({
        name: 'riserFrontEdges', description: 'The two upright edges of the front face',
        query: `query=qIntersection([qSubtraction(qCreatedBy(makeId("${ids.body}"), EntityType.EDGE), qCapEntity(makeId("${ids.body}"), CapType.EITHER, EntityType.EDGE)), qLoopEdges(qParallelPlanes(qCreatedBy(makeId("${ids.body}"), EntityType.FACE), vector(0, -1, 0), false))]);`,
      }), 'chamferFront', false),
    },
    { key: 'frontChamfer', make: () => suppressedByInput(chamfer({ name: 'Front chamfer', edges: q.variable('riserFrontEdges'), width: '#frontChamfer' }), 'chamferFront', false) },
    { key: 'rightGroove', make: () => grooveSketch(+1).build() },
    { key: 'rightGrooveCut', make: (ids) => grooveSuppression(+1)(extrude({ name: 'Right groove cut', regions: q.sketchRegions(ids.rightGroove), operation: 'REMOVE', depth: '#coreSectionDepth', symmetric: true })) },
    { key: 'rightGroovePattern', make: (ids) => grooveSuppression(+1)(linearPatternFeatures({ name: 'Right grooves', featureIds: [ids.rightGrooveCut], direction: q.plane('Top'), distance: `${SLIDE_SPACING} mm`, count: SLIDE_COUNT })) },
    { key: 'leftGroove', make: () => grooveSketch(-1).build() },
    { key: 'leftGrooveCut', make: (ids) => grooveSuppression(-1)(extrude({ name: 'Left groove cut', regions: q.sketchRegions(ids.leftGroove), operation: 'REMOVE', depth: '#coreSectionDepth', symmetric: true })) },
    { key: 'leftGroovePattern', make: (ids) => grooveSuppression(-1)(linearPatternFeatures({ name: 'Left grooves', featureIds: [ids.leftGrooveCut], direction: q.plane('Top'), distance: `${SLIDE_SPACING} mm`, count: SLIDE_COUNT })) },
    { key: 'zAxis', make: () => axisSketch('Z axis', 'Front').build() },
    {
      key: 'cutoutTool',
      make: (ids, refs) => derivePartStudio({
        name: 'HOK cutout tool',
        reference: refs.hokConnector,
        partQuery: `query = qUnion([ qCreatedBy(makeId("${refs.hokConnector.features['Cutout tool body']}"), EntityType.BODY) ]);`,
      }),
    },
    { key: 'toolTurn', make: (ids) => rotateBodies({ name: 'Turn tool along depth', bodies: q.bodiesOf(ids.cutoutTool), axis: q.constructionEdges(ids.zAxis), angle: '90 deg' }) },
    { key: 'toolPlace', make: (ids) => translateBodies({ name: 'Seat tool at bottom', bodies: q.bodiesOf(ids.cutoutTool), dx: `-(${HOK_INSET} mm - ${CLEARANCE / 2} mm)`, dy: `-${CUTOUT_SPACING}/2`, dz: `${CUTOUT_HEIGHT / 2} mm` }) },
    { key: 'toolMirrorX', make: (ids) => mirrorParts({ name: 'Second tool across', bodies: q.bodiesOf(ids.cutoutTool), plane: q.plane('Right') }) },
    { key: 'toolMirrorY', make: (ids) => mirrorParts({ name: 'Tools front and back', bodies: q.bodiesOfAll([ids.cutoutTool, ids.toolMirrorX]), plane: q.plane('Front') }) },
    { key: 'midPlane', make: () => offsetPlane({ name: 'Mid height', plane: q.plane('Top'), offset: `(${HEIGHT})/2` }) },
    { key: 'toolMirrorZ', make: (ids) => mirrorParts({ name: 'Tools top and bottom', bodies: q.bodiesOfAll([ids.cutoutTool, ids.toolMirrorX, ids.toolMirrorY]), plane: `query=qCreatedBy(makeId("${ids.midPlane}"), EntityType.FACE);` }) },
    { key: 'cutouts', make: (ids) => booleanBodies({ name: 'HOK cutouts', operation: 'SUBTRACTION', tools: q.bodiesOfAll([ids.cutoutTool, ids.toolMirrorX, ids.toolMirrorY, ids.toolMirrorZ]), targets: q.bodiesOf(ids.body) }) },
    { key: 'tabTools', make: () => tabToolSketch().build() },
    { key: 'tabToolBodies', make: (ids) => extrude({ name: 'Tab pocket tool bodies', regions: q.sketchRegions(ids.tabTools), depth: `${TAB_POCKET_DEPTH + CLEARANCE} mm`, symmetric: true }) },
    // TopPlateTab's delete tool is chamfered on every edge but its base: here the floor edges (the -y end) and the four edges running along the depth.
    {
      key: 'tabToolEdges',
      make: (ids) => queryVariable({
        name: 'tabToolEdges', description: 'Every edge of the tab tools but their mouths',
        query: `query=qUnion([qCoincidesWithPlane(qCreatedBy(makeId("${ids.tabToolBodies}"), EntityType.EDGE), plane(vector(0, ${-(TAB_POCKET_DEPTH + CLEARANCE) / 2}, 0) * millimeter, vector(0, 1, 0))), qParallelEdges(qCreatedBy(makeId("${ids.tabToolBodies}"), EntityType.EDGE), vector(0, 1, 0))]);`,
      }),
    },
    { key: 'tabToolChamfer', make: () => chamfer({ name: 'Tab pocket tool chamfer', edges: q.variable('tabToolEdges'), width: '0.5 mm' }) },
    { key: 'tabToolPlace', make: (ids) => translateBodies({ name: 'Seat tab tools in back face', bodies: q.bodiesOf(ids.tabToolBodies), dy: `(${DEPTH})/2 - ${(TAB_POCKET_DEPTH + CLEARANCE) / 2} mm` }) },
    { key: 'tabPockets', make: (ids) => booleanBodies({ name: 'Backer tab pockets', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.tabToolBodies), targets: q.bodiesOf(ids.body) }) },
  ],
  partName: () => 'Riser',
  checks: [
    { label: 'defaults', configuration: null, expect: expectRiser(REFERENCE.defaults), scad: scad({}) },
    { label: 'totalHeight 147.5', configuration: { totalHeight: 147.5 }, expect: expectRiser(REFERENCE.height147), scad: scad({ Total_Height: 147.5 }) },
    { label: 'coreSectionDepth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectRiser(REFERENCE.depth280), scad: scad({ Core_Section_Depth: 280.5 }) },
    { label: 'front chamfer 2 mm', configuration: { chamferFront: true, frontChamfer: 2 }, expect: expectRiser(REFERENCE.chamfer2), scad: scad({ Riser_Front_Chamfer: 2 }) },
    { label: 'slides left only', configuration: { slideSides: 'LEFT' }, expect: expectRiser(REFERENCE.left), scad: scad({ Slide_Side_Selection: 'LEFT' }) },
    { label: 'no slides', configuration: { slideSides: 'NONE' }, expect: expectRiser(REFERENCE.none), scad: scad({ Slide_Side_Selection: 'NONE' }) },
  ],
};

/** The OpenSCAD render of Riser() with the given customizer overrides, for the face comparison. */
function scad(assignments) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call: 'Riser(slideSides = Slide_Side_Selection, chamfer = Riser_Front_Chamfer);',
  };
}
