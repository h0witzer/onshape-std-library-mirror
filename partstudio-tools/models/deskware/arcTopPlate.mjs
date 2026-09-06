// arcTopPlate.mjs — the Deskware Arc Series Top Plate as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, module topPlateBuilderPath with arc != 0. The
// same twelve-sided profile as the straight Top Plate, swept along an arc instead of a line: the
// arc's radius is the riser's half depth plus the customizer's Core_Radius, and its angle is
// Degrees_of_Arc. Two tab pockets in the bottom face take the tabs the curved riser and baseplate
// stand up, one at each end.
//
// FRAME. Built about the ARC CENTRE, at the origin, with the plate bulging toward +y and standing
// symmetric about x = 0. The source's frame is an artifact: BOSL2 anchors the swept solid to its
// bounding box — a box that even depends on Core_Section_Width, which the curved geometry never
// uses — and then rotates it. Where that puts the render is read off OpenSCAD's own evaluation
// (`frameShift` in scad-csg.mjs) and the render is moved onto this frame before the faces are
// compared, so nothing here reasons about it.
//
// CONSTRUCTION. A profile carried round a circular arc is a REVOLVE about the arc's centre, and
// that is what it is here — not a sweep along a drawn arc, which is a sketch to solve and, placed by
// its centre and both ends, an over-defined one. Half the plate, mirrored: the profile sits on the
// Right plane at the arc's midpoint, is revolved through half the arc, and the half is mirrored
// across that plane. The source sweeps the whole arc and attaches a pocket to each end cap.
//
// The pocket is where the source puts it: attached to the end cap and moved 7.5 mm back along the
// cap's own tangent — a STRAIGHT offset, not an arc length, which is why its centre lands at
// sqrt(R^2 + 7.5^2) from the arc centre rather than at R, and OpenSCAD's evaluation shows it there.
// So the tool is drawn 7.5 mm along the arc's midpoint tangent and turned about the axis by half the
// arc, which is the same thing said with a rotation.
//
// Inputs mirror the SCAD customizer: Core_Section_Depth, Degrees_of_Arc, Core_Radius, and the top
// plate's recess and lip width. Core_Section_Width is not one — the arc branch never reads it.
import { SketchBuilder } from '../../sketch.mjs';
import { revolve, extrude, chamfer, translateBodies, rotateBodies, mirrorParts, booleanBodies, mateConnector, queryVariable, q } from '../../features.mjs';
import { quantityInput, angleInput } from '../../lib.mjs';
import { frameShift } from '../../scad-csg.mjs';

const DEFAULTS = { coreSectionDepth: 196.5, arc: 45, coreRadius: 50, topPlateRecess: 1, topPlateLipWidth: 0.5 };

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const PLATE_THICKNESS = 8.5; // Top_Plate_Thickness, before the recess is added on top of it
const BOTTOM_CHAMFER = 6; // Top_Bot_Plates_Interface_Chamfer * 2
const TOP_CHAMFER = 2; // topChamfer
// Top_Plate_Depth = (Core_Section_Depth + 10.5) + Top_Bot_Plates_Interface_Chamfer*2 - Top_Plate_Clearance*2
const DEPTH_OVER_CORE = 10.5 + 6 - 2;
const RISER_DEPTH_UNDER_CORE = 7.5; // Riser_Depth = Core_Section_Depth - 7.5
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = 4;
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const POCKET_DEPTH = TAB_HEIGHT + CLEARANCE;
const TAB_CENTRE_FROM_END = TAB_FROM_END + TAB_WIDTH / 2;

const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
// The path's radius: the riser's half depth plus the customizer's radius.
const RADIUS = `(#coreSectionDepth - ${RISER_DEPTH_UNDER_CORE} mm)/2 + #coreRadius`;
const HALF_ARC = '#arc/2';
const MIDDLE = `#topPlateRecess + ${PLATE_THICKNESS - BOTTOM_CHAMFER - TOP_CHAMFER} mm`;

const nominal = (() => {
  const depth = DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE;
  const radius = (DEFAULTS.coreSectionDepth - RISER_DEPTH_UNDER_CORE) / 2 + DEFAULTS.coreRadius;
  return {
    depth,
    radius,
    middle: DEFAULTS.topPlateRecess + PLATE_THICKNESS - BOTTOM_CHAMFER - TOP_CHAMFER,
    recess: DEFAULTS.topPlateRecess,
    lip: DEFAULTS.topPlateLipWidth,
  };
})();

/**
 * The swept profile, on the Right plane — its own x runs along the plate's depth, which is the
 * radial direction here, and its y up. Centred on the path radius, so that the plate's inner edge
 * is half a depth inside the arc and its outer edge half a depth beyond it. Traced clockwise from
 * the bottom inner corner, up the inner chamfer and over the top.
 */
function profileSketch() {
  const sketch = new SketchBuilder({ name: 'Plate profile', plane: 'Right' });
  const { depth, radius, middle, recess, lip } = nominal;
  const bottomDiagonal = `(${BOTTOM_CHAMFER} mm)*sqrt(2)`;
  const topDiagonal = `(${TOP_CHAMFER} mm)*sqrt(2)`;
  const floorWidth = `(${DEPTH}) - ${2 * TOP_CHAMFER} mm - 2*#topPlateLipWidth`;
  sketch.loop('profile', {
    start: [radius - depth / 2 + BOTTOM_CHAMFER, 0], heading: 135,
    anchor: { x: `(${RADIUS}) - (${DEPTH})/2 + ${BOTTOM_CHAMFER} mm` },
  }).run([
    ['move', BOTTOM_CHAMFER * Math.SQRT2, bottomDiagonal],
    ['right', 45], ['move', middle, MIDDLE],
    ['right', 45], ['move', TOP_CHAMFER * Math.SQRT2, topDiagonal],
    ['right', 45], ['move', lip, '#topPlateLipWidth'],
    ['right', 90], ['move', recess, '#topPlateRecess'],
    ['left', 90], ['move', depth - 2 * TOP_CHAMFER - 2 * lip, floorWidth],
    ['left', 90], ['move', recess, '#topPlateRecess'],
    ['right', 90], ['move', lip, '#topPlateLipWidth'],
    ['right', 45], ['move', TOP_CHAMFER * Math.SQRT2, topDiagonal],
    ['right', 45], ['move', middle, MIDDLE],
    ['right', 45], ['move', BOTTOM_CHAMFER * Math.SQRT2, bottomDiagonal],
    ['right', 45], ['move', depth - 2 * BOTTOM_CHAMFER, `(${DEPTH}) - ${2 * BOTTOM_CHAMFER} mm`],
  ]).close();
  return sketch;
}

/**
 * The pocket tool where it would sit if the plate's end were at the arc's midpoint: a clearance
 * larger than the tab all round, its centre TAB_CENTRE_FROM_END along the midpoint's tangent. Turned
 * through half the arc it lands on the end cap the source attached it to.
 */
function tabToolSketch() {
  const sketch = new SketchBuilder({ name: 'Tab pocket tool', plane: 'Top' });
  sketch.rectangle('tab', {
    center: [TAB_CENTRE_FROM_END, nominal.radius], size: [TAB_WIDTH + 2 * CLEARANCE, TAB_ACROSS + 2 * CLEARANCE],
    exprs: { cx: `${TAB_CENTRE_FROM_END} mm`, cy: RADIUS, w: `${TAB_WIDTH + 2 * CLEARANCE} mm`, h: `${TAB_ACROSS + 2 * CLEARANCE} mm` },
  });
  return sketch;
}

// OpenSCAD renders of topPlateBuilderPath with the arc on (snapshot 2026.09.03, $fn = 150 as the
// source calls it). Volumes carry the render's own faceting of the arc: a 45 degree arc at $fn =
// 150 is nineteen chords, which is what the size figures measure too.
const REFERENCE = {
  defaults: { volume: 198975.99, size: [191.338, 213.916, 9.500] },
  arc60radius70: { volume: 302298.26, size: [269.997, 218.846, 9.500] },
  arc90: { volume: 398491.39, size: [353.551, 222.424, 9.500] },
  arc20: { volume: 88137.13, size: [86.821, 211.546, 9.500] },
  depth280: { volume: 361521.25, size: [255.628, 297.898, 9.500] },
  recess3: { volume: 200110.57, size: [191.338, 213.916, 11.500] },
  lip2: { volume: 199316.37, size: [191.338, 213.916, 9.500] },
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectPlate = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], ref.sizeTol ?? 0.1)) && near(body.min[2], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < (ref.volumeTol ?? 0.002),
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/**
 * The OpenSCAD render of the curved top plate with the given customizer overrides, moved onto this
 * studio's frame by however far the source's evaluation put the arc centre from the origin.
 */
function scad(assignments) {
  const spec = {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, Enable_Curve_Mode: true, ...assignments },
    call: 'topPlateBuilderPath(Top_Plate_Depth, Core_Section_Width, arc=Degrees_of_Arc, radius=Core_Radius, totalHeight = Top_Plate_Thickness + topLipHeight, bottomChamfer = Top_Bot_Plates_Interface_Chamfer*2, topChamfer = topChamfer, topInset = topLipWidth, topRecess = topLipHeight, $fn=150, anchor=BOT);',
  };
  return { ...spec, translate: () => frameShift(spec) };
}

export const model = {
  name: 'Arc Top Plate',
  configuration: [
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    angleInput('arc', 'Degrees of arc', DEFAULTS.arc, [1, 180]),
    quantityInput('coreRadius', 'Core radius', DEFAULTS.coreRadius, [0, 2000]),
    quantityInput('topPlateRecess', 'Top plate recess', DEFAULTS.topPlateRecess, [0.1, 20]),
    quantityInput('topPlateLipWidth', 'Top plate lip width', DEFAULTS.topPlateLipWidth, [0.1, 10]),
  ],
  steps: [
    { key: 'profile', make: () => profileSketch().build() },
    // The arc's axis is a mate connector at the origin — its z is the world's, and there is nothing
    // to draw. Every revolve, turn and pattern about the arc centre selects it.
    { key: 'axis', make: () => mateConnector({ name: 'Arc axis' }) },
    // Half the plate: the profile revolved through half the arc about the axis at the arc centre.
    { key: 'body', make: (ids) => revolve({ name: 'Half plate', regions: q.sketchRegions(ids.profile), axis: q.mateConnectors([ids.axis]), angle: HALF_ARC }) },
    { key: 'tabTool', make: () => tabToolSketch().build() },
    { key: 'tabToolBody', make: (ids) => extrude({ name: 'Tab pocket tool body', regions: q.sketchRegions(ids.tabTool), depth: `${POCKET_DEPTH} mm`, symmetric: true }) },
    // TopPlateTab's delete tool is chamfered on every edge but its base: the top cap's edges and
    // the four running up the sides. The mouth stays sharp, so the pocket opens at full size.
    {
      key: 'tabToolEdges',
      make: (ids) => queryVariable({
        name: 'tabToolEdges', description: 'Every edge of the tab tool but its mouth',
        query: `query=qUnion([qCoincidesWithPlane(qCreatedBy(makeId("${ids.tabToolBody}"), EntityType.EDGE), plane(vector(0, 0, ${POCKET_DEPTH / 2}) * millimeter, vector(0, 0, 1))), qParallelEdges(qCreatedBy(makeId("${ids.tabToolBody}"), EntityType.EDGE), vector(0, 0, 1))]);`,
      }),
    },
    { key: 'tabToolChamfer', make: () => chamfer({ name: 'Tab pocket tool chamfer', edges: q.variable('tabToolEdges'), width: `${TAB_CHAMFER} mm` }) },
    { key: 'tabToolPlace', make: (ids) => translateBodies({ name: 'Seat the tool in the bottom face', bodies: q.bodiesOf(ids.tabToolBody), dz: `${POCKET_DEPTH / 2} mm` }) },
    { key: 'tabToolTurn', make: (ids) => rotateBodies({ name: 'Turn the tool to the end of the arc', bodies: q.bodiesOf(ids.tabToolBody), axis: q.mateConnectors([ids.axis]), angle: HALF_ARC }) },
    { key: 'tabPocket', make: (ids) => booleanBodies({ name: 'Tab pocket', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.tabToolBody), targets: q.bodiesOf(ids.body) }) },
    { key: 'whole', make: (ids) => mirrorParts({ name: 'Other half', bodies: q.bodiesOf(ids.body), plane: q.plane('Right'), operation: 'ADD' }) },
  ],
  partName: () => 'Arc Top Plate',
  // The render's arc is chords, so its curved chamfers and sides are rings of facets about the z
  // axis; `facetedAbout` has the comparison take those out and match the faces that are planar in
  // both. The size allowance is the chord's sag at $fn = 150 — a 45 degree arc in nineteen chords
  // peaks 0.05 mm inside the true arc.
  checks: [
    { label: 'defaults', configuration: null, expect: expectPlate(REFERENCE.defaults), scad: scad({}), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'arc 60, radius 70', configuration: { arc: '60+degree', coreRadius: 70 }, expect: expectPlate(REFERENCE.arc60radius70), scad: scad({ Degrees_of_Arc: 60, Core_Radius: 70 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'arc 90', configuration: { arc: '90+degree' }, expect: expectPlate(REFERENCE.arc90), scad: scad({ Degrees_of_Arc: 90 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'arc 20', configuration: { arc: '20+degree' }, expect: expectPlate(REFERENCE.arc20), scad: scad({ Degrees_of_Arc: 20 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'core depth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectPlate(REFERENCE.depth280), scad: scad({ Core_Section_Depth: 280.5 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'recess 3', configuration: { topPlateRecess: 3 }, expect: expectPlate(REFERENCE.recess3), scad: scad({ Top_Plate_Recess: 3 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
    { label: 'lip 2', configuration: { topPlateLipWidth: 2 }, expect: expectPlate(REFERENCE.lip2), scad: scad({ Top_Plate_Lip_Width: 2 }), minFaceArea: 5, facetedAbout: [0, 0, 1] },
  ],
};
