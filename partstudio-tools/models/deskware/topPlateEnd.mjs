// topPlateEnd.mjs — the Deskware Top Plate end pieces as one configurable Part Studio.
//
// Source: QuackWorks `Deskware/Deskware_Main.scad`, modules TopPlateEndSquared and
// TopPlateEndRoundNew. Both hand a flat outline to topPlateBuilderShape, which raises it into a
// plate the same way the core plate's swept profile does: a 6 mm chamfer up from the bottom, a
// 2 mm chamfer in to the top, and a recess sunk into the top inset by the chamfer plus the lip.
// The SCAD builds those with roof(), a straight skeleton truncated at the chamfer height, which
// over a convex outline is exactly a constant-offset chamfer, so each becomes one Onshape chamfer
// on a cap's loop of edges. The whole shape is then halved, because an end piece is half of a
// symmetric plate; a single tab pocket survives that cut.
//
// One outline per End_Style, because a straight skeleton and a chamfer part company on a corner
// rounded tighter than the chamfer is wide. roof() keeps offsetting inward and simply runs out of
// arc, mitering the two straight edges: measured on the SCAD's own render at a 1 mm rounding, the
// bottom face's corner is exactly square. Onshape's chamfer wants one offset valid across the whole
// face and refuses with "Distance of chamfer on face too large", at any radius below the chamfer
// width and at no radius at or above it. So the SCAD's Squared style, a 1 mm rounding, is drawn
// here with the square corner its own chamfer already produces; the rounded square keeps its radius
// as an input floored at the chamfer width; and the round style is a circle.
//
// Two places where the source disagrees with itself, both resolved towards the assembly:
//   * mw_plate_5 gives the round end Base_Plate_Depth while the assembly view gives it
//     Top_Plate_Depth, 4 mm larger. Only the latter meets the core plate's depth, so it is used.
//   * the tab pocket. TopPlateTab accepts an `anchor` parameter and never passes it to its cuboid,
//     so the tool is centred where the caller asked for it to sit on its base -- which is what
//     makes it work at all, since anchoring it as asked would leave the pocket a sealed void
//     inside the plate. But the `up()` that centres it raises by half the NOMINAL tab height where
//     the tool is a clearance taller, so it sits 0.075 low and the pocket comes out 4.065 deep
//     against the core plate's 4.14. The same tab goes into both, so both cut the design 4.15
//     here; the face check carries that as a declared deviation rather than a loosened tolerance.
import { SketchBuilder } from '../../sketch.mjs';
import {
  extrude, chamfer, translateBodies, booleanBodies, offsetPlane, queryVariable, suppressedByEnumValues, q,
} from '../../features.mjs';
import { quantityInput, enumInput } from '../../lib.mjs';

const DEFAULTS = { coreSectionDepth: 196.5, topPlateRecess: 1, topPlateLipWidth: 0.5, endStyle: 'ROUNDED_SQUARE', cornerRadius: 50 };
const STYLES = ['SQUARED', 'ROUNDED_SQUARE', 'ROUNDED'];
const STYLE_ENUM = 'endStyle_conf';

// Deskware constants (Deskware_Main.scad, hidden section).
const CLEARANCE = 0.15;
const PLATE_THICKNESS = 8.5; // Top_Plate_Thickness, before the recess is added on top of it
const BOTTOM_CHAMFER = 6; // Top_Bot_Plates_Interface_Chamfer * 2
const TOP_CHAMFER = 2; // topChamfer
const DEPTH_OVER_CORE = 10.5 + 6 - 2; // Top_Plate_Depth over Core_Section_Depth
const END_HALF_WIDTH = 89; // baseplateEndAngleDistance; the rectangle is twice this and then halved
const TAB_WIDTH = 3;
const TAB_ACROSS = 20;
const TAB_HEIGHT = 4;
const TAB_FROM_END = 6;
const TAB_CHAMFER = 0.5;
const TOOL_HEIGHT = TAB_HEIGHT + CLEARANCE;

const DEPTH = `#coreSectionDepth + ${DEPTH_OVER_CORE} mm`;
const HEIGHT = `${PLATE_THICKNESS} mm + #topPlateRecess`;
// offset(delta = -topInset - topChamfer): how far the recess is set in from the outline.
const RECESS_INSET = `${TOP_CHAMFER} mm + #topPlateLipWidth`;
// A wide lip on a tight corner would offset the recess to a negative radius, which no sketch can
// hold; OpenSCAD's delta offset squares such a corner off, and a hairline radius is the same shape.
const RECESS_RADIUS = `max(#cornerRadius - (${RECESS_INSET}), 0.05 mm)`;

const nominal = {
  depth: DEFAULTS.coreSectionDepth + DEPTH_OVER_CORE,
  height: PLATE_THICKNESS + DEFAULTS.topPlateRecess,
  radius: DEFAULTS.cornerRadius,
  inset: TOP_CHAMFER + DEFAULTS.topPlateLipWidth,
};

/** Each style's outline, and the same outline inset for its recess, both centred on the origin. */
const OUTLINES = {
  SQUARED: {
    outline: (sketch) => sketch.rectangle('outline', {
      center: [0, 0], size: [2 * END_HALF_WIDTH, nominal.depth],
      exprs: { cx: '0 mm', cy: '0 mm', w: `${2 * END_HALF_WIDTH} mm`, h: DEPTH },
    }),
    recess: (sketch) => sketch.rectangle('recess', {
      center: [0, 0], size: [2 * (END_HALF_WIDTH - nominal.inset), nominal.depth - 2 * nominal.inset],
      exprs: { cx: '0 mm', cy: '0 mm', w: `${2 * END_HALF_WIDTH} mm - 2*(${RECESS_INSET})`, h: `(${DEPTH}) - 2*(${RECESS_INSET})` },
    }),
  },
  ROUNDED_SQUARE: {
    outline: (sketch) => sketch.roundedRectangle('outline', {
      center: [0, 0], size: [2 * END_HALF_WIDTH, nominal.depth], radius: nominal.radius,
      exprs: { cx: '0 mm', cy: '0 mm', w: `2*(${END_HALF_WIDTH} mm)`, h: DEPTH, radius: '#cornerRadius' },
    }),
    recess: (sketch) => sketch.roundedRectangle('recess', {
      center: [0, 0], size: [2 * (END_HALF_WIDTH - nominal.inset), nominal.depth - 2 * nominal.inset],
      radius: nominal.radius - nominal.inset,
      exprs: {
        cx: '0 mm', cy: '0 mm',
        w: `2*(${END_HALF_WIDTH} mm - (${RECESS_INSET}))`, h: `(${DEPTH}) - 2*(${RECESS_INSET})`,
        radius: RECESS_RADIUS,
      },
    }),
  },
  ROUNDED: {
    outline: (sketch) => sketch.circle('outline', { radius: nominal.depth / 2, exprs: { radius: `(${DEPTH})/2` } }),
    recess: (sketch) => sketch.circle('recess', { radius: nominal.depth / 2 - nominal.inset, exprs: { radius: `(${DEPTH})/2 - (${RECESS_INSET})` } }),
  },
};

const outlineSketch = (style, which, name, plane) => {
  const sketch = new SketchBuilder({ name, plane });
  OUTLINES[style][which](sketch);
  return sketch.build();
};

/** The half of the plate that is cut away. */
function halfCutSketch() {
  const sketch = new SketchBuilder({ name: 'Half to remove', plane: 'Top' });
  sketch.rectangle('half', {
    center: [nominal.depth / 2, 0], size: [nominal.depth, 2 * nominal.depth],
    exprs: { cx: `(${DEPTH})/2`, cy: '0 mm', w: DEPTH, h: `2*(${DEPTH})` },
  });
  return sketch;
}

function tabToolSketch() {
  const sketch = new SketchBuilder({ name: 'Tab pocket tool', plane: 'Top' });
  const across = TAB_WIDTH + 2 * CLEARANCE;
  const along = TAB_ACROSS + 2 * CLEARANCE;
  // xcopies(spacing = TopPlateTabWidth + TabDistanceFromOutsideEdge*2): the copy the cut keeps.
  const centre = (TAB_WIDTH + 2 * TAB_FROM_END) / 2;
  sketch.rectangle('tab', {
    center: [-centre, 0], size: [across, along],
    exprs: { cx: `${-centre} mm`, cy: '0 mm', w: `${across} mm`, h: `${along} mm` },
  });
  return sketch;
}

const regionsOf = (...sketchIds) => `query=qUnion([${sketchIds.map((s) => `qSketchRegion(makeId("${s}"), true)`).join(', ')}]);`;
const suppressUnless = (style) => (featureJson) => suppressedByEnumValues(featureJson, 'endStyle', STYLE_ENUM, STYLES, STYLES.filter((s) => s !== style));

// OpenSCAD renders (snapshot 2026.09.03, --enable=roof). The round style's outline is a 150-gon, so
// its render is 0.03% under a true circle and its bounding box 0.046 mm narrow; the tolerances below
// allow for that. Its chamfer facets are about 37 mm2, which is why its face check floors at 40.
// The squared render keeps the SCAD's 1 mm rounding, so its corners read as an extent difference.
const REFERENCE = {
  roundedSquare: { volume: 144294.837, size: [89, 211, 9.5], sizeTol: 0.02 },
  squared: { volume: 152703.006, size: [89, 211, 9.5], sizeTol: 0.02 },
  round: { volume: 142624.758, size: [105.5, 210.954, 9.5], sizeTol: 0.06 },
  depth280: { volume: 206378.103, size: [89, 295, 9.5], sizeTol: 0.02 },
  recess3: { volume: 146005.541, size: [89, 211, 11.5], sizeTol: 0.02 },
  lip2: { volume: 144798.118, size: [89, 211, 9.5], sizeTol: 0.02 },
};

// The one face this studio means to put somewhere the render does not; see the header.
const POCKET_FLOOR = {
  reason: 'tab pocket floor at 4.15, the design depth the core plate also cuts, against the render 4.065',
  matches: (f) => f.n[2] < -0.99 && f.d > -4.2 && f.d < -4.0 && Math.abs(f.area - 44.39) < 1,
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectEnd = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], ref.sizeTol)) && near(body.min[2], 0, 0.02) && near(body.max[0], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}, cut face at x = ${body.max[0].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < 0.002,
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)`,
  });
  return results;
};

/** The OpenSCAD render of one end style with the given customizer overrides. */
function scad(call, assignments = {}) {
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true, ...assignments },
    call,
  };
}

const RECTANGLE_CALL = 'TopPlateEndSquared(width = baseplateEndAngleDistance*2, depth = Top_Plate_Depth, radius = Rounded_Square_Rounding, thickness = Top_Plate_Thickness, topRecess = topLipHeight, half=LEFT);';
const ROUND_CALL = 'TopPlateEndRoundNew(depth = Top_Plate_Depth, thickness = Top_Plate_Thickness, topRecess = topLipHeight, half=LEFT);';

export const model = {
  name: 'Top Plate End',
  configuration: [
    quantityInput('coreSectionDepth', 'Core section depth', DEFAULTS.coreSectionDepth, [112.5, 840.5]),
    enumInput('endStyle', 'End style', [
      { id: 'SQUARED', name: 'Squared' }, { id: 'ROUNDED_SQUARE', name: 'Rounded square' }, { id: 'ROUNDED', name: 'Rounded' },
    ], DEFAULTS.endStyle),
    quantityInput('cornerRadius', 'Corner radius', DEFAULTS.cornerRadius, [BOTTOM_CHAMFER, 100]),
    quantityInput('topPlateRecess', 'Top plate recess', DEFAULTS.topPlateRecess, [0.1, 20]),
    quantityInput('topPlateLipWidth', 'Top plate lip width', DEFAULTS.topPlateLipWidth, [0.1, 10]),
  ],
  steps: [
    { key: 'squaredOutline', make: () => suppressUnless('SQUARED')(outlineSketch('SQUARED', 'outline', 'Squared outline', 'Top')) },
    { key: 'rectOutline', make: () => suppressUnless('ROUNDED_SQUARE')(outlineSketch('ROUNDED_SQUARE', 'outline', 'Rounded square outline', 'Top')) },
    { key: 'roundOutline', make: () => suppressUnless('ROUNDED')(outlineSketch('ROUNDED', 'outline', 'Round outline', 'Top')) },
    // Whichever of the three the style leaves standing. Named, because the two it suppresses
    // resolve to nothing and a selection frozen at one style names nothing at the others.
    { key: 'outlineRegions', make: (ids) => queryVariable({ name: 'plateOutline', description: 'The active end outline', query: regionsOf(ids.squaredOutline, ids.rectOutline, ids.roundOutline) }) },
    { key: 'body', make: () => extrude({ name: 'Plate body', regions: q.variable('plateOutline'), depth: HEIGHT }) },
    // roof() truncated at the chamfer height, over a convex outline, is a constant-offset chamfer.
    { key: 'bottomEdges', make: (ids) => queryVariable({ name: 'plateBottomEdges', description: 'The plate outline at the bottom face', query: `query=qCapEntity(makeId("${ids.body}"), CapType.START, EntityType.EDGE);` }) },
    { key: 'bottomChamfer', make: () => chamfer({ name: 'Bottom chamfer', edges: q.variable('plateBottomEdges'), width: `${BOTTOM_CHAMFER} mm` }) },
    { key: 'topEdges', make: (ids) => queryVariable({ name: 'plateTopEdges', description: 'The plate outline at the top face', query: `query=qCapEntity(makeId("${ids.body}"), CapType.END, EntityType.EDGE);` }) },
    { key: 'topChamfer', make: () => chamfer({ name: 'Top chamfer', edges: q.variable('plateTopEdges'), width: `${TOP_CHAMFER} mm` }) },
    { key: 'topPlane', make: () => offsetPlane({ name: 'Top of plate', plane: q.plane('Top'), offset: HEIGHT }) },
    { key: 'squaredRecess', make: (ids) => suppressUnless('SQUARED')(outlineSketch('SQUARED', 'recess', 'Squared recess', `query=qCreatedBy(makeId("${ids.topPlane}"), EntityType.FACE);`)) },
    { key: 'rectRecess', make: (ids) => suppressUnless('ROUNDED_SQUARE')(outlineSketch('ROUNDED_SQUARE', 'recess', 'Rounded square recess', `query=qCreatedBy(makeId("${ids.topPlane}"), EntityType.FACE);`)) },
    { key: 'roundRecess', make: (ids) => suppressUnless('ROUNDED')(outlineSketch('ROUNDED', 'recess', 'Round recess', `query=qCreatedBy(makeId("${ids.topPlane}"), EntityType.FACE);`)) },
    { key: 'recessRegions', make: (ids) => queryVariable({ name: 'recessOutline', description: 'The active recess outline', query: regionsOf(ids.squaredRecess, ids.rectRecess, ids.roundRecess) }) },
    { key: 'recessCut', make: () => extrude({ name: 'Recess', regions: q.variable('recessOutline'), operation: 'REMOVE', depth: '#topPlateRecess', oppositeDirection: true }) },
    { key: 'halfCut', make: () => halfCutSketch().build() },
    { key: 'halfRemove', make: (ids) => extrude({ name: 'Halve the plate', regions: q.sketchRegions(ids.halfCut), operation: 'REMOVE', depth: `4*(${HEIGHT})`, symmetric: true }) },
    { key: 'tabTool', make: () => tabToolSketch().build() },
    { key: 'tabToolBody', make: (ids) => extrude({ name: 'Tab pocket tool body', regions: q.sketchRegions(ids.tabTool), depth: `${TOOL_HEIGHT} mm`, symmetric: true }) },
    // TopPlateTab's delete tool is chamfered on every edge but its base, so the pocket opens at full size.
    {
      key: 'tabToolEdges',
      make: (ids) => queryVariable({
        name: 'tabToolEdges', description: 'Every edge of the tab tool but its mouth',
        query: `query=qUnion([qCoincidesWithPlane(qCreatedBy(makeId("${ids.tabToolBody}"), EntityType.EDGE), plane(vector(0, 0, ${TOOL_HEIGHT / 2}) * millimeter, vector(0, 0, 1))), qParallelEdges(qCreatedBy(makeId("${ids.tabToolBody}"), EntityType.EDGE), vector(0, 0, 1))]);`,
      }),
    },
    { key: 'tabToolChamfer', make: () => chamfer({ name: 'Tab pocket tool chamfer', edges: q.variable('tabToolEdges'), width: `${TAB_CHAMFER} mm` }) },
    // Seated on the bottom face, which is 0.075 higher than the SCAD puts it: its up() raises the
    // tool by half the NOMINAL tab height where the tool is a clearance taller than that, so its
    // pocket comes out 4.065 deep against the core plate's 4.14 for the same 4 mm tab. Both plates
    // take the same tab, so both cut the design depth here; see the spec's ledger.
    { key: 'tabToolPlace', make: (ids) => translateBodies({ name: 'Seat tab tool in bottom face', bodies: q.bodiesOf(ids.tabToolBody), dz: `${TOOL_HEIGHT / 2} mm` }) },
    { key: 'tabPocket', make: (ids) => booleanBodies({ name: 'Tab pocket', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.tabToolBody), targets: q.bodiesOf(ids.body) }) },
  ],
  partName: () => 'Top Plate End',
  checks: [
    { label: 'rounded square', configuration: null, expect: expectEnd(REFERENCE.roundedSquare), scad: scad(RECTANGLE_CALL), minFaceArea: 20, knownDeviations: [POCKET_FLOOR] },
    { label: 'squared', configuration: { endStyle: 'SQUARED' }, expect: expectEnd(REFERENCE.squared), scad: scad(RECTANGLE_CALL, { Rounded_Square_Rounding: 1 }), minFaceArea: 20, knownDeviations: [POCKET_FLOOR] },
    { label: 'rounded', configuration: { endStyle: 'ROUNDED' }, expect: expectEnd(REFERENCE.round), scad: scad(ROUND_CALL), minFaceArea: 40, knownDeviations: [POCKET_FLOOR] },
    { label: 'coreSectionDepth 280.5', configuration: { coreSectionDepth: 280.5 }, expect: expectEnd(REFERENCE.depth280), scad: scad(RECTANGLE_CALL, { Core_Section_Depth: 280.5 }), minFaceArea: 20, knownDeviations: [POCKET_FLOOR] },
    { label: 'topPlateRecess 3', configuration: { topPlateRecess: 3 }, expect: expectEnd(REFERENCE.recess3), scad: scad(RECTANGLE_CALL, { Top_Plate_Recess: 3 }), minFaceArea: 20, knownDeviations: [POCKET_FLOOR] },
    { label: 'topPlateLipWidth 2', configuration: { topPlateLipWidth: 2 }, expect: expectEnd(REFERENCE.lip2), scad: scad(RECTANGLE_CALL, { Top_Plate_Lip_Width: 2 }), minFaceArea: 20, knownDeviations: [POCKET_FLOOR] },
  ],
};
